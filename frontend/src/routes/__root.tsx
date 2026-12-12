import { createRootRoute, Link, Outlet } from '@tanstack/react-router'
import {
  BookOpen,
  Database,
  Hash,
  History,
  LayoutDashboard,
  Map as MapIcon,
  Music,
  Video,
} from 'lucide-react'
import { useOverview } from '@/api/queries'
import { AccountBox, AuthGate } from '@/components/auth'
import { Empty } from '@/components/page'
import { Toaster } from '@/components/ui/sonner'
import { TooltipProvider } from '@/components/ui/tooltip'
import { fmtUsd } from '@/lib/format'

/**
 * Khung chung của MỌI trang: menu trái (màn hẹp: menu ngang), chi phí Apify tháng ở góc, khu tài khoản.
 * <AuthGate> chặn toàn bộ app khi server bật khóa API mà trình duyệt chưa đăng nhập.
 * <Outlet /> là chỗ trang con (routes/*.tsx) hiển thị. Dữ liệu: useOverview → GET /api/stats/overview.
 */
export const Route = createRootRoute({
  component: RootLayout,
  notFoundComponent: () => <Empty title="Không có trang này">Kiểm tra lại đường dẫn.</Empty>,
})

// Thứ tự menu = thứ tự người dùng hay đi: xem nhạc/video trước, công cụ vận hành sau
const NAV = [
  { to: '/', label: 'Tổng quan', icon: LayoutDashboard },
  { to: '/sounds', label: 'Nhạc', icon: Music },
  { to: '/videos', label: 'Video', icon: Video },
  { to: '/hashtags', label: 'Hashtag', icon: Hash },
  { to: '/dictionary', label: 'Từ điển style', icon: BookOpen },
  { to: '/dictionary/map', label: 'Bản đồ hook', icon: MapIcon },
  { to: '/runs', label: 'Lịch sử chạy', icon: History },
  { to: '/catalog', label: 'Kho có gì', icon: Database },
] as const

function RootLayout() {
  return (
    <TooltipProvider>
      <AuthGate>
      <div className="flex min-h-screen bg-muted/30">
        <aside className="sticky top-0 hidden h-screen w-56 shrink-0 flex-col border-r bg-background p-4 md:flex">
          <Link to="/" className="mb-6 px-2 text-lg font-semibold tracking-tight">
            TrendHub <span className="text-xs font-normal text-muted-foreground">TikTok US</span>
          </Link>
          <nav className="flex flex-col gap-1" aria-label="Menu chính">
            {NAV.map(({ to, label, icon: Icon }) => (
              <Link
                key={to}
                to={to}
                // exact: "/dictionary" không sáng khi đang ở "/dictionary/map"
                activeOptions={{ exact: to === '/' || to === '/dictionary' }}
                className="flex items-center gap-2 rounded-md px-2 py-1.5 text-sm text-muted-foreground hover:bg-muted hover:text-foreground data-[status=active]:bg-muted data-[status=active]:font-medium data-[status=active]:text-foreground"
              >
                <Icon className="size-4" /> {label}
              </Link>
            ))}
          </nav>
          <SpendFooter />
          <AccountBox />
        </aside>

        <div className="min-w-0 flex-1">
          {/* Menu ngang cho màn hình hẹp */}
          <nav className="flex gap-1 overflow-x-auto border-b bg-background p-2 md:hidden" aria-label="Menu">
            {NAV.map(({ to, label }) => (
              <Link key={to} to={to} activeOptions={{ exact: to === '/' || to === '/dictionary' }}
                className="whitespace-nowrap rounded-md px-2 py-1 text-sm data-[status=active]:bg-muted data-[status=active]:font-medium">
                {label}
              </Link>
            ))}
          </nav>
          <main className="mx-auto max-w-7xl p-4 md:p-8">
            <Outlet />
          </main>
        </div>
      </div>
      </AuthGate>
      <Toaster position="bottom-right" richColors />
    </TooltipProvider>
  )
}

/** Chi phí Apify tháng này, luôn hiện ở góc menu. */
function SpendFooter() {
  const { data } = useOverview()
  if (!data) return null
  const s = data.apifySpend
  return (
    <div className="mt-auto rounded-md border p-2 text-xs text-muted-foreground">
      Apify tháng này
      <div className="text-sm font-medium text-foreground tabular-nums">
        {fmtUsd(s.monthUsd)} / {fmtUsd(s.planUsd, 0)}
      </div>
    </div>
  )
}
