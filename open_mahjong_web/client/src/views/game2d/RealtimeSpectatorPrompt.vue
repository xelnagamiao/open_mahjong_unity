<template>
  <aside v-if="request" class="spectator-prompt" role="dialog" aria-labelledby="realtime-spectator-title"
    @pointerdown.stop @click.stop @contextmenu.stop>
    <h2 id="realtime-spectator-title">{{ tr('实时观战申请') }}</h2>
    <p data-no-translate>{{ tr('玩家 {fromName} 申请实时观战您的游戏', { fromName: request.username }) }}</p>
    <div class="spectator-actions">
      <el-button @click="reply(request, false)">{{ tr('拒绝') }}</el-button>
      <el-button type="primary" @click="reply(request, true)">{{ tr('同意') }}</el-button>
    </div>
  </aside>
</template>

<script setup>
import { computed, onBeforeUnmount, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useGame2dSessionStore } from '@/stores/game2dSession'
import { salasasaClient } from '@/game2d/salasasa/client'
import { spectatorReply } from '@/game2d/salasasa/realtimeSpectator'
import { tr } from '@/i18n'

const session = useGame2dSessionStore()
const request = computed(() => session.spectatorRequests[0])
function dismiss(id) {
  session.spectatorRequests = session.spectatorRequests.filter(item => item.id !== id)
}
watch(request, (current, _, onCleanup) => {
  if (!current) return
  const timer = window.setTimeout(() => dismiss(current.id), Math.max(0, current.expiresAt - performance.now()))
  onCleanup(() => window.clearTimeout(timer))
}, { immediate: true })
onBeforeUnmount(() => { session.spectatorRequests = [] })

function reply(current, accept) {
  if (!current || current.id !== request.value?.id) return
  const message = spectatorReply(current, accept)
  if (message && !salasasaClient.send(message)) ElMessage.warning(tr('游戏连接尚未就绪'))
  dismiss(current.id)
}
</script>

<style scoped>
.spectator-prompt { position: fixed; top: max(12px, env(safe-area-inset-top)); right: max(12px, env(safe-area-inset-right)); z-index: 2050; max-width: min(340px, calc(100vw - 24px)); box-sizing: border-box; padding: 14px 16px; background: white; color: #23352d; border: 1px solid #c5d1c9; border-radius: 8px; box-shadow: 0 4px 18px #102c1e30; }
.spectator-prompt h2 { margin: 0; font-size: 16px; font-weight: 400; }
.spectator-prompt p { margin: 8px 0 12px; overflow-wrap: anywhere; }
.spectator-actions { --el-font-weight-primary: 400; display: flex; justify-content: flex-end; }
</style>
