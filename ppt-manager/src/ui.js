import { reactive } from 'vue'

export const toasts = reactive([])

let seq = 0
const timers = new Map()

export function dismissToast(id) {
  const index = toasts.findIndex((item) => item.id === id)
  if (index >= 0) toasts.splice(index, 1)
  const timer = timers.get(id)
  if (timer) {
    clearTimeout(timer)
    timers.delete(id)
  }
}

export function toast(message, type = 'success', duration) {
  if (!message) return 0
  const id = ++seq
  const timeout = duration || (type === 'error' ? 5200 : 3200)
  toasts.push({ id, message: String(message), type })
  // 最多同时显示 4 条，避免堆叠遮挡页面。
  while (toasts.length > 4) dismissToast(toasts[0].id)
  timers.set(
    id,
    setTimeout(() => dismissToast(id), timeout)
  )
  return id
}

export function toastError(message) {
  return toast(message, 'error')
}
