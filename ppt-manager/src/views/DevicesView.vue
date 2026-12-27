<script setup>
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import DeviceCard from '../components/DeviceCard.vue'
import Icon from '../components/Icon.vue'
import Modal from '../components/Modal.vue'
import { api, errorText } from '../api'
import { isAdmin } from '../session'
import { toast } from '../ui'

const devices = ref([])
const system = ref(null)
const loading = ref(true)
const error = ref('')

const showAdd = ref(false)
const addForm = reactive({ name: '', location: '', code: '', mac: '' })
const addError = ref('')
const saving = ref(false)

const selectedIds = ref([])
const batchBusy = ref('')
const wakeBusyId = ref('')

let timer = null
let fetching = false

const totalCount = computed(() => {
  if (system.value && Number.isFinite(Number(system.value.device_count))) {
    return Number(system.value.device_count)
  }
  return devices.value.length
})

const onlineCount = computed(() => {
  if (system.value && Number.isFinite(Number(system.value.online_count))) {
    return Number(system.value.online_count)
  }
  return devices.value.filter((item) => item.online).length
})

const offlineCount = computed(() => Math.max(0, totalCount.value - onlineCount.value))
const versionText = computed(() => (system.value && system.value.version) || '—')

const query = ref('')
const statusFilter = ref('all')

const filteredDevices = computed(() => {
  const keyword = query.value.trim().toLowerCase()
  return devices.value.filter((device) => {
    if (statusFilter.value === 'online' && !device.online) return false
    if (statusFilter.value === 'offline' && device.online) return false
    if (!keyword) return true
    return [
      device.name,
      device.location,
      device.last_ip,
      device.hostname,
      device.code,
      device.mac,
      device.ppt_name,
      device.web_url
    ].some((value) => String(value || '').toLowerCase().includes(keyword))
  })
})

const statusOptions = computed(() => [
  { value: 'all', label: '全部', count: devices.value.length },
  { value: 'online', label: '在线', count: devices.value.filter((item) => item.online).length },
  { value: 'offline', label: '离线', count: devices.value.filter((item) => !item.online).length }
])

const hasFilter = computed(() => query.value.trim() !== '' || statusFilter.value !== 'all')
const summaryText = computed(() => {
  if (!hasFilter.value) return `共 ${devices.value.length} 台`
  return `显示 ${filteredDevices.value.length} / ${devices.value.length} 台`
})

const canManage = computed(() => isAdmin())
const filteredIds = computed(() => filteredDevices.value.map((device) => device.id))
const allSelected = computed(
  () =>
    filteredIds.value.length > 0 &&
    filteredIds.value.every((id) => selectedIds.value.includes(id))
)
const someSelected = computed(
  () => !allSelected.value && filteredIds.value.some((id) => selectedIds.value.includes(id))
)

const pptOnlineDevices = computed(() =>
  devices.value.filter((device) => device.online && device.mode === 'ppt')
)
const offlineDevices = computed(() => devices.value.filter((device) => !device.online))

const batchActions = [
  { action: 'wake', label: 'WOL 唤醒', icon: 'zap', kind: 'btn-soft' },
  { action: 'reload', label: '重启播放', icon: 'play', kind: 'btn-secondary' },
  { action: 'restart_client', label: '重启客户端', icon: 'restart', kind: 'btn-secondary' },
  {
    action: 'reboot',
    label: '重启电脑',
    icon: 'refresh',
    kind: 'btn-danger-outline',
    confirm: '重启电脑当前为模拟操作，确认向 %n 台设备发送指令？'
  },
  {
    action: 'shutdown',
    label: '关机',
    icon: 'power',
    kind: 'btn-danger',
    confirm: '关机当前为模拟操作，确认向 %n 台设备发送指令？'
  }
]

function clearFilters() {
  query.value = ''
  statusFilter.value = 'all'
}

function isSelected(id) {
  return selectedIds.value.includes(id)
}

function toggleDevice(id) {
  if (!canManage.value) return
  selectedIds.value = selectedIds.value.includes(id)
    ? selectedIds.value.filter((item) => item !== id)
    : [...selectedIds.value, id]
}

function toggleSelectAll(event) {
  if (!canManage.value) return
  const ids = filteredIds.value
  if (event.target.checked) {
    selectedIds.value = [...new Set([...selectedIds.value, ...ids])]
  } else {
    const hidden = new Set(ids)
    selectedIds.value = selectedIds.value.filter((id) => !hidden.has(id))
  }
}

function clearSelection() {
  selectedIds.value = []
}

async function runBatch(action) {
  if (!canManage.value || batchBusy.value) return
  const ids = [...selectedIds.value]
  if (!ids.length) return
  const meta = batchActions.find((item) => item.action === action)
  if (!meta) return
  if (meta.confirm && !window.confirm(meta.confirm.replace('%n', ids.length))) return

  batchBusy.value = action
  try {
    const result = await api.post('/api/devices/batch', { action, ids })
    const sent = Number(result && result.sent) || 0
    const failed = Number(result && result.failed) || 0
    if (sent > 0) toast(`已向 ${sent} 台设备发送「${meta.label}」指令`)
    if (failed > 0) {
      const first = (result && result.results ? result.results : []).find((item) => !item.ok)
      toast(`${failed} 台设备失败${first && first.error ? `：${first.error}` : ''}`, 'error')
    }
    if (!sent && !failed) toast('没有可操作的设备', 'error')
    clearSelection()
    setTimeout(() => loadDevices(true), 1000)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    batchBusy.value = ''
  }
}

async function runWakeAllOffline() {
  if (!canManage.value || batchBusy.value) return
  const targets = offlineDevices.value
  if (!targets.length) {
    toast('当前没有离线设备', 'error')
    return
  }
  const withMac = targets.filter((device) => device.mac)
  const skipped = targets.length - withMac.length
  if (!withMac.length) {
    toast('离线设备均未登记 MAC 地址，请先进入设备详情编辑补充', 'error')
    return
  }
  const skippedText = skipped > 0 ? `
另有 ${skipped} 台未登记 MAC 地址将被跳过。` : ''
  if (!window.confirm(`确认向 ${withMac.length} 台离线设备发送 WOL 唤醒包？${skippedText}`)) return

  batchBusy.value = 'wake_all'
  try {
    const result = await api.post('/api/devices/batch', {
      action: 'wake',
      ids: withMac.map((device) => device.id)
    })
    const sent = Number(result && result.sent) || 0
    const failed = Number(result && result.failed) || 0
    if (sent > 0) toast(`已向 ${sent} 台离线设备发送 WOL 唤醒包`)
    if (failed > 0) {
      const first = (result && result.results ? result.results : []).find((item) => !item.ok)
      toast(`${failed} 台设备发送失败${first && first.error ? `：${first.error}` : ''}`, 'error')
    }
    if (skipped > 0) toast(`${skipped} 台离线设备未登记 MAC 地址，已跳过`, 'error')
    if (!sent && !failed) toast('没有可操作的设备', 'error')
    setTimeout(() => loadDevices(true), 1500)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    batchBusy.value = ''
  }
}

async function wakeDevice(id) {
  if (!canManage.value || wakeBusyId.value) return
  const device = devices.value.find((item) => item.id === id)
  if (!device) return
  if (!device.mac) {
    toast('设备未登记 MAC 地址，请先进入设备详情编辑补充', 'error')
    return
  }
  wakeBusyId.value = id
  try {
    const result = await api.post(`/api/devices/${encodeURIComponent(id)}/wake`)
    toast(`已向 ${(result && result.mac) || device.mac} 发送唤醒包`)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    wakeBusyId.value = ''
  }
}

async function runReloadAll() {
  if (!canManage.value || batchBusy.value) return
  const targets = pptOnlineDevices.value
  if (!targets.length) {
    toast('当前没有在线的 PPT 播放设备', 'error')
    return
  }
  if (!window.confirm(`确认重启全部 ${targets.length} 台在线 PPT 设备的播放？`)) return

  batchBusy.value = 'reload_all'
  try {
    const result = await api.post('/api/devices/batch', {
      action: 'reload',
      ids: targets.map((device) => device.id)
    })
    const sent = Number(result && result.sent) || 0
    const failed = Number(result && result.failed) || 0
    if (sent > 0) toast(`已向 ${sent} 台设备发送「重启播放」指令`)
    if (failed > 0) {
      const first = (result && result.results ? result.results : []).find((item) => !item.ok)
      toast(`${failed} 台设备失败${first && first.error ? `：${first.error}` : ''}`, 'error')
    }
    if (!sent && !failed) toast('没有可操作的设备', 'error')
    setTimeout(() => loadDevices(true), 1000)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    batchBusy.value = ''
  }
}

async function loadDevices(silent = false) {
  if (fetching) return
  fetching = true
  try {
    const [deviceData, systemData] = await Promise.all([
      api.get('/api/devices'),
      api.get('/api/system')
    ])
    devices.value = Array.isArray(deviceData && deviceData.devices) ? deviceData.devices : []
    system.value = systemData || null
    if (canManage.value) {
      const alive = new Set(devices.value.map((device) => device.id))
      selectedIds.value = selectedIds.value.filter((id) => alive.has(id))
    } else {
      selectedIds.value = []
    }
    error.value = ''
  } catch (err) {
    error.value = errorText(err)
  } finally {
    fetching = false
    if (!silent) loading.value = false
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

function resetAddForm() {
  addForm.name = ''
  addForm.location = ''
  addForm.code = ''
  addForm.mac = ''
  addError.value = ''
}

function openAdd() {
  if (!canManage.value) return
  resetAddForm()
  showAdd.value = true
}

function closeAdd() {
  if (!saving.value) showAdd.value = false
}

function onCodeInput(event) {
  const raw = String(event.target.value || '')
    .toUpperCase()
    .replace(/[^0-9A-F]/g, '')
    .slice(0, 16)
  addForm.code = raw.replace(/(.{4})/g, '$1-').replace(/-$/, '')
  event.target.value = addForm.code
}

function normalizeMac() {
  addForm.mac = addForm.mac.trim().toUpperCase()
}

async function submitAdd() {
  if (saving.value || !canManage.value) return
  addError.value = ''

  if (!addForm.name.trim()) {
    addError.value = '请填写设备名称'
    return
  }
  const code = addForm.code.trim().toUpperCase()
  if (!/^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$/.test(code)) {
    addError.value = '设备码格式应为 XXXX-XXXX-XXXX-XXXX（16 位十六进制）'
    return
  }
  const mac = addForm.mac.trim().toUpperCase()
  if (mac && !/^([0-9A-F]{2}[:-]){5}[0-9A-F]{2}$/.test(mac)) {
    addError.value = 'MAC 地址格式应为 AA:BB:CC:DD:EE:FF'
    return
  }

  saving.value = true
  try {
    const created = await api.post('/api/devices', {
      name: addForm.name.trim(),
      location: addForm.location.trim(),
      code,
      mac
    })
    showAdd.value = false
    toast(`设备「${(created && created.name) || addForm.name.trim()}」已添加`)
    await loadDevices(true)
  } catch (err) {
    addError.value = errorText(err)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>设备</h1>
        <p class="subtitle">集中查看终端状态、当前内容与屏幕截图</p>
      </div>
      <div class="head-actions">
        <button class="btn btn-secondary" type="button" :disabled="fetching" @click="loadDevices()">
          <Icon name="refresh" :size="17" />
          <span>刷新</span>
        </button>
        <button
          v-if="canManage"
          class="btn btn-secondary"
          type="button"
          title="向所有离线设备发送 WOL 唤醒包"
          :disabled="Boolean(batchBusy) || loading"
          @click="runWakeAllOffline"
        >
          <span v-if="batchBusy === 'wake_all'" class="spinner"></span>
          <Icon v-else name="zap" :size="17" />
          <span>WOL 唤醒离线</span>
        </button>
        <button
          v-if="canManage"
          class="btn btn-secondary"
          type="button"
          title="重启全部在线 PPT 设备的播放"
          :disabled="Boolean(batchBusy) || loading"
          @click="runReloadAll"
        >
          <span v-if="batchBusy === 'reload_all'" class="spinner"></span>
          <Icon v-else name="restart" :size="17" />
          <span>重启全部播放</span>
        </button>
        <button v-if="canManage" class="btn btn-primary" type="button" @click="openAdd">
          <Icon name="plus" :size="17" />
          <span>添加设备</span>
        </button>
      </div>
    </div>

    <div class="stats-grid">
      <div class="stat-card">
        <div class="stat-top">
          <span>设备总数</span>
          <span class="stat-icon"><Icon name="monitor" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system ? totalCount : '—' }}</strong>
        <span class="stat-sub">已登记终端</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>在线设备</span>
          <span class="stat-icon green"><Icon name="wifi" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system ? onlineCount : '—' }}</strong>
        <span class="stat-sub">长连接正常</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>离线设备</span>
          <span class="stat-icon gray"><Icon name="power" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system ? offlineCount : '—' }}</strong>
        <span class="stat-sub">可尝试 WOL 唤醒</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>服务端版本</span>
          <span class="stat-icon blue"><Icon name="server" :size="16" /></span>
        </div>
        <strong class="stat-value text">{{ versionText }}</strong>
        <span class="stat-sub">PPT 集中控制服务</span>
      </div>
    </div>

    <div v-if="!loading && devices.length" class="device-toolbar">
      <label v-if="canManage" class="select-all">
        <input
          type="checkbox"
          :checked="allSelected"
          :indeterminate.prop="someSelected"
          :disabled="!filteredDevices.length"
          aria-label="全选当前筛选结果"
          @change="toggleSelectAll"
        />
        <span>全选</span>
      </label>

      <label class="search-box">
        <Icon name="search" :size="16" class="search-icon" />
        <input
          v-model="query"
          class="search-input"
          type="search"
          autocomplete="off"
          placeholder="搜索名称、IP、位置、主机名、设备码…"
          aria-label="搜索设备"
        />
        <button
          v-if="query"
          class="search-clear"
          type="button"
          aria-label="清空搜索"
          @click="query = ''"
        >
          <Icon name="x" :size="14" />
        </button>
      </label>

      <div class="filter-group" role="group" aria-label="按在线状态筛选">
        <button
          v-for="option in statusOptions"
          :key="option.value"
          class="filter-chip"
          :class="{ active: statusFilter === option.value }"
          type="button"
          :aria-pressed="statusFilter === option.value"
          @click="statusFilter = option.value"
        >
          {{ option.label }}
          <span class="filter-count">{{ option.count }}</span>
        </button>
      </div>

      <span class="filter-summary">{{ summaryText }}</span>
    </div>

    <div v-if="!canManage" class="alert alert-info guest-note">
      <Icon name="info" :size="17" />
      <span>游客模式：可查看设备与地图，不能修改、控制或下载。</span>
    </div>

    <div v-if="canManage && selectedIds.length" class="batch-bar">
      <span class="batch-count">已选 {{ selectedIds.length }} 台</span>
      <div class="batch-actions">
        <button
          v-for="item in batchActions"
          :key="item.action"
          class="btn batch-btn"
          :class="item.kind"
          type="button"
          :disabled="Boolean(batchBusy)"
          @click="runBatch(item.action)"
        >
          <span v-if="batchBusy === item.action" class="spinner light"></span>
          <Icon v-else :name="item.icon" :size="15" />
          {{ item.label }}
        </button>
      </div>
      <button
        class="btn btn-ghost batch-clear"
        type="button"
        :disabled="Boolean(batchBusy)"
        @click="clearSelection"
      >
        取消选择
      </button>
    </div>

    <div v-if="error" class="alert alert-error" role="alert">
      <Icon name="alert" :size="17" />
      <span class="error-line">
        <span>无法刷新设备状态：{{ error }}</span>
        <button class="alert-retry" type="button" @click="loadDevices()">重试</button>
      </span>
    </div>

    <div v-if="loading" class="device-grid" aria-label="正在加载设备">
      <div v-for="n in 6" :key="n" class="skeleton skeleton-card"></div>
    </div>

    <div v-else-if="!devices.length" class="empty-state">
      <span class="empty-icon"><Icon name="monitor" :size="26" /></span>
      <h3>还没有设备</h3>
      <p v-if="canManage">添加终端设备，并让客户端使用对应设备码注册，即可在这里查看和控制。</p>
      <p v-else>请联系管理员添加终端设备。</p>
      <button v-if="canManage" class="btn btn-primary" type="button" @click="openAdd">
        <Icon name="plus" :size="17" />
        添加第一台设备
      </button>
    </div>

    <div v-else-if="!filteredDevices.length" class="empty-state">
      <span class="empty-icon"><Icon name="search" :size="26" /></span>
      <h3>没有匹配的设备</h3>
      <p>试试其他关键词，或清除在线状态筛选。</p>
      <button class="btn btn-secondary" type="button" @click="clearFilters">
        <Icon name="x" :size="16" />
        清除筛选
      </button>
    </div>

    <div v-else class="device-grid">
      <DeviceCard
        v-for="device in filteredDevices"
        :key="device.id"
        :device="device"
        :selectable="canManage"
        :selected="isSelected(device.id)"
        :waking="wakeBusyId === device.id"
        @toggle="toggleDevice"
        @wake="wakeDevice"
      />
    </div>

    <Modal :open="showAdd" title="添加设备" :dismissible="!saving" @close="closeAdd">
      <form id="add-device-form" class="form-stack" autocomplete="off" @submit.prevent="submitAdd">
        <div class="form-grid">
          <div class="field">
            <label for="device-name">设备名称<span class="req">*</span></label>
            <input
              id="device-name"
              v-model="addForm.name"
              class="input"
              type="text"
              maxlength="80"
              placeholder="例如：一楼大厅"
              :disabled="saving"
            />
          </div>
          <div class="field">
            <label for="device-location">位置</label>
            <input
              id="device-location"
              v-model="addForm.location"
              class="input"
              type="text"
              maxlength="120"
              placeholder="例如：1F 大厅"
              :disabled="saving"
            />
          </div>
        </div>

        <div class="field">
          <label for="device-code">设备码<span class="req">*</span></label>
          <input
            id="device-code"
            :value="addForm.code"
            class="input mono code-input"
            type="text"
            inputmode="text"
            maxlength="19"
            placeholder="XXXX-XXXX-XXXX-XXXX"
            :disabled="saving"
            @input="onCodeInput"
          />
          <span class="hint">由客户端根据本机硬件信息生成，格式为 16 位十六进制，每 4 位用“-”分隔。</span>
        </div>

        <div class="field">
          <label for="device-mac">MAC 地址</label>
          <input
            id="device-mac"
            v-model="addForm.mac"
            class="input mono"
            type="text"
            maxlength="17"
            placeholder="AA:BB:CC:DD:EE:FF"
            :disabled="saving"
            @blur="normalizeMac"
          />
          <span class="hint">用于网络唤醒（WOL），可以稍后在设备详情中补充。</span>
        </div>

        <div v-if="addError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ addError }}</span>
        </div>
      </form>

      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="saving" @click="closeAdd">取消</button>
        <button class="btn btn-primary" type="submit" form="add-device-form" :disabled="saving">
          <span v-if="saving" class="spinner light"></span>
          <span>{{ saving ? '正在添加…' : '添加设备' }}</span>
        </button>
      </template>
    </Modal>
  </div>
</template>

<style scoped>
.select-all {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-2);
  font-size: 13px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
  user-select: none;
}

.select-all input {
  width: 16px;
  height: 16px;
  margin: 0;
  accent-color: var(--primary);
  cursor: pointer;
}

.guest-note {
  margin-bottom: 14px;
}

.batch-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 14px;
  padding: 9px 12px;
  border: 1px solid var(--primary-border);
  border-radius: 11px;
  background: var(--primary-soft);
}

.batch-count {
  color: var(--primary);
  font-size: 13px;
  font-weight: 700;
  white-space: nowrap;
}

.batch-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.batch-btn {
  min-height: 32px;
  padding: 5px 10px;
  font-size: 12.5px;
}

.batch-clear {
  margin-left: auto;
  color: var(--muted);
}

.device-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 16px;
}

.search-box {
  position: relative;
  flex: 1 1 260px;
  max-width: 420px;
  display: flex;
  align-items: center;
}

.search-icon {
  position: absolute;
  left: 11px;
  color: var(--muted-2);
  pointer-events: none;
}

.search-input {
  width: 100%;
  min-height: 38px;
  padding: 8px 36px 8px 35px;
  border: 1px solid var(--line-strong);
  border-radius: 9px;
  background: #fff;
  color: var(--text);
  font-size: 14px;
  transition: border-color 0.15s ease, box-shadow 0.15s ease;
}

.search-input::placeholder {
  color: var(--muted-2);
}

.search-input:focus {
  outline: none;
  border-color: var(--primary);
  box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.14);
}

.search-input::-webkit-search-cancel-button {
  -webkit-appearance: none;
}

.search-clear {
  position: absolute;
  right: 6px;
  display: grid;
  place-items: center;
  width: 26px;
  height: 26px;
  padding: 0;
  border: 0;
  border-radius: 7px;
  background: transparent;
  color: var(--muted);
  cursor: pointer;
  transition: background 0.15s ease, color 0.15s ease;
}

.search-clear:hover {
  background: #f1f5f9;
  color: var(--text-2);
}

.filter-group {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 3px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: var(--surface);
}

.filter-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 30px;
  padding: 0 11px;
  border: 0;
  border-radius: 7px;
  background: transparent;
  color: var(--muted);
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
  transition: background 0.15s ease, color 0.15s ease;
}

.filter-chip:hover {
  background: #f1f5f9;
  color: var(--text-2);
}

.filter-chip.active {
  background: var(--primary-soft);
  color: var(--primary);
}

.filter-count {
  min-width: 18px;
  padding: 1px 5px;
  border-radius: 999px;
  background: #f1f5f9;
  color: var(--muted);
  font-size: 11px;
  font-weight: 700;
  line-height: 1.4;
  text-align: center;
}

.filter-chip.active .filter-count {
  background: #dbeafe;
  color: var(--primary);
}

.filter-summary {
  margin-left: auto;
  color: var(--muted);
  font-size: 12.5px;
}

.error-line {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 14px;
  flex: 1;
  flex-wrap: wrap;
}

.alert-retry {
  border: 0;
  background: transparent;
  color: inherit;
  font-weight: 700;
  font-size: 12.5px;
  text-decoration: underline;
  padding: 0;
}

.code-input {
  letter-spacing: 0.08em;
}

@media (max-width: 767px) {
  .select-all {
    order: -1;
  }

  .batch-bar {
    align-items: stretch;
  }

  .batch-count {
    width: 100%;
  }

  .batch-actions {
    width: 100%;
  }

  .batch-btn {
    flex: 1 1 calc(50% - 4px);
    min-height: 38px;
  }

  .batch-clear {
    width: 100%;
    margin-left: 0;
  }

  .device-toolbar {
    gap: 8px;
  }

  .search-box {
    flex-basis: 100%;
    max-width: none;
  }

  .filter-group {
    flex: 1;
  }

  .filter-chip {
    flex: 1;
    justify-content: center;
    min-height: 36px;
  }

  .filter-summary {
    margin-left: 0;
  }

  .page-head .head-actions {
    display: grid;
    grid-template-columns: auto 1fr;
    width: 100%;
  }

  .page-head .head-actions .btn {
    flex: none;
  }

  .page-head .head-actions .btn:first-child {
    width: 46px;
    padding: 0;
  }

  .page-head .head-actions .btn:first-child span {
    display: none;
  }
}
</style>
