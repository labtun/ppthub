<script setup>
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Icon from '../components/Icon.vue'
import Modal from '../components/Modal.vue'
import { api, errorText } from '../api'
import { formatDateTime, formatSize } from '../utils'
import { toast } from '../ui'

const route = useRoute()
const router = useRouter()

const devices = ref([])
const loadingDevices = ref(true)
const devicesError = ref('')
const selectedId = ref('')

const files = ref([])
const dir = ref('')
const loading = ref(false)
const loadError = ref('')
const busy = ref('')
const search = ref('')

const showRename = ref(false)
const renameTarget = ref(null)
const renameName = ref('')
const renameError = ref('')
const renaming = ref(false)

const selectedDevice = computed(
  () => devices.value.find((device) => device.id === selectedId.value) || null
)
const online = computed(() => Boolean(selectedDevice.value && selectedDevice.value.online))
const filteredFiles = computed(() => {
  const keyword = search.value.trim().toLowerCase()
  if (!keyword) return files.value
  return files.value.filter((file) =>
    String(file.name || '').toLowerCase().includes(keyword)
  )
})

async function loadDevices() {
  loadingDevices.value = true
  try {
    const data = await api.get('/api/devices')
    devices.value = Array.isArray(data && data.devices) ? data.devices : []
    devicesError.value = ''
    if (!selectedId.value || !devices.value.some((item) => item.id === selectedId.value)) {
      const wanted = String(route.query.device || '')
      const preferred =
        devices.value.find((item) => item.id === wanted) ||
        devices.value.find((item) => item.online) ||
        devices.value[0]
      selectedId.value = preferred ? preferred.id : ''
    }
  } catch (err) {
    devicesError.value = errorText(err)
  } finally {
    loadingDevices.value = false
  }
}

async function loadFiles() {
  if (!selectedId.value) {
    files.value = []
    return
  }
  if (!online.value) {
    files.value = []
    loadError.value = ''
    return
  }
  loading.value = true
  loadError.value = ''
  try {
    const data = await api.get(`/api/devices/${encodeURIComponent(selectedId.value)}/documents`)
    dir.value = (data && data.dir) || ''
    files.value = Array.isArray(data && data.files) ? data.files : []
  } catch (err) {
    loadError.value = errorText(err)
  } finally {
    loading.value = false
  }
}

async function refreshAll() {
  await loadDevices()
  await loadFiles()
}

watch(selectedId, (id) => {
  if (id && String(route.query.device || '') !== id) {
    router.replace({ query: { ...route.query, device: id } }).catch(() => {})
  }
  loadFiles()
})

onMounted(loadDevices)

function openRename(file) {
  renameTarget.value = file
  renameName.value = file.name
  renameError.value = ''
  showRename.value = true
}

function closeRename() {
  if (!renaming.value) showRename.value = false
}

async function saveRename() {
  if (renaming.value || !renameTarget.value || !selectedId.value) return
  const name = renameName.value.trim()
  if (!name) {
    renameError.value = '请输入新文件名'
    return
  }
  renaming.value = true
  renameError.value = ''
  try {
    await api.post(`/api/devices/${encodeURIComponent(selectedId.value)}/documents/rename`, {
      name: renameTarget.value.name,
      new_name: name
    })
    showRename.value = false
    toast(`已重命名为「${name}」`)
    await loadFiles()
  } catch (err) {
    renameError.value = errorText(err)
  } finally {
    renaming.value = false
  }
}

async function removeFile(file) {
  if (busy.value || !selectedId.value) return
  if (!window.confirm(`确定删除客户端文件「${file.name}」吗？删除后无法恢复。`)) return
  busy.value = `delete:${file.name}`
  try {
    await api.post(`/api/devices/${encodeURIComponent(selectedId.value)}/documents/delete`, {
      name: file.name
    })
    toast(`已删除「${file.name}」`)
    await loadFiles()
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    busy.value = ''
  }
}

async function importFile(file) {
  if (busy.value || !selectedId.value) return
  busy.value = `import:${file.name}`
  try {
    await api.post(`/api/devices/${encodeURIComponent(selectedId.value)}/documents/import`, {
      name: file.name
    })
    toast(`「${file.name}」已上传到内容库`)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    busy.value = ''
  }
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>远程文档</h1>
        <p class="subtitle">管理客户端 文档\ppt-rc 中的 PPT 文件：列出、重命名、删除或上传到内容库</p>
      </div>
      <div class="head-actions">
        <button
          class="btn btn-secondary"
          type="button"
          :disabled="!selectedId || loading"
          @click="refreshAll"
        >
          <Icon name="refresh" :size="17" />
          刷新
        </button>
      </div>
    </div>

    <div v-if="devicesError" class="alert alert-error" role="alert">
      <Icon name="alert" :size="17" />
      <span>设备列表读取失败：{{ devicesError }}</span>
      <button class="inline-link" type="button" @click="loadDevices">重试</button>
    </div>

    <div class="doc-toolbar">
      <label class="toolbar-field">
        <span class="field-label">选择设备</span>
        <select v-model="selectedId" class="select" :disabled="loadingDevices || !devices.length">
          <option v-if="!devices.length" value="">
            {{ loadingDevices ? '正在加载设备…' : '暂无已登记设备' }}
          </option>
          <option v-for="item in devices" :key="item.id" :value="item.id">
            {{ item.name || '未命名设备' }}（{{ item.online ? '在线' : '离线' }}）
          </option>
        </select>
      </label>
      <div v-if="selectedDevice" class="dir-chip">
        <span class="badge badge-gray">文档\ppt-rc</span>
        <code v-if="dir" class="dir-path">{{ dir }}</code>
      </div>
    </div>

    <div v-if="selectedDevice && !online" class="alert alert-warn">
      <Icon name="alert" :size="17" />
      <span>设备当前离线，无法读取或管理其 文档\ppt-rc 文件，请先通过 WOL 唤醒并等待设备上线。</span>
    </div>

    <div v-if="!devices.length && !loadingDevices" class="empty-state">
      <span class="empty-icon"><Icon name="monitor" :size="26" /></span>
      <h3>还没有设备</h3>
      <p>请先在设备页添加终端设备并完成注册。</p>
    </div>

    <section v-else class="card">
      <div class="card-header">
        <h2>文档文件</h2>
        <div class="header-actions">
          <div class="search-box">
            <Icon name="search" :size="15" class="search-icon" />
            <input
              v-model="search"
              class="input search-input"
              type="search"
              placeholder="搜索文件名…"
              aria-label="搜索文档"
              :disabled="!online"
            />
          </div>
        </div>
      </div>
      <div class="card-body">
        <div v-if="loadError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ loadError }}</span>
          <button class="inline-link" type="button" @click="loadFiles">重试</button>
        </div>
        <div v-else-if="loading" class="doc-hint">正在读取客户端 文档\ppt-rc 目录…</div>
        <div v-else-if="!online" class="doc-hint">设备上线后点击“刷新”读取文件列表。</div>
        <div v-else-if="!files.length" class="doc-hint">
          客户端 文档\ppt-rc 中暂无 ppt / pptx 文件，可在内容库页面对该设备执行“下发”。
        </div>
        <div v-else-if="!filteredFiles.length" class="doc-hint">没有匹配“{{ search }}”的文件。</div>
        <div v-else class="doc-list">
          <div v-for="file in filteredFiles" :key="file.path" class="doc-row">
            <span class="doc-icon"><Icon name="file" :size="18" /></span>
            <div class="doc-main">
              <strong class="truncate" :title="file.path">{{ file.name }}</strong>
              <small>{{ formatSize(file.size) }} · 修改于 {{ formatDateTime(file.modified_at) }}</small>
            </div>
            <div class="doc-actions">
              <button
                class="btn btn-secondary btn-sm"
                type="button"
                :disabled="Boolean(busy)"
                @click="openRename(file)"
              >
                <Icon name="pencil" :size="14" />
                重命名
              </button>
              <button
                class="btn btn-secondary btn-sm"
                type="button"
                :disabled="Boolean(busy)"
                @click="importFile(file)"
              >
                <span v-if="busy === `import:${file.name}`" class="spinner"></span>
                <Icon v-else name="upload" :size="14" />
                上传到内容库
              </button>
              <button
                class="btn btn-danger-outline btn-sm"
                type="button"
                :disabled="Boolean(busy)"
                @click="removeFile(file)"
              >
                <span v-if="busy === `delete:${file.name}`" class="spinner"></span>
                <Icon v-else name="trash" :size="14" />
                删除
              </button>
            </div>
          </div>
        </div>
      </div>
    </section>

    <Modal :open="showRename" title="重命名客户端文件" :dismissible="!renaming" @close="closeRename">
      <form id="rename-doc-form" class="form-stack" @submit.prevent="saveRename">
        <div class="field">
          <span class="field-label">原文件名</span>
          <code class="old-name">{{ renameTarget && renameTarget.name }}</code>
        </div>
        <div class="field">
          <label for="rename-doc-name">新文件名</label>
          <input
            id="rename-doc-name"
            v-model="renameName"
            class="input mono"
            type="text"
            maxlength="200"
            :disabled="renaming"
          />
          <span class="hint">仅修改客户端 文档\ppt-rc 中的文件名，需以 .ppt 或 .pptx 结尾。</span>
        </div>
        <div v-if="renameError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ renameError }}</span>
        </div>
      </form>
      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="renaming" @click="closeRename">
          取消
        </button>
        <button
          class="btn btn-primary"
          type="submit"
          form="rename-doc-form"
          :disabled="renaming || !renameName.trim()"
        >
          <span v-if="renaming" class="spinner light"></span>
          <Icon v-else name="check" :size="16" />
          {{ renaming ? '保存中…' : '保存' }}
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

.doc-toolbar {
  display: flex;
  align-items: flex-end;
  gap: 14px;
  flex-wrap: wrap;
  margin-bottom: 14px;
}

.toolbar-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 240px;
}

.dir-chip {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  padding-bottom: 7px;
}

.dir-path {
  color: var(--muted);
  font-size: 12px;
  word-break: break-all;
}

.search-box {
  position: relative;
  display: flex;
  align-items: center;
}

.search-icon {
  position: absolute;
  left: 10px;
  color: var(--muted-2);
  pointer-events: none;
}

.search-box .search-input {
  width: 220px;
  min-height: 34px;
  padding: 6px 10px 6px 30px;
}

.doc-hint {
  padding: 18px 4px;
  color: var(--muted);
  font-size: 13px;
  text-align: center;
}

.doc-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.doc-row {
  display: flex;
  align-items: center;
  gap: 11px;
  padding: 10px 12px;
  border: 1px solid var(--line);
  border-radius: 10px;
  background: #fbfdff;
  flex-wrap: wrap;
}

.doc-icon {
  display: grid;
  place-items: center;
  width: 34px;
  height: 38px;
  border-radius: 8px;
  border: 1px solid var(--primary-border);
  background: linear-gradient(155deg, #eff6ff, #dbeafe);
  color: var(--primary);
  flex: none;
}

.doc-main {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
  flex: 1 1 220px;
}

.doc-main strong {
  font-size: 13.5px;
}

.doc-main small {
  color: var(--muted);
  font-size: 11.5px;
}

.doc-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.doc-actions .spinner {
  width: 14px;
  height: 14px;
  border-width: 2px;
}

.old-name {
  display: inline-block;
  padding: 5px 8px;
  border-radius: 6px;
  background: #f1f5f9;
  color: var(--text-2);
  font-size: 12.5px;
  word-break: break-all;
}

@media (max-width: 767px) {
  .doc-toolbar {
    flex-direction: column;
    align-items: stretch;
  }

  .search-box .search-input {
    width: 100%;
  }

  .card-header {
    flex-wrap: wrap;
    gap: 8px;
  }

  .doc-actions {
    width: 100%;
  }

  .doc-actions .btn {
    flex: 1 1 auto;
  }
}
</style>
