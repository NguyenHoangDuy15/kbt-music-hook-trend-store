import { useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Check, Loader2, Music, RefreshCw, X } from 'lucide-react'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { ApiError, api, type S } from '@/api/client'
import { useJob } from '@/api/queries'
import { Cover } from '@/components/media'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { fmtCompact, fmtInt, fmtScore, fmtUsd } from '@/lib/format'
import { isJobFinished, resultNumber } from '@/lib/jobs'

// Bước 8: thẻ 1 mục từ điển + nút "Dựng lại từ điển".

/** Câu mẫu: tô nổi các chỗ trống [..] để người làm video thấy chỗ cần điền. */
function Template({ text }: { text: string }) {
  const parts = text.split(/(\[[^\]]+\])/g)
  return (
    <p className="rounded-md bg-muted px-3 py-2 font-mono text-sm leading-relaxed">
      {parts.map((p, i) =>
        p.startsWith('[') ? <mark key={i} className="rounded bg-amber-100 px-0.5 text-amber-900">{p}</mark> : <span key={i}>{p}</span>,
      )}
    </p>
  )
}

export function EntryCard({ entry }: { entry: S['DictionaryEntryDto'] }) {
  return (
    <Card id={entry.slug} className="scroll-mt-24">
      <CardHeader className="pb-2">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div>
            <CardTitle className="text-base">{entry.name}</CardTitle>
            <code className="text-xs text-muted-foreground">{entry.slug}</code>
          </div>
          <div className="flex flex-wrap gap-1 text-xs">
            <Badge variant="secondary" title="Số video đã phân tích thuộc mục này">
              {fmtInt(entry.videoCount)} video{entry.sharePct != null && ` · ${entry.sharePct.toFixed(0)}%`}
            </Badge>
            {entry.trendScore != null && (
              <Badge variant="outline" title="Điểm trung bình (z-score) của các video: > 0 là hơn mức trung bình tuần">
                điểm {fmtScore(entry.trendScore)}
              </Badge>
            )}
            {!entry.writtenBy && <Badge variant="outline" title="Chưa có AI viết: đang dùng định nghĩa gốc của bộ nhãn">chưa viết</Badge>}
          </div>
        </div>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {entry.definitionVi && <p>{entry.definitionVi}</p>}
        {entry.template && <Template text={entry.template} />}
        {(entry.do.length > 0 || entry.dont.length > 0) && (
          <div className="grid gap-3 sm:grid-cols-2">
            <ul className="space-y-1">
              {entry.do.map((x) => (
                <li key={x} className="flex gap-1.5"><Check className="mt-0.5 size-4 shrink-0 text-emerald-700" aria-label="Nên" />{x}</li>
              ))}
            </ul>
            <ul className="space-y-1">
              {entry.dont.map((x) => (
                <li key={x} className="flex gap-1.5"><X className="mt-0.5 size-4 shrink-0 text-red-700" aria-label="Không nên" />{x}</li>
              ))}
            </ul>
          </div>
        )}
        {entry.examples.length > 0 && (
          <div>
            <div className="mb-1 text-xs font-medium text-muted-foreground">Video ví dụ (điểm cao nhất trước)</div>
            <div className="flex gap-2 overflow-x-auto pb-1">
              {entry.examples.map((v) => (
                <Link key={v.videoId} to="/videos/$id" params={{ id: v.videoId }} className="w-24 shrink-0" title={v.hookText ?? undefined}>
                  <Cover kind="video" id={v.videoId} className="aspect-[9/16] w-24" />
                  <div className="mt-0.5 line-clamp-2 text-xs">{v.hookText ?? '—'}</div>
                  <div className="text-xs tabular-nums text-muted-foreground">{fmtCompact(v.plays)} view</div>
                </Link>
              ))}
            </div>
          </div>
        )}
        {entry.sounds.length > 0 && (
          <div>
            <div className="mb-1 text-xs font-medium text-muted-foreground">Nhạc hay đi kèm (chỉ gợi ý tên bài)</div>
            <ul className="flex flex-wrap gap-1.5">
              {entry.sounds.map((s) => (
                <li key={s.musicId}>
                  <Link to="/sounds/$id" params={{ id: s.musicId }}
                    className="inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs hover:bg-muted">
                    <Music className="size-3" aria-hidden />
                    {s.title ?? s.musicId}
                    {s.isHot && <span className="font-medium">· hot</span>}
                    {s.hasCommerceRight && <span title="Cờ thương mại từ TikTok: vẫn phải tìm lại bài trong thư viện CML">· TM?</span>}
                  </Link>
                </li>
              ))}
            </ul>
          </div>
        )}
      </CardContent>
    </Card>
  )
}

/** Nút dựng lại từ điển: báo trước số mục AI cần viết + tiền ước tính, theo dõi job tới khi xong. */
export function BuildDictionaryButton({ status }: { status: S['DictionaryStatus'] }) {
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [mode, setMode] = useState<'changed' | 'all'>('changed')
  const [sending, setSending] = useState(false)
  const [jobId, setJobId] = useState<string | null>(null)
  const job = useJob(jobId)
  const plan = status.plan
  const need = mode === 'all' ? (plan.writerReady ? plan.entries : 0) : plan.needWriting
  const estimate = need * plan.usdPerEntry

  useEffect(() => {
    if (!jobId || !isJobFinished(job.data?.state)) return
    const r = job.data?.result
    const note = r && typeof r === 'object' && 'Note' in r && r.Note ? String(r.Note) : undefined
    const summary = `${resultNumber(r, 'Entries')} mục · AI viết ${resultNumber(r, 'Written')} · giữ ${resultNumber(r, 'Reused')} · ${resultNumber(r, 'Clusters')} cụm · tốn ${fmtUsd(resultNumber(r, 'CostUsd'), 4)}`
    if (job.data?.state !== 'Succeeded') toast.error('Dựng từ điển lỗi', { description: job.data?.error ?? undefined })
    else if (resultNumber(r, 'Failed') > 0) toast.warning(`Từ điển có lỗi: ${summary}`, { description: note, duration: 60_000, closeButton: true })
    else toast.success('Đã dựng lại từ điển', { description: note ? `${summary}. ${note}` : summary, duration: 15_000 })
    void qc.invalidateQueries({ queryKey: ['dictionary'] })
    void qc.invalidateQueries({ queryKey: ['llm'] })
    // Đồng bộ với job Hangfire vừa xong → tắt theo dõi.
    // oxlint-disable-next-line react/set-state-in-effect
    setJobId(null)
  }, [jobId, job.data, qc])

  async function confirm() {
    setSending(true)
    try {
      const { data, error, response } = await api.POST('/api/dictionary/build', { params: { query: { rewrite: mode === 'all' } } })
      if (!response.ok) throw new ApiError(response.status, error)
      setJobId(data!.jobId)
      toast.info('Đang dựng từ điển…', { description: 'Gom cụm câu hook (~10–60 giây) rồi AI viết từng mục mới' })
      setOpen(false)
    } catch (e) {
      toast.error(e instanceof Error ? e.message : 'Lỗi không rõ')
      setOpen(false)
    } finally {
      setSending(false)
    }
  }

  return (
    <>
      <Button size="sm" onClick={() => setOpen(true)} disabled={jobId != null || plan.analyzedVideos === 0}
        title={plan.analyzedVideos === 0 ? 'Chưa có video nào được AI phân loại (Bước 7)' : undefined}>
        {jobId ? <Loader2 className="animate-spin" /> : <RefreshCw />}
        {jobId ? 'Đang dựng…' : 'Dựng lại từ điển'}
      </Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Dựng lại từ điển style?</DialogTitle>
            <DialogDescription>
              Từ {fmtInt(plan.analyzedVideos)} video đã phân loại: gom cụm câu hook trên máy (miễn phí), chia mục theo kiểu hook /
              format / nhịp (mỗi mục ≥ 3 video), rồi {plan.writerReady ? <><b>{plan.writerModel}</b> viết tên, định nghĩa, câu mẫu, nên/không nên.</> : 'dùng định nghĩa có sẵn (chưa gắn AI viết).'}
            </DialogDescription>
          </DialogHeader>
          {plan.writerReady && (
            <div className="flex items-center gap-2 text-sm">
              AI viết:
              <Select value={mode} onValueChange={(v) => setMode(v as 'changed' | 'all')}>
                <SelectTrigger className="w-64"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="changed">Chỉ mục có ví dụ mới ({plan.needWriting})</SelectItem>
                  <SelectItem value="all">Viết lại tất cả ({plan.entries})</SelectItem>
                </SelectContent>
              </Select>
            </div>
          )}
          <div className="rounded-lg bg-muted p-3 text-sm">
            {plan.writerReady ? (
              <>{fmtInt(plan.entries)} mục, AI cần viết <b>{fmtInt(need)}</b> mục → ước tính <b>{fmtUsd(estimate, 3)}</b>,
                trừ vào tài khoản Claude API (ghi vào sổ chi phí ở trang Lịch sử chạy). Mục không đổi ví dụ thì giữ chữ cũ, không tốn tiền.</>
            ) : (
              <>Không gọi AI nên <b>không tốn tiền</b>. {plan.notReadyReason && <>Lý do: {plan.notReadyReason}.</>}</>
            )}
          </div>
          <DialogFooter>
            <DialogClose asChild>
              <Button variant="outline">Hủy</Button>
            </DialogClose>
            <Button onClick={confirm} disabled={sending}>
              {sending && <Loader2 className="animate-spin" />} {need > 0 ? 'Dựng (tốn tiền)' : 'Dựng (miễn phí)'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
