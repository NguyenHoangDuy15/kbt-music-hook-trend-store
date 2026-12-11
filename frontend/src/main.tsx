import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createRouter, RouterProvider } from '@tanstack/react-router'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { ApiError } from './api/client'
import './index.css'
import { routeTree } from './routeTree.gen'

// Gặp 401 (cookie hết hạn / khóa bị thu hồi trên server) → hỏi lại /api/auth/me → AuthGate hiện màn đăng nhập.
const on401 = (error: Error) => {
  if (error instanceof ApiError && error.status === 401) queryClient.invalidateQueries({ queryKey: ['auth', 'me'] })
}

// Cache dữ liệu API: coi là "còn tươi" 30 giây, lỗi thì thử lại 1 lần (trừ 401/403: thử lại cũng vô ích).
const queryClient: QueryClient = new QueryClient({
  queryCache: new QueryCache({ onError: on401 }),
  mutationCache: new MutationCache({ onError: on401 }),
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      retry: (count, error) => !(error instanceof ApiError && (error.status === 401 || error.status === 403)) && count < 1,
    },
  },
})

// routeTree.gen.ts do plugin TanStack Router tự sinh từ thư mục src/routes (đừng sửa tay).
const router = createRouter({
  routeTree,
  defaultPreload: 'intent',   // rê chuột vào link → tải trước code trang đó
  scrollRestoration: true,
})

// Khai báo để TypeScript biết mọi đường dẫn hợp lệ → <Link to="/sai-ten"> báo lỗi lúc build.
declare module '@tanstack/react-router' {
  interface Register {
    router: typeof router
  }
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  </StrictMode>,
)
