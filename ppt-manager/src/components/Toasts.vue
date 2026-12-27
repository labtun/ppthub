<script setup>
import Icon from './Icon.vue'
import { dismissToast, toasts } from '../ui'
</script>

<template>
  <div class="toast-stack" aria-live="polite" aria-atomic="false">
    <TransitionGroup name="toast">
      <div v-for="item in toasts" :key="item.id" class="toast" :class="`toast-${item.type}`">
        <span class="toast-symbol">
          <Icon :name="item.type === 'error' ? 'alert' : 'check'" :size="17" />
        </span>
        <span class="toast-message">{{ item.message }}</span>
        <button class="toast-close" type="button" aria-label="关闭提示" @click="dismissToast(item.id)">
          <Icon name="x" :size="15" />
        </button>
      </div>
    </TransitionGroup>
  </div>
</template>

<style scoped>
.toast-stack {
  position: fixed;
  right: 20px;
  bottom: 20px;
  z-index: 1000;
  display: flex;
  flex-direction: column;
  gap: 10px;
  max-width: min(380px, calc(100vw - 32px));
  pointer-events: none;
}

.toast {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  padding: 12px 12px 12px 14px;
  border-radius: 10px;
  background: #0f172a;
  color: #f8fafc;
  box-shadow: 0 16px 40px -12px rgba(15, 23, 42, 0.5);
  font-size: 14px;
  line-height: 1.45;
  pointer-events: auto;
}

.toast-symbol {
  display: grid;
  place-items: center;
  width: 22px;
  height: 22px;
  border-radius: 50%;
  background: rgba(255, 255, 255, 0.12);
  color: #86efac;
  flex: none;
}

.toast-error .toast-symbol {
  color: #fca5a5;
}

.toast-message {
  flex: 1;
  padding-top: 1px;
  word-break: break-word;
}

.toast-close {
  border: 0;
  background: transparent;
  color: rgba(248, 250, 252, 0.65);
  padding: 2px;
  margin-top: 1px;
  cursor: pointer;
  border-radius: 4px;
}

.toast-close:hover {
  color: #fff;
}

.toast-enter-active,
.toast-leave-active {
  transition: opacity 0.2s ease, transform 0.2s ease;
}

.toast-enter-from,
.toast-leave-to {
  opacity: 0;
  transform: translateY(8px);
}

@media (max-width: 767px) {
  .toast-stack {
    right: 12px;
    left: 12px;
    bottom: calc(76px + env(safe-area-inset-bottom));
    max-width: none;
  }
}
</style>
