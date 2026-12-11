import { useQueryClient } from '@tanstack/react-query'
import { Loader2, Music, Plus } from 'lucide-react'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'
import { ApiError, api, type S } from '@/api/client'
import { useCollectCheck, useJob, useRefreshCheck } from '@/api/queries'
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
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { fmtUsd, waitUntilText } from '@/lib/format'
import { isJobFinished, resultNumber } from '@/lib/jobs'

// Hai nút TỐN TIỀN Apify. Quy trình giống nhau:
//   1. GET .../check (miễn phí) → nút bị khóa kèm "Chờ đến HH:mm" nếu đang trong giờ chờ / hết trần.
//   2. Bấm → hộp thoại hiện chi phí ước tính → xác nhận.
//   3. POST → 202 {jobId} → hỏi trạng thái job mỗi 3s → toast kết quả → tải lại bảng.
//   409 (bấm chen / vừa hết ngân sách) → toast lý do.

/** Kết quả job (Status: 1 = Succeeded, 2 = Failed, 3 = Skipped; Hangfire bỏ trường = 0). */
const ingestStatus = (result: unknown) => resultNumber(result, 'Status')
const ingestMessage = (result: unknown) =>
  result && typeof result === 'object' && 'Message' in result ? String((result as { Message: unknown }).Message) : null

/** Nút bị khóa → bọc trong Tooltip giải thích vì sao (nút disabled không nhận hover → bọc bằng span). */
function GuardedButton({ check, busy, onClick, children }: {
  check: S['ActionCheck'] | undefined
  busy: boolean
  onClick: () => void
  children: ReactNode
}) {
  const blocked = !check?.allowed
  const label = busy ? 'Đang chạy…' : blocked ? (waitUntilText(check?.nextAllowedAt) ?? children) : children
  const button = (
    <Button onClick={onClick} disabled={busy || blocked}>
      {busy ? <Loader2 className="animate-spin" /> : null}
      {label}
    </Button>
  )
  if (!blocked || busy || !check) return button
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <span tabIndex={0}>{button}</span>
      </TooltipTrigger>
      <TooltipContent>{check.reason ?? 'Chưa bấm được'}</TooltipContent>
    </Tooltip>
  )
}

/** Báo 409 hoặc lỗi khác. */
function toastRefused(e: unknown) {
  if (e instanceof ApiError && e.status === 409) {
    const body = e.body as S['Refused']
    toast.warning(body.reason, { description: waitUntilText(body.nextAllowedAt) ?? undefined })
  } else toast.error(e instanceof Error ? e.message : 'Lỗi không rõ')
}

/**
 * Nút "Lấy thêm nhạc hot mới": chạy actor nhạc chỉ lấy bài CHƯA có → tính lại 150 bài hot.
 * onDone(newIds): báo trang biết để đánh dấu bài mới.
 */
export function RefreshSoundsButton({ onDone }: { onDone?: () => void }) {
  const qc = useQueryClient()
  const check = useRefreshCheck()
  const [open, setOpen] = useState(false)
  const [sending, setSending] = useState(false)
  const [jobs, setJobs] = useState<{ ingest: string; hot: string } | null>(null)
  const ingest = useJob(jobs?.ingest ?? null)
  const hot = useJob(jobs?.hot ?? null)
  const toastId = useRef<string | number>(undefined)

  // Job tính lại nhạc hot chạy SAU job lấy nhạc → nó xong là mọi thứ đã xong.
  useEffect(() => {
    if (!jobs || !isJobFinished(hot.data?.state) || !isJobFinished(ingest.data?.state)) return
    const r = ingest.data?.result
    const failed = ingest.data?.state !== 'Succeeded' || ingestStatus(r) === 2
    if (failed) toast.error('Lấy nhạc lỗi', { id: toastId.current, description: ingest.data?.error ?? ingestMessage(r) })
    else if (ingestStatus(r) === 3) toast.warning('Không chạy', { id: toastId.current, description: ingestMessage(r) })
    else
      toast.success(`Đã thêm ${resultNumber(r, 'NewSounds')} bài mới`, {
        id: toastId.current,
        description: `${resultNumber(r, 'Rows')} dòng chart · tốn ${fmtUsd(resultNumber(r, 'CostUsd'), 3)}`,
      })
    // Đồng bộ với hệ thống bên ngoài (job Hangfire vừa xong) → tắt theo dõi. Đúng mục đích của effect.
    // oxlint-disable-next-line react/set-state-in-effect
    setJobs(null)
    void qc.invalidateQueries({ queryKey: ['sounds'] })
    void qc.invalidateQueries({ queryKey: ['overview'] })
    void qc.invalidateQueries({ queryKey: ['check'] })
    onDone?.()
  }, [jobs, hot.data?.state, ingest.data, qc, onDone])

  async function confirm() {
    setSending(true)
    try {
      const { data, error, response } = await api.POST('/api/sounds/refresh')
      if (!response.ok) throw new ApiError(response.status, error)
      setJobs({ ingest: data!.jobId, hot: data!.hotSoundsJobId })
      toastId.current = toast.loading('Đang lấy nhạc mới từ Apify…', { description: 'Thường mất 1–3 phút' })
      setOpen(false)
    } catch (e) {
      toastRefused(e)
      setOpen(false)
    } finally {
      setSending(false)
      void qc.invalidateQueries({ queryKey: ['check', 'sounds'] })
    }
  }

  return (
    <>
      <GuardedButton check={check.data} busy={jobs != null} onClick={() => setOpen(true)}>
        <Music /> Lấy thêm nhạc hot mới
      </GuardedButton>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Lấy thêm nhạc hot mới?</DialogTitle>
            <DialogDescription>
              Gọi actor nhạc trên Apify, chỉ lấy bài <b>chưa có</b> trong Top 50 / Viral 50 US, rồi tính lại 150 bài hot.
            </DialogDescription>
          </DialogHeader>
          <div className="rounded-lg bg-muted p-3 text-sm">
            Chi phí ước tính tối đa <b>{fmtUsd(check.data?.estimateUsd)}</b> (thường thấp hơn). Tính vào trần $0.50/tháng của nút
            này; sau khi bấm phải chờ 6 giờ.
          </div>
          <DialogFooter>
            <DialogClose asChild>
              <Button variant="outline">Hủy</Button>
            </DialogClose>
            <Button onClick={confirm} disabled={sending}>
              {sending && <Loader2 className="animate-spin" />} Chạy (tốn tiền)
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}

const KINDS = [
  { value: 'hashtag', label: 'Hashtag', placeholder: 'vd: christmasoutfit (không cần #)' },
  { value: 'keyword', label: 'Từ khóa', placeholder: 'vd: christmas outfit ideas' },
  { value: 'sound', label: 'Nhạc (music_id)', placeholder: 'vd: 7211105586333632514' },
] as const

/** Nút "Lấy thêm video" cho 1 hashtag / từ khóa / bài nhạc (~100 video, trần $0.25/tháng). */
export function CollectVideosButton({ defaultKind = 'hashtag', defaultValue = '' }: {
  defaultKind?: (typeof KINDS)[number]['value']
  defaultValue?: string
}) {
  const qc = useQueryClient()
  const check = useCollectCheck(true)
  const [open, setOpen] = useState(false)
  const [kind, setKind] = useState<string>(defaultKind)
  const [value, setValue] = useState(defaultValue)
  const [sending, setSending] = useState(false)
  const [jobs, setJobs] = useState<{ ingest: string; score: string } | null>(null)
  const ingest = useJob(jobs?.ingest ?? null)
  const score = useJob(jobs?.score ?? null)
  const toastId = useRef<string | number>(undefined)

  // Job video lỗi → job chấm điểm (nối "chỉ khi thành công") không bao giờ chạy → chỉ chờ job video.
  useEffect(() => {
    if (!jobs || !isJobFinished(ingest.data?.state)) return
    const r = ingest.data?.result
    const ok = ingest.data?.state === 'Succeeded' && ingestStatus(r) === 1
    if (ok && !isJobFinished(score.data?.state)) return   // chờ chấm điểm xong mới tải lại bảng
    if (ok)
      toast.success(`Đã lấy ${resultNumber(r, 'NewVideos')} video mới`, {
        id: toastId.current,
        description: `${resultNumber(r, 'Kept')} video giữ lại / ${resultNumber(r, 'Rows')} dòng · tốn ${fmtUsd(resultNumber(r, 'CostUsd'), 3)}`,
      })
    else if (ingestStatus(r) === 3) toast.warning('Không chạy', { id: toastId.current, description: ingestMessage(r) })
    else toast.error('Lấy video lỗi', { id: toastId.current, description: ingest.data?.error ?? ingestMessage(r) })
    // oxlint-disable-next-line react/set-state-in-effect
    setJobs(null)
    void qc.invalidateQueries({ queryKey: ['videos'] })
    void qc.invalidateQueries({ queryKey: ['overview'] })
    void qc.invalidateQueries({ queryKey: ['hashtags'] })
    void qc.invalidateQueries({ queryKey: ['check'] })
  }, [jobs, ingest.data, score.data?.state, qc])

  const trimmed = value.trim().replace(/^#/, '')

  async function confirm() {
    setSending(true)
    try {
      const { data, error, response } = await api.POST('/api/collect', { body: { kind, value: trimmed } })
      if (!response.ok) throw new ApiError(response.status, error)
      setJobs({ ingest: data!.jobId, score: data!.scoreJobId })
      toastId.current = toast.loading(`Đang lấy video cho "${trimmed}"…`, { description: 'Có thể mất 5–20 phút' })
      setOpen(false)
    } catch (e) {
      toastRefused(e)
    } finally {
      setSending(false)
      void qc.invalidateQueries({ queryKey: ['check', 'collect'] })
    }
  }

  const k = KINDS.find((x) => x.value === kind) ?? KINDS[0]
  return (
    <>
      <GuardedButton check={check.data} busy={jobs != null} onClick={() => setOpen(true)}>
        <Plus /> Lấy thêm video
      </GuardedButton>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Lấy thêm video</DialogTitle>
            <DialogDescription>Gọi actor video trên Apify, lấy khoảng 100 video US đăng trong 7 ngày gần đây.</DialogDescription>
          </DialogHeader>
          <div className="grid gap-3">
            <Select value={kind} onValueChange={setKind}>
              <SelectTrigger className="w-full" aria-label="Loại">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {KINDS.map((x) => (
                  <SelectItem key={x.value} value={x.value}>
                    {x.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <Input
              value={value}
              onChange={(e) => setValue(e.target.value)}
              placeholder={k.placeholder}
              maxLength={100}
              aria-label="Giá trị"
              onKeyDown={(e) => e.key === 'Enter' && trimmed && void confirm()}
            />
            <div className="rounded-lg bg-muted p-3 text-sm">
              Chi phí ước tính <b>{fmtUsd(check.data?.estimateUsd, 3)}</b>. Tính vào trần $0.25/tháng của nút này.
            </div>
          </div>
          <DialogFooter>
            <DialogClose asChild>
              <Button variant="outline">Hủy</Button>
            </DialogClose>
            <Button onClick={confirm} disabled={sending || !trimmed}>
              {sending && <Loader2 className="animate-spin" />} Chạy (tốn tiền)
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
