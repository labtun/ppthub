<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Icon from '../components/Icon.vue'
import { api, errorText } from '../api'
import { isAdmin } from '../session'
import { clamp01, modeLabel } from '../utils'
import { toast } from '../ui'

const router = useRouter()

const devices = ref([])
const loading = ref(true)
const refreshing = ref(false)
const error = ref('')
const canvas = ref(null)
const draggingId = ref('')
const savingId = ref('')
const suppressClick = ref(false)

let dragState = null
let pollTimer = null
let suppressTimer = null
let inFlight = false

const placedCount = computed(
  () => devices.value.filter((item) => Number(item.map_x) || Number(item.map_y)).length
)
const unplacedCount = computed(() => devices.value.length - placedCount.value)
const canManage = computed(() => isAdmin())

function markerStyle(device) {
  const x = Math.min(0.97, Math.max(0.03, clamp01(device.map_x)))
  const y = Math.min(0.96, Math.max(0.04, clamp01(device.map_y)))
  return {
    left: `${x * 100}%`,
    top: `${y * 100}%`,
    '--marker-color': device.online ? '#16a34a' : '#94a3b8'
  }
}

async function loadDevices(silent = false) {
  if (inFlight) return
  inFlight = true
  if (!silent) refreshing.value = true
  try {
    const data = await api.get('/api/devices')
    if (!draggingId.value && !savingId.value) {
      devices.value = Array.isArray(data && data.devices) ? data.devices : []
    }
    error.value = ''
  } catch (err) {
    error.value = errorText(err)
  } finally {
    inFlight = false
    refreshing.value = false
    loading.value = false
  }
}

onMounted(() => {
  loadDevices()
  pollTimer = setInterval(() => loadDevices(true), 3000)
})

onBeforeUnmount(() => {
  if (pollTimer) {
    clearInterval(pollTimer)
    pollTimer = null
  }
  if (suppressTimer) {
    clearTimeout(suppressTimer)
    suppressTimer = null
  }
})

function pointFromEvent(event, rect) {
  const x = (event.clientX - rect.left) / rect.width
  const y = (event.clientY - rect.top) / rect.height
  return {
    x: Math.min(0.97, Math.max(0.03, clamp01(x))),
    y: Math.min(0.96, Math.max(0.04, clamp01(y)))
  }
}

function onPointerDown(event, device) {
  if (!canManage.value) return
  if (event.pointerType === 'mouse' && event.button !== 0) return
  if (savingId.value) return
  const canvasEl = canvas.value
  if (!canvasEl) return

  const rect = canvasEl.getBoundingClientRect()
  dragState = {
    id: device.id,
    pointerId: event.pointerId,
    startX: event.clientX,
    startY: event.clientY,
    rect,
    moved: false,
    el: event.currentTarget
  }
  draggingId.value = device.id
  try {
    event.currentTarget.setPointerCapture(event.pointerId)
  } catch {
    // 某些旧浏览器不支持 pointer capture，仍可通过事件冒泡拖动。
  }
}

function onPointerMove(event) {
  if (!dragState || event.pointerId !== dragState.pointerId) return
  const dx = event.clientX - dragState.startX
  const dy = event.clientY - dragState.startY
  if (!dragState.moved && Math.hypot(dx, dy) < 4) return
  dragState.moved = true

  const point = pointFromEvent(event, dragState.rect)
  const device = devices.value.find((item) => item.id === dragState.id)
  if (device) {
    device.map_x = point.x
    device.map_y = point.y
  }
}

async function savePosition(device) {
  if (!canManage.value) return
  savingId.value = device.id
  try {
    const updated = await api.patch(`/api/devices/${encodeURIComponent(device.id)}`, {
      map_x: Math.round(device.map_x * 10000) / 10000,
      map_y: Math.round(device.map_y * 10000) / 10000
    })
    const target = devices.value.find((item) => item.id === device.id)
    if (target && updated) {
      target.map_x = updated.map_x
      target.map_y = updated.map_y
    }
    toast(`「${device.name}」的位置已保存`)
  } catch (err) {
    toast(errorText(err), 'error')
    await loadDevices(true)
  } finally {
    savingId.value = ''
  }
}

function onPointerUp(event) {
  if (!dragState || event.pointerId !== dragState.pointerId) return
  const state = dragState
  dragState = null
  draggingId.value = ''

  try {
    state.el.releasePointerCapture(state.pointerId)
  } catch {
    // 忽略释放失败。
  }

  if (!state.moved) return

  suppressClick.value = true
  if (suppressTimer) clearTimeout(suppressTimer)
  suppressTimer = setTimeout(() => {
    suppressClick.value = false
  }, 180)

  const device = devices.value.find((item) => item.id === state.id)
  if (device) savePosition(device)
}

function onPointerCancel() {
  if (!dragState) return
  const state = dragState
  dragState = null
  draggingId.value = ''
  try {
    state.el.releasePointerCapture(state.pointerId)
  } catch {
    // 忽略释放失败。
  }
  if (state.moved) loadDevices(true)
}

function openDevice(device) {
  if (suppressClick.value) return
  router.push({ name: 'device-detail', params: { id: device.id } })
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>地图</h1>
        <p class="subtitle">
          {{
            canManage
              ? '空白坐标画布，拖动设备标记摆放位置，松手自动保存'
              : '查看设备在画布上的位置，点击标记可进入详情'
          }}
        </p>
      </div>
      <div class="head-actions">
        <button class="btn btn-secondary" type="button" :disabled="refreshing" @click="loadDevices()">
          <span v-if="refreshing" class="spinner"></span>
          <Icon v-else name="refresh" :size="17" />
          刷新
        </button>
      </div>
    </div>

    <div v-if="error" class="alert alert-error map-alert" role="alert">
      <Icon name="alert" :size="17" />
      <span>读取设备失败：{{ error }}</span>
      <button class="inline-link" type="button" @click="loadDevices()">重试</button>
    </div>

    <div v-if="!canManage" class="alert alert-info map-alert">
      <Icon name="info" :size="17" />
      <span>游客模式：可以查看设备位置，不能拖动修改。</span>
    </div>

    <div v-if="canManage && unplacedCount > 0" class="alert alert-info map-alert">
      <Icon name="info" :size="17" />
      <span>有 {{ unplacedCount }} 台设备尚未设置坐标，默认位于画布左上角，拖动标记即可定位。</span>
    </div>

    <div class="map-card">
      <div class="map-toolbar">
        <div class="map-title">
          <Icon name="map" :size="16" />
          <span>设备位置</span>
          <span class="badge badge-gray">已定位 {{ placedCount }} / {{ devices.length }}</span>
        </div>
        <span class="hint">空白坐标画布 · 无底图</span>
      </div>

      <div ref="canvas" class="map-canvas" aria-label="设备坐标画布">
        <div v-if="loading" class="map-loading">
          <span class="spinner"></span>
          正在加载设备…
        </div>

        <div v-else-if="!devices.length" class="map-empty">
          <Icon name="map" :size="34" />
          <strong>暂无设备</strong>
          <span>请先在设备页添加设备</span>
        </div>

        <button
          v-for="item in devices"
          :key="item.id"
          type="button"
          class="map-marker"
          :class="{
            dragging: draggingId === item.id,
            offline: !item.online,
            readonly: !canManage,
            'label-left': clamp01(item.map_x) < 0.16,
            'label-right': clamp01(item.map_x) > 0.84
          }"
          :style="markerStyle(item)"
          :aria-label="`${item.name}，${item.online ? '在线' : '离线'}${
            canManage ? '，拖动调整位置，点击查看详情' : '，点击查看详情'
          }`"
          :title="`${item.name} · ${modeLabel(item.mode)} · ${
            item.online ? '在线' : '离线'
          }（${(item.map_x * 100).toFixed(1)}%, ${(item.map_y * 100).toFixed(1)}%）`"
          @pointerdown="onPointerDown($event, item)"
          @pointermove="onPointerMove"
          @pointerup="onPointerUp"
          @pointercancel="onPointerCancel"
          @click="openDevice(item)"
        >
          <span class="marker-pin">
            <span class="marker-pin-core"></span>
          </span>
          <span class="marker-label">
            <span class="marker-status-dot"></span>
            <span class="marker-name">{{ item.name || '未命名设备' }}</span>
          </span>
        </button>

        <div v-if="savingId" class="canvas-save">
          <span class="spinner"></span>
          正在保存位置…
        </div>
      </div>

      <div class="map-foot">
        <span>
          <Icon name="info" :size="14" />
          {{
            canManage
              ? '拖动标记调整位置，松手后保存坐标；点击标记进入设备详情。'
              : '点击标记进入设备详情。'
          }}
        </span>
        <span class="legend-inline">
          <span class="legend-dot online"></span>在线
          <span class="legend-dot offline"></span>离线
        </span>
      </div>
    </div>

    <div v-if="devices.length" class="legend-card">
      <div class="legend-head">
        <h2>设备列表</h2>
        <span class="hint">点击进入设备详情</span>
      </div>
      <div class="legend-grid">
        <button
          v-for="item in devices"
          :key="`legend-${item.id}`"
          class="legend-item"
          type="button"
          @click="openDevice(item)"
        >
          <span class="legend-dot" :class="item.online ? 'online' : 'offline'"></span>
          <span class="legend-copy">
            <strong class="truncate">{{ item.name || '未命名设备' }}</strong>
            <small class="truncate">{{ item.location || '未设置位置' }}</small>
          </span>
          <Icon name="chevron-right" :size="15" class="legend-arrow" />
        </button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.map-alert {
  margin-bottom: 12px;
}

.inline-link {
  border: 0;
  background: transparent;
  padding: 0;
  color: var(--primary);
  font-size: 12.5px;
  font-weight: 600;
  text-decoration: underline;
  cursor: pointer;
  margin-left: auto;
}

.map-card {
  background: #fff;
  border: 1px solid var(--line);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
  overflow: hidden;
}

.map-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 16px;
  border-bottom: 1px solid var(--line);
  flex-wrap: wrap;
}

.map-title {
  display: flex;
  align-items: center;
  gap: 8px;
  color: var(--text-2);
  font-size: 13px;
  font-weight: 600;
}

.map-canvas {
  position: relative;
  height: clamp(380px, calc(100vh - 320px), 720px);
  min-height: 380px;
  overflow: hidden;
  touch-action: pan-y;
  background-color: #f8fafc;
  background-image: linear-gradient(rgba(100, 116, 139, 0.16) 1px, transparent 1px),
    linear-gradient(90deg, rgba(100, 116, 139, 0.16) 1px, transparent 1px),
    linear-gradient(rgba(100, 116, 139, 0.07) 1px, transparent 1px),
    linear-gradient(90deg, rgba(100, 116, 139, 0.07) 1px, transparent 1px);
  background-size: 200px 200px, 200px 200px, 40px 40px, 40px 40px;
  background-position: -1px -1px, -1px -1px, -1px -1px, -1px -1px;
}

.map-loading,
.map-empty {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  color: var(--muted);
  font-size: 13px;
  pointer-events: none;
}

.map-empty strong {
  color: var(--text-2);
  font-size: 15px;
}

.map-empty > .icon {
  color: var(--muted-2);
  margin-bottom: 2px;
}

.map-marker {
  position: absolute;
  z-index: 2;
  display: flex;
  flex-direction: column;
  align-items: center;
  width: 34px;
  padding: 0;
  border: 0;
  background: transparent;
  transform: translate(-50%, -100%);
  cursor: grab;
  touch-action: none;
  user-select: none;
  -webkit-user-select: none;
  -webkit-touch-callout: none;
}

.map-marker:active,
.map-marker.dragging {
  cursor: grabbing;
  z-index: 5;
}

.map-marker.readonly,
.map-marker.readonly:active {
  cursor: pointer;
}

.marker-pin {
  position: relative;
  display: grid;
  place-items: center;
  width: 34px;
  height: 34px;
  border: 2px solid #fff;
  border-radius: 50% 50% 50% 3px;
  background: var(--marker-color);
  box-shadow: 0 7px 16px -6px rgba(15, 23, 42, 0.5);
  transform: rotate(-45deg);
  transition: transform 0.12s ease, box-shadow 0.12s ease;
}

.map-marker:hover .marker-pin,
.map-marker.dragging .marker-pin {
  transform: rotate(-45deg) scale(1.08);
  box-shadow: 0 10px 22px -8px rgba(15, 23, 42, 0.62);
}

.marker-pin-core {
  width: 10px;
  height: 10px;
  border-radius: 50%;
  background: rgba(255, 255, 255, 0.92);
  transform: rotate(45deg);
}

.marker-label {
  position: absolute;
  top: calc(100% + 4px);
  left: 50%;
  transform: translateX(-50%);
  display: inline-flex;
  align-items: center;
  gap: 5px;
  max-width: 172px;
  padding: 2px 8px;
  border: 1px solid var(--line);
  border-radius: 999px;
  background: rgba(255, 255, 255, 0.96);
  box-shadow: 0 4px 10px -6px rgba(15, 23, 42, 0.4);
  color: var(--text-2);
  font-size: 11px;
  font-weight: 600;
  line-height: 1.5;
  white-space: nowrap;
}

.marker-status-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--marker-color);
  flex: none;
}

.marker-name {
  overflow: hidden;
  text-overflow: ellipsis;
}

.map-marker.offline .marker-label {
  color: var(--muted);
}

.map-marker.label-left .marker-label {
  left: 0;
  transform: none;
}

.map-marker.label-right .marker-label {
  left: auto;
  right: 0;
  transform: none;
}

.canvas-save {
  position: absolute;
  right: 12px;
  top: 12px;
  z-index: 10;
  display: flex;
  align-items: center;
  gap: 7px;
  padding: 6px 11px;
  border-radius: 999px;
  background: rgba(255, 255, 255, 0.95);
  border: 1px solid var(--line);
  box-shadow: var(--shadow);
  color: var(--muted);
  font-size: 11.5px;
}

.canvas-save .spinner {
  width: 13px;
  height: 13px;
  border-width: 2px;
}

.map-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 16px;
  border-top: 1px solid var(--line);
  background: #fbfdff;
  color: var(--muted);
  font-size: 11.5px;
  flex-wrap: wrap;
}

.map-foot > span {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.legend-inline {
  gap: 5px !important;
}

.legend-dot {
  display: inline-block;
  width: 7px;
  height: 7px;
  border-radius: 50%;
  flex: none;
}

.legend-dot.online {
  background: var(--green);
}

.legend-dot.offline {
  background: var(--muted-2);
}

.legend-card {
  margin-top: 16px;
  background: #fff;
  border: 1px solid var(--line);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
}

.legend-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 13px 16px;
  border-bottom: 1px solid var(--line);
}

.legend-head h2 {
  font-size: 14px;
  font-weight: 700;
}

.legend-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
  gap: 8px;
  padding: 12px;
}

.legend-item {
  display: flex;
  align-items: center;
  gap: 9px;
  padding: 9px 11px;
  border: 1px solid var(--line);
  border-radius: 9px;
  background: #fbfdff;
  color: var(--text-2);
  text-align: left;
  transition: border-color 0.15s ease, background 0.15s ease;
}

.legend-item:hover {
  border-color: var(--primary-border);
  background: var(--primary-soft);
}

.legend-copy {
  display: flex;
  flex-direction: column;
  gap: 1px;
  flex: 1;
  min-width: 0;
  line-height: 1.35;
}

.legend-copy strong {
  font-size: 12.5px;
  font-weight: 600;
}

.legend-copy small {
  color: var(--muted);
  font-size: 10.5px;
}

.legend-arrow {
  color: var(--muted-2);
  flex: none;
}

@media (max-width: 767px) {
  .map-canvas {
    height: 62vh;
    min-height: 340px;
  }

  .map-marker {
    width: 31px;
    max-width: none;
  }

  .marker-label {
    max-width: 128px;
  }

  .marker-pin {
    width: 31px;
    height: 31px;
  }

  .map-toolbar {
    padding: 10px 12px;
  }

  .map-toolbar > .hint {
    display: none;
  }

  .map-foot {
    padding: 9px 12px;
  }

  .legend-grid {
    grid-template-columns: 1fr;
    padding: 10px;
  }
}
</style>
