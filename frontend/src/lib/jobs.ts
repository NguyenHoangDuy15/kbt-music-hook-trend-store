// Trạng thái job Hangfire: Enqueued → Processing → Succeeded | Failed (Deleted khi bị xóa tay).

export const FINISHED_STATES = ['Succeeded', 'Failed', 'Deleted'] as const

export const isJobFinished = (state: string | null | undefined) =>
  state != null && (FINISHED_STATES as readonly string[]).includes(state)

/** Đọc 1 trường số trong kết quả job. Hangfire ghi PascalCase và BỎ trường có giá trị mặc định (0, null) → thiếu = 0. */
export function resultNumber(result: unknown, key: string): number {
  if (result && typeof result === 'object' && key in result) {
    const v = (result as Record<string, unknown>)[key]
    return typeof v === 'number' ? v : 0
  }
  return 0
}
