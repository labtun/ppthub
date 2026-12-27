import { reactive } from 'vue'

// 全局公告状态：未登录的登录页与已登录顶部的公告入口共用同一份数据。
export const announcement = reactive({
  html: '',
  loaded: false,
  error: ''
})

let inflight = null
let lastFetchAt = 0

export function hasAnnouncement() {
  return Boolean(announcement.html && announcement.html.trim())
}

export function setAnnouncement(html) {
  announcement.html = typeof html === 'string' ? html : ''
  announcement.loaded = true
  announcement.error = ''
  lastFetchAt = Date.now()
}

export async function loadAnnouncement({ force = false, maxAge = 30000 } = {}) {
  if (!force && announcement.loaded && Date.now() - lastFetchAt < maxAge) {
    return announcement.html
  }
  if (inflight) return inflight
  inflight = fetch('/api/announcement', {
    credentials: 'include',
    headers: { Accept: 'application/json' }
  })
    .then(async (res) => {
      if (!res.ok) throw new Error(`HTTP ${res.status}`)
      const data = await res.json().catch(() => null)
      setAnnouncement((data && data.html) || '')
      return announcement.html
    })
    .catch(() => {
      announcement.error = '公告读取失败'
      return announcement.html
    })
    .finally(() => {
      inflight = null
    })
  return inflight
}
