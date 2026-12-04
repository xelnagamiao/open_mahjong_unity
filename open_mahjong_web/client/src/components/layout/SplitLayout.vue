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
 * 内容侧栏的阈值是 900，不是全局 desktop 的 768。
 * 768–899 主栏只有 627px 左右，再塞 240px 筛选栏会挤坏表格。
 */
@include bp.panel-split {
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
