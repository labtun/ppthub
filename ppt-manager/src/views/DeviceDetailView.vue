<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router'
import Icon from '../components/Icon.vue'
import Modal from '../components/Modal.vue'
import { api, errorText } from '../api'
import { isAdmin } from '../session'
import {
  formatDateTime,
  formatLastSeen,
  formatSize,
  modeLabel,
  relativeTime,
  screenshotUrl
} from '../utils'
import { toast } from '../ui'

const route = useRoute()
const router = useRouter()
const deviceId = computed(() => String(route.params.id || ''))

const device = ref(null)
const contents = ref([])
const deviceLoading = ref(true)
const fatalError = ref('')
const refreshError = ref('')
const actionError = ref('')
const contentsError = ref('')

const busy = ref('')
const shotBump = ref(0)
const shotFailed = ref(false)

const pptContentId = ref('')
const webUrl = ref('')
const defaultPptDraft = ref('')
const defaultPptDirty = ref(false)
const docFiles = ref([])
const docDir = ref('')
const docSearch = ref('')
const docOpen = ref(false)
const docActive = ref(-1)
const docPickerEl = ref(null)
const docLoading = ref(false)
const docError = ref('')
const docLoaded = ref(false)
// 非空时表示正在配置即将切换到的模式（如网页模式尚无地址），配置面板跟随展示。
const pendingMode = ref('')

const showEdit = ref(false)
const editForm = ref({ name: '', location: '', mac: '' })
const editError = ref('')
const editSaving = ref(false)
const deleteBusy = ref(false)

const welcomeDraft = ref('')
const welcomeDirty = ref(false)
const previewHtml = ref('')

const blankPreview = `<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><style>
html,body{height:100%;margin:0}
body{display:grid;place-items:center;background:#f8fafc;color:#94a3b8;font-family:system-ui,-apple-system,"Segoe UI",sans-serif}
p{font-size:14px;margin:0}
</style></head><body><p>暂无欢迎页内容，输入 HTML 后可实时预览</p></body></html>`

const sampleHtml = `<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <style>
    html, body { height: 100%; margin: 0; }
    body {
      display: flex;
      align-items: center;
      justify-content: center;
      background: radial-gradient(circle at 50% 15%, #1e3a8a, #0f172a 70%);
      color: #fff;
      font-family: system-ui, -apple-system, "Microsoft YaHei", sans-serif;
      text-align: center;
    }
    .wrap { padding: 6vw; }
    .line { width: 76px; height: 4px; margin: 0 auto 3vw; border-radius: 2px; background: #60a5fa; }
    h1 { margin: 0 0 2vw; font-size: clamp(42px, 7vw, 104px); letter-spacing: 0.1em; font-weight: 700; }
    p { margin: 0; font-size: clamp(16px, 2vw, 30px); letter-spacing: 0.24em; color: #bfdbfe; }
    .hint { margin-top: 5vw; font-size: clamp(12px, 1.2vw, 18px); letter-spacing: 0.16em; color: #93c5fd; }
  </style>
</head>
<body>
  <main class="wrap">
    <div class="line"></div>
    <h1>欢迎莅临指导</h1>
    <p>WELCOME</p>
    <div class="hint">PPT 集中控制 · 欢迎页示例</div>
  </main>
</body>
</html>`

let pollTimer = null
let screenshotTimer = null
let previewTimer = null
let polling = false

const isBusy = computed(() => Boolean(busy.value))
const canManage = computed(() => isAdmin())
const isOnline = computed(() => Boolean(device.value && device.value.online))
const commandsDisabled = computed(() => !isOnline.value || isBusy.value)
const screenshotSrc = computed(() => screenshotUrl(device.value, shotBump.value))
const showScreenshot = computed(() => Boolean(device.value && device.value.has_screenshot) && !shotFailed.value)
const shownMode = computed(() => pendingMode.value || (device.value && device.value.mode) || 'ppt')
const filteredDocFiles = computed(() => {
  const keyword = docSearch.value.trim().toLowerCase()
  if (!keyword) return docFiles.value
  return docFiles.value.filter((file) => String(file.name || '').toLowerCase().includes(keyword))
})
const selectedDocFile = computed(
  () => docFiles.value.find((file) => sameDocPath(file.path)) || null
)
const welcomeBytes = computed(() => new TextEncoder().encode(welcomeDraft.value || '').length)
const welcomeSizeText = computed(() => `${formatSize(welcomeBytes.value)} / 2 MB`)

watch(
  () => device.value && device.value.mode,
  (mode) => {
    if (mode) pendingMode.value = ''
  }
)

watch(
  () => device.value && device.value.online,
  (online) => {
    if (online && canManage.value) loadDocFiles()
    else if (!online) {
      docOpen.value = false
      docActive.value = -1
    }
  }
)

watch(shownMode, (mode) => {
  if (mode === 'ppt' && canManage.value && device.value && device.value.online) loadDocFiles()
})

watch(welcomeDraft, (value) => {
  if (previewTimer) clearTimeout(previewTimer)
  previewTimer = setTimeout(() => {
    previewHtml.value = value.trim() ? value : blankPreview
  }, 260)
}, { immediate: true })

watch(
  () => `${(device.value && device.value.screenshot_at) || 0}-${shotBump.value}`,
  () => {
    shotFailed.value = false
  }
)

function clearScreenshotTimer() {
  if (screenshotTimer) {
    clearTimeout(screenshotTimer)
    screenshotTimer = null
  }
}

function scheduleDeviceRefresh(delay = 800) {
  clearScreenshotTimer()
  screenshotTimer = setTimeout(() => {
    fetchDevice(true)
  }, delay)
}

async function fetchDevice(silent = false) {
  if (polling) return
  polling = true
  try {
    const data = await api.get(`/api/devices/${encodeURIComponent(deviceId.value)}`)
    const firstLoad = !device.value
    device.value = data
    if (firstLoad) {
      pptContentId.value = data.ppt_content_id || ''
      webUrl.value = data.web_url || ''
    }
    if (!defaultPptDirty.value) {
      defaultPptDraft.value = data.default_ppt_path || ''
    }
    if (!welcomeDirty.value) {
      welcomeDraft.value = data.welcome_html || ''
    }
    fatalError.value = ''
    refreshError.value = ''
  } catch (err) {
    if (err && err.status === 404) {
      fatalError.value = errorText(err)
    } else {
      refreshError.value = errorText(err)
    }
  } finally {
    polling = false
    if (!silent) deviceLoading.value = false
  }
}

async function fetchContents() {
  if (!canManage.value) return
  try {
    const data = await api.get('/api/contents')
    contents.value = Array.isArray(data && data.contents) ? data.contents : []
    contentsError.value = ''
  } catch (err) {
    contentsError.value = errorText(err)
  }
}

watch([defaultPptDraft, docFiles, docOpen], () => {
  if (docOpen.value) return
  const name = selectedDocFile.value ? selectedDocFile.value.name : ''
  if (docSearch.value !== name) docSearch.value = name
})

onMounted(() => {
  fetchDevice()
  fetchContents()
  pollTimer = setInterval(() => fetchDevice(true), 3000)
  document.addEventListener('mousedown', onDocumentMousedown)
})

onBeforeUnmount(() => {
  document.removeEventListener('mousedown', onDocumentMousedown)
  if (pollTimer) {
    clearInterval(pollTimer)
    pollTimer = null
  }
  clearScreenshotTimer()
  if (previewTimer) {
    clearTimeout(previewTimer)
    previewTimer = null
  }
})

onBeforeRouteLeave(() => {
  if (welcomeDirty.value) {
    return window.confirm('欢迎页有未保存的修改，确定离开吗？')
  }
  return true
})

function setActionError(error) {
  actionError.value = error
}

async function applyMode(mode) {
  if (!canManage.value || isBusy.value || !device.value) return
  actionError.value = ''

  const url = webUrl.value.trim()
  if (mode === 'web' && !url) {
    pendingMode.value = 'web'
    actionError.value = ''
    return
  }

  pendingMode.value = ''
  busy.value = `mode:${mode}`
  try {
    await api.put(`/api/devices/${encodeURIComponent(deviceId.value)}/mode`, {
      mode,
      ppt_content_id: pptContentId.value || '',
      web_url: url
    })
    toast(`已切换为${modeLabel(mode)}模式`)
    await fetchDevice(true)
  } catch (err) {
    const message = errorText(err)
    setActionError(message)
    toast(message, 'error')
  } finally {
    busy.value = ''
  }
}

async function saveWelcome() {
  if (!canManage.value || isBusy.value || !device.value) return
  actionError.value = ''

  const html = welcomeDraft.value
  const bytes = new TextEncoder().encode(html).length
  if (bytes > 2 * 1024 * 1024) {
    setActionError('欢迎页 HTML 不能超过 2 MB，请精简内容后再保存')
    return
  }

  busy.value = 'welcome'
  try {
    await api.put(`/api/devices/${encodeURIComponent(deviceId.value)}/welcome`, { html })
    if (welcomeDraft.value === html) welcomeDirty.value = false
    toast('欢迎页已保存')
    await fetchDevice(true)
  } catch (err) {
    const message = errorText(err)
    setActionError(message)
    toast(message, 'error')
  } finally {
    busy.value = ''
  }
}

function resetWelcome() {
  if (!device.value || isBusy.value) return
  welcomeDraft.value = device.value.welcome_html || ''
  welcomeDirty.value = false
}

function loadSample() {
  if (isBusy.value) return
  if (welcomeDraft.value.trim() && !window.confirm('载入示例会覆盖当前编辑内容，确定继续吗？')) {
    return
  }
  welcomeDraft.value = sampleHtml
  welcomeDirty.value = true
}

async function runCommand(action, successMessage, confirmMessage) {
  if (!canManage.value) return
  if (!device.value) return
  if (!device.value.online) {
    setActionError('设备离线，无法下发命令。如设备已关机，可先尝试 WOL 唤醒。')
    return
  }
  if (isBusy.value) return
  if (confirmMessage && !window.confirm(confirmMessage)) return

  actionError.value = ''
  busy.value = `cmd:${action}`
  try {
    await api.post(`/api/devices/${encodeURIComponent(deviceId.value)}/command`, { action })
    toast(successMessage)
    if (action === 'screenshot') {
      clearScreenshotTimer()
      screenshotTimer = setTimeout(async () => {
        shotBump.value += 1
        await fetchDevice(true)
      }, 1800)
    } else {
      scheduleDeviceRefresh(800)
    }
  } catch (err) {
    const message = errorText(err)
    setActionError(message)
    toast(message, 'error')
    await fetchDevice(true)
  } finally {
    busy.value = ''
  }
}

async function loadDocFiles(force = false) {
  if (!canManage.value || !device.value || docLoading.value) return
  if (!device.value.online) {
    docError.value = '设备离线，无法读取客户端文档目录'
    return
  }
  if (docLoaded.value && !force) return
  docLoading.value = true
  docError.value = ''
  try {
    const data = await api.get(`/api/devices/${encodeURIComponent(deviceId.value)}/documents`)
    docDir.value = (data && data.dir) || ''
    docFiles.value = Array.isArray(data && data.files) ? data.files : []
    docLoaded.value = true
  } catch (err) {
    docError.value = errorText(err)
    docOpen.value = false
    docActive.value = -1
  } finally {
    docLoading.value = false
  }
}

function pickDocFile(file) {
  defaultPptDraft.value = file.path
  defaultPptDirty.value = true
  docSearch.value = file.name
  docOpen.value = false
  docActive.value = -1
}

function sameDocPath(path) {
  return defaultPptDraft.value.trim().toLowerCase() === String(path || '').toLowerCase()
}

function openDocCombo() {
  if (docOpen.value || !docLoaded.value) return
  if (docSearch.value === (selectedDocFile.value && selectedDocFile.value.name)) {
    docSearch.value = ''
  }
  docActive.value = -1
  docOpen.value = true
}

function closeDocCombo() {
  if (!docOpen.value) return
  docOpen.value = false
  docActive.value = -1
  docSearch.value = selectedDocFile.value ? selectedDocFile.value.name : ''
}

function toggleDocCombo() {
  if (docOpen.value) closeDocCombo()
  else {
    openDocCombo()
    const input = docPickerEl.value && docPickerEl.value.querySelector('input')
    if (input) input.focus()
  }
}

function onDocSearchInput() {
  docActive.value = -1
  docOpen.value = true
}

function scrollDocOptionIntoView(index) {
  nextTick(() => {
    const el = docPickerEl.value && docPickerEl.value.querySelector(`#doc-option-${index}`)
    if (el) el.scrollIntoView({ block: 'nearest' })
  })
}

function onDocKeydown(event) {
  const files = filteredDocFiles.value
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault()
    if (!docOpen.value) openDocCombo()
    if (!files.length) return
    const delta = event.key === 'ArrowDown' ? 1 : -1
    let next = docActive.value + delta
    if (next < 0) next = files.length - 1
    if (next >= files.length) next = 0
    docActive.value = next
    scrollDocOptionIntoView(next)
  } else if (event.key === 'Enter') {
    if (docOpen.value && files.length) {
      event.preventDefault()
      const file = files[docActive.value >= 0 ? docActive.value : 0]
      if (file) pickDocFile(file)
    }
  } else if (event.key === 'Escape') {
    if (docOpen.value) {
      event.preventDefault()
      closeDocCombo()
    }
  }
}

function onDocumentMousedown(event) {
  if (!docOpen.value) return
  if (docPickerEl.value && !docPickerEl.value.contains(event.target)) closeDocCombo()
}

async function saveDefaultPpt() {
  if (!canManage.value || !device.value || isBusy.value) return
  if (!device.value.online) {
    setActionError('设备离线，无法下发命令。如设备已关机，可先尝试 WOL 唤醒。')
    return
  }
  const path = defaultPptDraft.value.trim()
  if (!path) {
    setActionError('请输入客户端本机上的 PPT 文件路径')
    return
  }
  actionError.value = ''
  busy.value = 'default_ppt'
  try {
    const data = await api.put(`/api/devices/${encodeURIComponent(deviceId.value)}/default-ppt`, { path })
    if (data) device.value = { ...device.value, ...data }
    defaultPptDraft.value = (data && data.default_ppt_path) || path
    defaultPptDirty.value = false
    toast('默认 PPT 已设置并开始播放')
    scheduleDeviceRefresh(800)
  } catch (err) {
    const message = errorText(err)
    setActionError(message)
    toast(message, 'error')
    await fetchDevice(true)
  } finally {
    busy.value = ''
  }
}

async function wake() {
  if (!canManage.value || !device.value || isBusy.value) return
  if (!device.value.mac) {
    setActionError('设备未登记 MAC 地址，无法发送唤醒包')
    return
  }
  actionError.value = ''
  busy.value = 'wake'
  try {
    const result = await api.post(`/api/devices/${encodeURIComponent(deviceId.value)}/wake`)
    toast(`已向 ${(result && result.mac) || device.value.mac} 发送唤醒包`)
  } catch (err) {
    const message = errorText(err)
    setActionError(message)
    toast(message, 'error')
  } finally {
    busy.value = ''
  }
}

function openEdit() {
  if (!canManage.value || !device.value) return
  editForm.value = {
    name: device.value.name || '',
    location: device.value.location || '',
    mac: device.value.mac || ''
  }
  editError.value = ''
  showEdit.value = true
}

function closeEdit() {
  if (!editSaving.value) showEdit.value = false
}

async function saveEdit() {
  if (editSaving.value || !canManage.value) return
  const name = editForm.value.name.trim()
  if (!name) {
    editError.value = '设备名称不能为空'
    return
  }
  editSaving.value = true
  editError.value = ''
  try {
    const data = await api.patch(`/api/devices/${encodeURIComponent(deviceId.value)}`, {
      name,
      location: editForm.value.location.trim(),
      mac: editForm.value.mac.trim()
    })
    device.value = { ...device.value, ...data }
    showEdit.value = false
    toast('设备信息已保存')
  } catch (err) {
    editError.value = errorText(err)
  } finally {
    editSaving.value = false
  }
}

async function removeDevice() {
  if (deleteBusy.value || !device.value || !canManage.value) return
  if (!window.confirm(`确认删除设备“${device.value.name || '未命名设备'}”？删除后需要重新注册才能接入。`)) {
    return
  }
  deleteBusy.value = true
  try {
    await api.delete(`/api/devices/${encodeURIComponent(deviceId.value)}`)
    toast('设备已删除')
    router.push('/')
  } catch (err) {
    toast(errorText(err), 'error')
    deleteBusy.value = false
  }
}

function retryLoad() {
  deviceLoading.value = !device.value
  fetchDevice()
  fetchContents()
}

function actionBusy(action) {
  return busy.value === `cmd:${action}`
}

function modeBusy(mode) {
  return busy.value === `mode:${mode}`
}
</script>

<template>
  <div v-if="deviceLoading" class="page">
    <div class="loading-center">
      <span class="spinner"></span>
      <span>正在读取设备信息…</span>
    </div>
  </div>

  <div v-else-if="!device" class="page">
    <RouterLink to="/" class="back-link">
      <Icon name="arrow-left" :size="17" />
      返回设备列表
    </RouterLink>
    <div class="empty-state">
      <span class="empty-icon error-icon"><Icon name="alert" :size="26" /></span>
      <h3>无法读取设备</h3>
      <p>{{ fatalError || refreshError || '设备不存在或已被删除' }}</p>
      <button class="btn btn-primary" type="button" @click="retryLoad">
        <Icon name="refresh" :size="16" />
        重试
      </button>
    </div>
  </div>

  <div v-else class="page detail-page">
    <RouterLink to="/" class="back-link">
      <Icon name="arrow-left" :size="17" />
      返回设备列表
    </RouterLink>

    <div class="detail-heading">
      <div class="heading-main">
        <div class="title-row">
          <h1 :title="device.name">{{ device.name || '未命名设备' }}</h1>
          <span class="status-pill" :class="device.online ? 'online' : 'offline'">
            <span class="status-dot"></span>
            {{ device.online ? '在线' : '离线' }}
          </span>
        </div>
        <p class="subtitle">
          <span>{{ device.location || '未设置位置' }}</span>
          <template v-if="device.last_ip"><span class="sep">·</span>{{ device.last_ip }}</template>
          <template v-if="device.hostname"><span class="sep">·</span>{{ device.hostname }}</template>
          <span class="sep">·</span>
          <span>最后在线 {{ formatLastSeen(device) }}</span>
        </p>
      </div>
      <div class="heading-actions">
        <button v-if="canManage" class="btn btn-secondary" type="button" @click="openEdit">
          <Icon name="pencil" :size="16" />
          编辑
        </button>
        <button v-if="canManage" class="btn btn-danger-outline" type="button" :disabled="deleteBusy" @click="removeDevice">
          <Icon name="trash" :size="16" />
          {{ deleteBusy ? '删除中…' : '删除' }}
        </button>
        <button class="btn btn-secondary" type="button" @click="fetchDevice()">
          <Icon name="refresh" :size="16" />
          刷新状态
        </button>
      </div>
    </div>

    <div v-if="!canManage" class="alert alert-info detail-alert">
      <Icon name="info" :size="17" />
      <span>游客模式：仅可查看设备信息与截图，不能修改、控制或下载。</span>
    </div>

    <div v-if="canManage && !device.online" class="alert alert-warn detail-alert">
      <Icon name="alert" :size="17" />
      <span class="offline-alert-text">
        设备当前离线，翻页、重启、关机与截图命令不可用。
        <template v-if="device.mac">如设备已关机，可点击右侧按钮发送 WOL 唤醒包。</template>
        <template v-else>请先点击“编辑”补充 MAC 地址后才能 WOL 唤醒。</template>
      </span>
      <button
        v-if="device.mac"
        class="btn btn-secondary btn-sm wake-alert-btn"
        type="button"
        :disabled="isBusy"
        @click="wake"
      >
        <span v-if="busy === 'wake'" class="spinner"></span>
        <Icon v-else name="zap" :size="15" />
        WOL 唤醒
      </button>
    </div>

    <div v-if="refreshError" class="alert alert-error detail-alert">
      <Icon name="alert" :size="17" />
      <span>状态刷新失败：{{ refreshError }}</span>
      <button class="inline-link" type="button" @click="fetchDevice()">重试</button>
    </div>

    <div v-if="actionError" class="alert alert-error detail-alert">
      <Icon name="alert" :size="17" />
      <span>{{ actionError }}</span>
      <button class="inline-link" type="button" @click="actionError = ''">关闭</button>
    </div>

    <div class="detail-grid">
      <div class="detail-col">
        <section class="card">
          <div class="card-header">
            <h2>屏幕截图</h2>
            <div class="header-actions">
              <span class="shot-time">{{ device.screenshot_at ? formatDateTime(device.screenshot_at) : '暂无截图' }}</span>
              <button
                v-if="canManage"
                class="btn btn-secondary btn-sm"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法获取截图' : '向设备发送截图指令'"
                @click="runCommand('screenshot', '截图指令已发送，稍后自动刷新')"
              >
                <span v-if="actionBusy('screenshot')" class="spinner"></span>
                <Icon v-else name="camera" :size="15" />
                刷新截图
              </button>
            </div>
          </div>
          <div class="shot-body">
            <div class="shot-frame">
              <img
                v-if="showScreenshot"
                :src="screenshotSrc"
                :alt="`${device.name} 的屏幕截图`"
                @error="shotFailed = true"
              />
              <div v-else class="shot-empty">
                <Icon name="monitor" :size="34" />
                <strong>{{ device.has_screenshot ? '截图加载失败' : '暂无截图' }}</strong>
                <span v-if="device.online">点击“刷新截图”获取设备当前画面</span>
                <span v-else>设备离线，无法获取截图</span>
              </div>
            </div>
          </div>
        </section>

        <section v-if="canManage" class="card">
          <div class="card-header">
            <h2>设备控制</h2>
            <span v-if="!device.online" class="badge badge-gray">离线</span>
          </div>
          <div class="card-body">
            <h3 class="control-title">播放翻页</h3>
            <div class="page-controls">
              <button
                class="btn btn-secondary control-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法下发命令' : '发送上一页按键'"
                @click="runCommand('prev', '已发送上一页指令')"
              >
                <span v-if="actionBusy('prev')" class="spinner"></span>
                <Icon v-else name="chevron-left" :size="20" />
                <span>上一页</span>
              </button>
              <button
                class="btn btn-secondary control-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法下发命令' : '发送下一页按键'"
                @click="runCommand('next', '已发送下一页指令')"
              >
                <span>下一页</span>
                <span v-if="actionBusy('next')" class="spinner"></span>
                <Icon v-else name="chevron-right" :size="20" />
              </button>
            </div>
            <p class="section-note">翻页通过模拟 PageUp / PageDown 按键发送，播放器窗口失去焦点时可能无效。</p>

            <div class="divider"></div>

            <h3 class="control-title">电源与维护</h3>
            <div class="action-grid">
              <button
                class="btn btn-soft action-btn"
                type="button"
                :disabled="isBusy || !device.mac"
                :title="!device.mac ? '设备未登记 MAC 地址' : '通过网络唤醒设备'"
                @click="wake"
              >
                <span v-if="busy === 'wake'" class="spinner"></span>
                <Icon v-else name="zap" :size="17" />
                WOL 唤醒
              </button>
              <button
                class="btn btn-secondary action-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法获取截图' : '重新获取截图'"
                @click="runCommand('screenshot', '截图指令已发送，稍后自动刷新')"
              >
                <span v-if="actionBusy('screenshot')" class="spinner"></span>
                <Icon v-else name="camera" :size="17" />
                刷新截图
              </button>
              <button
                class="btn btn-secondary action-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法下发命令' : '重启客户端程序'"
                @click="runCommand('restart_client', '重启客户端指令已发送')"
              >
                <span v-if="actionBusy('restart_client')" class="spinner"></span>
                <Icon v-else name="restart" :size="17" />
                重启客户端
              </button>
              <button
                class="btn btn-danger-outline action-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法下发命令' : '远程重启电脑'"
                @click="
                  runCommand(
                    'reboot',
                    '重启电脑指令已发送（模拟）',
                    '当前为模拟模式，仅发送重启指令，不会真正重启电脑。继续？'
                  )
                "
              >
                <span v-if="actionBusy('reboot')" class="spinner"></span>
                <Icon v-else name="refresh" :size="17" />
                重启电脑
              </button>
              <button
                class="btn btn-danger action-btn"
                type="button"
                :disabled="commandsDisabled"
                :title="!device.online ? '设备离线，无法下发命令' : '远程关闭电脑'"
                @click="
                  runCommand(
                    'shutdown',
                    '关机指令已发送（模拟）',
                    '当前为模拟模式，仅发送关机指令，不会真正关机。继续？'
                  )
                "
              >
                <span v-if="actionBusy('shutdown')" class="spinner light"></span>
                <Icon v-else name="power" :size="17" />
                关机
              </button>
            </div>
            <p v-if="!device.online" class="section-note">设备离线时命令按钮不可用；WOL 唤醒不依赖设备在线状态。</p>
            <p v-else class="section-note">重启电脑与关机当前为模拟操作，不会实际执行；重启客户端会真实重启客户端程序。</p>
          </div>
        </section>

        <section class="card">
          <div class="card-header">
            <h2>设备信息</h2>
            <span class="badge" :class="device.online ? 'badge-green' : 'badge-gray'">
              {{ device.online ? '在线' : '离线' }}
            </span>
          </div>
          <div class="card-body">
            <dl class="info-list">
              <div class="info-row">
                <dt>设备码</dt>
                <dd><code>{{ device.code || '—' }}</code></dd>
              </div>
              <div class="info-row">
                <dt>位置</dt>
                <dd>{{ device.location || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>MAC 地址</dt>
                <dd class="mono">{{ device.mac || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>当前 IP</dt>
                <dd class="mono">{{ device.last_ip || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>主机名</dt>
                <dd>{{ device.hostname || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>默认 PPT</dt>
                <dd class="mono path-text">{{ device.default_ppt_path || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>客户端版本</dt>
                <dd>{{ device.client_version || '—' }}</dd>
              </div>
              <div class="info-row">
                <dt>最后在线</dt>
                <dd>
                  {{ formatLastSeen(device) }}
                  <span v-if="device.last_seen" class="muted">（{{ relativeTime(device.last_seen) }}）</span>
                </dd>
              </div>
              <div class="info-row">
                <dt>最后截图</dt>
                <dd>{{ device.screenshot_at ? formatDateTime(device.screenshot_at) : '—' }}</dd>
              </div>
            </dl>
          </div>
        </section>
      </div>

      <div class="detail-col">
        <section v-if="canManage" class="card">
          <div class="card-header">
            <h2>播放模式</h2>
            <span class="badge badge-blue">当前：{{ modeLabel(device.mode) }}</span>
          </div>
          <div class="card-body">
            <div class="mode-switch" role="group" aria-label="播放模式">
              <button
                class="mode-btn"
                :class="{ active: device.mode === 'ppt' }"
                type="button"
                :disabled="isBusy"
                :aria-pressed="device.mode === 'ppt'"
                @click="applyMode('ppt')"
              >
                <span class="mode-icon"><span v-if="modeBusy('ppt')" class="spinner"></span><Icon v-else name="play" :size="18" /></span>
                <strong>PPT</strong>
                <small>播放 PPT 内容</small>
              </button>
              <button
                class="mode-btn"
                :class="{ active: device.mode === 'welcome' }"
                type="button"
                :disabled="isBusy"
                :aria-pressed="device.mode === 'welcome'"
                @click="applyMode('welcome')"
              >
                <span class="mode-icon"><span v-if="modeBusy('welcome')" class="spinner"></span><Icon v-else name="layout" :size="18" /></span>
                <strong>欢迎页</strong>
                <small>全屏显示 HTML</small>
              </button>
              <button
                class="mode-btn"
                :class="{ active: device.mode === 'web' }"
                type="button"
                :disabled="isBusy"
                :aria-pressed="device.mode === 'web'"
                @click="applyMode('web')"
              >
                <span class="mode-icon"><span v-if="modeBusy('web')" class="spinner"></span><Icon v-else name="globe" :size="18" /></span>
                <strong>网页</strong>
                <small>打开指定网址</small>
              </button>
            </div>
            <p class="section-note">点击模式卡片切换模式，下方只显示当前模式的配置；设备离线时仍可保存配置，上线后自动同步。</p>
          </div>
        </section>

        <section v-if="canManage && shownMode === 'ppt'" class="card">
          <div class="card-header">
            <h2>PPT 内容</h2>
            <RouterLink to="/contents" class="inline-link">管理内容库</RouterLink>
          </div>
          <div class="card-body">
            <div class="field">
              <label for="ppt-select">选择要播放的 PPT</label>
              <select id="ppt-select" v-model="pptContentId" class="select" :disabled="isBusy">
                <option value="">默认 PPT（由客户端本地配置）</option>
                <option
                  v-if="pptContentId && !contents.some((item) => item.id === pptContentId)"
                  :value="pptContentId"
                >
                  已失效的内容（{{ pptContentId.slice(0, 8) }}…）
                </option>
                <option v-for="item in contents" :key="item.id" :value="item.id">
                  {{ item.name }}（{{ formatSize(item.size) }}）
                </option>
              </select>
            </div>
            <p v-if="contentsError" class="field-error content-error">内容库读取失败：{{ contentsError }}</p>
            <p v-else-if="!contents.length" class="section-note">内容库暂无 PPT，请先到内容库上传。</p>
            <button
              class="btn btn-primary btn-block apply-btn"
              type="button"
              :disabled="isBusy"
              @click="applyMode('ppt')"
            >
              <span v-if="modeBusy('ppt')" class="spinner light"></span>
              <Icon v-else name="play" :size="16" />
              应用 PPT 并切换到播放模式
            </button>
            <p class="section-note">选择“默认 PPT”时，由客户端播放本地配置的默认文件。</p>

            <div class="divider"></div>

            <h3 class="control-title">客户端默认 PPT</h3>
            <div class="doc-picker">
              <div class="doc-picker-head">
                <label class="field-label" for="doc-picker-input">从 文档\ppt-rc 快速选择</label>
                <button
                  class="btn btn-ghost btn-sm"
                  type="button"
                  :disabled="docLoading || !device.online"
                  @click="loadDocFiles(true)"
                >
                  <span v-if="docLoading" class="spinner"></span>
                  <Icon v-else name="refresh" :size="14" />
                  刷新列表
                </button>
              </div>
              <div v-if="!device.online" class="hint">设备离线，上线后可读取客户端 文档\ppt-rc 中的 PPT 文件。</div>
              <div v-else-if="docError" class="doc-error">
                <span>{{ docError }}</span>
                <button class="inline-link" type="button" @click="loadDocFiles(true)">重试</button>
              </div>
              <div v-else-if="docLoading && !docLoaded" class="hint">正在读取客户端文档目录…</div>
              <div v-else-if="docLoaded && !docFiles.length" class="hint">客户端 文档\ppt-rc 中暂无 ppt / pptx 文件。</div>
              <div v-else-if="docLoaded" ref="docPickerEl" class="doc-combo">
                <div class="doc-combo-control">
                  <Icon name="search" :size="15" class="doc-combo-icon" />
                  <input
                    id="doc-picker-input"
                    v-model="docSearch"
                    class="doc-combo-input"
                    type="text"
                    role="combobox"
                    autocomplete="off"
                    aria-autocomplete="list"
                    aria-controls="doc-combo-list"
                    :aria-expanded="docOpen"
                    :aria-activedescendant="docActive >= 0 ? `doc-option-${docActive}` : undefined"
                    placeholder="搜索或选择 ppt / pptx 文件…"
                    :disabled="!device.online"
                    @focus="openDocCombo"
                    @click="openDocCombo"
                    @input="onDocSearchInput"
                    @keydown="onDocKeydown"
                  />
                  <button
                    class="doc-combo-toggle"
                    type="button"
                    tabindex="-1"
                    aria-label="展开或收起文件列表"
                    @mousedown.prevent="toggleDocCombo"
                  >
                    <Icon name="chevron-down" :size="14" />
                  </button>
                </div>
                <div v-if="docOpen" id="doc-combo-list" class="doc-combo-menu" role="listbox">
                  <button
                    v-for="(file, index) in filteredDocFiles"
                    :id="`doc-option-${index}`"
                    :key="file.path"
                    class="doc-file-item"
                    :class="{ active: sameDocPath(file.path), highlighted: index === docActive }"
                    type="button"
                    role="option"
                    :aria-selected="sameDocPath(file.path)"
                    :title="file.path"
                    @mousedown.prevent="pickDocFile(file)"
                    @mouseenter="docActive = index"
                  >
                    <Icon name="file" :size="14" />
                    <span class="truncate">{{ file.name }}</span>
                    <Icon v-if="sameDocPath(file.path)" name="check" :size="13" class="doc-file-check" />
                  </button>
                  <div v-if="!filteredDocFiles.length" class="doc-no-match">没有匹配的文件</div>
                </div>
              </div>
              <RouterLink
                :to="{ name: 'documents', query: { device: device.id } }"
                class="inline-link doc-manage-link"
              >
                管理远程文档（重命名 / 删除 / 上传内容库）
              </RouterLink>
            </div>
            <div class="field">
              <label for="default-ppt-path">或使用指定路径</label>
              <input
                id="default-ppt-path"
                v-model="defaultPptDraft"
                class="input mono"
                type="text"
                placeholder="例如：C:\ppts\welcome.pptx"
                :disabled="isBusy"
                @input="defaultPptDirty = true"
                @keyup.enter="saveDefaultPpt"
              />
              <span v-if="defaultPptDirty" class="hint">
                客户端当前已保存：{{ device.default_ppt_path || '未设置' }}
              </span>
            </div>
            <button
              class="btn btn-secondary btn-block apply-btn"
              type="button"
              :disabled="commandsDisabled"
              :title="!device.online ? '设备离线，无法下发命令' : '在客户端保存该路径并立即播放'"
              @click="saveDefaultPpt"
            >
              <span v-if="busy === 'default_ppt'" class="spinner"></span>
              <Icon v-else name="play" :size="16" />
              设置默认 PPT 并播放
            </button>
            <p class="section-note">远程保存到客户端配置后，立即切换到 PPT 模式播放该文件（会清除当前选择的内容库 PPT）。</p>
          </div>
        </section>

        <section v-if="canManage && shownMode === 'web'" class="card">
          <div class="card-header">
            <h2>网页模式</h2>
            <span v-if="device.mode === 'web'" class="badge badge-blue">当前使用</span>
            <span v-else class="badge badge-gray">待应用</span>
          </div>
          <div class="card-body">
            <div class="field">
              <label for="web-url">网页地址</label>
              <input
                id="web-url"
                v-model="webUrl"
                class="input"
                type="url"
                inputmode="url"
                placeholder="例如：http://192.168.1.50/page"
                :disabled="isBusy"
                @keyup.enter="applyMode('web')"
              />
            </div>
            <button class="btn btn-secondary btn-block apply-btn" type="button" :disabled="isBusy" @click="applyMode('web')">
              <span v-if="modeBusy('web')" class="spinner"></span>
              <Icon v-else name="globe" :size="16" />
              应用网页并切换到网页模式
            </button>
            <p class="section-note">网页模式会全屏打开该地址，不限制键鼠操作，允许现场人员交互。</p>
          </div>
        </section>

        <section v-if="canManage && shownMode === 'welcome'" class="card">
          <div class="card-header">
            <h2>欢迎页</h2>
            <div class="header-actions">
              <button
                v-if="welcomeDirty"
                class="btn btn-ghost btn-sm"
                type="button"
                :disabled="isBusy"
                @click="resetWelcome"
              >
                恢复
              </button>
              <button class="btn btn-primary btn-sm" type="button" :disabled="isBusy" @click="saveWelcome">
                <span v-if="busy === 'welcome'" class="spinner light"></span>
                <Icon v-else name="check" :size="15" />
                保存欢迎页
              </button>
            </div>
          </div>
          <div class="card-body">
            <div class="welcome-toolbar">
              <span class="field-label">
                HTML 源码
                <span v-if="welcomeDirty" class="dirty-dot" title="有未保存的修改"></span>
              </span>
              <div class="welcome-tools">
                <span class="hint">{{ welcomeSizeText }}</span>
                <button
                  v-if="!welcomeDraft"
                  class="btn btn-ghost btn-sm"
                  type="button"
                  :disabled="isBusy"
                  @click="loadSample"
                >
                  载入示例
                </button>
              </div>
            </div>
            <textarea
              v-model="welcomeDraft"
              class="textarea code-area"
              spellcheck="false"
              :disabled="busy === 'welcome'"
              placeholder="在此输入完整 HTML，例如：<!doctype html><html>...</html>"
              @input="welcomeDirty = true"
            ></textarea>

            <div class="preview-block">
              <div class="preview-head">
                <span class="field-label">实时预览</span>
                <span class="badge badge-gray">16:9</span>
              </div>
              <iframe
                class="preview-frame"
                :srcdoc="previewHtml"
                sandbox="allow-scripts"
                title="欢迎页实时预览"
              ></iframe>
            </div>

            <p class="section-note">
              支持完整 HTML / CSS / JavaScript；保存后推送到设备，仅在“欢迎页”模式下全屏显示。
            </p>
          </div>
        </section>
      </div>
    </div>
  </div>

  <Modal :open="showEdit" title="编辑设备" :dismissible="!editSaving" @close="closeEdit">
    <form id="edit-device-form" class="form-stack" @submit.prevent="saveEdit">
      <div class="field">
        <label for="edit-device-name">设备名称</label>
        <input
          id="edit-device-name"
          v-model="editForm.name"
          class="input"
          type="text"
          maxlength="60"
          :disabled="editSaving"
        />
      </div>
      <div class="field">
        <label for="edit-device-location">位置</label>
        <input
          id="edit-device-location"
          v-model="editForm.location"
          class="input"
          type="text"
          maxlength="80"
          placeholder="例如：1F 大厅"
          :disabled="editSaving"
        />
      </div>
      <div class="field">
        <label for="edit-device-mac">MAC 地址</label>
        <input
          id="edit-device-mac"
          v-model="editForm.mac"
          class="input mono"
          type="text"
          maxlength="17"
          placeholder="AA:BB:CC:DD:EE:FF"
          :disabled="editSaving"
        />
        <span class="hint">用于网络唤醒（WOL），可留空。</span>
      </div>
      <div v-if="editError" class="alert alert-error" role="alert">
        <Icon name="alert" :size="17" />
        <span>{{ editError }}</span>
      </div>
    </form>
    <template #footer>
      <button class="btn btn-secondary" type="button" :disabled="editSaving" @click="closeEdit">取消</button>
      <button class="btn btn-primary" type="submit" form="edit-device-form" :disabled="editSaving">
        <span v-if="editSaving" class="spinner light"></span>
        {{ editSaving ? '保存中…' : '保存' }}
      </button>
    </template>
  </Modal>
</template>

<style scoped>
.back-link {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin-bottom: 14px;
  color: var(--muted);
  font-size: 13px;
  font-weight: 600;
  text-decoration: none;
}

.back-link:hover {
  color: var(--primary);
}

.detail-heading {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 16px;
  margin-bottom: 18px;
  flex-wrap: wrap;
}

.heading-main {
  min-width: 0;
}

.title-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.title-row h1 {
  font-size: clamp(22px, 2.4vw, 28px);
  font-weight: 700;
  letter-spacing: -0.02em;
  line-height: 1.25;
  word-break: break-word;
}

.detail-heading .subtitle {
  margin-top: 5px;
  color: var(--muted);
  font-size: 13px;
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.sep {
  color: var(--muted-2);
}

.heading-actions {
  flex: none;
}

.detail-alert {
  margin-bottom: 14px;
}

.wake-alert-btn {
  flex: none;
  margin-left: auto;
}

.inline-link {
  border: 0;
  background: transparent;
  padding: 0;
  color: var(--primary);
  font-size: 12.5px;
  font-weight: 600;
  text-decoration: none;
  cursor: pointer;
  margin-left: auto;
  white-space: nowrap;
}

.detail-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.08fr) minmax(0, 0.92fr);
  gap: 16px;
  align-items: start;
}

.detail-col {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-width: 0;
}

.shot-time {
  color: var(--muted);
  font-size: 11.5px;
}

.shot-body {
  padding: 14px;
}

.shot-frame {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  aspect-ratio: 16 / 9;
  overflow: hidden;
  border-radius: 9px;
  background:
    radial-gradient(circle at 30% 20%, rgba(59, 130, 246, 0.14), transparent 55%),
    linear-gradient(145deg, #1e293b, #0f172a);
}

.shot-frame img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: contain;
}

.shot-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 7px;
  padding: 20px;
  color: #94a3b8;
  text-align: center;
  font-size: 12px;
}

.shot-empty strong {
  color: #cbd5e1;
  font-size: 13.5px;
  font-weight: 600;
}

.control-title {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--muted);
  letter-spacing: 0.02em;
  margin-bottom: 9px;
}

.page-controls {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.control-btn {
  min-height: 52px;
  font-size: 15px;
}

.action-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 9px;
}

.action-btn {
  min-height: 44px;
  font-size: 13px;
}

.action-btn .spinner {
  width: 16px;
  height: 16px;
  border-width: 2px;
}

.mode-switch {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
}

.mode-btn {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 3px;
  min-height: 94px;
  padding: 12px 6px 10px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: #fbfdff;
  color: var(--muted);
  transition: border-color 0.15s ease, background 0.15s ease, color 0.15s ease,
    box-shadow 0.15s ease;
}

.mode-btn:hover:not(:disabled) {
  border-color: var(--primary-border);
  background: #f8fbff;
}

.mode-btn.active {
  border-color: var(--primary);
  background: var(--primary-soft);
  color: var(--primary);
  box-shadow: 0 0 0 1px var(--primary) inset;
}

.mode-btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.mode-icon {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  margin-bottom: 2px;
  border-radius: 8px;
  background: #fff;
  color: var(--primary);
  border: 1px solid var(--line);
}

.mode-btn.active .mode-icon {
  background: var(--primary);
  border-color: var(--primary);
  color: #fff;
}

.mode-icon .spinner {
  width: 15px;
  height: 15px;
  border-width: 2px;
}

.mode-btn strong {
  font-size: 13px;
  font-weight: 700;
  line-height: 1.35;
}

.mode-btn small {
  font-size: 10.5px;
  line-height: 1.3;
  color: var(--muted);
  text-align: center;
}

.mode-btn.active small {
  color: #3b6fd4;
}

.apply-btn {
  margin-top: 12px;
  min-height: 42px;
}

.content-error {
  margin-top: 6px;
}

.path-text {
  word-break: break-all;
}

.doc-picker {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-bottom: 12px;
  padding: 10px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: #fbfdff;
}

.doc-picker-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.doc-error {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  color: var(--red);
  font-size: 12px;
}

.doc-combo {
  position: relative;
}

.doc-combo-control {
  display: flex;
  align-items: center;
  gap: 6px;
  padding-left: 10px;
  border: 1px solid var(--line-strong);
  border-radius: 9px;
  background: #fff;
  transition: border-color 0.15s ease, box-shadow 0.15s ease;
}

.doc-combo-control:focus-within {
  border-color: var(--primary);
  box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.13);
}

.doc-combo-icon {
  color: var(--muted);
}

.doc-combo-input {
  flex: 1;
  min-width: 0;
  padding: 9px 0;
  border: 0;
  background: transparent;
  font-size: 14px;
  color: var(--text);
  outline: none;
}

.doc-combo-input::placeholder {
  color: var(--muted-2);
}

.doc-combo-toggle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  margin-right: 3px;
  border: 0;
  border-radius: 7px;
  background: transparent;
  color: var(--muted);
  cursor: pointer;
}

.doc-combo-toggle:hover {
  background: var(--primary-soft);
  color: var(--primary);
}

.doc-combo-menu {
  position: absolute;
  top: calc(100% + 4px);
  left: 0;
  right: 0;
  z-index: 30;
  display: flex;
  flex-direction: column;
  gap: 2px;
  max-height: 220px;
  padding: 4px;
  overflow: auto;
  border: 1px solid var(--line-strong);
  border-radius: 9px;
  background: #fff;
  box-shadow: var(--shadow);
}

.doc-file-item {
  display: flex;
  align-items: center;
  gap: 6px;
  width: 100%;
  padding: 6px 8px;
  border: 1px solid transparent;
  border-radius: 7px;
  background: #fff;
  color: var(--text-2);
  font-size: 12.5px;
  text-align: left;
  cursor: pointer;
}

.doc-file-item:hover,
.doc-file-item.highlighted {
  border-color: var(--primary-border);
  background: var(--primary-soft);
}

.doc-file-check {
  margin-left: auto;
  color: var(--primary);
}

.doc-file-item.active {
  border-color: var(--primary);
  background: var(--primary-soft);
  color: var(--primary);
  font-weight: 600;
}

.doc-no-match {
  padding: 6px 4px;
  color: var(--muted);
  font-size: 12px;
}

.doc-manage-link {
  margin-left: 0;
  align-self: flex-start;
}

.welcome-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 6px;
  flex-wrap: wrap;
}

.welcome-tools {
  display: flex;
  align-items: center;
  gap: 8px;
}

.dirty-dot {
  display: inline-block;
  width: 6px;
  height: 6px;
  margin-left: 5px;
  border-radius: 50%;
  background: var(--amber);
  vertical-align: 1px;
}

.code-area {
  min-height: 220px;
  font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, 'Liberation Mono', monospace;
  font-size: 12.5px;
  line-height: 1.55;
  tab-size: 2;
}

.preview-block {
  margin-top: 12px;
}

.preview-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-bottom: 6px;
}

.preview-frame {
  display: block;
  width: 100%;
  aspect-ratio: 16 / 9;
  border: 1px solid var(--line);
  border-radius: 9px;
  background: #f8fafc;
}

.error-icon {
  background: var(--red-soft);
  color: var(--red);
}

@media (max-width: 1050px) {
  .detail-grid {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 767px) {
  .heading-actions {
    width: 100%;
  }

  .heading-actions .btn {
    width: 100%;
  }

  .action-grid {
    grid-template-columns: 1fr 1fr;
  }

  .action-btn {
    min-height: 48px;
    font-size: 12.5px;
    padding-left: 8px;
    padding-right: 8px;
  }

  .mode-btn {
    min-height: 100px;
  }

  .code-area {
    min-height: 200px;
    font-size: 13px;
  }

  .inline-link {
    margin-left: 0;
  }
}
</style>
