import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { createRouter, RouterProvider } from '@tanstack/react-router'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { routeTree } from './routeTree.gen'

// Cache dữ liệu API: coi là "còn tươi" 30 giây, lỗi thì thử lại 1 lần.
const queryClient = new QueryClient({
  defaultOptions: { queries: { staleTime: 30_000, retry: 1 } },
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
