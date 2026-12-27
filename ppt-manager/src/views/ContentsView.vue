<script setup>
import { computed, nextTick, onMounted, ref } from 'vue'
import Icon from '../components/Icon.vue'
import Modal from '../components/Modal.vue'
import { api, errorText } from '../api'
import { formatDateTime, formatSize } from '../utils'
import { toast } from '../ui'

const contents = ref([])
const devices = ref([])
const loading = ref(true)
const loadError = ref('')

const showPush = ref(false)
const pushContent = ref(null)
const pushSelected = ref([])
const pushBusy = ref(false)
const pushError = ref('')

const showRename = ref(false)
const renameTarget = ref(null)
const renameName = ref('')
const renameError = ref('')
const renaming = ref(false)

const showUpload = ref(false)
const fileInput = ref(null)
const file = ref(null)
const displayName = ref('')
const uploadError = ref('')
const uploading = ref(false)
const deletingId = ref('')

const totalSize = computed(() =>
  contents.value.reduce((sum, item) => sum + (Number(item.size) || 0), 0)
)

async function loadContents(silent = false) {
  if (!silent) loading.value = true
  try {
    const [data, deviceData] = await Promise.all([
      api.get('/api/contents'),
      api.get('/api/devices').catch(() => null)
    ])
    contents.value = Array.isArray(data && data.contents) ? data.contents : []
    devices.value = Array.isArray(deviceData && deviceData.devices) ? deviceData.devices : []
    loadError.value = ''
  } catch (err) {
    loadError.value = errorText(err)
  } finally {
    loading.value = false
  }
}

function assignedCount(contentId) {
  return devices.value.filter((device) => device.ppt_content_id === contentId).length
}

onMounted(() => loadContents())

function openUpload() {
  file.value = null
  displayName.value = ''
  uploadError.value = ''
  showUpload.value = true
  nextTick(() => {
    if (fileInput.value) fileInput.value.value = ''
  })
}

function closeUpload() {
  if (!uploading.value) showUpload.value = false
}

function onFileChange(event) {
  const selected = event.target.files && event.target.files[0]
  file.value = selected || null
  uploadError.value = ''
}

function chooseAgain() {
  if (uploading.value) return
  if (fileInput.value) fileInput.value.value = ''
  file.value = null
}

async function uploadContent() {
  if (uploading.value) return
  uploadError.value = ''
  if (!file.value) {
    uploadError.value = '请选择要上传的 PPT 文件'
    return
  }

  uploading.value = true
  try {
    const form = new FormData()
    form.append('file', file.value)
    if (displayName.value.trim()) form.append('name', displayName.value.trim())
    const created = await api.post('/api/contents', form)
    showUpload.value = false
    toast(`「${(created && created.name) || file.value.name}」已上传`)
    await loadContents(true)
  } catch (err) {
    uploadError.value = errorText(err)
  } finally {
    uploading.value = false
  }
}

async function removeContent(item) {
  if (deletingId.value) return
  const ok = window.confirm(
    `确定删除「${item.name}」吗？引用该内容作为当前 PPT 的设备将回退到默认 PPT。`
  )
  if (!ok) return

  deletingId.value = item.id
  try {
    await api.delete(`/api/contents/${encodeURIComponent(item.id)}`)
    toast('内容已删除')
    await loadContents(true)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    deletingId.value = ''
  }
}

function downloadUrl(item) {
  return `/api/contents/${encodeURIComponent(item.id)}/file`
}

function openRename(item) {
  renameTarget.value = item
  renameName.value = item.name
  renameError.value = ''
  showRename.value = true
}

function closeRename() {
  if (!renaming.value) showRename.value = false
}

async function saveRename() {
  if (renaming.value || !renameTarget.value) return
  const name = renameName.value.trim()
  if (!name) {
    renameError.value = '请输入名称'
    return
  }
  renaming.value = true
  renameError.value = ''
  try {
    const updated = await api.patch(`/api/contents/${encodeURIComponent(renameTarget.value.id)}`, { name })
    showRename.value = false
    toast(`已重命名为「${(updated && updated.name) || name}」`)
    await loadContents(true)
  } catch (err) {
    renameError.value = errorText(err)
  } finally {
    renaming.value = false
  }
}

function openPush(item) {
  pushContent.value = item
  pushSelected.value = devices.value
    .filter((device) => device.ppt_content_id === item.id)
    .map((device) => device.id)
  pushError.value = ''
  showPush.value = true
}

function closePush() {
  if (!pushBusy.value) showPush.value = false
}

function isPushed(id) {
  return pushSelected.value.includes(id)
}

function togglePushDevice(id) {
  if (pushBusy.value) return
  pushSelected.value = isPushed(id)
    ? pushSelected.value.filter((item) => item !== id)
    : [...pushSelected.value, id]
}

function togglePushAll(event) {
  if (pushBusy.value) return
  if (event.target.checked) {
    pushSelected.value = devices.value.map((device) => device.id)
  } else {
    pushSelected.value = []
  }
}

async function pushContentToDevices() {
  if (!pushContent.value || pushBusy.value) return
  pushError.value = ''
  if (!pushSelected.value.length) {
    pushError.value = '请选择至少一台设备'
    return
  }
  pushBusy.value = true
  const item = pushContent.value
  let ok = 0
  let failCount = 0
  let firstError = ''
  try {
    for (const id of pushSelected.value) {
      try {
        await api.post(`/api/devices/${encodeURIComponent(id)}/documents/push`, {
          content_id: item.id
        })
        ok += 1
      } catch (err) {
        failCount += 1
        if (!firstError) firstError = errorText(err)
      }
    }
    if (ok > 0) {
      toast(`「${item.name}」已下发到 ${ok} 台设备的 文档\\ppt-rc`)
    }
    if (failCount > 0) {
      pushError.value = `${failCount} 台下发失败${firstError ? `：${firstError}` : ''}`
      toast(pushError.value, 'error')
      await loadContents(true)
      return
    }
    showPush.value = false
    await loadContents(true)
  } finally {
    pushBusy.value = false
  }
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>内容库</h1>
        <p class="subtitle">
          {{ contents.length ? `共 ${contents.length} 个 PPT，合计 ${formatSize(totalSize)}` : '上传并管理用于终端播放的 PPT' }}
        </p>
      </div>
      <div class="head-actions">
        <button class="btn btn-secondary" type="button" :disabled="loading" @click="loadContents()">
          <Icon name="refresh" :size="17" />
          刷新
        </button>
        <button class="btn btn-primary" type="button" @click="openUpload">
          <Icon name="upload" :size="17" />
          上传 PPT
        </button>
      </div>
    </div>

    <div v-if="loadError" class="alert alert-error" role="alert">
      <Icon name="alert" :size="17" />
      <span>内容库读取失败：{{ loadError }}</span>
      <button class="inline-link" type="button" @click="loadContents()">重试</button>
    </div>

    <div v-if="loading" class="content-grid" aria-label="正在加载内容">
      <div v-for="n in 6" :key="n" class="skeleton content-skeleton"></div>
    </div>

    <div v-else-if="!contents.length" class="empty-state">
      <span class="empty-icon"><Icon name="folder" :size="26" /></span>
      <h3>内容库为空</h3>
      <p>上传 PPT 文件后，点击卡片上的“下发”即可推送到终端自动下载并播放，也可在设备详情中单独分配。</p>
      <button class="btn btn-primary" type="button" @click="openUpload">
        <Icon name="upload" :size="17" />
        上传第一份 PPT
      </button>
    </div>

    <div v-else class="content-grid">
      <article v-for="item in contents" :key="item.id" class="file-card">
        <div class="file-icon"><span>PPT</span></div>
        <div class="file-main">
          <h3 class="truncate" :title="item.name">{{ item.name }}</h3>
          <p class="filename truncate" :title="item.filename">{{ item.filename }}</p>
          <div class="file-meta">
            <span>{{ formatSize(item.size) }}</span>
            <span class="meta-sep"></span>
            <span>{{ formatDateTime(item.created_at) }}</span>
            <template v-if="assignedCount(item.id)">
              <span class="meta-sep"></span>
              <span class="assigned-tag">当前播放 {{ assignedCount(item.id) }} 台</span>
            </template>
          </div>
        </div>
        <div class="file-actions">
          <button
            class="btn btn-soft btn-sm push-btn"
            type="button"
            :title="`仅下发 ${item.name} 到设备的 文档\\ppt-rc（不切换、不播放）`"
            @click="openPush(item)"
          >
            <Icon name="upload" :size="14" />
            下发
          </button>
          <button
            class="icon-btn"
            type="button"
            :title="`重命名 ${item.name}`"
            :aria-label="`重命名 ${item.name}`"
            @click="openRename(item)"
          >
            <Icon name="pencil" :size="17" />
          </button>
          <a
            class="icon-btn"
            :href="downloadUrl(item)"
            :title="`下载 ${item.filename}`"
            :aria-label="`下载 ${item.name}`"
          >
            <Icon name="download" :size="18" />
          </a>
          <button
            class="icon-btn danger"
            type="button"
            :disabled="deletingId === item.id"
            :title="`删除 ${item.name}`"
            :aria-label="`删除 ${item.name}`"
            @click="removeContent(item)"
          >
            <span v-if="deletingId === item.id" class="spinner"></span>
            <Icon v-else name="trash" :size="18" />
          </button>
        </div>
      </article>
    </div>

    <Modal :open="showPush" title="下发 PPT 到设备" :dismissible="!pushBusy" @close="closePush">
      <div v-if="pushContent" class="form-stack">
        <p class="push-target">
          将 <strong>{{ pushContent.name }}</strong> 仅下发到所选设备的 <code>文档\ppt-rc</code> 目录：只保存文件，不切换播放模式、不自动播放、不修改默认 PPT。需要播放时请到设备详情选择；离线设备需上线后才能接收。
        </p>
        <div class="push-toolbar">
          <label class="push-select-all">
            <input
              type="checkbox"
              :checked="devices.length > 0 && pushSelected.length === devices.length"
              :disabled="pushBusy || !devices.length"
              @change="togglePushAll"
            />
            <span>全选（{{ devices.length }} 台）</span>
          </label>
          <span class="push-count">已选 {{ pushSelected.length }} 台</span>
        </div>
        <div v-if="!devices.length" class="push-empty">暂无已登记设备</div>
        <div v-else class="push-list">
          <label v-for="device in devices" :key="device.id" class="push-device">
            <input
              type="checkbox"
              :checked="isPushed(device.id)"
              :disabled="pushBusy"
              @change="togglePushDevice(device.id)"
            />
            <span class="push-device-main">
              <strong class="truncate">{{ device.name || '未命名设备' }}</strong>
              <small class="truncate">
                {{ device.location || '未设置位置' }}<template v-if="device.last_ip"> · {{ device.last_ip }}</template>
              </small>
            </span>
            <span v-if="device.ppt_content_id === pushContent.id" class="badge badge-blue">当前使用</span>
            <span class="badge" :class="device.online ? 'badge-green' : 'badge-gray'">
              {{ device.online ? '在线' : '离线' }}
            </span>
          </label>
        </div>
        <div v-if="pushError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ pushError }}</span>
        </div>
      </div>

      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="pushBusy" @click="closePush">取消</button>
        <button
          class="btn btn-primary"
          type="button"
          :disabled="pushBusy || !pushSelected.length"
          @click="pushContentToDevices"
        >
          <span v-if="pushBusy" class="spinner light"></span>
          <Icon v-else name="play" :size="16" />
          {{ pushBusy ? '正在下发…' : `下发到 ${pushSelected.length} 台设备` }}
        </button>
      </template>
    </Modal>

    <Modal :open="showRename" title="重命名内容" :dismissible="!renaming" @close="closeRename">
      <form id="rename-content-form" class="form-stack" @submit.prevent="saveRename">
        <div class="field">
          <label for="rename-content-name">显示名称</label>
          <input
            id="rename-content-name"
            v-model="renameName"
            class="input"
            type="text"
            maxlength="120"
            :disabled="renaming"
          />
          <span class="hint">重命名只修改内容库中的名称与下发给客户端的文件名，不会改动文件内容。</span>
        </div>
        <div v-if="renameError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ renameError }}</span>
        </div>
      </form>

      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="renaming" @click="closeRename">取消</button>
        <button class="btn btn-primary" type="submit" form="rename-content-form" :disabled="renaming || !renameName.trim()">
          <span v-if="renaming" class="spinner light"></span>
          <Icon v-else name="check" :size="16" />
          {{ renaming ? '保存中…' : '保存' }}
        </button>
      </template>
    </Modal>

    <Modal :open="showUpload" title="上传 PPT" :dismissible="!uploading" @close="closeUpload">
      <form id="upload-content-form" class="form-stack" @submit.prevent="uploadContent">
        <div class="field">
          <span class="field-label">PPT 文件<span class="req">*</span></span>
          <input
            id="content-file"
            ref="fileInput"
            class="file-input"
            type="file"
            accept=".ppt,.pptx,.pps,.ppsx,application/vnd.ms-powerpoint,application/vnd.openxmlformats-officedocument.presentationml.presentation"
            :disabled="uploading"
            @change="onFileChange"
          />

          <div v-if="!file" class="file-picker-wrap">
            <label class="file-picker" for="content-file">
              <span class="picker-icon"><Icon name="upload" :size="22" /></span>
              <strong>选择 PPT 文件</strong>
              <span>支持 .ppt、.pptx、.pps、.ppsx</span>
            </label>
          </div>

          <div v-else class="chosen-file">
            <span class="chosen-icon"><Icon name="file" :size="20" /></span>
            <span class="chosen-copy">
              <strong class="truncate" :title="file.name">{{ file.name }}</strong>
              <small>{{ formatSize(file.size) }}</small>
            </span>
            <button class="btn btn-ghost btn-sm" type="button" :disabled="uploading" @click="chooseAgain">
              重新选择
            </button>
          </div>
        </div>

        <div class="field">
          <label for="content-name">显示名称（可选）</label>
          <input
            id="content-name"
            v-model="displayName"
            class="input"
            type="text"
            maxlength="120"
            placeholder="例如：公司介绍 2026"
            :disabled="uploading"
          />
          <span class="hint">留空时使用文件名（不含扩展名）。</span>
        </div>

        <div v-if="uploadError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ uploadError }}</span>
        </div>
      </form>

      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="uploading" @click="closeUpload">取消</button>
        <button class="btn btn-primary" type="submit" form="upload-content-form" :disabled="uploading || !file">
          <span v-if="uploading" class="spinner light"></span>
          <Icon v-else name="upload" :size="16" />
          {{ uploading ? '正在上传…' : '上传' }}
        </button>
      </template>
    </Modal>
  </div>
</template>

<style scoped>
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

.content-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(330px, 1fr));
  gap: 12px;
}

.content-skeleton {
  height: 96px;
  border-radius: var(--radius);
}

.file-card {
  display: flex;
  align-items: center;
  gap: 13px;
  padding: 14px 14px 14px 15px;
  background: #fff;
  border: 1px solid var(--line);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
  min-width: 0;
  transition: border-color 0.15s ease, box-shadow 0.15s ease;
}

.file-card:hover {
  border-color: #cbd8e8;
  box-shadow: 0 2px 4px rgba(15, 23, 42, 0.04), 0 16px 32px -26px rgba(15, 23, 42, 0.4);
}

.file-icon {
  display: grid;
  place-items: center;
  width: 48px;
  height: 56px;
  border-radius: 9px;
  background: linear-gradient(155deg, #eff6ff, #dbeafe);
  border: 1px solid var(--primary-border);
  color: var(--primary);
  flex: none;
}

.file-icon span {
  font-size: 11px;
  font-weight: 800;
  letter-spacing: 0.04em;
}

.file-main {
  flex: 1;
  min-width: 0;
}

.file-main h3 {
  font-size: 14px;
  font-weight: 700;
  line-height: 1.4;
}

.filename {
  margin-top: 1px;
  color: var(--muted);
  font-size: 11.5px;
}

.file-meta {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-top: 6px;
  color: var(--muted);
  font-size: 11px;
  flex-wrap: wrap;
}

.meta-sep {
  width: 3px;
  height: 3px;
  border-radius: 50%;
  background: var(--muted-2);
}

.file-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex: none;
}

.push-btn {
  min-height: 30px;
  padding: 4px 9px;
  font-size: 12px;
}

.assigned-tag {
  color: var(--primary);
  font-weight: 600;
}

.push-target {
  margin: 0;
  color: var(--text-2);
  font-size: 13px;
  line-height: 1.6;
}

.push-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  font-size: 12.5px;
  color: var(--muted);
}

.push-select-all {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  cursor: pointer;
  user-select: none;
}

.push-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  max-height: 320px;
  overflow: auto;
  padding: 2px;
}

.push-device {
  display: flex;
  align-items: center;
  gap: 9px;
  padding: 8px 10px;
  border: 1px solid var(--line);
  border-radius: 9px;
  background: #fbfdff;
  cursor: pointer;
}

.push-device-main {
  display: flex;
  flex-direction: column;
  gap: 1px;
  min-width: 0;
  flex: 1;
}

.push-device-main strong {
  font-size: 13px;
}

.push-device-main small {
  color: var(--muted);
  font-size: 11.5px;
}

.push-empty {
  padding: 18px;
  border: 1px dashed var(--line-strong);
  border-radius: 10px;
  color: var(--muted);
  text-align: center;
  font-size: 13px;
}

.file-actions .spinner {
  width: 15px;
  height: 15px;
  border-width: 2px;
}

.file-input {
  display: none;
}

.file-picker-wrap {
  display: block;
}

.file-picker {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 5px;
  padding: 26px 18px;
  border: 1.5px dashed var(--line-strong);
  border-radius: 11px;
  background: #fbfdff;
  color: var(--muted);
  text-align: center;
  cursor: pointer;
  transition: border-color 0.15s ease, background 0.15s ease;
}

.file-picker:hover {
  border-color: var(--primary);
  background: var(--primary-soft);
}

.picker-icon {
  display: grid;
  place-items: center;
  width: 42px;
  height: 42px;
  margin-bottom: 2px;
  border-radius: 11px;
  background: #fff;
  border: 1px solid var(--line);
  color: var(--primary);
}

.file-picker strong {
  color: var(--text-2);
  font-size: 13.5px;
  font-weight: 600;
}

.file-picker > span:last-child {
  font-size: 11.5px;
}

.chosen-file {
  display: flex;
  align-items: center;
  gap: 11px;
  padding: 11px 12px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: #f8fafc;
}

.chosen-icon {
  display: grid;
  place-items: center;
  width: 38px;
  height: 38px;
  border-radius: 9px;
  background: #fff;
  border: 1px solid var(--line);
  color: var(--primary);
  flex: none;
}

.chosen-copy {
  display: flex;
  flex-direction: column;
  gap: 1px;
  min-width: 0;
  flex: 1;
  line-height: 1.35;
}

.chosen-copy strong {
  font-size: 13px;
}

.chosen-copy small {
  color: var(--muted);
  font-size: 11px;
}

@media (max-width: 767px) {
  .content-grid {
    grid-template-columns: 1fr;
    gap: 10px;
  }

  .file-card {
    padding: 13px;
  }
}
</style>
