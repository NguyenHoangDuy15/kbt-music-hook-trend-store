import { createFileRoute, Link } from '@tanstack/react-router'
import { Download } from 'lucide-react'
import { useDictionary, useDictionaryStatus } from '@/api/queries'
import { BuildDictionaryButton, EntryCard } from '@/components/dictionary'
import { Empty, ErrorBox, Loading, PageHeader, Stat } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { fmtInt, timeAgo } from '@/lib/format'

/**
 * Trang "/dictionary" Từ điển style: các mục theo tab Hook / Format / Nhịp, mỗi mục 1 EntryCard.
 * Dữ liệu: useDictionary → GET /api/dictionary; useDictionaryStatus → GET /api/dictionary/status (số mục, ước tính tiền).
 * Tải file: GET /api/dictionary/export?format=md|json. Nút dựng lại: POST /api/dictionary/build (Claude Sonnet, tốn tiền).
 */
export const Route = createFileRoute('/dictionary/')({ component: DictionaryPage })

const KINDS = [
  { kind: 'Hook', label: 'Kiểu hook', hint: '3 giây đầu giữ người xem bằng cách nào' },
  { kind: 'Format', label: 'Format', hint: 'Cách quay cả video' },
  { kind: 'Pacing', label: 'Nhịp dựng', hint: 'Cắt cảnh nhanh hay chậm (đo bằng ffmpeg)' },
] as const

/** Bước 8: từ điển style — sản phẩm giao cho người làm video. */
function DictionaryPage() {
  const status = useDictionaryStatus()
  const entries = useDictionary()

  if (status.isLoading || entries.isLoading) return <Loading rows={8} />
  if (status.error || !status.data) return <ErrorBox error={status.error} onRetry={status.refetch} />
  if (entries.error || !entries.data) return <ErrorBox error={entries.error} onRetry={entries.refetch} />
  const s = status.data
  const list = entries.data

  return (
    <>
      <PageHeader
        title="Từ điển style"
        description={<>Các kiểu hook / format / nhịp đang chạy trên TikTok US, kèm câu mẫu, video ví dụ và nhạc hay đi kèm.
          Mỗi mục cần ≥ 3 video. Xem các câu hook giống nhau nằm gần nhau ở <Link to="/dictionary/map" className="underline">bản đồ hook</Link>.</>}
        actions={<>
          <Button size="sm" variant="outline" asChild>
            <a href="/api/dictionary/export?format=md" download><Download /> Markdown</a>
          </Button>
          <Button size="sm" variant="outline" asChild>
            <a href="/api/dictionary/export?format=json" download="tu-dien-style.json"><Download /> JSON</a>
          </Button>
          <BuildDictionaryButton status={s} />
        </>}
      />

      <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Stat label="Mục trong từ điển" value={fmtInt(s.entries)} hint={`${fmtInt(s.withExamples)} mục có ≥ 3 ví dụ`} />
        <Stat label="Video đã phân loại" value={fmtInt(s.plan.analyzedVideos)} hint="nguồn dựng từ điển (Bước 7)" />
        <Stat label="Câu hook trên bản đồ" value={fmtInt(s.mapPoints)} hint={s.mapWeek ? `tuần ${s.mapWeek}` : 'chưa gom cụm'} />
        <Stat label="Cập nhật" value={s.updatedAt ? timeAgo(s.updatedAt) : '—'}
          hint={s.plan.needWriting > 0 ? `${s.plan.needWriting} mục có ví dụ mới chờ AI viết` : 'mọi mục đã cập nhật'} />
      </div>

      {list.length === 0 ? (
        <Empty title="Chưa có mục nào">
          {s.plan.analyzedVideos === 0
            ? 'Cần AI phân loại hook trước (Bước 7, trang Lịch sử chạy → "Chạy AI phân loại").'
            : <>Bấm <b>Dựng lại từ điển</b> để gom {fmtInt(s.plan.analyzedVideos)} video đã phân loại thành {fmtInt(s.plan.entries)} mục.</>}
        </Empty>
      ) : (
        <Tabs defaultValue="Hook">
          <TabsList>
            {KINDS.map((k) => (
              <TabsTrigger key={k.kind} value={k.kind}>
                {k.label} ({list.filter((e) => e.kind === k.kind).length})
              </TabsTrigger>
            ))}
          </TabsList>
          {KINDS.map((k) => (
            <TabsContent key={k.kind} value={k.kind} className="mt-3">
              <p className="mb-3 text-sm text-muted-foreground">{k.hint}. Xếp theo số video.</p>
              <div className="grid gap-4 xl:grid-cols-2">
                {list.filter((e) => e.kind === k.kind).map((e) => <EntryCard key={e.slug} entry={e} />)}
              </div>
            </TabsContent>
          ))}
        </Tabs>
      )}
    </>
  )
}
