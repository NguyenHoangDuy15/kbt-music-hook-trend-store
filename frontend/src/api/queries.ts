import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { isJobFinished } from '@/lib/jobs'
import { api, unwrap } from './client'

// Mỗi hook = 1 endpoint. TanStack Query lo cache, gọi lại khi quay lại tab, trạng thái loading/error.
// queryKey: "tên" của dữ liệu trong cache. Đổi tham số → key khác → gọi API mới.

export const useOverview = () =>
  useQuery({ queryKey: ['overview'], queryFn: () => unwrap(api.GET('/api/stats/overview')) })

export const useCatalog = () => useQuery({ queryKey: ['catalog'], queryFn: () => unwrap(api.GET('/api/catalog')) })

export const useRuns = (limit = 100) =>
  useQuery({ queryKey: ['runs', limit], queryFn: () => unwrap(api.GET('/api/runs', { params: { query: { limit } } })) })

export const useHotSounds = (week?: string) =>
  useQuery({
    queryKey: ['sounds', 'hot', week ?? null],
    queryFn: () => unwrap(api.GET('/api/sounds/hot', { params: { query: { week } } })),
  })

export const useSoundSearch = (q: string, page: number, pageSize = 50) =>
  useQuery({
    queryKey: ['sounds', 'search', q, page, pageSize],
    queryFn: () => unwrap(api.GET('/api/sounds', { params: { query: { q: q || undefined, page, pageSize } } })),
    placeholderData: keepPreviousData,   // giữ trang cũ trong lúc tải trang mới → bảng không nhấp nháy
  })

export const useSound = (id: string) =>
  useQuery({
    queryKey: ['sound', id],
    queryFn: () => unwrap(api.GET('/api/sounds/{id}', { params: { path: { id } } })),
  })

export type VideoQuery = {
  week?: string
  hashtag?: string
  musicId?: string
  minScore?: number
  includeAds?: boolean
  hookType?: string
  format?: string
  pacing?: 'Slow' | 'Medium' | 'Fast'
  sort?: 'score' | 'plays' | 'velocity' | 'engagement' | 'recent'
  page?: number
  pageSize?: number
}

export const useVideos = (q: VideoQuery) =>
  useQuery({
    queryKey: ['videos', q],
    queryFn: () => unwrap(api.GET('/api/videos', { params: { query: q } })),
    placeholderData: keepPreviousData,
  })

export const useVideo = (id: string) =>
  useQuery({
    queryKey: ['video', id],
    queryFn: () => unwrap(api.GET('/api/videos/{id}', { params: { path: { id } } })),
  })

export const useHashtags = (limit = 60) =>
  useQuery({
    queryKey: ['hashtags', limit],
    queryFn: () => unwrap(api.GET('/api/hashtags/top', { params: { query: { limit } } })),
  })

export const useHeatmap = () =>
  useQuery({ queryKey: ['heatmap'], queryFn: () => unwrap(api.GET('/api/videos/heatmap')) })

/** Nút "Lấy thêm nhạc hot mới" bấm được không (gọi lại mỗi phút để nút tự mở khóa khi hết giờ chờ). */
export const useRefreshCheck = () =>
  useQuery({
    queryKey: ['check', 'sounds'],
    queryFn: () => unwrap(api.GET('/api/sounds/refresh')),
    refetchInterval: 60_000,
  })

export const useCollectCheck = (enabled: boolean) =>
  useQuery({
    queryKey: ['check', 'collect'],
    queryFn: () => unwrap(api.GET('/api/collect/check')),
    enabled,
    refetchInterval: 60_000,
  })

/**
 * Theo dõi 1 job: hỏi lại mỗi 3 giây cho tới khi xong (Succeeded/Failed).
 * jobId = null → không làm gì.
 */
export const useJob = (jobId: string | null) =>
  useQuery({
    queryKey: ['job', jobId],
    queryFn: () => unwrap(api.GET('/api/jobs/{id}', { params: { path: { id: jobId! } } })),
    enabled: jobId != null,
    refetchInterval: (query) => (isJobFinished(query.state.data?.state) ? false : 3000),
  })

// ---- Bước 7: phân tích video ----

export const useAnalysisStatus = () =>
  useQuery({ queryKey: ['analysis', 'status'], queryFn: () => unwrap(api.GET('/api/analysis/status')) })

/** Bộ nhãn hook/format: gần như không đổi → giữ trong cache suốt phiên. */
export const useTaxonomy = () =>
  useQuery({ queryKey: ['analysis', 'taxonomy'], queryFn: () => unwrap(api.GET('/api/analysis/taxonomy')), staleTime: Infinity })

export const useAccuracy = () =>
  useQuery({ queryKey: ['analysis', 'accuracy'], queryFn: () => unwrap(api.GET('/api/analysis/accuracy')) })

export type LabelInput = { hookTypePrimary: string | null; format: string | null; note: string | null }

/** Lưu nhãn tay → tải lại chi tiết video + số đo độ chính xác. */
export const useSaveLabel = (videoId: string) => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (body: LabelInput) =>
      unwrap(api.PUT('/api/videos/{id}/label', { params: { path: { id: videoId } }, body })),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ['video', videoId] })
      void qc.invalidateQueries({ queryKey: ['analysis'] })
    },
  })
}

// ---- Bước 8: từ điển style + chi phí Claude ----

export const useDictionary = () =>
  useQuery({ queryKey: ['dictionary', 'entries'], queryFn: () => unwrap(api.GET('/api/dictionary')) })

export const useDictionaryStatus = () =>
  useQuery({ queryKey: ['dictionary', 'status'], queryFn: () => unwrap(api.GET('/api/dictionary/status')) })

export const useHookMap = () =>
  useQuery({ queryKey: ['dictionary', 'map'], queryFn: () => unwrap(api.GET('/api/hooks/map')) })

/** Sổ chi phí Claude (raw.llm_call): tổng, tháng này, theo tháng, 30 ngày, các lần gọi gần nhất. */
export const useLlmUsage = (recent = 50) =>
  useQuery({
    queryKey: ['llm', 'usage', recent],
    queryFn: () => unwrap(api.GET('/api/llm/usage', { params: { query: { recent } } })),
  })

// --- Bước 10: đăng nhập web bằng khóa API (chỉ khi server bật Auth) ---
export const useAuth = () =>
  useQuery({ queryKey: ['auth', 'me'], queryFn: () => unwrap(api.GET('/api/auth/me')), staleTime: 5 * 60_000 })

export const useLogin = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (key: string) => unwrap(api.POST('/api/auth/login', { body: { key } })),
    // Đăng nhập xong → tải lại MỌI dữ liệu (trước đó toàn 401)
    onSuccess: () => qc.invalidateQueries(),
  })
}

export const useLogout = () => {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: () => unwrap(api.POST('/api/auth/logout')),
    onSuccess: () => qc.resetQueries(),
  })
}
