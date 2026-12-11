import type { ColumnDef } from '@tanstack/react-table'
import { Link } from '@tanstack/react-router'
import { useMemo } from 'react'
import type { S } from '@/api/client'
import { useLlmUsage } from '@/api/queries'
import { DataTable } from '@/components/DataTable'
import { EChart } from '@/components/EChart'
import { ErrorBox, Loading, Section, Stat } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { INK, SERIES } from '@/lib/chart-theme'
import { fmtDateTime, fmtInt, fmtUsd } from '@/lib/format'

// Sổ chi phí Claude (raw.llm_call): mỗi lần gọi API 1 dòng, kể cả lần lỗi.

const PURPOSE: Record<string, string> = {
  'hook-full': 'Phân loại hook (khung hình)',
  'hook-metadata': 'Phân loại hook (chỉ chữ)',
  dictionary: 'Viết từ điển',
}

/** Dòng nhỏ ở trang Tổng quan: Claude tháng này + tổng. */
export function ClaudeSpendLine() {
  const { data } = useLlmUsage(1)
  if (!data) return null
  return (
    <p className="mt-3 border-t pt-3 text-sm">
      Claude API (tính riêng): tháng này <b className="tabular-nums">{fmtUsd(data.thisMonth.costUsd, 4)}</b> ·
      tổng <b className="tabular-nums">{fmtUsd(data.allTime.costUsd, 4)}</b> ({fmtInt(data.allTime.calls)} lần gọi).{' '}
      <Link to="/runs" hash="claude" className="underline">Xem sổ chi phí</Link>
    </p>
  )
}

function RefCell({ row }: { row: S['LlmCallDto'] }) {
  if (row.ref && row.purpose.startsWith('hook') && /^\d+$/.test(row.ref))
    return <Link to="/videos/$id" params={{ id: row.ref }} className="underline">{row.ref}</Link>
  return <span className="text-muted-foreground">{row.ref ?? '—'}</span>
}

function ResultCell({ row }: { row: S['LlmCallDto'] }) {
  if (row.ok) return <Badge variant="secondary">✓ Xong</Badge>
  return (
    <span title={row.error ?? ''}>
      <Badge variant="destructive">✕ Lỗi</Badge>{' '}
      <span className="text-xs text-muted-foreground">{row.error?.slice(0, 60)}</span>
    </span>
  )
}

export function ClaudeUsageSection() {
  const { data, error, isLoading, refetch } = useLlmUsage(100)

  const monthCols = useMemo<ColumnDef<S['LlmMonthRow']>[]>(() => [
    { accessorKey: 'month', header: 'Tháng' },
    { accessorKey: 'purpose', header: 'Việc', cell: (c) => PURPOSE[c.getValue<string>()] ?? c.getValue<string>() },
    { accessorKey: 'model', header: 'Model' },
    { accessorKey: 'calls', header: 'Lần gọi', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'failed', header: 'Lỗi', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'inputTokens', header: 'Token vào', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'outputTokens', header: 'Token ra', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'costUsd', header: 'Tiền', cell: (c) => fmtUsd(c.getValue<number>(), 4), meta: { className: 'text-right tabular-nums' } },
  ], [])

  const callCols = useMemo<ColumnDef<S['LlmCallDto']>[]>(() => [
    { accessorKey: 'at', header: 'Lúc', cell: (c) => fmtDateTime(c.getValue<string>()) },
    { accessorKey: 'purpose', header: 'Việc', cell: (c) => PURPOSE[c.getValue<string>()] ?? c.getValue<string>() },
    { accessorKey: 'ref', header: 'Cho', cell: (c) => <RefCell row={c.row.original} /> },
    { accessorKey: 'inputTokens', header: 'Vào', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'outputTokens', header: 'Ra', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'costUsd', header: 'Tiền', cell: (c) => fmtUsd(c.getValue<number>(), 5), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'ok', header: 'Kết quả', cell: (c) => <ResultCell row={c.row.original} /> },
  ], [])

  const daily = useMemo(() => data && {
    grid: { top: 16, left: 56, right: 8, bottom: 24 },
    xAxis: { type: 'category', data: data.daily.map((d) => d.day.slice(5)), axisLine: { lineStyle: { color: INK.grid } } },
    yAxis: { type: 'value', axisLabel: { formatter: (v: number) => `$${v}` }, splitLine: { lineStyle: { color: INK.grid } } },
    tooltip: { trigger: 'axis', valueFormatter: (v: number) => fmtUsd(v, 4) },
    series: [{
      type: 'bar', name: 'Tiền Claude', data: data.daily.map((d) => d.costUsd),
      itemStyle: { color: SERIES[0], borderRadius: [4, 4, 0, 0] }, barMaxWidth: 24,
    }],
  }, [data])

  if (isLoading) return <Loading rows={4} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />

  return (
    <div id="claude" className="mb-6 scroll-mt-24 space-y-4">
      <Section
        title="Chi phí Claude API"
        description="Mỗi lần gọi Claude ghi 1 dòng (kể cả lần lỗi; lỗi trước khi Anthropic xử lý thì $0). Tính theo giờ UTC như hóa đơn Anthropic; không tính vào ngân sách Apify $5."
      >
        <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
          <Stat label="Tháng này" value={fmtUsd(data.thisMonth.costUsd, 4)} hint={`${fmtInt(data.thisMonth.calls)} lần gọi`} />
          <Stat label="Từ trước tới nay" value={fmtUsd(data.allTime.costUsd, 4)} hint={`${fmtInt(data.allTime.calls)} lần gọi, ${fmtInt(data.allTime.failed)} lỗi`} />
          <Stat label="Token vào" value={fmtInt(data.allTime.inputTokens)} hint="gồm cả token đọc/ghi cache" />
          <Stat label="Token ra" value={fmtInt(data.allTime.outputTokens)} hint="gồm cả phần suy nghĩ" />
        </div>
        {data.daily.length > 0 && daily && (
          <div className="mt-4">
            <div className="mb-1 text-xs font-medium text-muted-foreground">Tiền mỗi ngày (30 ngày gần nhất)</div>
            <EChart option={daily} height={180} ariaLabel="Tiền Claude mỗi ngày trong 30 ngày gần nhất" />
          </div>
        )}
      </Section>
      <Section title="Theo tháng × việc × model">
        <DataTable columns={monthCols} data={data.byMonth} getRowId={(r) => `${r.month}-${r.purpose}-${r.model}`} />
      </Section>
      <Section title={`${fmtInt(data.recent.length)} lần gọi gần nhất`}>
        <DataTable columns={callCols} data={data.recent} getRowId={(r) => String(r.id)} />
      </Section>
    </div>
  )
}
