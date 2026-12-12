import { createFileRoute, Link } from '@tanstack/react-router'
import { ExternalLink } from 'lucide-react'
import { useMemo, useState } from 'react'
import type { S } from '@/api/client'
import { useSound } from '@/api/queries'
import { CollectVideosButton } from '@/components/actions'
import { CommerceBadge } from '@/components/badges'
import { EChart } from '@/components/EChart'
import { INK, SERIES } from '@/lib/chart-theme'
import { Cover, TikTokPlayer } from '@/components/media'
import { Empty, ErrorBox, Loading, Section } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { fmtCompact, fmtDateTime, fmtScore, fmtWeek } from '@/lib/format'
import { cn } from '@/lib/utils'

/**
 * Trang "/sounds/:id": chi tiết 1 bài nhạc. Thông tin bài + cờ thương mại, đường hạng trên Top 50 / Viral 50,
 * các tuần lọt top 150, video dùng bài. Dữ liệu: useSound → GET /api/sounds/{id}.
 */
export const Route = createFileRoute('/sounds/$id')({ component: SoundPage })

function SoundPage() {
  const { id } = Route.useParams()
  const { data, error, isLoading, refetch } = useSound(id)
  const [playing, setPlaying] = useState<string | null>(null)

  if (isLoading) return <Loading rows={10} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />
  const s = data.sound
  const current = playing ?? data.topVideos[0]?.videoId

  return (
    <>
      <div className="mb-6 flex flex-wrap items-center gap-4">
        <Cover kind="sound" id={s.musicId} className="size-20" />
        <div className="min-w-0 flex-1">
          <h1 className="text-2xl font-semibold tracking-tight">{s.title ?? s.musicId}</h1>
          <p className="text-muted-foreground">{s.author ?? 'Không rõ tác giả'}</p>
          <div className="mt-2 flex flex-wrap gap-2">
            <CommerceBadge isCommerce={s.isCommerceMusic} hasRight={s.hasCommerceRight} />
            {s.isOriginal && <Badge variant="outline">Âm thanh gốc</Badge>}
            {s.durationS != null && <Badge variant="outline">{s.durationS}s</Badge>}
          </div>
        </div>
        <div className="flex gap-2">
          <Button variant="outline" asChild>
            <a href={s.tikTokUrl} target="_blank" rel="noreferrer"><ExternalLink /> Mở trên TikTok</a>
          </Button>
          <CollectVideosButton defaultKind="sound" defaultValue={s.musicId} />
        </div>
      </div>

      <div className="grid gap-4 lg:grid-cols-3">
        <Section title="Hạng trên bảng xếp hạng" description="Hạng 1 ở trên cùng. Mỗi lần lấy chart là 1 điểm." className="lg:col-span-2">
          <RankChart points={data.chartHistory} />
        </Section>
        <Section title="Các tuần lọt top 150">
          {data.hotWeeks.length === 0 ? <p className="text-sm text-muted-foreground">Chưa lọt top tuần nào.</p> : (
            <ul className="space-y-1 text-sm">
              {data.hotWeeks.map((w) => (
                <li key={w.week} className="flex justify-between tabular-nums">
                  <span>Tuần {fmtWeek(w.week)}</span>
                  <span>hạng <b>{w.rank}</b> · điểm {fmtScore(w.score)}</span>
                </li>
              ))}
            </ul>
          )}
        </Section>
      </div>

      <Section title="Video US dùng bài này" description="Điểm cao nhất trước. Bấm để xem." className="mt-4">
        {data.topVideos.length === 0 ? (
          <Empty title="Chưa có video nào trong kho dùng bài này">Bấm “Lấy thêm video” để tìm video theo bài nhạc.</Empty>
        ) : (
          <div className="flex flex-col gap-4 md:flex-row">
            {current && <TikTokPlayer videoId={current} className="shrink-0" />}
            <ul className="grid flex-1 content-start gap-2 sm:grid-cols-2">
              {data.topVideos.map((v) => (
                <li key={v.videoId}>
                  <button
                    type="button"
                    onClick={() => setPlaying(v.videoId)}
                    className={cn('flex w-full gap-3 rounded-lg border p-2 text-left hover:bg-muted', v.videoId === current && 'border-primary bg-muted')}
                  >
                    <Cover kind="video" id={v.videoId} className="h-20 w-14 shrink-0" />
                    <div className="min-w-0 text-sm">
                      <p className="line-clamp-2">{v.caption || <i className="text-muted-foreground">(không có chú thích)</i>}</p>
                      <p className="mt-1 text-xs text-muted-foreground tabular-nums">{fmtCompact(v.plays)} lượt xem · điểm {fmtScore(v.score)}</p>
                      <Link to="/videos/$id" params={{ id: v.videoId }} className="text-xs underline" onClick={(e) => e.stopPropagation()}>
                        Chi tiết
                      </Link>
                    </div>
                  </button>
                </li>
              ))}
            </ul>
          </div>
        )}
      </Section>
    </>
  )
}

/** Mỗi chart (Top50, Viral50) 1 đường hạng theo thời gian. */
function RankChart({ points }: { points: S['ChartPoint'][] }) {
  const option = useMemo(() => {
    const charts = [...new Set(points.map((p) => p.chart))].sort()
    return {
      grid: { left: 40, right: 90, top: 32, bottom: 32 },
      legend: { top: 0, left: 0 },
      tooltip: { trigger: 'axis' },
      xAxis: { type: 'time', axisLine: { lineStyle: { color: INK.grid } } },
      // inverse: hạng 1 ở trên cùng (hạng càng nhỏ càng tốt)
      yAxis: { type: 'value', inverse: true, min: 1, max: 50, splitLine: { lineStyle: { color: INK.grid } } },
      series: charts.map((c, i) => ({
        name: c === 'Top50' ? 'Top 50' : c === 'Viral50' ? 'Viral 50' : c,
        type: 'line',
        color: SERIES[i % SERIES.length],
        lineStyle: { width: 2 },
        symbolSize: 8,
        endLabel: { show: true, formatter: '{a}', color: INK.secondary },
        data: points.filter((p) => p.chart === c).map((p) => [p.observedAt, p.rank]),
        tooltip: { valueFormatter: (v: number) => `hạng ${v}` },
      })),
    }
  }, [points])
  if (points.length === 0) return <p className="text-sm text-muted-foreground">Bài này chưa từng có mặt trên chart (vào danh sách nhờ số video dùng).</p>
  return (
    <>
      <EChart option={option} height={240} ariaLabel="Hạng của bài trên bảng xếp hạng theo thời gian" />
      <p className="text-xs text-muted-foreground">Lần cuối: {fmtDateTime(points.at(-1)?.observedAt)}</p>
    </>
  )
}
