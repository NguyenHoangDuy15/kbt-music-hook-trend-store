import { createFileRoute } from '@tanstack/react-router'
import { Empty, PageHeader } from '@/components/page'

export const Route = createFileRoute('/dictionary/')({ component: DictionaryPage })

/** Bước 8 sẽ lấp trang này: thẻ hook/format (template, ví dụ, nhạc gợi ý, trend_score) + word cloud. */
function DictionaryPage() {
  return (
    <>
      <PageHeader title="Từ điển style" description="Các kiểu hook / format đang lên, kèm câu mẫu, video ví dụ và nhạc hay đi kèm." />
      <Empty title="Chưa có dữ liệu">
        Cần phân tích hook của video trước (Bước 7: Claude xem video top 10% mỗi tuần), rồi gom thành từ điển ở Bước 8.
      </Empty>
    </>
  )
}
