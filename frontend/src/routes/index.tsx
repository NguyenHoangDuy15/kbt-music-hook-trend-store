import { createFileRoute, Link } from '@tanstack/react-router'
import { useMemo } from 'react'
import type { S } from '@/api/client'
import { useOverview } from '@/api/queries'
import { EChart } from '@/components/EChart'
import { INK, SERIES } from '@/lib/chart-theme'
import { ClaudeSpendLine } from '@/components/llm-usage'
import { ErrorBox, Loading, PageHeader, Section, Stat } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { fmtInt, fmtPct, fmtUsd, fmtWeek, timeAgo } from '@/lib/format'

/**
 * Trang "/" Tổng quan: thẻ số kho, chi phí Apify + Claude tháng này, số video mỗi tuần, tỉ lệ ảnh/quảng cáo,
 * seed đang dùng, lần chạy gần nhất mỗi actor.
 * Dữ liệu: useOverview → GET /api/stats/overview; ClaudeSpendLine → GET /api/llm/usage.
 */
export const Route = createFileRoute('/')({ component: OverviewPage })

// Tên tiếng Việt cho nguồn seed (enum SeedSource ở backend)
const SEED_LABEL: Record<string, string> = {
  CreativeCenter: 'Hashtag trend',
  HotSound: 'Nhạc hot',
  Snowball: 'Snowball',
  Manual: 'Nhập tay',
}

function OverviewPage() {
  const { data, error, isLoading, refetch } = useOverview()
  if (isLoading) return <Loading rows={10} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />

  return (
    <>
      <PageHeader
        title="Tổng quan"
        description={<>Kho trend TikTok US. Tuần mới nhất đã chấm điểm: <b>{fmtWeek(data.latestWeek)}</b> (tuần tính từ thứ 2, giờ New York).</>}
      />

      <div className="grid grid-cols-2 gap-3 lg:grid-cols-5">
        <Stat label="Video trong kho" value={fmtInt(data.videos)} />
        <Stat label="Video tuần này" value={fmtInt(data.videosLatestWeek)} hint="đã chấm điểm" />
        <Stat label="Nhạc hot tuần này" value={fmtInt(data.hotSoundsLatestWeek)} hint={<Link to="/sounds" className="underline">xem danh sách</Link>} />
        <Stat label="Bài nhạc" value={fmtInt(data.sounds)} />
        <Stat label="Creator" value={fmtInt(data.authors)} />
      </div>

      <div className="mt-4 grid gap-4 lg:grid-cols-3">
        <Section title="Chi phí Apify tháng này" className="lg:col-span-1">
          <SpendMeter spend={data.apifySpend} />
          <ClaudeSpendLine />
        </Section>
        <Section title="Video mỗi tuần" description="Tất cả video đã chấm điểm và video “sạch” (không quảng cáo, không thương hiệu)." className="lg:col-span-2">
          <WeeklyChart weeks={data.weeks} />
        </Section>
      </div>

      <div className="mt-4 grid gap-4 lg:grid-cols-3">
        <Section title="Tỉ lệ trong kho" description="Phần trăm trên tổng số video.">
          <dl className="grid grid-cols-3 gap-2 text-center">
            <Ratio label="Bài ảnh" value={data.ratios.photo} />
            <Ratio label="Quảng cáo" value={data.ratios.ad} />
            <Ratio label="Thương hiệu" value={data.ratios.branded} />
          </dl>
        </Section>
        <Section title="Seed đang dùng" description="Hashtag / từ khóa / nhạc để tìm video tuần tới.">
          <ul className="space-y-1 text-sm">
            {Object.entries(data.activeSeedsBySource).map(([k, n]) => (
              <li key={k} className="flex justify-between">
                <span>{SEED_LABEL[k] ?? k}</span>
                <span className="tabular-nums font-medium">{fmtInt(n)}</span>
              </li>
            ))}
          </ul>
        </Section>
        <Section title="Lần chạy gần nhất" description={<Link to="/runs" className="underline">Xem toàn bộ lịch sử</Link>}>
          <LastRuns runs={data.lastRuns} />
        </Section>
      </div>
    </>
  )
}

/** Thanh chi phí: đã tiêu / $5 của gói Free, vạch đứng = trần an toàn BudgetGuard. */
function SpendMeter({ spend }: { spend: S['SpendInfo'] }) {
  // Cả thanh = $5 của gói; vạch = trần an toàn (Budget:Apify:MonthlyUsd); quá 80% trần thì đổi màu cảnh báo
  const pct = Math.min(100, (spend.monthUsd / spend.planUsd) * 100)
  const capPct = Math.min(100, (spend.capUsd / spend.planUsd) * 100)
  const warn = spend.monthUsd >= spend.capUsd * 0.8
  return (
    <div>
      <div className="text-3xl font-semibold tabular-nums">
        {fmtUsd(spend.monthUsd)} <span className="text-base font-normal text-muted-foreground">/ {fmtUsd(spend.planUsd, 0)}</span>
      </div>
      <div
        className="relative mt-3 h-3 rounded-full bg-muted"
        role="meter"
        aria-valuemin={0}
        aria-valuemax={spend.planUsd}
        aria-valuenow={spend.monthUsd}
        aria-label="Chi phí Apify tháng này"
      >
        <div className="h-3 rounded-full" style={{ width: `${pct}%`, background: warn ? '#f18a59' : SERIES[0] }} />
        <div className="absolute -top-1 h-5 w-0.5" style={{ left: `${capPct}%`, background: INK.primary }} />
      </div>
      <p className="mt-2 text-xs text-muted-foreground">
        Vạch đứng = trần an toàn {fmtUsd(spend.capUsd)}: chạm trần thì mọi job tự dừng, không vượt $5.
        {warn && <b className="text-foreground"> Đã dùng trên 80% trần.</b>}
      </p>
    </div>
  )
}

function WeeklyChart({ weeks }: { weeks: S['WeekStat'][] }) {
  const option = useMemo(() => {
    const x = weeks.map((w) => fmtWeek(w.week))
    // Nhãn tên chuỗi ở cuối đường (ngoài chú thích) → không phải dò màu
    const endLabel = { show: true, formatter: '{a}', color: INK.secondary }
    return {
      grid: { left: 48, right: 110, top: 32, bottom: 32 },
      legend: { top: 0, left: 0, textStyle: { color: INK.secondary } },
      tooltip: { trigger: 'axis' },
      xAxis: { type: 'category', data: x, axisLine: { lineStyle: { color: INK.grid } }, axisTick: { show: false } },
      yAxis: { type: 'value', splitLine: { lineStyle: { color: INK.grid } }, minInterval: 1 },
      series: [
        { name: 'Tất cả', type: 'line', data: weeks.map((w) => w.videos), color: SERIES[0], lineStyle: { width: 2 }, symbolSize: 8, endLabel },
        { name: 'Video sạch', type: 'line', data: weeks.map((w) => w.eligible), color: SERIES[1], lineStyle: { width: 2 }, symbolSize: 8, endLabel },
      ],
    }
  }, [weeks])
  if (weeks.length === 0) return <p className="text-sm text-muted-foreground">Chưa có tuần nào được chấm điểm.</p>
  return (
    <>
      <EChart option={option} height={240} ariaLabel="Biểu đồ số video mỗi tuần" />
      {weeks.length === 1 && <p className="text-xs text-muted-foreground">Mới có 1 tuần dữ liệu: đường sẽ hiện khi có tuần thứ 2.</p>}
    </>
  )
}

function Ratio({ label, value }: { label: string; value: number }) {
  return (
    <div className="rounded-md bg-muted/60 p-2">
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="text-lg font-semibold tabular-nums">{fmtPct(value)}</dd>
    </div>
  )
}

/** Lần chạy gần nhất của mỗi actor; actor id "user~tên" chỉ hiện phần tên. */
function LastRuns({ runs }: { runs: S['LastRun'][] }) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Actor</TableHead>
          <TableHead>Khi nào</TableHead>
          <TableHead className="text-right">Chi phí</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {runs.map((r) => (
          <TableRow key={r.actor}>
            <TableCell className="max-w-36 truncate" title={r.actor}>
              {r.actor.split('~')[1] ?? r.actor}
              {r.status !== 'Succeeded' && <Badge variant="destructive" className="ml-1">{r.status}</Badge>}
            </TableCell>
            <TableCell className="text-muted-foreground">{timeAgo(r.startedAt)}</TableCell>
            <TableCell className="text-right tabular-nums">{fmtUsd(r.costUsd, 3)}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  )
}
