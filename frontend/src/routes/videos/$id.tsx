import { createFileRoute, Link } from '@tanstack/react-router'
import { ArrowLeft, ChevronLeft, ChevronRight, ExternalLink } from 'lucide-react'
import { type ReactNode, useEffect, useMemo, useState } from 'react'
import type { S } from '@/api/client'
import { useVideo } from '@/api/queries'
import { VideoFlags } from '@/components/badges'
import { EChart } from '@/components/EChart'
import { INK, SERIES } from '@/lib/chart-theme'
import { TikTokPlayer } from '@/components/media'
import { HookPanel } from '@/components/analysis'
import { ErrorBox, Loading, Section, Stat } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { fmtCompact, fmtDateTime, fmtInt, fmtPct, fmtScore, fmtWeek } from '@/lib/format'
import { readVideoList, setLastVideo } from '@/lib/video-nav'
import type { VideoListSearch } from './index'

/**
 * Trang "/videos/:id": chi tiết 1 video. Trình phát TikTok chính thức (không tải MP4 lên trình duyệt),
 * số liệu, lượt xem theo thời gian, "tìm thấy nhờ đâu" (seed + kênh), điểm từng tuần, khối phân tích hook.
 * Dữ liệu: useVideo → GET /api/videos/{id}. Khối HookPanel: khung hình GET /api/media/frames/{id}/{n},
 * gắn nhãn PUT/DELETE /api/videos/{id}/label.
 */
export const Route = createFileRoute('/videos/$id')({ component: VideoPage })

const CHANNEL: Record<string, string> = { Search: 'Tìm từ khóa', Hashtag: 'Hashtag', Sound: 'Nhạc', Feed: 'Feed For You' }

function VideoPage() {
  const { id } = Route.useParams()
  const { data, error, isLoading, refetch } = useVideo(id)
  useEffect(() => setLastVideo(id), [id])   // nhớ video vừa xem → về danh sách sẽ cuộn tới đúng dòng
  if (isLoading) return <><VideoNav id={id} /><Loading rows={10} /></>
  if (error || !data) return <><VideoNav id={id} /><ErrorBox error={error} onRetry={refetch} /></>
  const v = data.video

  return (
    <>
    <VideoNav id={id} />
    <div className="grid gap-6 lg:grid-cols-[340px_1fr]">
      <div className="space-y-3">
        <TikTokPlayer videoId={v.videoId} />
        <Button variant="outline" asChild className="w-full max-w-[340px]">
          <a href={v.url} target="_blank" rel="noreferrer"><ExternalLink /> Mở trên TikTok</a>
        </Button>
      </div>

      <div className="min-w-0 space-y-4">
        <div>
          <p className="text-sm text-muted-foreground">@{v.authorHandle ?? '?'} · đăng {fmtDateTime(v.createdAt)}{v.durationS ? ` · ${v.durationS}s` : ''}</p>
          <h1 className="mt-1 text-lg font-medium">{v.caption || <i className="text-muted-foreground">(không có chú thích)</i>}</h1>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <VideoFlags isAd={v.isAd} isBranded={v.isBranded} isPhoto={v.isPhoto} />
            {v.hashtags.map((t) => (
              <Link key={t} to="/videos" search={{ hashtag: t }} className="text-sm text-[#1757ac] hover:underline">#{t}</Link>
            ))}
          </div>
          {v.musicId && (
            <p className="mt-2 text-sm">
              Nhạc: <Link to="/sounds/$id" params={{ id: v.musicId }} className="font-medium hover:underline">{v.musicTitle ?? v.musicId}</Link>
            </p>
          )}
        </div>

        <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
          <Stat label="Điểm tuần" value={fmtScore(v.score)} hint={v.rank ? `hạng ${v.rank}` : 'không xếp hạng'} />
          <Stat label="Lượt xem" value={fmtCompact(v.plays)} hint={`${fmtCompact(v.velocity)} view/giờ`} />
          <Stat label="Tương tác" value={fmtPct(v.engagement)} hint="(like+bình luận+share+lưu) / view" />
          <Stat label="Lượt lưu" value={fmtCompact(v.saves)} hint={`${fmtCompact(v.shares)} lượt share`} />
        </div>

        <Section title="Lượt xem theo thời gian" description="Mỗi lần actor thấy lại video là 1 điểm.">
          <PlaysChart snaps={data.snapshots} />
        </Section>

        <div className="grid gap-4 md:grid-cols-2">
          <Section title="Tìm thấy nhờ đâu">
            <Table>
              <TableHeader><TableRow><TableHead>Lúc</TableHead><TableHead>Kênh</TableHead><TableHead>Seed</TableHead></TableRow></TableHeader>
              <TableBody>
                {data.foundBy.map((f, i) => (
                  <TableRow key={i}>
                    <TableCell className="text-muted-foreground">{fmtDateTime(f.observedAt)}</TableCell>
                    <TableCell>{CHANNEL[f.channel ?? ''] ?? f.channel ?? '—'}</TableCell>
                    <TableCell className="max-w-40 truncate">{f.seed ?? '—'}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </Section>
          <Section title="Điểm từng tuần">
            <ul className="space-y-1 text-sm tabular-nums">
              {data.scores.map((s) => (
                <li key={s.week} className="flex justify-between">
                  <span>Tuần {fmtWeek(s.week)}</span>
                  <span>điểm <b>{fmtScore(s.score)}</b>{s.rank ? ` · hạng ${fmtInt(s.rank)}` : ''}</span>
                </li>
              ))}
            </ul>
          </Section>
        </div>

        <HookPanel videoId={v.videoId} media={data.media} analysis={data.analysis} label={data.label} />
      </div>
    </div>
    </>
  )
}

/**
 * Thanh trên cùng: "← Danh sách video" (đúng bộ lọc + trang đã xem) và "‹ Trước / Sau ›" theo thứ tự danh sách.
 * Mở thẳng link video (không qua danh sách) → nút quay lại về trang Video mặc định, không có Trước/Sau.
 */
function VideoNav({ id }: { id: string }) {
  // Đọc 1 lần khi mở trang: danh sách không đổi trong lúc xem chi tiết
  const [list] = useState(() => readVideoList<VideoListSearch>())
  const i = list ? list.ids.indexOf(id) : -1
  const prev = i > 0 ? list!.ids[i - 1] : undefined
  const next = i >= 0 && i < list!.ids.length - 1 ? list!.ids[i + 1] : undefined

  return (
    <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
      <Button variant="ghost" size="sm" asChild className="-ml-2">
        <Link to="/videos" search={list?.search ?? {}}><ArrowLeft /> Danh sách video</Link>
      </Button>
      {i >= 0 && (
        <div className="flex items-center gap-2">
          <span className="text-sm tabular-nums text-muted-foreground">{i + 1} / {list!.ids.length}</span>
          <NavButton id={prev} label="Trước"><ChevronLeft /> Trước</NavButton>
          <NavButton id={next} label="Sau">Sau <ChevronRight /></NavButton>
        </div>
      )}
    </div>
  )
}

function NavButton({ id, label, children }: { id: string | undefined; label: string; children: ReactNode }) {
  if (!id) return <Button variant="outline" size="sm" disabled aria-label={`${label} (hết danh sách)`}>{children}</Button>
  return (
    <Button variant="outline" size="sm" asChild>
      <Link to="/videos/$id" params={{ id }}>{children}</Link>
    </Button>
  )
}

/** Đường lượt xem qua các lần snapshot (trục thời gian thật, không phải cách đều). */
function PlaysChart({ snaps }: { snaps: S['SnapshotDto'][] }) {
  const option = useMemo(() => ({
    grid: { left: 56, right: 24, top: 16, bottom: 32 },
    tooltip: { trigger: 'axis', valueFormatter: (v: number) => `${fmtInt(v)} lượt xem` },
    xAxis: { type: 'time', axisLine: { lineStyle: { color: INK.grid } } },
    yAxis: { type: 'value', axisLabel: { formatter: (v: number) => fmtCompact(v) }, splitLine: { lineStyle: { color: INK.grid } } },
    series: [{
      name: 'Lượt xem', type: 'line', color: SERIES[0], lineStyle: { width: 2 }, symbolSize: 8,
      data: snaps.filter((s) => s.plays != null).map((s) => [s.observedAt, s.plays]),
    }],
  }), [snaps])
  return (
    <>
      <EChart option={option} height={200} ariaLabel="Lượt xem của video theo thời gian" />
      {snaps.length < 2 && <p className="text-xs text-muted-foreground">Mới thấy video 1 lần: cần lần thứ 2 để thấy tốc độ tăng.</p>}
    </>
  )
}
