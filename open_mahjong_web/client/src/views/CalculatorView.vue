<template>
  <PageShell>
    <ChineseMahjong v-if="kind === 'chinese'" />
    <HongqueCalc v-else />
  </PageShell>
</template>

<script setup>
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import PageShell from '@/components/layout/PageShell.vue'
import ChineseMahjong from '@/views/ChineseMahjong.vue'
import HongqueCalc from '@/views/HongqueCalc.vue'

const route = useRoute()

const kind = computed(() => (route.path === '/calc/hongque' ? 'hongque' : 'chinese'))
</script>
