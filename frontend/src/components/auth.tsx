import { KeyRound, LogOut } from 'lucide-react'
import { type FormEvent, type ReactNode, useState } from 'react'
import { useAuth, useLogin, useLogout } from '@/api/queries'
import { Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'

/**
 * Cổng đăng nhập. Máy local (Auth tắt) → hiện app luôn. Server (Auth bật) mà chưa có cookie → màn dán khóa.
 * Khóa được server cất vào cookie HttpOnly: JavaScript (kể cả code lạ chèn vào trang) không đọc được.
 */
export function AuthGate({ children }: { children: ReactNode }) {
  const { data, isLoading } = useAuth()
  if (isLoading) return <div className="p-8"><Loading rows={4} /></div>
  if (data?.enabled && !data.loggedIn) return <LoginScreen />
  return <>{children}</>
}

function LoginScreen() {
  const [key, setKey] = useState('')
  const login = useLogin()
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (key.trim()) login.mutate(key.trim())
  }
  return (
    <div className="flex min-h-screen items-center justify-center bg-muted/30 p-4">
      <Card className="w-full max-w-sm">
        <CardHeader>
          <CardTitle className="flex items-center gap-2"><KeyRound className="size-5" /> TrendHub</CardTitle>
          <CardDescription>Dán khóa API được cấp để vào. Trình duyệt sẽ nhớ 30 ngày.</CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={submit} className="space-y-3">
            <Input type="password" autoComplete="current-password" placeholder="Khóa API" aria-label="Khóa API"
              value={key} onChange={(e) => setKey(e.target.value)} autoFocus />
            {login.error && <p className="text-sm text-destructive" role="alert">{login.error.message}</p>}
            <Button type="submit" className="w-full" disabled={!key.trim() || login.isPending}>
              {login.isPending ? 'Đang kiểm tra…' : 'Đăng nhập'}
            </Button>
          </form>
        </CardContent>
      </Card>
    </div>
  )
}

/** Tên khóa đang dùng + nút đăng xuất (chỉ hiện khi server bật Auth). */
export function AccountBox() {
  const { data } = useAuth()
  const logout = useLogout()
  if (!data?.enabled || !data.loggedIn) return null
  return (
    <div className="mt-2 flex items-center justify-between gap-2 rounded-md border p-2 text-xs text-muted-foreground">
      <span className="truncate">{data.name} · {data.role}</span>
      <Button variant="ghost" size="icon" className="size-6" aria-label="Đăng xuất" onClick={() => logout.mutate()}>
        <LogOut className="size-3.5" />
      </Button>
    </div>
  )
}
