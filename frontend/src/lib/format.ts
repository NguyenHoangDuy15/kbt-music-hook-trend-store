// Định dạng hiển thị. Số theo kiểu Việt Nam (1.234.567); tiền theo USD ($0.89) vì Apify tính bằng USD.

const vi = new Intl.NumberFormat('vi-VN')
const viCompact = new Intl.NumberFormat('vi-VN', { notation: 'compact', maximumFractionDigits: 1 })

export const fmtInt = (n: number | null | undefined) => (n == null ? '—' : vi.format(n))

/** 12.500.000 → "12,5 Tr"; 8.400 → "8,4 N". */
export const fmtCompact = (n: number | null | undefined) => (n == null ? '—' : viCompact.format(n))

export const fmtUsd = (n: number | null | undefined, digits = 2) => (n == null ? '—' : `$${n.toFixed(digits)}`)

/** 0.0924 → "9,2%". */
export const fmtPct = (ratio: number | null | undefined, digits = 1) =>
  ratio == null ? '—' : `${(ratio * 100).toFixed(digits).replace('.', ',')}%`

export const fmtScore = (n: number | null | undefined) => (n == null ? '—' : n.toFixed(2).replace('.', ','))

const pad = (x: number) => String(x).padStart(2, '0')

/** "18:12 11/12/2026" theo giờ máy người xem. */
export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return '—'
  const d = new Date(iso)
  return `${pad(d.getHours())}:${pad(d.getMinutes())} ${pad(d.getDate())}/${pad(d.getMonth() + 1)}/${d.getFullYear()}`
}

/** "2026-12-07" (ngày đầu tuần) → "07/12/2026". Không đi qua Date để khỏi lệch múi giờ. */
export function fmtWeek(week: string | null | undefined): string {
  if (!week) return '—'
  const [y, m, d] = week.split('-')
  return `${d}/${m}/${y}`
}

/** "vừa xong", "5 phút trước", "3 giờ trước", "2 ngày trước". */
export function timeAgo(iso: string | null | undefined, now: Date = new Date()): string {
  if (!iso) return '—'
  const s = Math.round((now.getTime() - new Date(iso).getTime()) / 1000)
  if (s < 60) return 'vừa xong'
  if (s < 3600) return `${Math.floor(s / 60)} phút trước`
  if (s < 86400) return `${Math.floor(s / 3600)} giờ trước`
  return `${Math.floor(s / 86400)} ngày trước`
}

/** Chữ trên nút bị khóa: "Chờ đến 19:12" (cùng ngày) hoặc "Chờ đến 01:05 12/12". */
export function waitUntilText(iso: string | null | undefined, now: Date = new Date()): string | null {
  if (!iso) return null
  const d = new Date(iso)
  const time = `${pad(d.getHours())}:${pad(d.getMinutes())}`
  return d.toDateString() === now.toDateString()
    ? `Chờ đến ${time}`
    : `Chờ đến ${time} ${pad(d.getDate())}/${pad(d.getMonth() + 1)}`
}
