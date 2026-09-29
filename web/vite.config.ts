import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// ビルド成果物は ASP.NET Core の wwwroot へ直接出力する。
// これにより `dotnet run` 1 つで API と画面の両方が立ち上がる。
export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../src/OcrFileManager.Web/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 900,
  },
  server: {
    port: 5173,
    strictPort: false,
    proxy: {
      // 開発中 (npm run dev) は API だけ ASP.NET Core 側へ転送する
      '/api': {
        target: 'http://127.0.0.1:5290',
        changeOrigin: false,
      },
    },
  },
})
