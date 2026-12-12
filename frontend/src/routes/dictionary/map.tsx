import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import type { ECElementEvent } from 'echarts/core'
import { useCallback, useMemo } from 'react'
import type { S } from '@/api/client'
import { useHookMap, useTaxonomy } from '@/api/queries'
import { EChart } from '@/components/EChart'
import { Empty, ErrorBox, Loading, PageHeader, Section } from '@/components/page'
import { CATEGORICAL, INK, NEUTRAL } from '@/lib/chart-theme'
import { fmtCompact, fmtInt, fmtScore } from '@/lib/format'

/**
 * Trang "/dictionary/map" Bản đồ hook. Dữ liệu: useHookMap → GET /api/hooks/map (tọa độ UMAP + cụm HDBSCAN do
 * analysis/cluster.py tính khi dựng từ điển); useTaxonomy → tên tiếng Việt của kiểu hook. Bấm chấm → mở video.
 */
export const Route = createFileRoute('/dictionary/map')({ component: HookMapPage })

/** Tối đa 7 cụm có màu riêng (theo đúng thứ tự bảng màu); cụm thứ 8 trở đi + điểm lạc loài gộp thành "khác" màu xám. */
const MAX_COLORED = 7

/** "Cụm 2 · Kể chuyện (8)": số thứ tự + kiểu hook hay gặp nhất trong cụm (tên tiếng Việt của bộ nhãn). */
function useClusterName() {
  const { data: tax } = useTaxonomy()
  return useCallback((c: S['HookMapCluster'], i: number) => {
    if (c.isNoise) return `Lạc loài (${c.size})`
    const vi = tax?.hooks.find((h) => h.slug === c.label)?.vi ?? c.label ?? 'không rõ'
    return `Cụm ${i + 1} · ${vi} (${c.size})`
  }, [tax])
}

/** Bước 8: bản đồ UMAP — mỗi chấm 1 câu hook, các hook giống nhau nằm gần nhau, tô màu theo cụm. */
function HookMapPage() {
  const { data, error, isLoading, refetch } = useHookMap()
  const navigate = useNavigate()
  const clusterName = useClusterName()

  const option = useMemo(() => {
    if (!data) return {}
    const colored = data.clusters.filter((c) => !c.isNoise).slice(0, MAX_COLORED)
    const rest = new Set(data.clusters.filter((c) => !colored.includes(c)).map((c) => c.id))
    const point = (p: S['HookMapPoint']) => ({ value: [p.x, p.y], p })
    const series: { name: string; type: string; symbolSize: number; itemStyle: { color: string; borderColor: string; borderWidth: number }; data: ReturnType<typeof point>[] }[] = colored.map((c, i) => ({
      name: clusterName(c, i),
      type: 'scatter',
      symbolSize: 11,
      itemStyle: { color: CATEGORICAL[i], borderColor: '#fff', borderWidth: 2 },   // viền nền 2px khi chấm chồng nhau
      data: data.points.filter((p) => p.clusterId === c.id).map(point),
    }))
    if (rest.size > 0)
      series.push({
        name: 'Khác / lạc loài',
        type: 'scatter',
        symbolSize: 9,
        itemStyle: { color: NEUTRAL, borderColor: '#fff', borderWidth: 2 },
        data: data.points.filter((p) => rest.has(p.clusterId)).map(point),
      })
    return {
      legend: { top: 0, textStyle: { color: INK.primary } },
      grid: { top: 40, left: 16, right: 16, bottom: 16, containLabel: false },
      // Trục UMAP không có đơn vị: chỉ khoảng cách giữa các chấm có nghĩa → ẩn số trên trục
      xAxis: { type: 'value', scale: true, axisLabel: { show: false }, splitLine: { lineStyle: { color: INK.grid } } },
      yAxis: { type: 'value', scale: true, axisLabel: { show: false }, splitLine: { lineStyle: { color: INK.grid } } },
      tooltip: {
        trigger: 'item',
        formatter: (x: { data: { p: S['HookMapPoint'] }; seriesName: string }) => {
          const p = x.data.p
          const esc = (s: string) => s.replace(/[&<>"]/g, (ch) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[ch]!)
          return `<div style="max-width:280px;white-space:normal"><b>${esc(p.hookText ?? '—')}</b><br/>` +
            `${esc(p.hookType ?? '')} · ${fmtCompact(p.plays)} view<br/><span style="color:${INK.secondary}">${esc(x.seriesName)} · bấm để mở video</span></div>`
        },
      },
      series,
    }
  }, [data, clusterName])

  const onClick = useCallback((e: ECElementEvent) => {
    const p = (e.data as { p?: S['HookMapPoint'] } | undefined)?.p
    if (p) void navigate({ to: '/videos/$id', params: { id: p.videoId } })
  }, [navigate])

  if (isLoading) return <Loading rows={8} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />

  return (
    <>
      <PageHeader
        title="Bản đồ hook"
        description={<>Mỗi chấm là 1 câu hook (nhúng bằng model bge-small chạy trên máy, nén 2 chiều bằng UMAP). Câu giống nghĩa nằm gần nhau;
          màu = cụm do HDBSCAN tự tìm. Bấm chấm để mở video. {data.week && <>Tuần {data.week}.</>}</>}
      />
      {data.points.length === 0 ? (
        <Empty title="Chưa có bản đồ">
          Bấm <Link to="/dictionary" className="underline">Dựng lại từ điển</Link>: bước đầu tiên là gom cụm câu hook (miễn phí, chạy trên máy).
        </Empty>
      ) : (
        <div className="grid gap-4 lg:grid-cols-3">
          <Section title={`${fmtInt(data.points.length)} câu hook`} className="lg:col-span-2">
            <EChart option={option} height={520} onClick={onClick} ariaLabel={`Bản đồ ${data.points.length} câu hook chia ${data.clusters.length} cụm`} />
          </Section>
          <Section title="Các cụm" description="Tên cụm = kiểu hook hay gặp nhất trong cụm. Câu tiêu biểu = câu gần tâm cụm nhất.">
            <ul className="space-y-3 text-sm">
              {data.clusters.map((c, i) => (
                <li key={c.id} className="flex gap-2">
                  <span aria-hidden className="mt-1 size-3 shrink-0 rounded-full"
                    style={{ background: !c.isNoise && i < MAX_COLORED ? CATEGORICAL[i] : NEUTRAL }} />
                  <div>
                    <div className="font-medium">{clusterName(c, i)}{c.trendScore != null && <span className="font-normal text-muted-foreground"> · điểm {fmtScore(c.trendScore)}</span>}</div>
                    {c.example && <div className="text-muted-foreground">“{c.example}”</div>}
                    {c.template && <code className="text-xs">{c.template}</code>}
                  </div>
                </li>
              ))}
            </ul>
          </Section>
        </div>
      )}
    </>
  )
}
