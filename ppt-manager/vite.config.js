import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

// base 使用 '/'，构建输出为默认 dist，便于服务端内嵌。
const apiTarget = process.env.PPT_API_TARGET || 'http://127.0.0.1:8080'

export default defineConfig({
  base: '/',
  plugins: [vue()],
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: apiTarget,
        changeOrigin: false
      }
    }
  }
})
