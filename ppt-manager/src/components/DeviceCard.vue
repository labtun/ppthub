<script setup>
import { computed, ref, watch } from 'vue'
import Icon from './Icon.vue'
import {
  deviceCurrentContent,
  formatLastSeen,
  modeLabel,
  modeShortLabel,
  relativeTime,
  screenshotUrl
} from '../utils'

const props = defineProps({
  device: { type: Object, required: true },
  selectable: { type: Boolean, default: false },
  selected: { type: Boolean, default: false },
  waking: { type: Boolean, default: false }
})

const emit = defineEmits(['toggle', 'wake'])

const shotFailed = ref(false)

const shotSrc = computed(() => screenshotUrl(props.device))
const showShot = computed(() => props.device.has_screenshot && !shotFailed.value)
const current = computed(() => deviceCurrentContent(props.device))
const modeIcon = computed(() => {
  if (props.device.mode === 'welcome') return 'layout'
  if (props.device.mode === 'web') return 'globe'
  return 'play'
})
const modeClass = computed(() => {
  if (props.device.mode === 'welcome') return 'badge-amber'
  if (props.device.mode === 'web') return 'badge-blue'
  return 'badge-gray'
})

watch(
  () => [props.device.has_screenshot, props.device.screenshot_at],
  () => {
    shotFailed.value = false
  }
)
</script>

<template>
  <RouterLink
    :to="{ name: 'device-detail', params: { id: device.id } }"
    class="device-card"
    :aria-label="`查看设备 ${device.name} 详情`"
  >
    <div class="thumb">
      <label
        v-if="selectable"
        class="select-toggle"
        :class="{ checked: selected }"
        @click.stop
      >
        <input
          type="checkbox"
          :checked="selected"
          :aria-label="`选择设备 ${device.name || '未命名设备'}`"
          @change="emit('toggle', device.id)"
        />
        <span class="select-mark"><Icon name="check" :size="13" /></span>
      </label>
      <img
        v-if="showShot"
        :src="shotSrc"
        :alt="`${device.name} 的屏幕截图`"
        class="thumb-img"
        loading="lazy"
        @error="shotFailed = true"
      />
      <div v-else class="thumb-empty">
        <Icon name="monitor" :size="30" />
        <span>{{ device.has_screenshot ? '截图加载失败' : '暂无截图' }}</span>
      </div>
      <span class="thumb-mode" :class="{ shifted: selectable }">{{ modeShortLabel(device.mode) }}</span>
      <span class="thumb-status" :class="device.online ? 'is-online' : 'is-offline'">
        <span class="thumb-dot"></span>
        {{ device.online ? '在线' : '离线' }}
      </span>
    </div>

    <div class="card-main">
      <div class="card-head">
        <div class="name-wrap">
          <h3 class="truncate" :title="device.name">{{ device.name || '未命名设备' }}</h3>
          <p class="location truncate" :title="device.location">
            <Icon name="map" :size="13" />
            <span>{{ device.location || '未设置位置' }}</span>
          </p>
        </div>
        <span class="status-pill" :class="device.online ? 'online' : 'offline'">
          <span class="status-dot"></span>
          {{ device.online ? '在线' : '离线' }}
        </span>
      </div>

      <div class="meta">
        <div class="meta-row">
          <span>当前内容</span>
          <strong class="truncate" :title="current">{{ current }}</strong>
        </div>
        <div class="meta-row">
          <span>最后在线</span>
          <strong :title="relativeTime(device.last_seen)">{{ formatLastSeen(device) }}</strong>
        </div>
      </div>

      <div class="card-foot">
        <span class="badge" :class="modeClass">
          <Icon :name="modeIcon" :size="12" />
          {{ modeLabel(device.mode) }}
        </span>
        <button
          v-if="selectable && !device.online"
          class="wake-btn"
          type="button"
          :disabled="waking"
          :title="device.mac ? '发送 WOL 网络唤醒包' : '设备未登记 MAC 地址，请先进入详情编辑补充'"
          @click.prevent.stop="emit('wake', device.id)"
        >
          <span v-if="waking" class="spinner"></span>
          <Icon v-else name="zap" :size="13" />
          WOL 唤醒
        </button>
        <span class="detail-link">
          查看详情
          <Icon name="chevron-right" :size="14" />
        </span>
      </div>
    </div>
  </RouterLink>
</template>

<style scoped>
.device-card {
  display: flex;
  flex-direction: column;
  min-width: 0;
  overflow: hidden;
  background: var(--surface);
  border: 1px solid var(--line);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
  color: inherit;
  text-decoration: none;
  transition: transform 0.16s ease, box-shadow 0.16s ease, border-color 0.16s ease;
}

.device-card:hover {
  transform: translateY(-2px);
  border-color: #cbd8e8;
  box-shadow: 0 2px 4px rgba(15, 23, 42, 0.04), 0 18px 38px -24px rgba(15, 23, 42, 0.42);
}

.thumb {
  position: relative;
  aspect-ratio: 16 / 9;
  background: #0f172a;
  overflow: hidden;
}

.thumb-img {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.thumb-empty {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 7px;
  color: #8394ad;
  background:
    radial-gradient(circle at 30% 20%, rgba(59, 130, 246, 0.16), transparent 55%),
    linear-gradient(145deg, #1e293b, #0f172a);
  font-size: 11.5px;
}

.thumb-mode,
.thumb-status {
  position: absolute;
  top: 9px;
  display: inline-flex;
  align-items: center;
  gap: 5px;
  height: 21px;
  padding: 0 8px;
  border-radius: 999px;
  background: rgba(15, 23, 42, 0.65);
  color: #e2e8f0;
  font-size: 10.5px;
  font-weight: 600;
  line-height: 1;
  backdrop-filter: blur(4px);
}

.thumb-mode {
  left: 9px;
}

.thumb-mode.shifted {
  left: 42px;
}

.select-toggle {
  position: absolute;
  top: 9px;
  left: 9px;
  z-index: 3;
  display: grid;
  place-items: center;
  width: 24px;
  height: 24px;
  cursor: pointer;
}

.select-toggle input {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  margin: 0;
  opacity: 0;
  cursor: pointer;
}

.select-mark {
  display: grid;
  place-items: center;
  width: 22px;
  height: 22px;
  border: 1.5px solid rgba(255, 255, 255, 0.78);
  border-radius: 7px;
  background: rgba(15, 23, 42, 0.55);
  color: transparent;
  backdrop-filter: blur(4px);
  pointer-events: none;
  transition: background 0.15s ease, border-color 0.15s ease, color 0.15s ease;
}

.select-toggle:hover .select-mark {
  border-color: #fff;
}

.select-toggle.checked .select-mark {
  border-color: var(--primary);
  background: var(--primary);
  color: #fff;
}

.select-toggle input:focus-visible + .select-mark {
  box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.45);
}

.thumb-status {
  right: 9px;
  color: #e2e8f0;
}

.thumb-status.is-online {
  color: #bbf7d0;
}

.thumb-status.is-offline {
  color: #cbd5e1;
}

.thumb-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: currentColor;
}

.card-main {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px 15px 13px;
  min-width: 0;
}

.card-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 10px;
  min-width: 0;
}

.name-wrap {
  min-width: 0;
}

.name-wrap h3 {
  font-size: 15.5px;
  font-weight: 700;
  line-height: 1.35;
  letter-spacing: -0.01em;
}

.location {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-top: 2px;
  color: var(--muted);
  font-size: 12px;
  min-width: 0;
}

.meta {
  display: flex;
  flex-direction: column;
  gap: 5px;
  padding: 9px 10px;
  border-radius: 8px;
  background: #f8fafc;
}

.meta-row {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;
  font-size: 11.5px;
  min-width: 0;
}

.meta-row > span {
  color: var(--muted);
  flex: none;
}

.meta-row > strong {
  color: var(--text-2);
  font-weight: 600;
  font-size: 11.5px;
  min-width: 0;
}

.card-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.wake-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  margin-left: auto;
  padding: 4px 8px;
  border: 1px solid var(--primary-border);
  border-radius: 7px;
  background: var(--primary-soft);
  color: var(--primary);
  font-size: 11.5px;
  font-weight: 700;
  cursor: pointer;
  transition: background 0.15s ease, border-color 0.15s ease;
}

.wake-btn:hover:not(:disabled) {
  border-color: var(--primary);
}

.wake-btn:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.wake-btn .spinner {
  width: 13px;
  height: 13px;
  border-width: 2px;
}

.detail-link {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  color: var(--muted-2);
  font-size: 11.5px;
  font-weight: 600;
  transition: color 0.15s ease;
}

.device-card:hover .detail-link {
  color: var(--primary);
}
</style>
