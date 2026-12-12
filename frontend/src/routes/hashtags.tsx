import type { ColumnDef } from '@tanstack/react-table'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { useCallback, useMemo } from 'react'
import type { S } from '@/api/client'
import { useHashtags, useHeatmap } from '@/api/queries'
import { DataTable } from '@/components/DataTable'
import { EChart } from '@/components/EChart'
import { INK, SEQ } from '@/lib/chart-theme'
import { ErrorBox, Loading, PageHeader, Section } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { fmtCompact, fmtInt, fmtScore, fmtWeek } from '@/lib/format'

/**
 * Trang "/hashtags": hashtag nổi của tuần (treemap + bảng) và heatmap "đăng lúc nào thì lên" (thứ × giờ New York).
 * Dữ liệu: useHashtags → GET /api/hashtags/top; useHeatmap → GET /api/videos/heatmap.
 * Bấm 1 hashtag → /videos?hashtag=… để xem video của tag đó.
 */
export const Route = createFileRoute('/hashtags')({ component: HashtagsPage })

// Thứ tự khớp HeatCell.day của API: 0 = thứ 2 … 6 = Chủ nhật
const DAYS = ['Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7', 'CN']

function HashtagsPage() {
  const tags = useHashtags(60)
  const heat = useHeatmap()
  return (
    <>
      <PageHeader
        title="Hashtag"
        description={<>Hashtag xuất hiện ở ≥ 2 video “sạch” tuần {fmtWeek(tags.data?.week)}, xếp theo số video lọt top 10%. Đã bỏ hashtag chung chung (#fyp, #viral…).</>}
      />
      {tags.isLoading ? <Loading rows={10} /> : tags.error || !tags.data ? <ErrorBox error={tags.error} onRetry={tags.refetch} /> : (
        <div className="space-y-4">
          <Section title="Bản đồ hashtag" description="Ô càng to = càng nhiều video; màu càng đậm = điểm trung bình càng cao. Bấm ô để xem video.">
            {/* 40 hashtag đầu: ô nhỏ hơn nữa không đủ chỗ ghi tên; bảng bên dưới có đủ */}
            <Treemap items={tags.data.items.slice(0, 40)} />
          </Section>
          <Section title="Đăng lúc nào?" description="Số video theo thứ và giờ đăng (giờ New York). Rê chuột để xem điểm trung bình của ô.">
            {heat.isLoading ? <Loading rows={4} /> : heat.data ? <Heatmap cells={heat.data.cells} /> : <ErrorBox error={heat.error} />}
          </Section>
          <HashtagTable items={tags.data.items} />
        </div>
      )}
    </>
  )
}

/** Ô càng to = càng nhiều video dùng tag; màu càng đậm = điểm trung bình càng cao. */
function Treemap({ items }: { items: S['HashtagStat'][] }) {
  const navigate = useNavigate()
  const option = useMemo(() => {
    const scores = items.map((t) => t.avgScore)
    return {
      tooltip: {
        formatter: (p: { data: { name: string; value: number; score: number; top: number } }) =>
          `#${p.data.name}<br/>${p.data.value} video · ${p.data.top} trong top 10%<br/>điểm TB ${fmtScore(p.data.score)}`,
      },
      // Màu = điểm TB, một tông xanh nhạt → đậm (độ lớn, không phải danh tính)
      visualMap: {
        type: 'continuous', dimension: 2, min: Math.min(...scores), max: Math.max(...scores), show: true,
        orient: 'horizontal', left: 0, bottom: 0, itemHeight: 120, text: ['điểm cao', 'thấp'],
        inRange: { color: [SEQ[0], SEQ[3], SEQ[6]] }, textStyle: { color: INK.secondary },
      },
      series: [{
        type: 'treemap', roam: false, nodeClick: false, breadcrumb: { show: false },
        top: 0, left: 0, right: 0, bottom: 40,
        itemStyle: { borderColor: '#fff', borderWidth: 2, gapWidth: 2 },
        label: { formatter: '#{b}', color: INK.primary, fontSize: 12 },
        data: items.map((t) => ({ name: t.tag, value: [t.videos, t.topVideos, t.avgScore], score: t.avgScore, top: t.topVideos })),
      }],
    }
  }, [items])
  const onClick = useCallback((p: { name?: string }) => {
    if (p.name) void navigate({ to: '/videos', search: { hashtag: p.name } })
  }, [navigate])
  return <EChart option={option} height={380} onClick={onClick} ariaLabel="Treemap các hashtag theo số video và điểm trung bình" />
}

/** Lưới 7 ngày × 24 giờ: màu = số video đăng ở khung giờ đó (chỉ video sạch của tuần). */
function Heatmap({ cells }: { cells: S['HeatCell'][] }) {
  const option = useMemo(() => {
    const max = Math.max(1, ...cells.map((c) => c.videos))
    return {
      grid: { left: 56, right: 16, top: 8, bottom: 64 },
      tooltip: {
        formatter: (p: { data: [number, number, number, number] }) =>
          `${DAYS[p.data[1]]}, ${p.data[0]}h<br/>${p.data[2]} video · điểm TB ${fmtScore(p.data[3])}`,
      },
      xAxis: { type: 'category', data: Array.from({ length: 24 }, (_, h) => `${h}h`), splitArea: { show: false }, axisTick: { show: false } },
      yAxis: { type: 'category', data: DAYS, inverse: true, axisTick: { show: false } },
      visualMap: {
        min: 0, max, calculable: false, orient: 'horizontal', left: 'center', bottom: 0, itemHeight: 160,
        text: [`${max} video`, '0'], inRange: { color: [SEQ[0], SEQ[6]] }, textStyle: { color: INK.secondary },
      },
      series: [{
        type: 'heatmap',
        itemStyle: { borderColor: '#fff', borderWidth: 2, borderRadius: 2 },
        data: cells.map((c) => [c.hour, c.day, c.videos, c.avgScore]),
        emphasis: { itemStyle: { borderColor: INK.primary, borderWidth: 1 } },
      }],
    }
  }, [cells])
  return <EChart option={option} height={300} ariaLabel="Heatmap số video theo thứ và giờ đăng" />
}

function HashtagTable({ items }: { items: S['HashtagStat'][] }) {
  const columns = useMemo<ColumnDef<S['HashtagStat']>[]>(() => [
    {
      accessorKey: 'tag', header: 'Hashtag',
      cell: ({ row: { original: t } }) => (
        <span className="flex items-center gap-2">
          <Link to="/videos" search={{ hashtag: t.tag }} className="font-medium hover:underline">#{t.tag}</Link>
          {t.isSeed && <Badge variant="outline">đang là seed</Badge>}
        </span>
      ),
    },
    { accessorKey: 'videos', header: 'Video', meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'topVideos', header: 'Trong top 10%', meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'avgScore', header: 'Điểm TB', cell: (c) => fmtScore(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'totalPlays', header: 'Tổng view', cell: (c) => fmtCompact(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
  ], [])
  return (
    <Section title="Bảng hashtag" description={`${fmtInt(items.length)} hashtag. Bấm tiêu đề cột để sắp xếp.`}>
      <DataTable columns={columns} data={items} getRowId={(t) => t.tag} />
    </Section>
  )
}
