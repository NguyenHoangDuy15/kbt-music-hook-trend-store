import { Badge } from '@/components/ui/badge'

/** Cờ dùng thương mại: quan trọng với người làm video cho thương hiệu (nhạc không có quyền → dễ bị tắt tiếng). */
export function CommerceBadge({ isCommerce, hasRight }: { isCommerce?: boolean | null; hasRight?: boolean | null }) {
  if (hasRight === true || isCommerce === true) return <Badge variant="secondary">Dùng thương mại được</Badge>
  if (hasRight === false) return <Badge variant="outline">Không thương mại</Badge>
  return null
}

/** Cờ của video: quảng cáo / thương hiệu / bài ảnh. */
export function VideoFlags({ isAd, isBranded, isPhoto }: { isAd: boolean; isBranded: boolean; isPhoto: boolean }) {
  return (
    <>
      {isAd && <Badge variant="destructive">Quảng cáo</Badge>}
      {isBranded && <Badge variant="outline">Thương hiệu</Badge>}
      {isPhoto && <Badge variant="outline">Bài ảnh</Badge>}
    </>
  )
}
