import { useQueryClient } from '@tanstack/react-query'
import { Film, Gauge, Loader2, Mic, Play, Plug, Sparkles, Tag } from 'lucide-react'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { ApiError, api, type S, unwrap } from '@/api/client'
import { useAccuracy, useAnalysisStatus, useJob, useSaveLabel, useTaxonomy } from '@/api/queries'
import { Empty, ErrorBox, Loading, Section, Stat } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Select, SelectContent, SelectGroup, SelectItem, SelectLabel, SelectTrigger, SelectValue } from '@/components/ui/select'
import { fmtDateTime, fmtInt, fmtPct, fmtUsd, timeAgo } from '@/lib/format'
import { isJobFinished, resultNumber } from '@/lib/jobs'
import { PACING } from '@/lib/labels'

// Bước 7: khối "Phân tích hook" ở trang video + khối trạng thái ở trang Lịch sử chạy.

const GROUP: Record<string, string> = { spoken: 'Lời nói', visual: 'Hình ảnh', audio: 'Âm thanh' }
const NONE = '__none'

/** Tên tiếng Việt của 1 nhãn hook/format ("bold_claim" → "Khẳng định gây sốc"). */
function useLabelName() {
  const { data } = useTaxonomy()
  return (slug: string | null | undefined) => {
    if (!slug) return '—'
    if (slug === 'other') return 'Khác'
    return [...(data?.hooks ?? []), ...(data?.formats ?? [])].find((l) => l.slug === slug)?.vi ?? slug
  }
}

/** Khối "Phân tích hook" ở trang chi tiết video: số đo ffmpeg/Whisper, kết quả AI, ô gắn nhãn tay. */
export function HookPanel({ videoId, media, analysis, label }: {
  videoId: string
  media: S['MediaDto'] | null
  analysis: S['AnalysisDto'] | null
  label: S['LabelDto'] | null
}) {
  const name = useLabelName()
  return (
    <Section
      title="Phân tích hook"
      description="3 giây đầu của video: số đo trên máy (ffmpeg + Whisper, miễn phí) và nhãn của AI khi đã gắn AI."
    >
      {!media ? (
        <Empty title="Chưa tải video về">
          <Film className="mx-auto mb-1 size-4" />
          Chỉ top 10% video của tuần được tải MP4 để cắt khung hình và nghe lời. Video này chưa nằm trong nhóm đó, hoặc link tải đã hết hạn.
        </Empty>
      ) : (
        <div className="space-y-4">
          <Frames videoId={videoId} count={media.frameCount} hasMp4={media.hasMp4} />
          <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
            <Stat label="Nhịp cắt cảnh" value={media.pacing ? PACING[media.pacing] ?? media.pacing : '—'}
              hint={`${fmtInt(media.cutCount)} lần cắt · ${media.cutsPerSec?.toFixed(2) ?? '?'} lần/giây`} />
            <Stat label="Độ dài" value={media.durationS ? `${Math.round(media.durationS)}s` : '—'} hint={media.hasAudio ? 'có tiếng' : 'không có tiếng'} />
            <Stat label="Có lời nói" value={media.speechRatio != null ? fmtPct(media.speechRatio) : '—'} hint="trong 5 giây đầu" />
            <Stat label="Đo lúc" value={timeAgo(media.extractedAt)} hint={fmtDateTime(media.extractedAt)} />
          </div>
          <div className="rounded-md border p-3 text-sm">
            <p className="flex items-center gap-1 text-xs text-muted-foreground"><Mic className="size-3.5" /> Lời nói 3 giây đầu (Whisper, tiếng Anh)</p>
            <p className="mt-1 font-medium">{media.transcript03s ?? <i className="font-normal text-muted-foreground">Không nghe ra lời nói (chỉ có nhạc hoặc im lặng)</i>}</p>
            {media.transcript && media.transcript !== media.transcript03s && (
              <p className="mt-1 text-muted-foreground">Cả 5 giây: {media.transcript}</p>
            )}
          </div>
        </div>
      )}

      <div className="mt-4 grid gap-4 md:grid-cols-2">
        <AiResult analysis={analysis} name={name} />
        <LabelForm key={label?.labeledAt ?? 'new'} videoId={videoId} label={label} analysis={analysis} />
      </div>
    </Section>
  )
}

function Frames({ videoId, count, hasMp4 }: { videoId: string; count: number; hasMp4: boolean }) {
  if (count === 0) return null
  return (
    <div>
      <p className="mb-1 text-xs text-muted-foreground">
        {count} khung hình trong 3 giây đầu (mỗi 0,5 giây){hasMp4 ? '' : ' · MP4 đã bị dọn sau 30 ngày'}
      </p>
      <div className="flex gap-1.5 overflow-x-auto">
        {Array.from({ length: count }, (_, i) => (
          <figure key={i} className="shrink-0">
            <img src={`/api/media/frames/${videoId}/${i}`} alt={`Khung hình giây ${(i * 0.5).toFixed(1)}`} loading="lazy"
              className="h-36 w-auto rounded border bg-muted object-contain" />
            <figcaption className="text-center text-xs tabular-nums text-muted-foreground">{(i * 0.5).toFixed(1)}s</figcaption>
          </figure>
        ))}
      </div>
    </div>
  )
}

function AiResult({ analysis, name }: { analysis: S['AnalysisDto'] | null; name: (s?: string | null) => string }) {
  if (!analysis) {
    return (
      <div className="rounded-md border border-dashed p-3 text-sm text-muted-foreground">
        <p className="flex items-center gap-1 font-medium text-foreground"><Plug className="size-4" /> Chưa có nhãn AI</p>
        <p className="mt-1">"Ổ cắm" AI đã sẵn sàng nhưng chưa gắn AI nào (Claude, Gemini…). Khi gắn, nhãn kiểu hook, câu hook và mẫu câu sẽ hiện ở đây.</p>
      </div>
    )
  }
  return (
    <div className="rounded-md border p-3 text-sm">
      <p className="text-xs text-muted-foreground">AI ({analysis.model}, {analysis.depth === 'Full' ? 'xem khung hình' : 'chỉ đọc chữ'}) · {analysis.promptVersion}</p>
      <p className="mt-1">
        <Badge>{name(analysis.hookTypePrimary)}</Badge>{' '}
        {analysis.hookTypesSecondary.map((h) => <Badge key={h} variant="outline" className="mr-1">{name(h)}</Badge>)}
        {analysis.confidence != null && <span className="text-xs text-muted-foreground">tự tin {fmtPct(analysis.confidence)}</span>}
      </p>
      {analysis.hookText && <p className="mt-2 font-medium">“{analysis.hookText}”</p>}
      {analysis.hookTemplate && <p className="mt-1">Mẫu câu: <code className="rounded bg-muted px-1">{analysis.hookTemplate}</code></p>}
      <p className="mt-2 text-muted-foreground">
        Format: <b className="text-foreground">{name(analysis.format)}</b>
        {analysis.onScreenText ? <> · Chữ trên màn hình: “{analysis.onScreenText}”</> : null}
        {analysis.ctaType && analysis.ctaType !== 'none' ? <> · CTA: {analysis.ctaType}</> : null}
      </p>
    </div>
  )
}

/** Gắn nhãn tay: chọn kiểu hook + format (cùng bộ nhãn với AI) → dùng để đo AI đúng bao nhiêu %. */
function LabelForm({ videoId, label, analysis }: { videoId: string; label: S['LabelDto'] | null; analysis: S['AnalysisDto'] | null }) {
  const { data: tax } = useTaxonomy()
  const save = useSaveLabel(videoId)
  const [hook, setHook] = useState(label?.hookTypePrimary ?? NONE)
  const [format, setFormat] = useState(label?.format ?? NONE)
  const [note, setNote] = useState(label?.note ?? '')
  const groups = ['spoken', 'visual', 'audio']

  const submit = () => save.mutate(
    { hookTypePrimary: hook === NONE ? null : hook, format: format === NONE ? null : format, note: note || null },
    {
      onSuccess: () => toast.success('Đã lưu nhãn'),
      onError: (e) => toast.error('Không lưu được', { description: e.message }),
    },
  )
  const matches = (human: string, ai?: string | null) => human !== NONE && ai != null ? (human === ai ? '✓ trùng AI' : '✕ khác AI') : null

  return (
    <div className="rounded-md border p-3 text-sm">
      <p className="flex items-center gap-1 font-medium"><Tag className="size-4" /> Nhãn của bạn</p>
      <p className="mt-1 text-xs text-muted-foreground">Xem video rồi chọn. Dùng để đo AI đúng bao nhiêu % (cần khoảng 50 video).</p>
      <div className="mt-2 grid gap-2">
        <Select value={hook} onValueChange={setHook}>
          <SelectTrigger aria-label="Kiểu hook"><SelectValue placeholder="Kiểu hook" /></SelectTrigger>
          <SelectContent>
            <SelectItem value={NONE}>— Chưa chọn kiểu hook —</SelectItem>
            {groups.map((g) => (
              <SelectGroup key={g}>
                <SelectLabel>{GROUP[g]}</SelectLabel>
                {tax?.hooks.filter((h) => h.group === g).map((h) => (
                  <SelectItem key={h.slug} value={h.slug} title={h.definition}>{h.vi} ({h.slug})</SelectItem>
                ))}
              </SelectGroup>
            ))}
            <SelectItem value="other">Khác (other)</SelectItem>
          </SelectContent>
        </Select>
        <Select value={format} onValueChange={setFormat}>
          <SelectTrigger aria-label="Format"><SelectValue placeholder="Format" /></SelectTrigger>
          <SelectContent>
            <SelectItem value={NONE}>— Chưa chọn format —</SelectItem>
            {tax?.formats.map((f) => <SelectItem key={f.slug} value={f.slug} title={f.definition}>{f.vi} ({f.slug})</SelectItem>)}
            <SelectItem value="other">Khác (other)</SelectItem>
          </SelectContent>
        </Select>
        <Input value={note} onChange={(e) => setNote(e.target.value)} placeholder="Ghi chú (tùy chọn)" aria-label="Ghi chú" />
        <div className="flex items-center gap-2">
          <Button size="sm" onClick={submit} disabled={save.isPending}>{save.isPending ? 'Đang lưu…' : 'Lưu nhãn'}</Button>
          {label && <span className="text-xs text-muted-foreground">đã lưu {fmtDateTime(label.labeledAt)}</span>}
          {analysis && label && (
            <span className="text-xs">
              {[matches(label.hookTypePrimary ?? NONE, analysis.hookTypePrimary), matches(label.format ?? NONE, analysis.format)].filter(Boolean).join(' · ')}
            </span>
          )}
        </div>
      </div>
    </div>
  )
}

/** Khối trạng thái ở trang Lịch sử chạy: đã tải / đã cắt / đã phân loại + nút chạy tay + độ chính xác. */
export function AnalysisSection() {
  const status = useAnalysisStatus()
  const accuracy = useAccuracy()
  const qc = useQueryClient()
  const [jobId, setJobId] = useState<string | null>(null)
  const job = useJob(jobId)
  const name = useLabelName()

  useEffect(() => {
    if (!jobId || !isJobFinished(job.data?.state)) return
    if (job.data?.state === 'Failed') toast.error('Chuỗi phân tích lỗi', { description: job.data.error ?? undefined })
    else toast.success('Phân tích xong', { description: 'Đã tải MP4, cắt khung hình và nghe lời của video mới.' })
    void qc.invalidateQueries({ queryKey: ['analysis'] })
    // oxlint-disable-next-line react/set-state-in-effect
    setJobId(null)
  }, [jobId, job.data, qc])

  const run = async () => {
    try {
      const r = await unwrap(api.POST('/api/analysis/run'))
      setJobId(r.analyzeJobId)
      toast.info('Đang chạy: tải MP4 → cắt khung hình → nghe lời', { description: 'Miễn phí. Khoảng 1–2 phút với ~40 video.' })
    } catch (e) {
      toast.error(e instanceof Error ? e.message : 'Lỗi không rõ')
    }
  }

  if (status.isLoading) return <Loading rows={3} />
  if (status.error || !status.data) return <ErrorBox error={status.error} onRetry={status.refetch} />
  const s = status.data
  const r = accuracy.data?.report
  const pace = (p: string) => s.pacing.find((x) => x.pacing === p)?.videos ?? 0

  return (
    <Section
      className="mb-6"
      title="Phân tích video (Bước 7)"
      description="Top 10% video mỗi tuần: tải MP4 → ffmpeg cắt 6 khung hình 0–3s + đếm cắt cảnh → Whisper nghe lời. Chạy trên máy, không tốn tiền."
      actions={
        <div className="flex gap-2">
          <Button size="sm" variant="outline" onClick={run} disabled={jobId != null}>
            <Play /> {jobId ? 'Đang chạy…' : 'Chạy phân tích'}
          </Button>
          <ClassifyButton status={s} />
        </div>
      }
    >
      <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
        <Stat label="MP4 đã tải" value={fmtInt(s.mp4Files)} hint={`${(s.mp4Bytes / 1024 / 1024).toFixed(0)} MB, xóa sau 30 ngày`} />
        <Stat label="Đã cắt + nghe" value={fmtInt(s.prepared)} hint={`${fmtInt(s.withSpeech)} video có lời nói`} />
        <Stat label="Nhịp nhanh / vừa / chậm" value={`${pace('Fast')} / ${pace('Medium')} / ${pace('Slow')}`} hint="số lần cắt cảnh mỗi giây" />
        <Stat label="AI đang gắn" value={s.analyzerReady ? s.analyzer : 'Chưa gắn'}
          hint={s.analyzerReady
            ? `${s.model} · ${fmtInt(s.analyzed)} video đã phân loại · ${fmtInt(s.pendingFull)} chờ`
            : (s.notReadyReason ?? 'ổ cắm trống → bỏ qua bước phân loại')} />
        <Stat label="Nhãn tay" value={fmtInt(s.labeled)} hint="cần ~50 để đo độ chính xác" />
      </div>
      <div className="mt-4 rounded-md border p-3 text-sm">
        <p className="flex items-center gap-1 font-medium"><Gauge className="size-4" /> Độ chính xác của AI ({s.promptVersion})</p>
        {!r || r.videos === 0 ? (
          <p className="mt-1 text-muted-foreground">
            Chưa đo được: cần video vừa có nhãn tay vừa có nhãn AI.
            {s.analyzerReady ? '' : ' Hiện chưa gắn AI, nhưng bạn có thể gắn nhãn tay trước ở trang chi tiết video.'}
          </p>
        ) : (
          <>
            <p className="mt-1">
              Kiểu hook đúng <b>{r.hookAccuracy != null ? fmtPct(r.hookAccuracy) : '—'}</b> ({r.hookCorrect}/{r.hookCompared}) ·
              Format đúng <b>{r.formatAccuracy != null ? fmtPct(r.formatAccuracy) : '—'}</b> ({r.formatCorrect}/{r.formatCompared})
            </p>
            {r.topConfusions.length > 0 && (
              <p className="mt-1 text-muted-foreground">
                Hay nhầm: {r.topConfusions.map((c) => `${name(c.human)} → ${name(c.ai)} (${c.count})`).join(' · ')}
              </p>
            )}
          </>
        )}
      </div>
    </Section>
  )
}

/**
 * Nút TỐN TIỀN "Chạy AI phân loại": gửi N video đã có khung hình cho AI đang cắm (vd Claude Haiku).
 * Bấm → hộp thoại chọn số video + chi phí ước tính → xác nhận → theo dõi job → toast số video + tiền thật đã tốn.
 */
function ClassifyButton({ status }: { status: S['AnalysisStatus'] }) {
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const [count, setCount] = useState('5')
  const [sending, setSending] = useState(false)
  const [jobId, setJobId] = useState<string | null>(null)
  const job = useJob(jobId)
  const pending = status.pendingFull
  const options = [...new Set([5, 20, pending].filter((n) => n > 0 && n <= pending))].sort((a, b) => a - b)
  const n = Math.min(Number(count), pending)

  useEffect(() => {
    if (!jobId || !isJobFinished(job.data?.state)) return
    const r = job.data?.result
    const note = r && typeof r === 'object' && 'Note' in r && r.Note ? String(r.Note) : null
    const summary = `${resultNumber(r, 'Analyzed')} xong · ${resultNumber(r, 'Failed')} lỗi · tốn ${fmtUsd(resultNumber(r, 'CostUsd'), 4)}`
    if (job.data?.state !== 'Succeeded') toast.error('AI phân loại lỗi', { description: job.data?.error ?? undefined })
    else if (resultNumber(r, 'Failed') > 0)
      // Hiện nguyên lý do lỗi đầu tiên (vd "Claude API 400: ...") để khỏi phải đọc log Worker
      toast.warning(`AI phân loại có lỗi: ${summary}`, { description: note ?? undefined, duration: 60_000, closeButton: true })
    else
      toast.success(`AI đã phân loại ${resultNumber(r, 'Analyzed')} video`, {
        description: `${summary} · mở trang video để xem nhãn AI`,
      })
    void qc.invalidateQueries({ queryKey: ['analysis'] })
    void qc.invalidateQueries({ queryKey: ['video'] })
    // Đồng bộ với job Hangfire vừa xong → tắt theo dõi.
    // oxlint-disable-next-line react/set-state-in-effect
    setJobId(null)
  }, [jobId, job.data, qc])

  async function confirm() {
    setSending(true)
    try {
      const { data, error, response } = await api.POST('/api/analysis/classify', { params: { query: { limit: n } } })
      if (!response.ok) throw new ApiError(response.status, error)
      setJobId(data!.jobId)
      toast.info(`Đang gửi ${data!.videos} video cho ${status.model}…`, { description: 'Khoảng 3–5 giây mỗi video' })
      setOpen(false)
    } catch (e) {
      const reason = e instanceof ApiError && e.status === 409 ? (e.body as S['ClassifyRefused']).reason : null
      toast.error(reason ?? (e instanceof Error ? e.message : 'Lỗi không rõ'))
      setOpen(false)
    } finally {
      setSending(false)
    }
  }

  const disabled = !status.analyzerReady || pending === 0 || jobId != null
  return (
    <>
      <Button size="sm" onClick={() => setOpen(true)} disabled={disabled}
        title={!status.analyzerReady ? (status.notReadyReason ?? 'Chưa gắn AI') : pending === 0 ? 'Không còn video chờ phân loại' : undefined}>
        {jobId ? <Loader2 className="animate-spin" /> : <Sparkles />}
        {jobId ? 'AI đang chạy…' : 'Chạy AI phân loại'}
      </Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Chạy AI phân loại hook?</DialogTitle>
            <DialogDescription>
              Gửi 6 khung hình + lời nói 5 giây đầu + caption của mỗi video cho <b>{status.model}</b>. AI trả về kiểu hook,
              format, câu hook… và lưu lại để so với nhãn tay của bạn.
            </DialogDescription>
          </DialogHeader>
          <div className="flex items-center gap-2 text-sm">
            Số video:
            <Select value={String(n)} onValueChange={setCount}>
              <SelectTrigger className="w-40"><SelectValue /></SelectTrigger>
              <SelectContent>
                {options.map((o) => (
                  <SelectItem key={o} value={String(o)}>{o === pending ? `Tất cả (${o})` : `${o} video`}</SelectItem>
                ))}
              </SelectContent>
            </Select>
            <span className="text-muted-foreground">còn {fmtInt(pending)} video chờ</span>
          </div>
          <div className="rounded-lg bg-muted p-3 text-sm">
            Chi phí ước tính khoảng <b>{fmtUsd(n * status.estimatedUsdPerVideo, 3)}</b> (≈ {fmtUsd(status.estimatedUsdPerVideo, 4)}/video),
            trừ vào tài khoản Claude API, không tính vào ngân sách Apify. Số tiền thật hiện ở thông báo khi chạy xong.
          </div>
          <DialogFooter>
            <DialogClose asChild>
              <Button variant="outline">Hủy</Button>
            </DialogClose>
            <Button onClick={confirm} disabled={sending || n <= 0}>
              {sending && <Loader2 className="animate-spin" />} Chạy (tốn tiền)
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
