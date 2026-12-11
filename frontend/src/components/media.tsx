import { ImageOff } from 'lucide-react'
import { useState } from 'react'
import { cn } from '@/lib/utils'

/**
 * Ảnh bìa lấy qua API: bản sao JPEG trong S3 (CoverCopyJob); chưa chép thì API chuyển tới link TikTok gốc.
 * loading="lazy": chỉ tải ảnh khi cuộn tới → bảng 100 dòng không tải 100 ảnh cùng lúc.
 */
export function Cover({ kind, id, className, alt = '' }: { kind: 'video' | 'sound'; id: string; className?: string; alt?: string }) {
  const [broken, setBroken] = useState(false)
  if (broken)
    return (
      <div className={cn('flex items-center justify-center rounded-md bg-muted text-muted-foreground', className)}>
        <ImageOff className="size-4" aria-label="Không có ảnh bìa" />
      </div>
    )
  return (
    <img
      src={`/api/media/covers/${kind}/${id}`}
      alt={alt}
      loading="lazy"
      onError={() => setBroken(true)}
      className={cn('rounded-md bg-muted object-cover', className)}
    />
  )
}

/**
 * Trình phát chính thức của TikTok (Embed Player v1): xem video ngay trong trang, không tải MP4 về.
 * https://developers.tiktok.com/doc/embed-player
 */
export function TikTokPlayer({ videoId, className }: { videoId: string; className?: string }) {
  const src = `https://www.tiktok.com/player/v1/${videoId}?music_info=1&description=1&rel=0`
  return (
    <iframe
      src={src}
      title="Trình phát TikTok"
      className={cn('aspect-[9/16] w-full max-w-[340px] rounded-xl border bg-black', className)}
      allow="encrypted-media; fullscreen; picture-in-picture"
      referrerPolicy="strict-origin-when-cross-origin"
    />
  )
}
