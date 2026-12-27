<script setup>
import { onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Icon from '../components/Icon.vue'
import { api, errorText } from '../api'
import { announcement, hasAnnouncement, loadAnnouncement } from '../announcement'
import { setUser } from '../session'

const route = useRoute()
const router = useRouter()

const username = ref('admin')
const password = ref('')
const error = ref('')
const submitting = ref(false)

onMounted(() => {
  loadAnnouncement({ force: true })
})

function safeRedirect() {
  const target = route.query.redirect
  if (typeof target === 'string' && target.startsWith('/') && !target.startsWith('//')) {
    return target
  }
  return '/'
}

async function submit() {
  if (submitting.value) return
  error.value = ''
  if (!username.value.trim()) {
    error.value = '请输入用户名'
    return
  }
  if (!password.value) {
    error.value = '请输入密码'
    return
  }

  submitting.value = true
  try {
    const data = await api.post(
      '/api/auth/login',
      { username: username.value.trim(), password: password.value },
      { skipAuthRedirect: true }
    )
    setUser((data && data.user) || username.value.trim(), (data && data.role) || 'admin')
    router.replace(safeRedirect())
  } catch (err) {
    error.value = errorText(err)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="login-page">
    <div class="login-glow glow-a"></div>
    <div class="login-glow glow-b"></div>

    <div class="login-wrap">
    <section v-if="hasAnnouncement()" class="announce-panel" aria-label="系统公告">
      <div class="announce-panel-head">
        <span class="announce-panel-icon"><Icon name="megaphone" :size="18" /></span>
        <div class="announce-panel-title">
          <strong>公告</strong>
          <small>系统公告栏</small>
        </div>
      </div>
      <div class="announce-html" v-html="announcement.html"></div>
    </section>

    <div class="login-card">
      <div class="login-brand">
        <span class="brand-mark"><Icon name="monitor" :size="22" /></span>
        <div class="brand-copy">
          <strong>PPT 集中控制</strong>
          <small>显示终端管理平台</small>
        </div>
      </div>

      <div class="login-heading">
        <h1>登录</h1>
        <p>管理员可管理终端与控制播放；游客仅可查看设备与地图。</p>
      </div>

      <div v-if="error" class="alert alert-error login-alert" role="alert">
        <Icon name="alert" :size="17" />
        <span>{{ error }}</span>
      </div>

      <form class="login-form" @submit.prevent="submit">
        <div class="field">
          <label for="login-username">用户名</label>
          <div class="input-wrap">
            <Icon name="user" :size="18" />
            <input
              id="login-username"
              v-model="username"
              class="input has-icon"
              type="text"
              name="username"
              autocomplete="username"
              placeholder="请输入用户名"
              :disabled="submitting"
            />
          </div>
        </div>

        <div class="field">
          <label for="login-password">密码</label>
          <div class="input-wrap">
            <Icon name="lock" :size="18" />
            <input
              id="login-password"
              v-model="password"
              class="input has-icon"
              type="password"
              name="password"
              autocomplete="current-password"
              placeholder="请输入密码"
              :disabled="submitting"
            />
          </div>
        </div>

        <button class="btn btn-primary btn-lg btn-block login-submit" type="submit" :disabled="submitting">
          <span v-if="submitting" class="spinner light"></span>
          <span>{{ submitting ? '正在登录…' : '登录' }}</span>
        </button>
      </form>

      <div class="login-hint">
        <Icon name="info" :size="15" />
        <span>默认账号：管理员 admin / admin，游客 guest / guest；管理员登录后可在“设置”中修改密码。</span>
      </div>

      <p class="login-foot">仅限内网使用 · PPT 集中控制</p>
    </div>
    </div>
  </div>
</template>

<style scoped>
.login-page {
  position: relative;
  min-height: 100vh;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 32px 18px;
  overflow: hidden;
  background: linear-gradient(160deg, #f8fbff 0%, #eef4fd 55%, #e8f0fb 100%);
}

.login-glow {
  position: absolute;
  border-radius: 50%;
  filter: blur(2px);
  pointer-events: none;
}

.glow-a {
  width: 520px;
  height: 520px;
  top: -220px;
  right: -140px;
  background: radial-gradient(circle, rgba(37, 99, 235, 0.16), rgba(37, 99, 235, 0) 68%);
}

.glow-b {
  width: 460px;
  height: 460px;
  bottom: -210px;
  left: -130px;
  background: radial-gradient(circle, rgba(14, 165, 233, 0.13), rgba(14, 165, 233, 0) 68%);
}

.login-wrap {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 18px;
  width: 100%;
}

.login-card {
  position: relative;
  width: min(424px, 100%);
  padding: 32px 32px 22px;
  background: rgba(255, 255, 255, 0.97);
  border: 1px solid rgba(226, 232, 240, 0.9);
  border-radius: 18px;
  box-shadow: 0 30px 70px -32px rgba(15, 23, 42, 0.38), 0 2px 8px rgba(15, 23, 42, 0.04);
}

.login-brand {
  display: flex;
  align-items: center;
  gap: 11px;
}

.brand-mark {
  display: grid;
  place-items: center;
  width: 44px;
  height: 44px;
  border-radius: 12px;
  color: #fff;
  background: linear-gradient(145deg, #3b82f6, #1d4ed8);
  box-shadow: 0 10px 22px -12px rgba(37, 99, 235, 0.9);
  flex: none;
}

.brand-copy {
  display: flex;
  flex-direction: column;
  line-height: 1.25;
}

.brand-copy strong {
  font-size: 17px;
  letter-spacing: 0.01em;
}

.brand-copy small {
  margin-top: 2px;
  color: var(--muted);
  font-size: 11.5px;
}

.login-heading {
  margin: 26px 0 20px;
}

.login-heading h1 {
  font-size: 23px;
  font-weight: 700;
  letter-spacing: -0.02em;
}

.login-heading p {
  margin-top: 5px;
  color: var(--muted);
  font-size: 13px;
}

.login-alert {
  margin-bottom: 16px;
}

.login-form {
  display: flex;
  flex-direction: column;
  gap: 15px;
}

.input-wrap {
  position: relative;
}

.input-wrap > .icon {
  position: absolute;
  left: 12px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--muted-2);
  pointer-events: none;
}

.input.has-icon {
  padding-left: 39px;
  min-height: 44px;
}

.login-submit {
  margin-top: 5px;
}

.login-hint {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  margin-top: 20px;
  padding: 10px 12px;
  border-radius: 9px;
  background: #f8fafc;
  border: 1px solid var(--line);
  color: var(--muted);
  font-size: 12px;
  line-height: 1.5;
}

.login-hint > .icon {
  margin-top: 1px;
  flex: none;
}

.login-foot {
  margin-top: 18px;
  text-align: center;
  color: var(--muted-2);
  font-size: 11.5px;
}

.announce-panel {
  width: min(560px, 100%);
  padding: 18px 22px 20px;
  background: rgba(255, 255, 255, 0.97);
  border: 1px solid rgba(226, 232, 240, 0.9);
  border-radius: 16px;
  box-shadow: 0 22px 55px -34px rgba(15, 23, 42, 0.34), 0 2px 8px rgba(15, 23, 42, 0.04);
}

.announce-panel-head {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 12px;
  padding-bottom: 11px;
  border-bottom: 1px solid var(--line);
}

.announce-panel-icon {
  display: grid;
  place-items: center;
  width: 34px;
  height: 34px;
  border-radius: 10px;
  background: #fef3c7;
  color: #b45309;
  flex: none;
}

.announce-panel-title {
  display: flex;
  flex-direction: column;
  line-height: 1.3;
}

.announce-panel-title strong {
  font-size: 15px;
}

.announce-panel-title small {
  color: var(--muted);
  font-size: 11.5px;
}

@media (max-width: 480px) {
  .login-card {
    padding: 26px 20px 18px;
    border-radius: 16px;
  }

  .login-heading {
    margin: 22px 0 18px;
  }
}
</style>
