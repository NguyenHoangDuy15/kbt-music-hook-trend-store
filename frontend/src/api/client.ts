import createClient from 'openapi-fetch'
import type { components, paths } from './schema'

/**
 * Client gọi API .NET. Kiểu dữ liệu sinh tự động từ backend/openapi.json (`pnpm api`)
 * → đổi API bên C# mà quên sửa frontend thì `pnpm build` báo lỗi ngay.
 * baseUrl = địa chỉ trang web: Vite proxy chuyển /api sang localhost:5080 (xem vite.config.ts).
 */
export const api = createClient<paths>({ baseUrl: window.location.origin })

/** Viết tắt cho các kiểu dữ liệu của API, vd S['VideoItem']. */
export type S = components['schemas']

/** Lỗi API kèm mã HTTP và nội dung (vd 409 {reason, nextAllowedAt}). */
export class ApiError extends Error {
  readonly status: number
  readonly body: unknown
  constructor(status: number, body: unknown) {
    const b = body as { reason?: string; error?: string } | undefined
    super(b?.reason ?? b?.error ?? `API lỗi ${status}`)
    this.status = status
    this.body = body
  }
}

/** openapi-fetch trả {data, error, response} → đổi thành "trả data hoặc ném ApiError" (hợp với TanStack Query). */
export async function unwrap<T>(p: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  const { data, error, response } = await p
  if (!response.ok) throw new ApiError(response.status, error)
  return data as T
}
