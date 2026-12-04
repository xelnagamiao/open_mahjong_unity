<template>
  <div class="card-grid" :style="{ '--card-min': min }">
    <slot />
  </div>
</template>

<script setup>
defineProps({
  min: {
    type: String,
    default: '260px',
  },
})
</script>

<style scoped>
.card-grid {
  display: grid;
  gap: var(--space-3);
  grid-template-columns: repeat(auto-fit, minmax(min(100%, var(--card-min)), 1fr));
  min-width: 0;
}
</style>
