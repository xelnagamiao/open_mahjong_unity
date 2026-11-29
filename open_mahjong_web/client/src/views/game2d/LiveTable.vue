<template>
  <RankedTable v-if="session.liveRule && session.liveRule !== 'guobiao'" />
  <Game v-else />
  <RealtimeSpectatorPrompt />
</template>

<script setup>
import { useGame2dSessionStore } from '@/stores/game2dSession'
import Game from './Game.vue'
import RealtimeSpectatorPrompt from './RealtimeSpectatorPrompt.vue'
import RankedTable from './RankedTable.vue'
const session = useGame2dSessionStore()
</script>
