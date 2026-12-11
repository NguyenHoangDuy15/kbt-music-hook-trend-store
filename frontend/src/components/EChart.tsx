import { BarChart, HeatmapChart, LineChart, ScatterChart, TreemapChart } from 'echarts/charts'
import {
  GridComponent,
  LegendComponent,
  TooltipComponent,
  VisualMapComponent,
} from 'echarts/components'
import * as echarts from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { useEffect, useRef } from 'react'
import { baseOption } from '@/lib/chart-theme'

// Chỉ nạp phần ECharts thật sự dùng (tree-shaking) → file JS nhỏ hơn nhiều so với import 'echarts'.
echarts.use([
  LineChart, BarChart, ScatterChart, TreemapChart, HeatmapChart,
  GridComponent, TooltipComponent, LegendComponent, VisualMapComponent, CanvasRenderer,
])

type Props = {
  option: echarts.EChartsCoreOption
  height?: number
  /** Bấm vào 1 điểm/ô (vd mở trang chi tiết). */
  onClick?: (params: echarts.ECElementEvent) => void
  ariaLabel: string
}

/** Khung ECharts cho React: tạo 1 lần, cập nhật option khi đổi, tự co giãn theo khung, dọn khi rời trang. */
export function EChart({ option, height = 280, onClick, ariaLabel }: Props) {
  const el = useRef<HTMLDivElement>(null)
  const chart = useRef<echarts.ECharts | null>(null)

  useEffect(() => {
    const c = echarts.init(el.current!, undefined, { renderer: 'canvas' })
    chart.current = c
    const ro = new ResizeObserver(() => c.resize())
    ro.observe(el.current!)
    return () => {
      ro.disconnect()
      c.dispose()
      chart.current = null
    }
  }, [])

  useEffect(() => {
    // notMerge = true: thay hẳn option cũ (lọc bớt chuỗi thì chuỗi cũ biến mất thật)
    chart.current?.setOption({ ...baseOption, ...option }, true)
  }, [option])

  useEffect(() => {
    const c = chart.current
    if (!c || !onClick) return
    c.on('click', onClick)
    return () => {
      c.off('click', onClick)
    }
  }, [onClick])

  return <div ref={el} role="img" aria-label={ariaLabel} style={{ height, width: '100%' }} />
}
