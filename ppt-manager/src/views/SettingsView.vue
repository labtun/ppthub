<script setup>
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import Icon from '../components/Icon.vue'
import { api, errorText } from '../api'
import { setAnnouncement } from '../announcement'
import { logout, session } from '../session'
import { toast } from '../ui'

const router = useRouter()

const system = ref(null)
const loading = ref(true)
const loadError = ref('')

const oldPassword = ref('')
const newPassword = ref('')
const confirmPassword = ref('')
const passwordError = ref('')
const savingPassword = ref(false)

const announcementDraft = ref('')
const savedAnnouncement = ref('')
const announcementSaving = ref(false)
const announcementError = ref('')
const announcementDirty = computed(() => announcementDraft.value !== savedAnnouncement.value)

const userInitial = computed(() => (session.user || 'admin').slice(0, 1).toUpperCase())

async function loadSystem() {
  loading.value = true
  try {
    system.value = await api.get('/api/system')
    loadError.value = ''
  } catch (err) {
    loadError.value = errorText(err)
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  loadSystem()
  loadAnnouncementDraft()
})

async function loadAnnouncementDraft() {
  try {
    const data = await api.get('/api/announcement')
    const html = (data && data.html) || ''
    savedAnnouncement.value = html
    if (!announcementDirty.value) announcementDraft.value = html
    announcementError.value = ''
  } catch (err) {
    announcementError.value = errorText(err)
  }
}

async function saveAnnouncement() {
  if (announcementSaving.value) return
  announcementError.value = ''
  if (new TextEncoder().encode(announcementDraft.value).length > 64 * 1024) {
    announcementError.value = '公告内容不能超过 64 KB'
    return
  }
  announcementSaving.value = true
  try {
    const data = await api.put('/api/announcement', { html: announcementDraft.value })
    const html = data && typeof data.html === 'string' ? data.html : announcementDraft.value
    savedAnnouncement.value = html
    announcementDraft.value = html
    setAnnouncement(html)
    toast(html.trim() ? '公告已保存' : '公告已清空')
  } catch (err) {
    announcementError.value = errorText(err)
  } finally {
    announcementSaving.value = false
  }
}

async function changePassword() {
  if (savingPassword.value) return
  passwordError.value = ''

  if (!oldPassword.value) {
    passwordError.value = '请输入原密码'
    return
  }
  if (newPassword.value.length < 4) {
    passwordError.value = '新密码至少 4 位'
    return
  }
  if (newPassword.value !== confirmPassword.value) {
    passwordError.value = '两次输入的新密码不一致'
    return
  }

  savingPassword.value = true
  try {
    await api.put('/api/auth/password', {
      old_password: oldPassword.value,
      new_password: newPassword.value
    })
    oldPassword.value = ''
    newPassword.value = ''
    confirmPassword.value = ''
    toast('管理员密码已更新')
  } catch (err) {
    passwordError.value = errorText(err)
  } finally {
    savingPassword.value = false
  }
}

async function handleLogout() {
  if (!window.confirm('确定退出登录吗？')) return
  await logout()
  router.replace({ name: 'login' })
}
</script>

<template>
  <div class="page">
    <div class="page-head">
      <div>
        <h1>设置</h1>
        <p class="subtitle">查看服务端信息、修改管理员密码或退出登录</p>
      </div>
      <div class="head-actions">
        <button class="btn btn-secondary" type="button" :disabled="loading" @click="loadSystem">
          <span v-if="loading" class="spinner"></span>
          <Icon v-else name="refresh" :size="17" />
          刷新信息
        </button>
      </div>
    </div>

    <div v-if="loadError" class="alert alert-error settings-alert" role="alert">
      <Icon name="alert" :size="17" />
      <span>服务端信息读取失败：{{ loadError }}</span>
      <button class="inline-link" type="button" @click="loadSystem">重试</button>
    </div>

    <div class="stats-grid settings-stats">
      <div class="stat-card">
        <div class="stat-top">
          <span>服务端版本</span>
          <span class="stat-icon blue"><Icon name="server" :size="16" /></span>
        </div>
        <strong class="stat-value text">{{ system ? system.version || '—' : '—' }}</strong>
        <span class="stat-sub">PPT 集中控制服务</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>设备总数</span>
          <span class="stat-icon"><Icon name="monitor" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system ? system.device_count ?? 0 : '—' }}</strong>
        <span class="stat-sub">已登记终端</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>在线设备</span>
          <span class="stat-icon green"><Icon name="wifi" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system ? system.online_count ?? 0 : '—' }}</strong>
        <span class="stat-sub">长连接正常</span>
      </div>
      <div class="stat-card">
        <div class="stat-top">
          <span>内容文件</span>
          <span class="stat-icon gray"><Icon name="folder" :size="16" /></span>
        </div>
        <strong class="stat-value">{{ system && system.content_count != null ? system.content_count : '—' }}</strong>
        <span class="stat-sub">内容库中的 PPT</span>
      </div>
    </div>

    <div class="settings-grid">
      <section class="card">
        <div class="card-header">
          <h2>管理员账号</h2>
          <span class="badge badge-blue">已登录</span>
        </div>
        <div class="card-body">
          <div class="account-box">
            <span class="account-avatar">{{ userInitial }}</span>
            <span class="account-copy">
              <strong>{{ session.user || 'admin' }}</strong>
              <small>管理员 · 单账号模式</small>
            </span>
          </div>

          <dl class="info-list account-info">
            <div class="info-row">
              <dt>服务端版本</dt>
              <dd>{{ system ? system.version || '—' : '—' }}</dd>
            </div>
            <div class="info-row">
              <dt>当前设备 / 在线</dt>
              <dd>
                {{ system ? `${system.device_count ?? 0} / ${system.online_count ?? 0}` : '—' }}
              </dd>
            </div>
            <div class="info-row">
              <dt>会话方式</dt>
              <dd>HttpOnly Cookie</dd>
            </div>
          </dl>

          <div class="alert alert-info account-note">
            <Icon name="info" :size="16" />
            <span>管理端仅在内网使用，请勿将服务端端口暴露到公网。</span>
          </div>

          <button class="btn btn-danger-outline btn-block logout-action" type="button" @click="handleLogout">
            <Icon name="logout" :size="17" />
            退出登录
          </button>
        </div>
      </section>

      <section class="card">
        <div class="card-header">
          <h2>修改管理员密码</h2>
          <span class="badge badge-gray">至少 4 位</span>
        </div>
        <div class="card-body">
          <form class="form-stack" autocomplete="off" @submit.prevent="changePassword">
            <div class="field">
              <label for="old-password">原密码</label>
              <input
                id="old-password"
                v-model="oldPassword"
                class="input"
                type="password"
                autocomplete="current-password"
                placeholder="请输入当前密码"
                :disabled="savingPassword"
              />
            </div>
            <div class="field">
              <label for="new-password">新密码</label>
              <input
                id="new-password"
                v-model="newPassword"
                class="input"
                type="password"
                autocomplete="new-password"
                placeholder="请输入新密码"
                :disabled="savingPassword"
              />
            </div>
            <div class="field">
              <label for="confirm-password">确认新密码</label>
              <input
                id="confirm-password"
                v-model="confirmPassword"
                class="input"
                type="password"
                autocomplete="new-password"
                placeholder="请再次输入新密码"
                :disabled="savingPassword"
              />
            </div>

            <div v-if="passwordError" class="alert alert-error" role="alert">
              <Icon name="alert" :size="17" />
              <span>{{ passwordError }}</span>
            </div>

            <button class="btn btn-primary btn-block" type="submit" :disabled="savingPassword">
              <span v-if="savingPassword" class="spinner light"></span>
              <Icon v-else name="lock" :size="16" />
              {{ savingPassword ? '正在保存…' : '保存新密码' }}
            </button>
            <p class="hint">修改密码不会中断当前登录会话，下次登录请使用新密码。</p>
          </form>
        </div>
      </section>
    </div>

    <section class="card announce-settings">
      <div class="card-header">
        <h2>首页公告</h2>
        <span class="badge" :class="savedAnnouncement.trim() ? 'badge-blue' : 'badge-gray'">
          {{ savedAnnouncement.trim() ? '展示中' : '未设置' }}
        </span>
      </div>
      <div class="card-body">
        <div class="field">
          <label for="announcement-html">公告内容（HTML 片段）</label>
          <textarea
            id="announcement-html"
            v-model="announcementDraft"
            class="textarea mono announce-textarea"
            spellcheck="false"
            placeholder="例如：<h3>通知</h3><p>今晚 18:00 停机维护。</p>"
            :disabled="announcementSaving"
          ></textarea>
          <span class="hint">
            显示在未登录的登录首页；已登录用户在页面顶部看到闪烁的公告入口，点击查看。支持任意 HTML 片段，留空保存即关闭公告。
          </span>
        </div>

        <div v-if="announcementError" class="alert alert-error" role="alert">
          <Icon name="alert" :size="17" />
          <span>{{ announcementError }}</span>
        </div>

        <div class="announce-actions">
          <button
            class="btn btn-primary"
            type="button"
            :disabled="announcementSaving || !announcementDirty"
            @click="saveAnnouncement"
          >
            <span v-if="announcementSaving" class="spinner light"></span>
            <Icon v-else name="check" :size="16" />
            {{ announcementSaving ? '正在保存…' : '保存公告' }}
          </button>
          <span v-if="announcementDirty" class="hint">有未保存的修改</span>
        </div>

        <div v-if="announcementDraft.trim()" class="announce-preview">
          <span class="announce-preview-label">效果预览</span>
          <div class="announce-html" v-html="announcementDraft"></div>
        </div>
      </div>
    </section>
  </div>
</template>

<style scoped>
.settings-alert {
  margin-bottom: 14px;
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

.settings-stats {
  margin-bottom: 18px;
}

.settings-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 16px;
  align-items: start;
}

.account-box {
  display: flex;
  align-items: center;
  gap: 11px;
  padding-bottom: 14px;
}

.account-avatar {
  display: grid;
  place-items: center;
  width: 44px;
  height: 44px;
  border-radius: 50%;
  background: var(--primary-soft);
  border: 1px solid var(--primary-border);
  color: var(--primary);
  font-size: 17px;
  font-weight: 700;
  flex: none;
}

.account-copy {
  display: flex;
  flex-direction: column;
  line-height: 1.35;
}

.account-copy strong {
  font-size: 14px;
}

.account-copy small {
  color: var(--muted);
  font-size: 11.5px;
}

.account-info {
  border-top: 1px solid var(--line);
}

.account-note {
  margin-top: 14px;
  font-size: 12px;
}

.logout-action {
  margin-top: 14px;
}

.announce-settings {
  margin-top: 16px;
}

.announce-textarea {
  min-height: 150px;
}

.announce-actions {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-top: 14px;
}

.announce-preview {
  margin-top: 16px;
  padding: 12px 14px;
  border: 1px dashed var(--line-strong);
  border-radius: 10px;
  background: #fbfdff;
}

.announce-preview-label {
  display: block;
  margin-bottom: 8px;
  color: var(--muted);
  font-size: 11.5px;
  font-weight: 600;
}

@media (max-width: 900px) {
  .settings-grid {
    grid-template-columns: 1fr;
  }
}

@media (max-width: 767px) {
  .settings-stats {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
