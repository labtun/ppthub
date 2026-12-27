import { reactive } from 'vue'

// 全局登录会话状态。checkSession 直接使用 fetch，避免与 api.js / router.js 形成循环依赖。
export const session = reactive({
  user: null,
  role: null,
  checked: false,
  checking: null
})

export function setUser(user, role) {
  session.user = user || 'admin'
  session.role = role || 'admin'
  session.checked = true
}

export function clearSession() {
  session.user = null
  session.role = null
  session.checked = true
}

export function isAdmin() {
  return session.role === 'admin'
}

export function roleLabel(role = session.role) {
  return role === 'guest' ? '游客' : '管理员'
}

export async function checkSession(force = false) {
  if (session.checked && !force) return session.user
  if (session.checking) return session.checking

  session.checking = fetch('/api/auth/me', {
    credentials: 'include',
    headers: { Accept: 'application/json' }
  })
    .then(async (res) => {
      if (!res.ok) {
        session.user = null
        session.role = null
        return null
      }
      const data = await res.json().catch(() => null)
      session.user = (data && data.user) || 'admin'
      session.role = (data && data.role) || 'admin'
      return session.user
    })
    .catch(() => {
      session.user = null
      session.role = null
      return null
    })
    .finally(() => {
      session.checked = true
      session.checking = null
    })

  return session.checking
}

export async function logout() {
  try {
    await fetch('/api/auth/logout', {
      method: 'POST',
      credentials: 'include',
      headers: { Accept: 'application/json' }
    })
  } catch {
    // 退出登录以本地清理为准，网络异常不阻塞用户。
  }
  clearSession()
}
