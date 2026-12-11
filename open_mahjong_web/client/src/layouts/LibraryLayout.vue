<template>
  <SiteShell>
    <div class="library-surface">
      <PageShell>
        <router-view />
      </PageShell>
    </div>
  </SiteShell>
</template>

<script setup>
import SiteShell from '@/components/SiteShell.vue'
import PageShell from '@/components/layout/PageShell.vue'
</script>

<style scoped>
.library-surface {
  min-height: calc(100dvh - var(--app-nav-height));
  background: #dfeae4;
}
</style>
