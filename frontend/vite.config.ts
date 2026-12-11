/// <reference types="vitest/config" />
import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import { tanstackRouter } from '@tanstack/router-plugin/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Cấu hình Vite: https://vite.dev/config/
export default defineConfig({
  plugins: [
    // Đọc thư mục src/routes → sinh src/routeTree.gen.ts (danh sách trang + type cho link). Phải đứng TRƯỚC react().
    tanstackRouter({ target: 'react', autoCodeSplitting: true }),
    react(),
    tailwindcss(),
  ],
  resolve: {
    alias: { '@': path.resolve(import.meta.dirname, './src') },
  },
  server: {
    port: 5173,
    // Trình duyệt gọi /api/... ở cùng địa chỉ với trang web → Vite chuyển tiếp sang API .NET.
    // Nhờ vậy không cần cấu hình CORS ở backend.
    proxy: {
      '/api': 'http://localhost:5080',
      '/hangfire': 'http://localhost:5080',   // bảng theo dõi job (chỉ mở cho máy local)
    },
  },
  build: {
    // ECharts (~620 KB, gzip ~210 KB) nằm ở chunk riêng, chỉ tải khi mở trang có biểu đồ → nâng ngưỡng cảnh báo
    chunkSizeWarningLimit: 700,
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
})
