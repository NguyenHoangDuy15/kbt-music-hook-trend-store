import type { ColumnDef } from '@tanstack/react-table'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { Download, ExternalLink } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import type { S } from '@/api/client'
import { useHotSounds, useSoundSearch } from '@/api/queries'
import { RefreshSoundsButton } from '@/components/actions'
import { DataTable } from '@/components/DataTable'
import { CommerceBadge } from '@/components/badges'
import { Cover } from '@/components/media'
import { ErrorBox, Loading, PageHeader } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { fmtCompact, fmtInt, fmtScore, fmtWeek, timeAgo } from '@/lib/format'

type Search = { tab?: 'hot' | 'all'; q?: string; page?: number }

/**
 * Trang "/sounds": 2 tab.
 *   - "Nhạc hot": 150 bài của tuần (useHotSounds → GET /api/sounds/hot), xuất CSV (GET /api/sounds/hot/export.csv),
 *     nút "Lấy thêm nhạc hot mới" (RefreshSoundsButton → GET/POST /api/sounds/refresh, tốn tiền Apify).
 *   - "Tất cả bài": tìm mờ theo tên (useSoundSearch → GET /api/sounds?q=).
 */
export const Route = createFileRoute('/sounds/')({
  // Tham số trên URL (?tab=all&q=...&page=2) → F5 / gửi link vẫn giữ đúng chỗ đang xem
  validateSearch: (s: Record<string, unknown>): Search => ({
    tab: s.tab === 'all' ? 'all' : undefined,
    q: typeof s.q === 'string' && s.q ? s.q : undefined,
    page: Number(s.page) > 1 ? Number(s.page) : undefined,
  }),
  component: SoundsPage,
})

const SOURCE_LABEL: Record<string, string> = {
  top50: 'Top 50',
  viral50: 'Viral 50',
  manual_refresh: 'Nút',
  video_usage: 'Video',
}

function SoundsPage() {
  const search = Route.useSearch()
  const navigate = useNavigate({ from: Route.fullPath })
  const hot = useHotSounds()
  // Bài có trong danh sách TRƯỚC lần bấm nút → sau khi tải lại, bài không có ở đây được tô "Mới thêm"
  const [before, setBefore] = useState<Set<string> | null>(null)
  const markBefore = useCallback(() => setBefore(new Set(hot.data?.items.map((s) => s.musicId))), [hot.data])

  return (
    <>
      <PageHeader
        title="Nhạc"
        description={<>150 bài hot mỗi tuần = bảng xếp hạng Top/Viral 50 US + bài đang được nhiều video “sạch” dùng. Tuần {fmtWeek(hot.data?.week)}.</>}
        actions={
          <>
            <Button variant="outline" asChild>
              {/* Link tải file thẳng từ API (không qua JavaScript) */}
              <a href="/api/sounds/hot/export.csv" download>
                <Download /> Xuất CSV
              </a>
            </Button>
            <RefreshSoundsButton onDone={markBefore} />
          </>
        }
      />
      <Tabs value={search.tab ?? 'hot'} onValueChange={(t) => navigate({ search: { tab: t === 'all' ? 'all' : undefined } })}>
        <TabsList>
          <TabsTrigger value="hot">Hot 150 tuần này</TabsTrigger>
          <TabsTrigger value="all">Tất cả</TabsTrigger>
        </TabsList>
        <TabsContent value="hot" className="mt-4">
          {hot.isLoading ? <Loading /> : hot.error ? <ErrorBox error={hot.error} onRetry={hot.refetch} /> : (
            <HotTable items={hot.data?.items ?? []} before={before} />
          )}
        </TabsContent>
        <TabsContent value="all" className="mt-4">
          <AllSounds q={search.q ?? ''} page={search.page ?? 1} />
        </TabsContent>
      </Tabs>
    </>
  )
}

/** Bảng 150 bài hot, có ô lọc nhanh tại trình duyệt; bài mới thêm sau lần bấm nút được gắn nhãn "Mới thêm". */
function HotTable({ items, before }: { items: S['HotSoundDto'][]; before: Set<string> | null }) {
  const [filter, setFilter] = useState('')
  const rows = useMemo(() => {
    const f = filter.trim().toLowerCase()
    return f ? items.filter((s) => `${s.title} ${s.author}`.toLowerCase().includes(f)) : items
  }, [items, filter])
  const isAdded = useCallback((s: S['HotSoundDto']) => before != null && !before.has(s.musicId), [before])

  const columns = useMemo<ColumnDef<S['HotSoundDto']>[]>(() => [
    { accessorKey: 'rank', header: '#', meta: { className: 'w-10 tabular-nums text-muted-foreground' } },
    {
      id: 'title',
      header: 'Bài',
      accessorFn: (s) => s.title ?? '',
      cell: ({ row: { original: s } }) => (
        <div className="flex w-72 items-center gap-3">
          <Cover kind="sound" id={s.musicId} className="size-10 shrink-0" />
          <div className="min-w-0">
            <Link to="/sounds/$id" params={{ id: s.musicId }} className="block truncate font-medium hover:underline">
              {s.title ?? <span className="text-muted-foreground">(chưa có tên) {s.musicId}</span>}
            </Link>
            <div className="truncate text-xs text-muted-foreground">{s.author}</div>
          </div>
          {isAdded(s) && <Badge className="bg-[#00b894] text-white">Mới thêm</Badge>}
          {s.isNew && <Badge variant="outline">NEW</Badge>}
        </div>
      ),
    },
    { accessorKey: 'score', header: 'Điểm', cell: (c) => fmtScore(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    {
      id: 'sources',
      header: 'Nguồn',
      accessorFn: (s) => s.sources.join(','),
      cell: ({ row: { original: s } }) => (
        <div className="flex gap-1">
          {s.sources.map((x) => <Badge key={x} variant="outline" className="whitespace-nowrap">{SOURCE_LABEL[x] ?? x}</Badge>)}
        </div>
      ),
    },
    { accessorKey: 'bestChartRank', header: 'Hạng chart', cell: (c) => c.getValue<number | null>() ?? '—', meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'videoCount', header: 'Video US', meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'videoPlays', header: 'Lượt xem', cell: (c) => fmtCompact(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    {
      id: 'commerce',
      header: 'Thương mại',
      cell: ({ row: { original: s } }) => <CommerceBadge isCommerce={s.isCommerceMusic} hasRight={s.hasCommerceRight} />,
    },
    {
      id: 'open',
      header: '',
      cell: ({ row: { original: s } }) => (
        <a href={s.tikTokUrl} target="_blank" rel="noreferrer" aria-label="Mở trên TikTok" className="text-muted-foreground hover:text-foreground">
          <ExternalLink className="size-4" />
        </a>
      ),
    },
  ], [isAdded])

  return (
    <div className="space-y-3">
      <Input value={filter} onChange={(e) => setFilter(e.target.value)} placeholder="Lọc theo tên bài / tác giả…" className="max-w-xs" aria-label="Lọc" />
      <DataTable columns={columns} data={rows} getRowId={(s) => s.musicId}
        rowClassName={(s) => (isAdded(s) ? 'bg-[#00b894]/10' : undefined)} />
    </div>
  )
}

/** Tab tìm mọi bài trong kho (core.sound), phân trang ở server. */
function AllSounds({ q, page }: { q: string; page: number }) {
  const navigate = useNavigate({ from: Route.fullPath })
  const [text, setText] = useState(q)
  // Gõ xong 300ms mới tìm (debounce) → không gọi API mỗi phím
  useEffect(() => {
    const t = setTimeout(() => {
      if (text !== q) void navigate({ search: { tab: 'all', q: text || undefined } })
    }, 300)
    return () => clearTimeout(t)
  }, [text, q, navigate])

  const pageSize = 50
  const { data, error, isLoading, isFetching, refetch } = useSoundSearch(q, page, pageSize)
  const columns = useMemo<ColumnDef<S['SoundDto']>[]>(() => [
    {
      id: 'title',
      header: 'Bài',
      cell: ({ row: { original: s } }) => (
        <div className="flex min-w-56 items-center gap-3">
          <Cover kind="sound" id={s.musicId} className="size-9 shrink-0" />
          <div className="min-w-0">
            <Link to="/sounds/$id" params={{ id: s.musicId }} className="block truncate font-medium hover:underline">
              {s.title ?? s.musicId}
            </Link>
            <div className="truncate text-xs text-muted-foreground">{s.author}</div>
          </div>
        </div>
      ),
    },
    { id: 'original', header: 'Loại', cell: ({ row: { original: s } }) => (s.isOriginal ? 'Âm thanh gốc' : s.isOriginal === false ? 'Bài hát' : '—') },
    { id: 'commerce', header: 'Thương mại', cell: ({ row: { original: s } }) => <CommerceBadge isCommerce={s.isCommerceMusic} hasRight={s.hasCommerceRight} /> },
    { accessorKey: 'lastSeen', header: 'Thấy lần cuối', cell: (c) => timeAgo(c.getValue<string>()) },
  ], [])

  // API tìm nhạc không trả tổng số dòng → đủ 1 trang thì coi như còn trang sau
  const items = data ?? []
  const total = (page - 1) * pageSize + items.length + (items.length === pageSize ? 1 : 0)
  return (
    <div className="space-y-3">
      <Input value={text} onChange={(e) => setText(e.target.value)} placeholder="Tìm theo tên bài, tác giả hoặc music_id…" className="max-w-sm" aria-label="Tìm nhạc" />
      {isLoading ? <Loading /> : error ? <ErrorBox error={error} onRetry={refetch} /> : (
        <DataTable columns={columns} data={items} fetching={isFetching} getRowId={(s) => s.musicId}
          paging={{ page, pageSize, total, onPageChange: (p) => navigate({ search: { tab: 'all', q: q || undefined, page: p } }) }} />
      )}
      <p className="text-xs text-muted-foreground">{fmtInt(items.length)} bài trên trang này.</p>
    </div>
  )
}
