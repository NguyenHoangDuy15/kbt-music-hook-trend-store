import type { ColumnDef } from '@tanstack/react-table'
import { createFileRoute } from '@tanstack/react-router'
import { useMemo } from 'react'
import type { S } from '@/api/client'
import { useRuns } from '@/api/queries'
import { AnalysisSection } from '@/components/analysis'
import { DataTable } from '@/components/DataTable'
import { ClaudeUsageSection } from '@/components/llm-usage'
import { ErrorBox, Loading, PageHeader } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { fmtDateTime, fmtInt, fmtUsd } from '@/lib/format'

/**
 * Trang "/runs" Lịch sử chạy: mọi lần gọi Apify (useRuns → GET /api/runs) với trạng thái, số item, tiền, lỗi;
 * khối Phân tích video (AnalysisSection → /api/analysis/*) và sổ chi phí Claude (ClaudeUsageSection → GET /api/llm/usage).
 */
export const Route = createFileRoute('/runs')({ component: RunsPage })

const TRIGGER: Record<string, string> = { Weekly: 'Hằng tuần', Manual: 'Nút bấm', Pilot: 'Chạy thử' }
const STATUS: Record<string, { label: string; variant: 'default' | 'secondary' | 'destructive' | 'outline' }> = {
  Succeeded: { label: '✓ Xong', variant: 'secondary' },
  Failed: { label: '✕ Lỗi', variant: 'destructive' },
  Running: { label: '… Đang chạy', variant: 'default' },
  Skipped: { label: '− Bỏ qua', variant: 'outline' },
}

function RunsPage() {
  const { data, error, isLoading, refetch } = useRuns(200)
  const columns = useMemo<ColumnDef<S['RunDto']>[]>(() => [
    { accessorKey: 'id', header: '#', meta: { className: 'tabular-nums text-muted-foreground' } },
    { accessorKey: 'startedAt', header: 'Bắt đầu', cell: (c) => fmtDateTime(c.getValue<string>()) },
    { accessorKey: 'actor', header: 'Actor', cell: (c) => <span title={c.getValue<string>()}>{c.getValue<string>().split('~')[1] ?? c.getValue<string>()}</span> },
    { accessorKey: 'trigger', header: 'Kiểu', cell: (c) => TRIGGER[c.getValue<string>()] ?? c.getValue<string>() },
    {
      accessorKey: 'status', header: 'Trạng thái',
      // Trạng thái có biểu tượng + chữ, không chỉ dựa vào màu
      cell: (c) => {
        const s = STATUS[c.getValue<string>()] ?? { label: c.getValue<string>(), variant: 'outline' as const }
        return <Badge variant={s.variant}>{s.label}</Badge>
      },
    },
    { accessorKey: 'items', header: 'Số dòng', cell: (c) => fmtInt(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'costUsd', header: 'Chi phí', cell: (c) => fmtUsd(c.getValue<number>(), 3), meta: { className: 'text-right tabular-nums' } },
    {
      accessorKey: 'error', header: 'Lỗi / ghi chú',
      cell: (c) => <span className="line-clamp-2 max-w-72 text-xs text-muted-foreground" title={c.getValue<string | null>() ?? ''}>{c.getValue<string | null>() ?? ''}</span>,
    },
  ], [])

  if (isLoading) return <Loading rows={10} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />
  const total = data.reduce((s, r) => s + r.costUsd, 0)
  return (
    <>
      <PageHeader
        title="Lịch sử chạy"
        description={<>Mỗi lần gọi actor Apify (hằng tuần hoặc nút bấm). Tổng {fmtInt(data.length)} lần gần nhất: <b>{fmtUsd(total, 3)}</b>. Chi tiết job ở <a className="underline" href="/hangfire" target="_blank" rel="noreferrer">bảng Hangfire</a> (cổng 5080).</>}
      />
      <AnalysisSection />
      <ClaudeUsageSection />
      <DataTable columns={columns} data={data} getRowId={(r) => String(r.id)} />
    </>
  )
}
