// Nhớ "đang xem danh sách video nào" để trang chi tiết có nút quay lại đúng bộ lọc + nút video trước/sau.
// Lưu trong sessionStorage: riêng từng tab trình duyệt, đóng tab là mất (không cần dọn).

const LIST_KEY = 'trendhub.videoList'
const LAST_KEY = 'trendhub.lastVideo'

export type VideoListContext<TSearch = Record<string, unknown>> = {
  /** Bộ lọc + trang của danh sách (đúng như trên URL). */
  search: TSearch
  /** Thứ tự video đang hiện trên trang đó. */
  ids: string[]
}

export function saveVideoList<TSearch>(ctx: VideoListContext<TSearch>) {
  try {
    sessionStorage.setItem(LIST_KEY, JSON.stringify(ctx))
  } catch {
    // trình duyệt chặn storage (chế độ riêng tư...) → chỉ mất tiện ích, trang vẫn chạy
  }
}

export function readVideoList<TSearch>(): VideoListContext<TSearch> | null {
  try {
    const raw = sessionStorage.getItem(LIST_KEY)
    const ctx = raw ? (JSON.parse(raw) as VideoListContext<TSearch>) : null
    return ctx && Array.isArray(ctx.ids) ? ctx : null
  } catch {
    return null
  }
}

/** Video vừa mở → quay về danh sách thì cuộn tới và tô sáng dòng đó. */
export function setLastVideo(id: string) {
  try {
    sessionStorage.setItem(LAST_KEY, id)
  } catch {
    /* như trên */
  }
}

export function getLastVideo(): string | null {
  try {
    return sessionStorage.getItem(LAST_KEY)
  } catch {
    return null
  }
}
