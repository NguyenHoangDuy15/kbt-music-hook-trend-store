import type { EChartsCoreOption } from 'echarts/core'

/**
 * Màu biểu đồ (bảng màu tham chiếu đã kiểm tra mù màu, chế độ sáng).
 * - SERIES: màu theo DANH TÍNH, dùng theo đúng thứ tự, tối đa 3 chuỗi trên 1 biểu đồ.
 * - SEQ: một tông xanh nhạt → đậm cho ĐỘ LỚN (heatmap, treemap).
 */
export const SERIES = ['#257de0', '#f47230', '#00b894'] as const
/** 8 màu phân loại theo đúng thứ tự (bảng màu tham chiếu, đã kiểm tra mù màu) — cho biểu đồ nhiều nhóm như bản đồ hook. */
export const CATEGORICAL = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'] as const
/** Màu trung tính cho nhóm "khác / lạc loài" — không phải một màu nhóm. */
export const NEUTRAL = '#9c9c9c'
export const SEQ = ['#cce3fd', '#9dc8f7', '#6aabf1', '#338ced', '#2370cd', '#1757ac', '#0e3d7e'] as const
export const INK = { primary: '#191919', secondary: '#666666', grid: '#e5e5e5' } as const

/** Chữ/trục/lưới chung cho mọi biểu đồ: lưới mờ, chữ màu chữ (không mang màu chuỗi). */
export const baseOption = {
  textStyle: { fontFamily: 'Geist Variable, sans-serif', color: INK.secondary },
  tooltip: { confine: true, borderColor: INK.grid, textStyle: { color: INK.primary } },
  animationDuration: 300,
} satisfies EChartsCoreOption

