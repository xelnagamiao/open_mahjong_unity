<template>
  <SiteShell>
    <PageShell>
      <router-view />
    </PageShell>
  </SiteShell>
</template>

<script setup>
import SiteShell from '@/components/SiteShell.vue'
import PageShell from '@/components/layout/PageShell.vue'
</script>
