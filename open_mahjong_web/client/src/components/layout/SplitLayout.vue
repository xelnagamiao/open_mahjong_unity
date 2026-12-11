<template>
  <div class="split-layout" :class="{ 'split-layout--reverse': reverse }">
    <div class="split-layout__main">
      <slot />
    </div>
    <aside v-if="$slots.rail" class="split-layout__rail">
      <slot name="rail" />
    </aside>
  </div>
</template>

<script setup>
defineProps({
  reverse: {
    type: Boolean,
    default: false,
  },
})
</script>

<style lang="scss" scoped>
@use '../../styles/breakpoints' as bp;

.split-layout {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-4);
  align-items: start;
  min-width: 0;
}

.split-layout__main,
.split-layout__rail {
  min-width: 0;
}

/*
 * 内容侧栏只在大桌面（≥1200）并排。
 * 768–991 平板只有 64px App 栏，992–1199 桌面虽有 240px App 栏，
 * 但再塞 300px 内容侧栏后主栏仍不足；表格页应使用筛选抽屉。
 */
@include bp.up(large) {
  .split-layout {
    grid-template-columns: minmax(0, 1fr) minmax(var(--side-panel-min), var(--side-panel-max));
  }

  .split-layout--reverse {
    grid-template-columns: minmax(var(--side-panel-min), var(--side-panel-max)) minmax(0, 1fr);
  }

  .split-layout--reverse .split-layout__main {
    order: 2;
  }

  .split-layout--reverse .split-layout__rail {
    order: 1;
  }
}
</style>
