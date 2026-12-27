<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Icon from './Icon.vue'
import Modal from './Modal.vue'
import { announcement, hasAnnouncement, loadAnnouncement } from '../announcement'
import { isAdmin, logout, roleLabel, session } from '../session'

const route = useRoute()
const router = useRouter()

const allNavItems = [
  { to: '/', label: '设备', icon: 'monitor', match: 'devices' },
  { to: '/remote', label: '遥控', icon: 'remote', match: 'remote' },
  { to: '/map', label: '地图', icon: 'map', match: 'map' },
  { to: '/contents', label: '内容库', icon: 'folder', match: 'contents' },
  { to: '/documents', label: '远程文档', icon: 'file', match: 'documents' },
  { to: '/updates', label: '客户端升级', icon: 'box', match: 'updates' },
  { to: '/settings', label: '设置', icon: 'settings', match: 'settings' }
]

// 游客只保留设备与地图入口。
const navItems = computed(() =>
  isAdmin() ? allNavItems : allNavItems.filter((item) => item.to === '/' || item.to === '/map')
)

const roleText = computed(() => roleLabel(session.role))

function isActive(item) {
  if (item.match === 'devices') {
    return route.name === 'devices' || route.name === 'device-detail'
  }
  return route.name === item.match
}

const userInitial = computed(() => {
  const name = session.user || 'admin'
  return name.slice(0, 1).toUpperCase()
})

const showAnnouncement = ref(false)
let announceTimer = null

onMounted(() => {
  loadAnnouncement({ force: true })
  announceTimer = setInterval(() => loadAnnouncement({ force: true }), 30000)
})

onBeforeUnmount(() => {
  if (announceTimer) {
    clearInterval(announceTimer)
    announceTimer = null
  }
})

async function handleLogout() {
  await logout()
  router.replace({ name: 'login' })
}
</script>

<template>
  <div class="shell">
    <aside class="sidebar">
      <RouterLink to="/" class="brand" aria-label="PPT 集中控制首页">
        <span class="brand-mark"><Icon name="monitor" :size="19" /></span>
        <span class="brand-copy">
          <strong>PPT 集中控制</strong>
          <small>显示终端管理</small>
        </span>
      </RouterLink>

      <nav class="side-nav" aria-label="主导航">
        <RouterLink
          v-for="item in navItems"
          :key="item.to"
          :to="item.to"
          class="nav-link"
          :class="{ active: isActive(item) }"
        >
          <Icon :name="item.icon" :size="19" />
          <span>{{ item.label }}</span>
        </RouterLink>
      </nav>

      <div class="side-foot">
        <div class="user-box">
          <span class="avatar">{{ userInitial }}</span>
          <span class="user-copy">
            <strong>{{ session.user || 'admin' }}</strong>
            <small>{{ roleText }}</small>
          </span>
        </div>
        <button class="logout-btn" type="button" @click="handleLogout">
          <Icon name="logout" :size="18" />
          <span>退出登录</span>
        </button>
      </div>
    </aside>

    <header class="topbar">
      <RouterLink to="/" class="topbar-brand">
        <span class="brand-mark small"><Icon name="monitor" :size="17" /></span>
        <span>PPT 集中控制</span>
      </RouterLink>
      <button class="icon-btn topbar-logout" type="button" aria-label="退出登录" @click="handleLogout">
        <Icon name="logout" :size="20" />
      </button>
    </header>

    <main class="main">
      <section v-if="hasAnnouncement()" class="announce-board" aria-label="公告">
        <button
          class="announce-flash"
          type="button"
          aria-label="查看公告"
          @click="showAnnouncement = true"
        >
          <span class="announce-flash-dot" aria-hidden="true"></span>
          <Icon name="megaphone" :size="16" />
          <span>公告</span>
          <span class="announce-flash-hint">点击查看</span>
        </button>
        <div class="announce-board-body announce-html" v-html="announcement.html"></div>
      </section>
      <slot />
    </main>

    <Modal :open="showAnnouncement" title="公告" width="640px" @close="showAnnouncement = false">
      <div class="announce-html" v-html="announcement.html"></div>
    </Modal>

    <nav class="bottom-nav" aria-label="移动端主导航">
      <RouterLink
        v-for="item in navItems"
        :key="item.to"
        :to="item.to"
        class="bottom-link"
        :class="{ active: isActive(item) }"
      >
        <Icon :name="item.icon" :size="21" />
        <span>{{ item.label }}</span>
      </RouterLink>
    </nav>
  </div>
</template>

<style scoped>
.shell {
  min-height: 100vh;
}

.sidebar {
  position: fixed;
  inset: 0 auto 0 0;
  z-index: 40;
  display: flex;
  flex-direction: column;
  width: 236px;
  padding: 22px 14px 16px;
  background: #fff;
  border-right: 1px solid var(--line);
}

.brand,
.topbar-brand {
  display: flex;
  align-items: center;
  gap: 10px;
  text-decoration: none;
  color: var(--text);
}

.brand {
  padding: 2px 8px 20px;
}

.brand-mark {
  display: grid;
  place-items: center;
  width: 38px;
  height: 38px;
  border-radius: 11px;
  color: #fff;
  background: linear-gradient(145deg, #3b82f6, #1d4ed8);
  box-shadow: 0 8px 18px -8px rgba(37, 99, 235, 0.8);
  flex: none;
}

.brand-mark.small {
  width: 30px;
  height: 30px;
  border-radius: 9px;
}

.brand-copy {
  display: flex;
  flex-direction: column;
  line-height: 1.25;
}

.brand-copy strong {
  font-size: 16px;
  letter-spacing: 0.01em;
}

.brand-copy small {
  margin-top: 2px;
  color: var(--muted);
  font-size: 11px;
}

.side-nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
  flex: 1;
}

.nav-link {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 10px 12px;
  border-radius: 9px;
  color: #475569;
  font-size: 14px;
  font-weight: 500;
  text-decoration: none;
  transition: background 0.15s ease, color 0.15s ease;
}

.nav-link:hover {
  background: #f1f5f9;
  color: var(--text);
}

.nav-link.active {
  background: var(--primary-soft);
  color: var(--primary);
}

.side-foot {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding-top: 14px;
  border-top: 1px solid var(--line);
}

.user-box {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 4px 8px 8px;
}

.avatar {
  display: grid;
  place-items: center;
  width: 34px;
  height: 34px;
  border-radius: 50%;
  background: #e2e8f0;
  color: #334155;
  font-weight: 700;
  font-size: 14px;
  flex: none;
}

.user-copy {
  display: flex;
  flex-direction: column;
  line-height: 1.25;
  min-width: 0;
}

.user-copy strong {
  font-size: 13px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.user-copy small {
  color: var(--muted);
  font-size: 11px;
}

.logout-btn {
  display: flex;
  align-items: center;
  gap: 10px;
  width: 100%;
  padding: 9px 12px;
  border: 0;
  border-radius: 8px;
  background: transparent;
  color: var(--muted);
  font: inherit;
  font-size: 13px;
  cursor: pointer;
  text-align: left;
}

.logout-btn:hover {
  background: #fef2f2;
  color: #b91c1c;
}

.topbar {
  display: none;
}

.main {
  margin-left: 236px;
  min-height: 100vh;
  padding: 28px 32px 44px;
}

.announce-board {
  margin-bottom: 16px;
  overflow: hidden;
  border: 1px solid #fde68a;
  border-radius: 12px;
  background: #fffdf5;
}

.announce-board-body {
  padding: 12px 16px 14px;
  border-top: 1px solid #fde68a;
  background: #fff;
}

.announce-flash {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  padding: 9px 14px;
  border: 0;
  border-radius: 0;
  background: linear-gradient(90deg, #fffbeb, #fef3c7);
  color: #92400e;
  font: inherit;
  font-size: 13px;
  font-weight: 600;
  text-align: left;
  cursor: pointer;
  animation: announce-pulse 1.6s ease-in-out infinite;
}

.announce-flash:hover {
  background: linear-gradient(90deg, #fef3c7, #fde68a);
}

.announce-flash-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: #f59e0b;
  flex: none;
  animation: announce-dot 1.6s ease-out infinite;
}

.announce-flash-hint {
  margin-left: auto;
  color: #b45309;
  font-size: 12px;
  font-weight: 500;
}

@keyframes announce-pulse {
  0%,
  100% {
    box-shadow: 0 0 0 0 rgba(245, 158, 11, 0);
  }
  50% {
    box-shadow: 0 0 0 4px rgba(245, 158, 11, 0.18);
  }
}

@keyframes announce-dot {
  0% {
    box-shadow: 0 0 0 0 rgba(245, 158, 11, 0.6);
  }
  70% {
    box-shadow: 0 0 0 8px rgba(245, 158, 11, 0);
  }
  100% {
    box-shadow: 0 0 0 0 rgba(245, 158, 11, 0);
  }
}

@media (prefers-reduced-motion: reduce) {
  .announce-flash,
  .announce-flash-dot {
    animation: none;
  }
}

.bottom-nav {
  display: none;
}

@media (max-width: 767px) {
  .sidebar {
    display: none;
  }

  .topbar {
    position: fixed;
    inset: 0 0 auto 0;
    z-index: 40;
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: calc(56px + env(safe-area-inset-top));
    padding: env(safe-area-inset-top) 16px 0;
    background: rgba(255, 255, 255, 0.94);
    border-bottom: 1px solid var(--line);
    backdrop-filter: blur(10px);
  }

  .topbar-brand {
    font-weight: 700;
    font-size: 15px;
    gap: 9px;
  }

  .topbar-logout {
    color: var(--muted);
  }

  .main {
    margin-left: 0;
    padding: calc(72px + env(safe-area-inset-top)) 14px calc(84px + env(safe-area-inset-bottom));
  }

  .bottom-nav {
    position: fixed;
    inset: auto 0 0 0;
    z-index: 40;
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(56px, 1fr));
    gap: 2px;
    padding: 6px 4px calc(6px + env(safe-area-inset-bottom));
    background: rgba(255, 255, 255, 0.97);
    border-top: 1px solid var(--line);
    backdrop-filter: blur(10px);
  }

  .bottom-link {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 3px;
    min-height: 50px;
    border-radius: 9px;
    color: #64748b;
    font-size: 10px;
    text-decoration: none;
    line-height: 1.1;
  }

  .bottom-link.active {
    color: var(--primary);
    background: var(--primary-soft);
  }

  .bottom-link span {
    white-space: nowrap;
  }
}

@media (min-width: 768px) and (max-width: 1023px) {
  .sidebar {
    width: 204px;
  }

  .main {
    margin-left: 204px;
    padding: 24px 22px 40px;
  }

  .brand-copy small {
    display: none;
  }
}
</style>
