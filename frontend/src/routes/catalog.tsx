import { createFileRoute } from '@tanstack/react-router'
import { ChevronDown, ExternalLink } from 'lucide-react'
import { useCatalog } from '@/api/queries'
import { ErrorBox, Loading, PageHeader } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { fmtDateTime, fmtInt, timeAgo } from '@/lib/format'

/**
 * Trang "/catalog" Kho có gì: mọi bảng trong raw/core/analytics, số dòng, cập nhật lần cuối, các cột + kiểu.
 * Dữ liệu: useCatalog → GET /api/catalog (đọc thẳng catalog của Postgres → bảng mới tự hiện).
 */
export const Route = createFileRoute('/catalog')({ component: CatalogPage })

// Metabase chạy trong Docker (docker-compose.yml): kéo-thả để tự hỏi dữ liệu bằng SQL / biểu đồ
const METABASE_URL = 'http://localhost:3000'

const SCHEMA_INFO: Record<string, string> = {
  raw: 'Dữ liệu gốc từ Apify, giữ nguyên để chạy lại khi cần',
  core: 'Dữ liệu đã làm sạch, mỗi thứ 1 dòng (video, nhạc, creator…)',
  analytics: 'Kết quả tính toán: điểm, nhạc hot, phân tích hook',
}

function CatalogPage() {
  const { data, error, isLoading, refetch } = useCatalog()
  if (isLoading) return <Loading rows={12} />
  if (error || !data) return <ErrorBox error={error} onRetry={refetch} />

  const schemas = [...new Set(data.map((t) => t.schema))]
  return (
    <>
      <PageHeader
        title="Kho có gì"
        description="Mọi bảng trong Postgres: số dòng, dữ liệu mới nhất lúc nào, các cột. Bấm vào bảng để xem cột."
        actions={
          <Button variant="outline" asChild>
            <a href={METABASE_URL} target="_blank" rel="noreferrer"><ExternalLink /> Mở Metabase</a>
          </Button>
        }
      />
      <div className="space-y-6">
        {schemas.map((schema) => (
          <section key={schema}>
            <h2 className="font-semibold">
              {schema} <span className="text-sm font-normal text-muted-foreground">— {SCHEMA_INFO[schema]}</span>
            </h2>
            <div className="mt-2 grid gap-2">
              {data.filter((t) => t.schema === schema).map((t) => (
                <Card key={t.table} className="py-0">
                  {/* <details>: mở/đóng không cần JavaScript */}
                  <details className="group">
                    <summary className="flex cursor-pointer list-none flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3">
                      <ChevronDown className="size-4 transition-transform group-open:rotate-180" />
                      <code className="font-medium">{t.table}</code>
                      <span className="flex-1 text-sm text-muted-foreground">{t.description}</span>
                      <span className="text-sm tabular-nums">{fmtInt(t.rowCount)} dòng</span>
                      <span className="w-32 text-right text-xs text-muted-foreground" title={t.lastUpdated ? `${t.freshnessColumn}: ${fmtDateTime(t.lastUpdated)}` : undefined}>
                        {t.lastUpdated ? timeAgo(t.lastUpdated) : t.rowCount === 0 ? 'trống' : '—'}
                      </span>
                    </summary>
                    <div className="flex flex-wrap gap-1 border-t px-4 py-3">
                      {t.columns.map((c) => (
                        <Badge key={c.name} variant="outline" className="font-mono font-normal">
                          {c.name}<span className="text-muted-foreground">: {c.type}{c.nullable ? '?' : ''}</span>
                        </Badge>
                      ))}
                    </div>
                  </details>
                </Card>
              ))}
            </div>
          </section>
        ))}
      </div>
    </>
  )
}
