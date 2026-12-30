<script setup>
import { computed, nextTick, onMounted, ref } from 'vue'
import Icon from '../components/Icon.vue'
import Modal from '../components/Modal.vue'
import { api, errorText } from '../api'
import { formatDateTime, formatSize } from '../utils'
import { toast } from '../ui'

const updates = ref([])
const loading = ref(true)
const loadError = ref('')

const showUpload = ref(false)
const fileInput = ref(null)
const file = ref(null)
const version = ref('')
const uploadError = ref('')
const uploading = ref(false)
const deletingId = ref('')
const restarting = ref(false)

const totalSize = computed(() =>
  updates.value.reduce((sum, item) => sum + (Number(item.size) || 0), 0)
)

async function loadUpdates(silent = false) {
  if (!silent) loading.value = true
  try {
    const data = await api.get('/api/client-updates')
    updates.value = Array.isArray(data && data.updates) ? data.updates : []
    loadError.value = ''
  } catch (err) {
    loadError.value = errorText(err)
  } finally {
    loading.value = false
  }
}

onMounted(() => loadUpdates())

function openUpload() {
  file.value = null
  version.value = ''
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

async function uploadUpdate() {
  if (uploading.value) return
  uploadError.value = ''
  if (!version.value.trim()) {
    uploadError.value = '请填写版本号'
    return
  }
  if (!file.value) {
    uploadError.value = '请选择升级包文件'
    return
  }

  uploading.value = true
  try {
    const form = new FormData()
    form.append('version', version.value.trim())
    form.append('file', file.value)
    const created = await api.post('/api/client-updates', form)
    showUpload.value = false
    toast(`客户端版本 ${(created && created.version) || version.value.trim()} 已上传`)
    await loadUpdates(true)
  } catch (err) {
    uploadError.value = errorText(err)
  } finally {
    uploading.value = false
  }
}

async function removeUpdate(item) {
  if (deletingId.value) return
  if (!window.confirm(`确定删除版本 ${item.version}（${item.filename}）吗？`)) return

  deletingId.value = item.id
  try {
    await api.delete(`/api/client-updates/${encodeURIComponent(item.id)}`)
    toast('升级包已删除')
    await loadUpdates(true)
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    deletingId.value = ''
  }
}

async function restartOnlineClients() {
  if (restarting.value) return
  restarting.value = true
  try {
    const data = await api.get('/api/devices')
    const online = (Array.isArray(data && data.devices) ? data.devices : []).filter((item) => item.online)
    if (!online.length) {
      toast('当前没有在线客户端', 'error')
      return
    }
    if (
      !window.confirm(
        `将向 ${online.length} 台在线终端发送“重启客户端”指令，已下载的升级包会在重启时应用。继续？`
      )
    ) {
      return
    }
    const result = await api.post('/api/devices/batch', {
      action: 'restart_client',
      ids: online.map((item) => item.id)
    })
    const sent = Number(result && result.sent) || 0
    const failed = Number(result && result.failed) || 0
    if (sent > 0) toast(`已向 ${sent} 台设备发送重启客户端指令`)
    if (failed > 0) {
      const first = (result && result.results ? result.results : []).find((item) => !item.ok)
      toast(`${failed} 台设备失败${first && first.error ? `：${first.error}` : ''}`, 'error')
    }
  } catch (err) {
    toast(errorText(err), 'error')
  } finally {
    restarting.value = false
  }
}

function downloadUrl(item) {
  return `/api/client-updates/${encodeURIComponent(item.id)}/file`
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>客户端升级</h1>
        <p class="subtitle">
          {{ updates.length ? `共 ${updates.length} 个升级包，合计 ${formatSize(totalSize)}` : '上传客户端安装包，由终端按需下载更新' }}
        </p>
      </div>
      <div class="head-actions">
        <button class="btn btn-secondary" type="button" :disabled="loading" @click="loadUpdates()">
          <Icon name="refresh" :size="17" />
          刷新
        </button>
        <button class="btn btn-secondary" type="button" :disabled="restarting" @click="restartOnlineClients">
          <span v-if="restarting" class="spinner"></span>
          <Icon v-else name="restart" :size="17" />
          重启在线客户端
        </button>
        <button class="btn btn-primary" type="button" @click="openUpload">
          <Icon name="upload" :size="17" />
          上传升级包
        </button>
      </div>
    </div>

    <div class="alert alert-info update-note">
      <Icon name="info" :size="17" />
      <div class="update-steps">
        <strong>如何让客户端升级到新版本：</strong>
        <ol>
          <li>
            上传新版本升级包（取 <code>dist/client/</code> 目录内容压缩为 zip，根目录直接是
            <code>PptClient.exe</code> 等文件），版本号须与包内程序版本一致（纯数字，如
            <code>1.0.2</code>），且高于终端当前的客户端版本。
          </li>
          <li>在线终端收到更新信息后自动下载；离线终端下次上线后自动下载。</li>
          <li>
            下载完成后，到「设备」列表进入对应设备，在“设备控制 → 电源与维护”中逐个点击“重启客户端”（或直接点击上方“重启在线客户端”批量重启），客户端才会重启并替换为新版本；1.0.2 及以上客户端在重启电脑或重新打开客户端时也会自动应用已下载的更新，更早的旧客户端必须手动重启一次。
          </li>
        </ol>
        <span class="update-steps-note">更新失败时客户端会继续使用旧版本，清理修复后可重新上传同版本号的升级包。</span>
      </div>
    </div>

    <div v-if="loadError" class="alert alert-error" role="alert">
      <Icon name="alert" :size="17" />
      <span>升级包列表读取失败：{{ loadError }}</span>
      <button class="inline-link" type="button" @click="loadUpdates()">重试</button>
    </div>

    <div v-if="loading" class="update-list" aria-label="正在加载升级包">
      <div v-for="n in 4" :key="n" class="skeleton update-skeleton"></div>
    </div>

    <div v-else-if="!updates.length" class="empty-state">
      <span class="empty-icon"><Icon name="box" :size="26" /></span>
      <h3>还没有客户端升级包</h3>
      <p>上传 PptClient 安装包并标注版本号，客户端连接后可获取更新。</p>
      <button class="btn btn-primary" type="button" @click="openUpload">
        <Icon name="upload" :size="17" />
        上传第一个升级包
      </button>
    </div>

    <div v-else class="update-list">
      <article v-for="item in updates" :key="item.id" class="update-card">
        <div class="update-badge">
          <Icon name="box" :size="19" />
          <span>v{{ item.version }}</span>
        </div>
        <div class="update-main">
          <h3 class="truncate" :title="item.filename">{{ item.filename }}</h3>
          <div class="update-meta">
            <span>版本 {{ item.version }}</span>
            <span class="meta-sep"></span>
            <span>{{ formatSize(item.size) }}</span>
            <span class="meta-sep"></span>
            <span>上传于 {{ formatDateTime(item.created_at) }}</span>
          </div>
        </div>
        <div class="file-actions">
          <a
            class="icon-btn"
            :href="downloadUrl(item)"
            :title="`下载 ${item.filename}`"
            :aria-label="`下载版本 ${item.version}`"
          >
            <Icon name="download" :size="18" />
          </a>
          <button
            class="icon-btn danger"
            type="button"
            :disabled="deletingId === item.id"
            :title="`删除版本 ${item.version}`"
            :aria-label="`删除版本 ${item.version}`"
            @click="removeUpdate(item)"
          >
            <span v-if="deletingId === item.id" class="spinner"></span>
            <Icon v-else name="trash" :size="18" />
          </button>
        </div>
      </article>
    </div>

    <Modal :open="showUpload" title="上传客户端升级包" :dismissible="!uploading" @close="closeUpload">
      <form id="upload-update-form" class="form-stack" @submit.prevent="uploadUpdate">
        <div class="field">
          <label for="update-version">版本号<span class="req">*</span></label>
          <input
            id="update-version"
            v-model="version"
            class="input"
            type="text"
            maxlength="40"
            placeholder="例如：1.0.2"
            :disabled="uploading"
          />
          <span class="hint">版本号需与客户端程序版本一致（纯数字，如 1.0.2），且高于终端当前版本，客户端才会下载更新。</span>
        </div>

        <div class="field">
          <span class="field-label">升级包文件<span class="req">*</span></span>
          <input
            id="update-file"
            ref="fileInput"
            class="file-input"
            type="file"
            accept=".zip,.7z,.rar,.exe,.msi"
            :disabled="uploading"
            @change="onFileChange"
          />

          <div v-if="!file" class="file-picker-wrap">
            <label class="file-picker" for="update-file">
              <span class="picker-icon"><Icon name="upload" :size="22" /></span>
              <strong>选择升级包</strong>
              <span>通常为 .zip 压缩包，也可以是安装程序</span>
            </label>
          </div>

          <div v-else class="chosen-file">
            <span class="chosen-icon"><Icon name="box" :size="20" /></span>
            <span class="chosen-copy">
              <strong class="truncate" :title="file.name">{{ file.name }}</strong>
              <small>{{ formatSize(file.size) }}</small>
            </span>
            <button class="btn btn-ghost btn-sm" type="button" :disabled="uploading" @click="chooseAgain">
              重新选择
            </button>
          </div>
        </div>

        <div v-if="uploadError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ uploadError }}</span>
        </div>
      </form>

      <template #footer>
        <button class="btn btn-secondary" type="button" :disabled="uploading" @click="closeUpload">取消</button>
        <button
          class="btn btn-primary"
          type="submit"
          form="upload-update-form"
          :disabled="uploading || !file"
        >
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

.update-note {
  margin-bottom: 14px;
}

.update-steps {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.update-steps ol {
  margin: 2px 0 0;
  padding-left: 18px;
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.update-steps code {
  padding: 1px 5px;
  border-radius: 4px;
  background: rgba(15, 23, 42, 0.06);
  font-size: 12px;
}

.update-steps-note {
  color: var(--muted);
  font-size: 12px;
}

.update-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.update-skeleton {
  height: 82px;
  border-radius: var(--radius);
}

.update-card {
  display: flex;
  align-items: center;
  gap: 14px;
  padding: 14px 15px;
  background: #fff;
  border: 1px solid var(--line);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
  min-width: 0;
  transition: border-color 0.15s ease, box-shadow 0.15s ease;
}

.update-card:hover {
  border-color: #cbd8e8;
  box-shadow: 0 2px 4px rgba(15, 23, 42, 0.04), 0 16px 32px -26px rgba(15, 23, 42, 0.4);
}

.update-badge {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 3px;
  width: 68px;
  height: 54px;
  border-radius: 9px;
  background: var(--primary-soft);
  border: 1px solid var(--primary-border);
  color: var(--primary);
  flex: none;
}

.update-badge span {
  max-width: 62px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 10.5px;
  font-weight: 700;
}

.update-main {
  flex: 1;
  min-width: 0;
}

.update-main h3 {
  font-size: 14px;
  font-weight: 700;
  line-height: 1.4;
}

.update-meta {
  display: flex;
  align-items: center;
  gap: 7px;
  margin-top: 4px;
  color: var(--muted);
  font-size: 11.5px;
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
  gap: 2px;
  flex: none;
}

.file-actions .spinner {
  width: 15px;
  height: 15px;
  border-width: 2px;
}

.file-input {
  display: none;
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
  .update-card {
    gap: 11px;
    padding: 12px;
  }

  .update-badge {
    width: 58px;
    height: 52px;
  }

  .update-meta {
    gap: 5px;
  }
}
</style>
