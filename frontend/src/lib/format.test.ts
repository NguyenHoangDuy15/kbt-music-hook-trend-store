// Test vitest (pnpm test) cho các hàm định dạng hiển thị và đọc kết quả job — chạy trong Node, không cần trình duyệt.
import { describe, expect, it } from 'vitest'
import { fmtCompact, fmtInt, fmtPct, fmtUsd, fmtWeek, timeAgo, waitUntilText } from './format'
import { isJobFinished, resultNumber } from './jobs'

describe('format', () => {
  it('số kiểu Việt Nam', () => {
    expect(fmtInt(1234567)).toBe('1.234.567')
    expect(fmtInt(null)).toBe('—')
    expect(fmtCompact(12_500_000)).toMatch(/^12,5\sTr$/)
  })

  it('tiền và phần trăm', () => {
    expect(fmtUsd(0.88622)).toBe('$0.89')
    expect(fmtUsd(0.0784, 3)).toBe('$0.078')
    expect(fmtPct(0.0924)).toBe('9,2%')
  })

  it('tuần không bị lệch múi giờ', () => {
    expect(fmtWeek('2026-12-07')).toBe('07/12/2026')
  })

  it('thời gian tương đối', () => {
    const now = new Date('2026-12-11T12:00:00Z')
    expect(timeAgo('2026-12-11T11:59:30Z', now)).toBe('vừa xong')
    expect(timeAgo('2026-12-11T11:15:00Z', now)).toBe('45 phút trước')
    expect(timeAgo('2026-12-11T09:00:00Z', now)).toBe('3 giờ trước')
    expect(timeAgo('2026-12-09T12:00:00Z', now)).toBe('2 ngày trước')
  })

  it('chữ "Chờ đến" trên nút bị khóa', () => {
    const now = new Date(2026, 11, 11, 10, 0)
    expect(waitUntilText(new Date(2026, 11, 11, 19, 12).toISOString(), now)).toBe('Chờ đến 19:12')
    expect(waitUntilText(new Date(2026, 11, 12, 1, 5).toISOString(), now)).toBe('Chờ đến 01:05 12/12')
    expect(waitUntilText(null, now)).toBeNull()
  })
})

describe('jobs', () => {
  it('nhận biết job đã xong', () => {
    expect(isJobFinished('Succeeded')).toBe(true)
    expect(isJobFinished('Failed')).toBe(true)
    expect(isJobFinished('Processing')).toBe(false)
    expect(isJobFinished(null)).toBe(false)
  })

  it('đọc số trong kết quả job; trường bị Hangfire bỏ đi = 0', () => {
    expect(resultNumber({ Rows: 87, CostUsd: 0.0784 }, 'Rows')).toBe(87)
    expect(resultNumber({ Rows: 87 }, 'NewSounds')).toBe(0)
    expect(resultNumber(null, 'Rows')).toBe(0)
  })
})
