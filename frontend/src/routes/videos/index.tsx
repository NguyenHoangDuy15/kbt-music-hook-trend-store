import type { ColumnDef } from '@tanstack/react-table'
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router'
import { X } from 'lucide-react'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { S } from '@/api/client'
import { useTaxonomy, useVideos, type VideoQuery } from '@/api/queries'
import { PACING } from '@/lib/labels'
import { CollectVideosButton } from '@/components/actions'
import { VideoFlags } from '@/components/badges'
import { DataTable } from '@/components/DataTable'
import { EChart } from '@/components/EChart'
import { INK, SERIES } from '@/lib/chart-theme'
import { Cover } from '@/components/media'
import { ErrorBox, Loading, PageHeader, Section } from '@/components/page'
import { getLastVideo, saveVideoList } from '@/lib/video-nav'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { fmtCompact, fmtPct, fmtScore, fmtWeek, timeAgo } from '@/lib/format'

type Sort = NonNullable<VideoQuery['sort']>
type Pacing = NonNullable<VideoQuery['pacing']>
export type VideoListSearch = Search
type Search = {
  hashtag?: string; musicId?: string; minScore?: number; sort?: Sort; ads?: boolean; page?: number
  pacing?: Pacing; hook?: string; format?: string
}
const SORTS: Record<Sort, string> = {
  score: 'Điểm cao nhất',
  velocity: 'Lên view nhanh nhất',
  engagement: 'Tương tác cao nhất',
  plays: 'Nhiều view nhất',
  recent: 'Mới đăng nhất',
}

/**
 * Trang "/videos": video đã chấm điểm của tuần mới nhất. Lọc, sắp xếp, phân trang đều nằm trên URL
 * (?hashtag=…&pacing=Fast&page=2) → F5, gửi link hay quay lại vẫn giữ đúng chỗ.
 * Dữ liệu: useVideos → GET /api/videos; useTaxonomy → GET /api/analysis/taxonomy (danh sách kiểu hook để lọc).
 * Nút "Lấy thêm video" (CollectVideosButton) → GET /api/collect/check + POST /api/collect (tốn tiền Apify).
 */
export const Route = createFileRoute('/videos/')({
  // Đọc tham số URL thành kiểu an toàn: giá trị lạ/sai → bỏ (undefined) thay vì làm hỏng truy vấn
  validateSearch: (s: Record<string, unknown>): Search => ({
    hashtag: typeof s.hashtag === 'string' && s.hashtag ? s.hashtag : undefined,
    musicId: typeof s.musicId === 'string' && s.musicId ? s.musicId : undefined,
    minScore: s.minScore != null && !Number.isNaN(Number(s.minScore)) ? Number(s.minScore) : undefined,
    sort: typeof s.sort === 'string' && s.sort in SORTS ? (s.sort as Sort) : undefined,
    ads: s.ads === true || s.ads === 'true' ? true : undefined,
    page: Number(s.page) > 1 ? Number(s.page) : undefined,
    pacing: s.pacing === 'Fast' || s.pacing === 'Medium' || s.pacing === 'Slow' ? s.pacing : undefined,
    hook: typeof s.hook === 'string' && s.hook ? s.hook : undefined,
    format: typeof s.format === 'string' && s.format ? s.format : undefined,
  }),
  component: VideosPage,
})

const PAGE_SIZE = 50

function VideosPage() {
  const search = Route.useSearch()
  const navigate = useNavigate({ from: Route.fullPath })
  // Đổi bộ lọc → về trang 1
  const setFilter = useCallback(
    (patch: Partial<Search>) => navigate({ search: (prev) => ({ ...prev, ...patch, page: undefined }) }),
    [navigate],
  )
  const query = useVideos({
    hashtag: search.hashtag,
    musicId: search.musicId,
    minScore: search.minScore,
    includeAds: search.ads,
    sort: search.sort,
    pacing: search.pacing,
    hookType: search.hook,
    format: search.format,
    page: search.page ?? 1,
    pageSize: PAGE_SIZE,
  })
  const { data, error, isLoading, isFetching, refetch } = query

  // Nhớ bộ lọc + thứ tự video → trang chi tiết có nút "← Danh sách video" và "Trước / Sau"
  useEffect(() => {
    if (data) saveVideoList<Search>({ search, ids: data.items.map((v) => v.videoId) })
  }, [data, search])

  // Quay về từ trang chi tiết → cuộn tới video vừa xem (1 lần mỗi lần mở trang)
  const [lastId] = useState(getLastVideo)
  const scrolled = useRef(false)
  useEffect(() => {
    if (scrolled.current || !data || !lastId || !data.items.some((v) => v.videoId === lastId)) return
    // Chờ router khôi phục cuộn (đưa về đầu trang) xong rồi mới cuộn tới dòng video.
    // Bật cờ trong hẹn giờ: StrictMode chạy effect 2 lần, lần 1 bị hủy hẹn giờ.
    const t = setTimeout(() => {
      scrolled.current = true
      document.getElementById(`video-row-${lastId}`)?.scrollIntoView({ block: 'center' })
    }, 150)
    return () => clearTimeout(t)
  }, [data, lastId])

  return (
    <>
      <PageHeader
        title="Video"
        description={<>Video TikTok US đã chấm điểm tuần {fmtWeek(data?.week)}. Điểm = 60% tốc độ lên view + 40% tương tác, so với các video khác cùng tuần.</>}
        actions={<CollectVideosButton defaultValue={search.hashtag ?? ''} />}
      />

      {/* key: đổi hashtag từ bên ngoài (bấm #tag trong bảng) → tạo lại bộ lọc với ô nhập mới */}
      <Filters key={search.hashtag ?? ''} search={search} setFilter={setFilter} />

      {isLoading ? <Loading rows={10} /> : error || !data ? <ErrorBox error={error} onRetry={refetch} /> : (
        <div className="space-y-4">
          <Section title="Lượt xem × tương tác" description="Mỗi chấm là 1 video của trang đang xem. Góc trên bên phải = vừa nhiều view vừa tương tác cao. Bấm chấm để mở video.">
            <Scatter items={data.items} />
          </Section>
          <VideoTable page={data} fetching={isFetching} highlightId={lastId} onPage={(p) => navigate({ search: (prev) => ({ ...prev, page: p > 1 ? p : undefined }) })}
            onHashtag={(tag) => setFilter({ hashtag: tag })} />
        </div>
      )}
    </>
  )
}

/** Hàng bộ lọc. Ô hashtag chờ 400ms sau phím cuối mới đổi URL (không gọi API mỗi phím). */
function Filters({ search, setFilter }: { search: Search; setFilter: (p: Partial<Search>) => void }) {
  const [tag, setTag] = useState(search.hashtag ?? '')
  const { data: tax } = useTaxonomy()
  useEffect(() => {
    const t = setTimeout(() => {
      const v = tag.trim().replace(/^#/, '')
      if (v !== (search.hashtag ?? '')) setFilter({ hashtag: v || undefined })
    }, 400)
    return () => clearTimeout(t)
  }, [tag, search.hashtag, setFilter])

  return (
    <div className="mb-4 flex flex-wrap items-center gap-2">
      <Input value={tag} onChange={(e) => setTag(e.target.value)} placeholder="#hashtag" className="w-44" aria-label="Lọc theo hashtag" />
      <Select value={search.sort ?? 'score'} onValueChange={(v) => setFilter({ sort: v === 'score' ? undefined : (v as Sort) })}>
        <SelectTrigger className="w-48" aria-label="Sắp xếp"><SelectValue /></SelectTrigger>
        <SelectContent>
          {Object.entries(SORTS).map(([k, label]) => <SelectItem key={k} value={k}>{label}</SelectItem>)}
        </SelectContent>
      </Select>
      <Select value={search.minScore != null ? String(search.minScore) : 'all'}
        onValueChange={(v) => setFilter({ minScore: v === 'all' ? undefined : Number(v) })}>
        <SelectTrigger className="w-40" aria-label="Điểm tối thiểu"><SelectValue /></SelectTrigger>
        <SelectContent>
          <SelectItem value="all">Mọi điểm</SelectItem>
          <SelectItem value="0">Điểm ≥ 0 (trên TB)</SelectItem>
          <SelectItem value="1">Điểm ≥ 1</SelectItem>
          <SelectItem value="2">Điểm ≥ 2 (rất nổi)</SelectItem>
        </SelectContent>
      </Select>
      <Select value={search.pacing ?? 'all'} onValueChange={(v) => setFilter({ pacing: v === 'all' ? undefined : (v as Pacing) })}>
        <SelectTrigger className="w-40" aria-label="Nhịp cắt cảnh"><SelectValue /></SelectTrigger>
        <SelectContent>
          <SelectItem value="all">Mọi nhịp</SelectItem>
          {(['Fast', 'Medium', 'Slow'] as const).map((p) => <SelectItem key={p} value={p}>Nhịp {PACING[p].toLowerCase()}</SelectItem>)}
        </SelectContent>
      </Select>
      {tax && (
        <Select value={search.hook ?? 'all'} onValueChange={(v) => setFilter({ hook: v === 'all' ? undefined : v })}>
          <SelectTrigger className="w-48" aria-label="Kiểu hook (nhãn AI)"><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="all">Mọi kiểu hook</SelectItem>
            {tax.hooks.map((h) => <SelectItem key={h.slug} value={h.slug}>{h.vi}</SelectItem>)}
            <SelectItem value="other">Khác</SelectItem>
          </SelectContent>
        </Select>
      )}
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={!!search.ads} onChange={(e) => setFilter({ ads: e.target.checked || undefined })} />
        Gồm quảng cáo / thương hiệu
      </label>
      {search.musicId && (
        <Button variant="secondary" size="sm" onClick={() => setFilter({ musicId: undefined })}>
          Nhạc {search.musicId} <X />
        </Button>
      )}
    </div>
  )
}

/** Bảng video (phân trang ở server). Dòng của video vừa xem được tô vàng để dễ tìm lại. */
function VideoTable({ page, fetching, highlightId, onPage, onHashtag }: {
  page: S['VideoPage']
  fetching: boolean
  highlightId: string | null
  onPage: (p: number) => void
  onHashtag: (tag: string) => void
}) {
  const columns = useMemo<ColumnDef<S['VideoItem']>[]>(() => [
    { accessorKey: 'rank', header: '#', cell: (c) => c.getValue<number | null>() ?? '—', meta: { className: 'w-10 tabular-nums text-muted-foreground' } },
    {
      id: 'video',
      header: 'Video',
      cell: ({ row: { original: v } }) => (
        <div id={`video-row-${v.videoId}`} className="flex min-w-72 max-w-md scroll-mt-24 gap-3">
          <Cover kind="video" id={v.videoId} className="h-20 w-14 shrink-0" />
          <div className="min-w-0 space-y-1">
            <Link to="/videos/$id" params={{ id: v.videoId }} className="line-clamp-2 text-sm hover:underline">
              {v.caption || <i className="text-muted-foreground">(không có chú thích)</i>}
            </Link>
            <div className="text-xs text-muted-foreground">@{v.authorHandle ?? '?'} · {timeAgo(v.createdAt)}</div>
            <div className="flex flex-wrap gap-1">
              <VideoFlags isAd={v.isAd} isBranded={v.isBranded} isPhoto={v.isPhoto} />
              {v.hashtags.slice(0, 4).map((t) => (
                <button key={t} type="button" onClick={() => onHashtag(t)} className="text-xs text-[#1757ac] hover:underline">#{t}</button>
              ))}
            </div>
          </div>
        </div>
      ),
    },
    {
      id: 'music',
      header: 'Nhạc',
      cell: ({ row: { original: v } }) => v.musicId ? (
        <Link to="/sounds/$id" params={{ id: v.musicId }} className="line-clamp-2 max-w-40 text-sm hover:underline">{v.musicTitle ?? v.musicId}</Link>
      ) : '—',
    },
    { accessorKey: 'plays', header: 'Lượt xem', cell: (c) => fmtCompact(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'velocity', header: 'View/giờ', cell: (c) => fmtCompact(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    { accessorKey: 'engagement', header: 'Tương tác', cell: (c) => fmtPct(c.getValue<number>()), meta: { className: 'text-right tabular-nums' } },
    {
      accessorKey: 'score', header: 'Điểm',
      cell: (c) => <Badge variant={c.getValue<number>() >= 1 ? 'default' : 'secondary'} className="tabular-nums">{fmtScore(c.getValue<number>())}</Badge>,
      meta: { className: 'text-right' },
    },
  ], [onHashtag])

  return (
    <DataTable columns={columns} data={page.items} fetching={fetching} getRowId={(v) => v.videoId}
      rowClassName={(v) => (v.videoId === highlightId ? 'bg-amber-50 hover:bg-amber-100' : undefined)}
      paging={{ page: page.page, pageSize: page.pageSize, total: page.total, onPageChange: onPage }} />
  )
}

/** Biểu đồ phân tán lượt xem (trục log) × tương tác của các video trên trang hiện tại; bấm chấm → mở video. */
function Scatter({ items }: { items: S['VideoItem'][] }) {
  const navigate = useNavigate()
  const option = useMemo(() => ({
    grid: { left: 56, right: 24, top: 16, bottom: 48 },
    tooltip: {
      trigger: 'item',
      formatter: (p: { data: [number, number, string, string] }) =>
        `${escapeHtml(p.data[3].slice(0, 80))}<br/>${fmtCompact(p.data[0])} lượt xem · tương tác ${fmtPct(p.data[1])}`,
    },
    // Trục log: view trải từ vài nghìn tới hàng chục triệu → trục thường dồn hết về 1 góc
    xAxis: { type: 'log', name: 'Lượt xem', nameLocation: 'middle', nameGap: 30, axisLabel: { formatter: (v: number) => fmtCompact(v) }, splitLine: { lineStyle: { color: INK.grid } } },
    yAxis: { type: 'value', name: 'Tương tác', axisLabel: { formatter: (v: number) => fmtPct(v, 0) }, splitLine: { lineStyle: { color: INK.grid } } },
    series: [{
      type: 'scatter',
      symbolSize: 9,
      itemStyle: { color: SERIES[0], opacity: 0.75, borderColor: '#fff', borderWidth: 1 },
      data: items.filter((v) => v.plays > 0).map((v) => [v.plays, v.engagement, v.videoId, v.caption ?? '']),
    }],
  }), [items])
  const onClick = useCallback(
    (p: { data?: unknown }) => {
      const id = (p.data as [number, number, string] | undefined)?.[2]
      if (id) void navigate({ to: '/videos/$id', params: { id } })
    },
    [navigate],
  )
  return <EChart option={option} height={300} onClick={onClick} ariaLabel="Biểu đồ phân tán lượt xem và tỉ lệ tương tác của video" />
}

/** Chú thích video là chữ của người khác → thoát HTML trước khi đưa vào tooltip (ECharts render HTML). */
function escapeHtml(s: string) {
  return s.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]!)
}
