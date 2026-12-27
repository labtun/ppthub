import router from './router'
import { clearSession } from './session'
import { toast } from './ui'

export class ApiError extends Error {
  constructor(message, status = 0, data = null) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.data = data
  }
}

let redirecting = false
let toldExpired = false

function handleUnauthorized() {
  clearSession()
  const current = router.currentRoute.value
  if (current.name === 'login') return

  if (!toldExpired) {
    toldExpired = true
    toast('登录已过期，请重新登录', 'error')
    setTimeout(() => {
      toldExpired = false
    }, 2500)
  }

  if (redirecting) return
  redirecting = true
  const query = current.fullPath && current.fullPath !== '/' ? { redirect: current.fullPath } : {}
  router
    .replace({ name: 'login', query })
    .catch(() => {})
    .finally(() => {
      setTimeout(() => {
        redirecting = false
      }, 600)
    })
}

/**
 * 统一请求封装：始终携带 Cookie；401 统一跳转登录页。
 * 服务端错误体为 {"error": "..."}，会转换为 ApiError 抛出。
 */
export async function request(path, options = {}) {
  const { method = 'GET', body, skipAuthRedirect = false, headers = {} } = options
  const init = {
    method,
    credentials: 'include',
    headers: {
      Accept: 'application/json',
      ...headers
    }
  }

  if (body !== undefined && body !== null) {
    if (body instanceof FormData) {
      init.body = body
    } else {
      init.headers['Content-Type'] = 'application/json'
      init.body = JSON.stringify(body)
    }
  }

  let response
  try {
    response = await fetch(path, init)
  } catch {
    throw new ApiError('网络错误，无法连接服务端', 0)
  }

  if (response.status === 401 && !skipAuthRedirect) {
    handleUnauthorized()
  }

  let data = null
  const text = await response.text().catch(() => '')
  if (text) {
    try {
      data = JSON.parse(text)
    } catch {
      data = text
    }
  }

  if (!response.ok) {
    let message = ''
    if (data && typeof data === 'object' && data.error) message = data.error
    if (!message && response.status === 401) message = '未登录或登录已过期'
    if (!message && response.status === 413) message = '文件过大'
    if (!message) message = `请求失败（HTTP ${response.status}）`
    throw new ApiError(message, response.status, data)
  }

  return data
}

export function errorText(error) {
  if (error instanceof ApiError) return error.message
  if (error && error.message) return error.message
  return '操作失败，请稍后重试'
}

export const api = {
  get(path, options) {
    return request(path, { ...options, method: 'GET' })
  },
  post(path, body, options) {
    return request(path, { ...options, method: 'POST', body })
  },
  put(path, body, options) {
    return request(path, { ...options, method: 'PUT', body })
  },
  patch(path, body, options) {
    return request(path, { ...options, method: 'PATCH', body })
  },
  delete(path, options) {
    return request(path, { ...options, method: 'DELETE' })
  }
}
