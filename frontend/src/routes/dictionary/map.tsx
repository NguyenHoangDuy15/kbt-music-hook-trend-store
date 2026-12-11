import { createFileRoute } from '@tanstack/react-router'
import { Empty, PageHeader } from '@/components/page'

export const Route = createFileRoute('/dictionary/map')({ component: HookMapPage })

/** Bước 8: bản đồ UMAP — mỗi chấm 1 câu hook, các hook giống nhau nằm gần nhau, tô màu theo cụm. */
function HookMapPage() {
  return (
    <>
      <PageHeader title="Bản đồ hook" description="Mỗi chấm là 1 câu hook; hook giống nhau nằm gần nhau. Bấm chấm để mở video." />
      <Empty title="Chưa có dữ liệu">
        Cần vector nhúng của câu hook (Bước 7) và bước gom cụm hằng tuần (Bước 8).
      </Empty>
    </>
  )
}
