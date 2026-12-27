<script setup>
import { useRoute } from 'vue-router'
import AppShell from './components/AppShell.vue'
import Toasts from './components/Toasts.vue'
import { session } from './session'

const route = useRoute()
</script>

<template>
  <RouterView v-if="route.meta.public" />
  <AppShell v-else-if="session.user">
    <RouterView />
  </AppShell>
  <div v-else class="boot-screen" aria-label="正在加载">
    <div class="boot-mark">PPT</div>
    <span class="spinner"></span>
  </div>
  <Toasts />
</template>
