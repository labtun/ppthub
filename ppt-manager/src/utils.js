export function pad2(value) {
  return String(value).padStart(2, '0')
}

export function formatDateTime(unixSeconds) {
  const value = Number(unixSeconds)
  if (!value) return '—'
  const date = new Date(value * 1000)
  if (Number.isNaN(date.getTime())) return '—'
  return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())} ${pad2(
    date.getHours()
  )}:${pad2(date.getMinutes())}:${pad2(date.getSeconds())}`
}

export function formatDate(unixSeconds) {
  const value = Number(unixSeconds)
  if (!value) return '—'
  const date = new Date(value * 1000)
  if (Number.isNaN(date.getTime())) return '—'
  return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())}`
}

export function relativeTime(unixSeconds) {
  const value = Number(unixSeconds)
  if (!value) return '从未上线'
  const diff = Math.max(0, Math.floor(Date.now() / 1000) - value)
  if (diff < 10) return '刚刚'
  if (diff < 60) return `${diff} 秒前`
  if (diff < 3600) return `${Math.floor(diff / 60)} 分钟前`
  if (diff < 86400) return `${Math.floor(diff / 3600)} 小时前`
  return `${Math.floor(diff / 86400)} 天前`
}

export function formatLastSeen(device) {
  if (!device || !device.last_seen) return '从未上线'
  return formatDateTime(device.last_seen)
}

export function formatSize(bytes) {
  const value = Number(bytes)
  if (!Number.isFinite(value) || value < 0) return '—'
  if (value < 1024) return `${value} B`
  const units = ['KB', 'MB', 'GB', 'TB']
  let size = value / 1024
  let index = 0
  while (size >= 1024 && index < units.length - 1) {
    size /= 1024
    index += 1
  }
  const digits = size >= 100 ? 0 : size >= 10 ? 1 : 2
  return `${size.toFixed(digits)} ${units[index]}`
}

export const MODE_LABELS = {
  ppt: 'PPT 播放',
  welcome: '欢迎页',
  web: '网页'
}

export function modeLabel(mode) {
  return MODE_LABELS[mode] || mode || '未知'
}

export function modeShortLabel(mode) {
  if (mode === 'ppt') return 'PPT'
  if (mode === 'welcome') return '欢迎页'
  if (mode === 'web') return '网页'
  return '未知'
}

export function deviceCurrentContent(device) {
  if (!device) return '—'
  if (device.mode === 'welcome') return '欢迎页'
  if (device.mode === 'web') return device.web_url || '未设置网页'
  if (device.ppt_name) return device.ppt_name
  return '默认 PPT'
}

export function clamp01(value) {
  const num = Number(value)
  if (!Number.isFinite(num)) return 0
  if (num < 0) return 0
  if (num > 1) return 1
  return num
}

export function screenshotUrl(device, bump = 0) {
  if (!device) return ''
  const id = encodeURIComponent(device.id)
  const stamp = device.screenshot_at || device.last_seen || 0
  return `/api/devices/${id}/screenshot?t=${stamp}${bump ? `-${bump}` : ''}`
}

export function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms))
}
