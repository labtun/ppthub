<script setup>
import { onBeforeUnmount, onMounted, watch } from 'vue'
import Icon from './Icon.vue'

const props = defineProps({
  open: { type: Boolean, default: false },
  title: { type: String, default: '' },
  width: { type: String, default: '520px' },
  dismissible: { type: Boolean, default: true }
})

const emit = defineEmits(['close'])

function close() {
  if (props.dismissible) emit('close')
}

function onKeydown(event) {
  if (event.key === 'Escape' && props.open) close()
}

function onBackdrop() {
  close()
}

watch(
  () => props.open,
  (open) => {
    document.body.classList.toggle('modal-open', open)
  },
  { immediate: true }
)

onMounted(() => {
  window.addEventListener('keydown', onKeydown)
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
  document.body.classList.remove('modal-open')
})
</script>

<template>
  <Teleport to="body">
    <Transition name="modal">
      <div v-if="open" class="modal-backdrop" @mousedown.self="onBackdrop">
        <div
          class="modal-card"
          :style="{ maxWidth: width }"
          role="dialog"
          aria-modal="true"
          :aria-label="title"
        >
          <div class="modal-head">
            <h2>{{ title }}</h2>
            <button class="icon-btn" type="button" aria-label="关闭" @click="close">
              <Icon name="x" :size="19" />
            </button>
          </div>
          <div class="modal-body">
            <slot />
          </div>
          <div v-if="$slots.footer" class="modal-foot">
            <slot name="footer" />
          </div>
        </div>
      </div>
    </Transition>
  </Teleport>
</template>
