<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import Icon from '../components/Icon.vue'
import { api, errorText } from '../api'
import { isAdmin } from '../session'
import { toast } from '../ui'
import { deviceCurrentContent, modeShortLabel } from '../utils'

const STORAGE_KEY = 'ppt-remote-device-id'

function readStoredId() {
  try {
    return window.localStorage.getItem(STORAGE_KEY) || ''
  } catch {
    return ''
  }
}

function storeId(id) {
  try {
    if (id) window.localStorage.setItem(STORAGE_KEY, id)
    else window.localStorage.removeItem(STORAGE_KEY)
  } catch {
    // 隐私模式等场景无法写入 localStorage，忽略即可。
  }
}

const devices = ref([])
const selectedId = ref(readStoredId())
const loading = ref(true)
const error = ref('')
const busy = ref('')
const wakeBusy = ref(false)

let timer = null
let fetching = false

const canManage = computed(() => isAdmin())
const selected = computed(
  () => devices.value.find((device) => device.id === selectedId.value) || null
)
const onlineCount = computed(() => devices.value.filter((device) => device.online).length)
const canCommand = computed(
  () => canManage.value && Boolean(selected.value) && Boolean(selected.value.online) && !busy.value
)

function selectDevice(device) {
  if (!device) return
  selectedId.value = device.id
  storeId(device.id)
}

function reconcileSelection() {
  if (selected.value) return
  const stored = readStoredId()
  const match = devices.value.find((device) => device.id === stored)
  const next = match || devices.value.find((device) => device.online) || devices.value[0] || null
  selectedId.value = next ? next.id : ''
  storeId(selectedId.value)
}

async function loadDevices(silent = false) {
  if (fetching) return
  fetching = true
  try {
    const data = await api.get('/api/devices')
    devices.value = Array.isArray(data && data.devices) ? data.devices : []
    reconcileSelection()
    error.value = ''
  } catch (err) {
    error.value = errorText(err)
  } finally {
    fetching = false
    if (!silent) loading.value = false
  }
}

function vibrate() {
  if (navigator.vibrate) {
    try {
      navigator.vibrate(12)
    } catch {
      // 不支持震动的浏览器忽略。
    }
  }
}

async function sendCommand(action, message) {
  if (!canManage.value) {
    toast('游客账号只能查看，无法控制播放', 'error')
    return
  }
  const device = selected.value
  if (!device) {
    toast('请先选择要控制的显示屏', 'error')
    return
  }
  if (!device.online) {
    toast('该显示屏当前离线，无法下发控制指令', 'error')
    return
  }
  if (busy.value) return

  busy.value = action
  try {
    await api.post(`/api/devices/${encodeURIComponent(device.id)}/command`, { action })
    vibrate()
    toast(message)
    setTimeout(() => loadDevices(true), 600)
  } catch (err) {
    toast(errorText(err), 'error')
    loadDevices(true)
  } finally {
    busy.value = ''
  }
}

async function wakeSelected() {
  const device = selected.value
  if (!device || wakeBusy.value) return
  if (!device.mac) {
    toast('该显示屏未登记 MAC 地址，请先在设备详情中补充', 'error')
    return
  }
  wakeBusy.value = true
  try {
    await api.post(`/api/devices/${encodeURIComponent(device.id)}/wake`)
    toast(`已向 ${device.mac} 发送唤醒包`)
    setTimeout(() => loadDevices(true), 1500)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    wakeBusy.value = false
  }
}

onMounted(() => {
  loadDevices()
  timer = setInterval(() => loadDevices(true), 3000)
})

onBeforeUnmount(() => {
  if (timer) {
    clearInterval(timer)
    timer = null
  }
})
</script>

<template>
  <div class="remote-page">
    <div class="remote-head">
      <div>
        <h1>手机遥控</h1>
        <p class="subtitle">选择显示屏后，点击按钮即可通过网页控制 PPT 播放</p>
      </div>
      <button class="btn btn-secondary btn-sm" type="button" :disabled="loading" @click="loadDevices()">
        <Icon name="refresh" :size="16" />
        <span>刷新</span>
      </button>
    </div>

    <div v-if="error" class="alert alert-error">
      <Icon name="alert" :size="18" />
      <span>{{ error }}</span>
    </div>

    <div v-if="loading" class="loading-center">
      <span class="spinner"></span>
    </div>

    <template v-else>
      <section class="card">
        <div class="card-header">
          <h2>选择显示屏</h2>
          <span class="remote-count">在线 {{ onlineCount }} / {{ devices.length }}</span>
        </div>
        <div v-if="devices.length" class="device-strip" role="tablist" aria-label="选择显示屏">
          <button
            v-for="device in devices"
            :key="device.id"
            class="device-chip"
            :class="{ active: device.id === selectedId, offline: !device.online }"
            type="button"
            role="tab"
            :aria-selected="device.id === selectedId"
            @click="selectDevice(device)"
          >
            <span class="chip-dot" :class="{ on: device.online }" aria-hidden="true"></span>
            <span class="chip-text">
              <strong>{{ device.name }}</strong>
              <small>{{ device.location || (device.online ? '在线' : '离线') }}</small>
            </span>
          </button>
        </div>
        <div v-else class="card-body">
          <p class="section-note">还没有登记设备，请先在“设备”页面添加终端。</p>
        </div>
      </section>

      <section v-if="selected" class="card screen-card">
        <div class="screen-info">
          <div class="screen-title">
            <h2>{{ selected.name }}</h2>
            <span class="badge" :class="selected.online ? 'badge-green' : 'badge-gray'">
              {{ selected.online ? '在线' : '离线' }}
            </span>
          </div>
          <p class="screen-meta">
            <span v-if="selected.location">{{ selected.location }} · </span>
            {{ modeShortLabel(selected.mode) }} · {{ deviceCurrentContent(selected) }}
          </p>
        </div>

        <div v-if="!selected.online" class="offline-bar">
          <span>显示屏离线，无法控制播放</span>
          <button
            v-if="canManage"
            class="btn btn-soft btn-sm"
            type="button"
            :disabled="wakeBusy || !selected.mac"
            :title="selected.mac ? '发送 WOL 唤醒包' : '未登记 MAC 地址'"
            @click="wakeSelected"
          >
            <span v-if="wakeBusy" class="spinner"></span>
            <Icon v-else name="zap" :size="15" />
            <span>WOL 唤醒</span>
          </button>
        </div>

        <div class="pad">
          <button
            class="pad-btn pad-prev"
            type="button"
            :disabled="!canCommand"
            @click="sendCommand('prev', '已发送：上一页')"
          >
            <span v-if="busy === 'prev'" class="spinner"></span>
            <Icon v-else name="chevron-left" :size="36" :stroke-width="2.4" />
            <span class="pad-label">上一页</span>
          </button>
          <button
            class="pad-btn pad-next"
            type="button"
            :disabled="!canCommand"
            @click="sendCommand('next', '已发送：下一页')"
          >
            <span v-if="busy === 'next'" class="spinner light"></span>
            <Icon v-else name="chevron-right" :size="36" :stroke-width="2.4" />
            <span class="pad-label">下一页</span>
          </button>
          <button
            class="pad-btn pad-reload"
            type="button"
            :disabled="!canCommand"
            @click="sendCommand('reload', '已发送：重新开始播放')"
          >
            <span v-if="busy === 'reload'" class="spinner"></span>
            <Icon v-else name="restart" :size="24" />
            <span class="pad-label">重新开始播放</span>
          </button>
        </div>
        <p v-if="!canManage" class="section-note pad-note">游客账号只能查看，无法控制播放。</p>
        <p v-else class="section-note pad-note">
          翻页通过模拟 PageUp / PageDown 发送，播放器窗口未获得焦点时可能无效。
        </p>
      </section>

      <div v-else class="empty-state">
        <span class="empty-icon"><Icon name="remote" :size="28" /></span>
        <h3>未选择显示屏</h3>
        <p>请先添加或选择一个显示屏。</p>
      </div>
    </template>
  </div>
</template>

<style scoped>
.remote-page {
  width: 100%;
  max-width: 560px;
  margin: 0 auto;
}

.remote-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 18px;
}

.remote-head h1 {
  font-size: 24px;
  letter-spacing: 0.01em;
}

.remote-count {
  color: var(--muted);
  font-size: 13px;
}

.device-strip {
  display: flex;
  gap: 10px;
  padding: 14px 16px;
  overflow-x: auto;
  scrollbar-width: none;
  -webkit-overflow-scrolling: touch;
}

.device-strip::-webkit-scrollbar {
  display: none;
}

.device-chip {
  display: flex;
  align-items: center;
  gap: 9px;
  flex: none;
  min-width: 132px;
  max-width: 200px;
  padding: 11px 14px;
  border: 1.5px solid var(--line);
  border-radius: 14px;
  background: #fff;
  text-align: left;
  transition: border-color 0.15s ease, background 0.15s ease, box-shadow 0.15s ease;
}

.device-chip:active {
  transform: scale(0.98);
}

.device-chip.active {
  border-color: var(--primary);
  background: var(--primary-soft);
  box-shadow: 0 6px 16px -12px rgba(37, 99, 235, 0.9);
}

.device-chip.offline {
  opacity: 0.62;
}

.chip-dot {
  width: 10px;
  height: 10px;
  border-radius: 50%;
  background: #cbd5e1;
  flex: none;
}

.chip-dot.on {
  background: var(--green);
  box-shadow: 0 0 0 3px rgba(22, 163, 74, 0.16);
}

.chip-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
  line-height: 1.3;
}

.chip-text strong {
  font-size: 14px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.chip-text small {
  color: var(--muted);
  font-size: 11px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.screen-card {
  margin-top: 14px;
  overflow: hidden;
}

.screen-info {
  padding: 16px 16px 12px;
}

.screen-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.screen-title h2 {
  font-size: 18px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.screen-meta {
  margin-top: 4px;
  color: var(--muted);
  font-size: 13px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.offline-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin: 12px 16px 0;
  padding: 10px 12px;
  border: 1px solid #fde68a;
  border-radius: 10px;
  background: var(--amber-soft);
  color: #92400e;
  font-size: 13px;
}

.pad {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  padding: 16px;
}

.pad-btn {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  min-height: 116px;
  padding: 14px 10px;
  border-radius: 18px;
  font-size: 19px;
  font-weight: 700;
  letter-spacing: 0.02em;
  user-select: none;
  -webkit-tap-highlight-color: transparent;
  transition: transform 0.08s ease, opacity 0.15s ease, background 0.15s ease;
}

.pad-btn:active:not(:disabled) {
  transform: scale(0.96);
}

.pad-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.pad-prev {
  border: 1.5px solid var(--line-strong);
  background: #fff;
  color: var(--text);
}

.pad-next {
  border: 1.5px solid var(--primary);
  background: linear-gradient(145deg, #3b82f6, #2563eb);
  color: #fff;
  box-shadow: 0 14px 26px -16px rgba(37, 99, 235, 0.9);
}

.pad-reload {
  grid-column: 1 / -1;
  flex-direction: row;
  min-height: 62px;
  gap: 10px;
  border: 1.5px solid var(--primary-border);
  background: var(--primary-soft);
  color: var(--primary);
  font-size: 16px;
}

.pad-label {
  line-height: 1.2;
}

.pad-note {
  padding: 0 16px 16px;
}

@media (max-width: 360px) {
  .pad-btn {
    min-height: 100px;
    font-size: 17px;
  }
}
</style>
