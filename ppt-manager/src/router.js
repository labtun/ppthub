import { createRouter, createWebHistory } from 'vue-router'
import { checkSession, isAdmin, session } from './session'

const routes = [
  {
    path: '/login',
    name: 'login',
    component: () => import('./views/LoginView.vue'),
    meta: { public: true, title: '登录' }
  },
  {
    path: '/',
    name: 'devices',
    component: () => import('./views/DevicesView.vue'),
    meta: { title: '设备' }
  },
  {
    path: '/remote',
    name: 'remote',
    component: () => import('./views/RemoteView.vue'),
    meta: { title: '手机遥控', adminOnly: true }
  },
  {
    path: '/devices/:id',
    name: 'device-detail',
    component: () => import('./views/DeviceDetailView.vue'),
    meta: { title: '设备详情' }
  },
  {
    path: '/map',
    name: 'map',
    component: () => import('./views/MapView.vue'),
    meta: { title: '地图' }
  },
  {
    path: '/contents',
    name: 'contents',
    component: () => import('./views/ContentsView.vue'),
    meta: { title: '内容库', adminOnly: true }
  },
  {
    path: '/documents',
    name: 'documents',
    component: () => import('./views/DocumentsView.vue'),
    meta: { title: '远程文档', adminOnly: true }
  },
  {
    path: '/updates',
    name: 'updates',
    component: () => import('./views/UpdatesView.vue'),
    meta: { title: '客户端升级', adminOnly: true }
  },
  {
    path: '/settings',
    name: 'settings',
    component: () => import('./views/SettingsView.vue'),
    meta: { title: '设置', adminOnly: true }
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    redirect: '/'
  }
]

const router = createRouter({
  history: createWebHistory(),
  routes,
  scrollBehavior(to, from, savedPosition) {
    if (savedPosition) return savedPosition
    return { top: 0 }
  }
})

router.beforeEach(async (to) => {
  if (to.meta.public) {
    if (to.name === 'login' && session.checked && session.user) {
      return { name: 'devices' }
    }
    return true
  }

  const user = await checkSession()
  if (!user) {
    return {
      name: 'login',
      query: to.fullPath && to.fullPath !== '/' ? { redirect: to.fullPath } : {}
    }
  }
  if (to.meta.adminOnly && !isAdmin()) {
    return { name: 'devices' }
  }
  return true
})

router.afterEach((to) => {
  const page = to.meta.title ? `${to.meta.title} - PPT 集中控制` : 'PPT 集中控制'
  document.title = page
})

export default router
