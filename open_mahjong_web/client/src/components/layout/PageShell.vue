<template>
  <div class="page-shell" :class="[`page-shell--${size}`, { 'page-shell--flush': flush }]">
    <slot />
  </div>
</template>

<script setup>
defineProps({
  size: {
    type: String,
    default: 'default',
    validator: (value) => ['default', 'narrow', 'wide'].includes(value),
  },
  flush: {
    type: Boolean,
    default: false,
  },
})
</script>

<style scoped>
.page-shell {
  width: min(calc(100% - 2 * var(--app-gutter)), var(--app-page-max));
  margin-inline: auto;
  /* 上下留白也流式：不为了 padding 加断点 */
  padding-block: clamp(var(--space-4), 2.5vw, var(--space-5))
    clamp(var(--space-6), 5vw, var(--space-8));
  min-width: 0;
  box-sizing: border-box;
}

.page-shell--narrow {
  --app-page-max: 920px;
}

.page-shell--wide {
  --app-page-max: 1440px;
}

.page-shell--flush {
  padding-block: 0;
}
</style>
