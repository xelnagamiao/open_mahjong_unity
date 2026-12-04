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

<style lang="scss" scoped>
@use '../../styles/breakpoints' as bp;

.page-shell {
  width: min(calc(100% - 2 * var(--app-gutter)), var(--app-page-max));
  margin-inline: auto;
  padding-block: var(--space-5) var(--space-8);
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

@include bp.down(desktop) {
  .page-shell {
    padding-block: var(--space-4) var(--space-6);
  }
}
</style>
