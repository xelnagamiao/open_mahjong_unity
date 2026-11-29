<template>
  <main class="ranked-table" :style="{ '--felt': appearance.backgroundColorTable }">
    <header>
      <h1>{{ title }}</h1>
      <span v-if="table.id">第 {{ table.round }} 局 · 余 {{ table.remaining }} 张</span>
      <button v-if="table.unlimited?.enabled && !table.final" :disabled="table.unlimited.finishing" @click="toggleWithdraw">
        {{ withdrawn ? '取消本局后结束' : '本局后结束' }}
      </button>
      <template v-if="table.roomType === 'custom' && table.me && !table.final">
        <button :disabled="voteIsBusy" @click="sendVoteStart('pause')">投票暂停</button>
        <button v-if="!table.unlimited?.enabled" :disabled="voteIsBusy" @click="sendVoteStart('end')">投票结束</button>
      </template>
      <button v-if="!table.final" @click="leave">离开牌桌</button>
    </header>
    <section v-if="table.final" class="result-card" aria-label="终局结算">
      <h2>终局结算</h2>
      <p v-for="p in table.final" :key="p.original_player_index ?? p.username">
        第 {{ p.rank }} 名　<span data-no-translate>{{ p.username }}</span>　{{ p.score }} 分
        <span v-if="p.team_score != null"> · 队伍 {{ p.team_score }} 分</span>
        <span v-if="p.elo_after != null"> · Elo {{ p.elo_before }} → {{ p.elo_after }}</span>
        <span v-else-if="p.rating_pt != null || p.pt != null"> · {{ p.rating_pt ?? p.pt }} PT</span>
      </p>
      <button @click="router.push('/2d')">返回大厅</button>
    </section>
    <template v-else-if="table.me">
      <GameVotePanel :info="voteInfo" :players="table.seats" :self-seat="table.me.index"
        :countdown="voteCountdown" :interactive="voteAvailable" :pending="votePending"
        @respond="sendVoteResponse" @resume="sendVoteResume" />
      <section class="felt" aria-label="牌桌">
        <div class="center">
          <span data-no-translate>{{ table.seats.find(p => p.index === table.current)?.username }}</span>
          <small v-if="!voteSuspended && table.actions.length && table.deadline != null" role="timer">剩余 {{ seconds }} 秒</small>
          <small v-if="table.dora?.length">宝牌指示牌</small>
          <div><img v-for="(tile,i) in table.dora" :key="i" :src="face(tile)" :alt="String(tile)" /></div>
        </div>
        <article v-for="p in table.seats" :key="p.index" class="seat" :class="'seat-' + relative(p)" :data-seat="p.index">
          <div class="seat-name" :class="{ current: table.current === p.index }">
            {{ winds[p.index] }} · <span data-no-translate>{{ p.username }}</span>　{{ p.score }} 分
            <span v-if="p.team != null">{{ p.team === table.me.team ? '本队' : '对队' }}</span>
            <span v-if="p.suit">缺{{ suits[p.suit] }}</span><span v-if="p.riichi">立直</span><span v-if="p.won">已和</span>
          </div>
          <small v-if="p !== table.me">手牌 {{ p.count }} 张</small>
          <div class="melds">
            <div v-for="(meld,i) in p.melds" :key="i" class="meld">
              <img v-for="(s,j) in meld.slots" :key="j" :src="face(s.mode === 2 ? 0 : s.tile)" :alt="s.mode === 2 ? '牌背' : String(s.tile)" />
            </div>
            <img v-for="(tile,i) in p.flowers" :key="'flower'+i" :src="face(tile)" :alt="String(tile)" />
          </div>
          <div class="river">
            <img v-for="(tile,i) in p.river" :key="i" :src="face(tile)" :alt="String(tile)" :class="{ horizontal: p.horizontal?.[i] }" />
          </div>
        </article>
      </section>
      <section class="decision" aria-label="手牌操作">
        <div v-if="table.result" class="round-result">
          <span>{{ resultTitle }}</span>
          <span v-for="(change,seat) in table.scoreChanges" :key="seat">{{ winds[seat] }} {{ change > 0 ? '+' : '' }}{{ change }}</span>
          <div v-if="table.teamResults.length" class="team-results" role="group" aria-label="队伍得分">
            <span v-for="row in table.teamResults" :key="row.team">
              {{ row.team === table.me.team ? '本队' : '对队' }} {{ row.change > 0 ? '+' : '' }}{{ row.change }} 分（累计 {{ row.score }} 分）
            </span>
          </div>
          <span v-if="table.result.hu_fan?.length">{{ table.result.hu_fan.join(' · ') }}</span>
          <span v-for="winner in table.result.winners" :key="winner.player">
            <span data-no-translate>{{ table.seats.find(p => p.index === winner.player)?.username }}</span>
            {{ winner.points }} 分　{{ winner.fans.map(fan => fan.name).join(' · ') }}
          </span>
          <button v-if="canReady" data-action="ready" :disabled="voteSuspended || table.ready[table.me.index]" @click="submit('ready')">
            {{ table.ready[table.me.index] ? '已确认' : '确认' }}
          </button>
        </div>
        <div class="choices">
          <span v-if="exchange">选三张同花色的牌　{{ selected.length }}/3</span>
          <span v-else-if="riichi">选择立直宣言牌</span>
          <button v-for="(choice,i) in table.choices()" :key="i" :data-action="choice.action" :disabled="voteSuspended || sent" @click="choose(choice)">
            {{ choice.label }} <img v-for="(tile,j) in choice.tiles" :key="j" :src="face(tile)" :alt="String(tile)" />
          </button>
          <button v-if="exchange" data-action="xueliu_exchange_three" :disabled="voteSuspended || selected.length !== 3 || sent"
            @click="submit('xueliu_exchange_three', { selectedTiles: selected.map(i => table.hand[i]) })">确认换三张</button>
        </div>
        <div class="hand">
          <button v-for="slot in orderedHand" :key="slot.index" :data-hand-index="slot.index" :data-tile="slot.tile"
            :class="{ chosen: selected.includes(slot.index), drawn: table.drawn && slot.index === table.hand.length - 1 }"
            :disabled="voteSuspended || sent || (!exchange && !table.canDiscard(slot.index, riichi)) || (exchange && !canSelect(slot.index))" @click="play(slot.index)">
            <img :src="face(slot.tile)" :alt="String(slot.tile)" />
          </button>
        </div>
      </section>
    </template>
    <p v-else>正在恢复牌桌…</p>
    <button v-if="session.status !== 'online' && !table.final" @click="reconnect">重新连接</button>
  </main>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useRouter, onBeforeRouteLeave } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useGame2dSessionStore } from '@/stores/game2dSession'
import { salasasaClient } from '@/game2d/salasasa/client'
import { useRoomVote } from '@/game2d/salasasa/roomVote'
import GameVotePanel from './GameVotePanel.vue'
import { customRoomMode, rankedPools, isTableStart } from '@/game2d/salasasa/rankedQueues'
import { RankedTable, suits, actionNames } from '@/game2d/salasasa/rankedTable'
import { loadStoredSceneAppearance } from '@/game2d/lib/storage'
import { tileFaceAssetUrl } from '@/game2d/lib/tileFaceAsset'
import { saveLocalGameRecord } from '@/utils/localGameRecordStore'

const router = useRouter()
const session = useGame2dSessionStore()
const appearance = loadStoredSceneAppearance()
const table = reactive(new RankedTable(session.player?.user_id))
const winds = ['东', '南', '西', '北']
const title = computed(() => table.roomType === 'custom'
  ? customRoomMode({ room_rule: table.rule, sub_rule: table.subRule })?.title ?? '自定义对局'
  : rankedPools({[table.queue]: {}})[0]?.title ?? '麻将对局')
const selected = ref([])
const riichi = ref(false)
const sent = ref(false)
const exchange = computed(() => table.actions.includes('xueliu_exchange_three'))
const withdrawn = computed(() => table.unlimited?.withdrawn_players.some(p => p.user_id === session.player?.user_id))
const { voteInfo, voteCountdown, voteIsBusy, voteSuspended, pending: votePending, available: voteAvailable,
  clearVoteState, applyVoteUpdate, sendVoteStart, sendVoteResponse, sendVoteResume } = useRoomVote({
  gameId: () => table.id, custom: () => table.roomType === 'custom' && !table.final,
  seat: () => table.me?.index ?? -1, online: () => session.status === 'online',
  unlimited: () => Boolean(table.unlimited?.enabled), send: message => salasasaClient.send(message),
  notice: message => ElMessage.info(message),
})
watch(() => session.status, status => { if (status !== 'online') clearVoteState() })
const now = ref(performance.now())
const seconds = computed(() => Math.max(0, Math.ceil((table.deadline - now.value) / 1000)))
const canReady = computed(() => table.result && (table.rule === 'hongque' ? table.result.winners?.length > 0
  : table.sync.current?.phase === 'waiting_ready' || table.result.next_status === 'round_end_by_ready'))
const resultTitle = computed(() => {
  const result = table.result
  if (result?.sichuan_settlement) {
    return result.sichuan_settlement.reason === 'team_finished' ? '队伍和牌，本局结束' : '牌墙摸尽，本局结束'
  }
  if (result?.reason === 'draw' || result?.hu_class === 'liuju') return '流局'
  return actionNames[result?.hu_class] || ({ self_draw: '自摸', ron: '和牌' })[result?.reason] || '本局结算'
})
const orderedHand = computed(() => {
  const tiles = table.hand.map((tile,index) => ({tile,index}))
  const drawn = table.drawn ? tiles.pop() : null
  tiles.sort((a,b) => typeof a.tile === 'number' ? sortNumber(a.tile) - sortNumber(b.tile) : a.tile.localeCompare(b.tile))
  return drawn ? [...tiles, drawn] : tiles
})
function sortNumber(t) { return ({105: 15.1, 205: 25.1, 305: 35.1})[t] ?? t }
function face(tile) {
  const baseUrl = import.meta.env.BASE_URL
  if (typeof tile === 'string') return baseUrl + 'game2d-assets/hongque-hand/' + tile + '.png'
  return tileFaceAssetUrl(tile, {baseUrl, guobiao: appearance.tileFaceTheme === 'guobiao', black: appearance.tileFaceTheme === 'black'})
}
function relative(p) {
  const n = table.seats.length
  const rel = (p.index - table.me.index + n) % n
  return n === 3 && rel === 2 ? 3 : rel
}
function canSelect(i) {
  return selected.value.includes(i) || (selected.value.length < 3 &&
    (!selected.value.length || Math.floor(table.hand[i]/10) === Math.floor(table.hand[selected.value[0]]/10)))
}
function play(i) {
  if (exchange.value) {
    selected.value = selected.value.includes(i) ? selected.value.filter(n => n !== i) : [...selected.value,i]
  } else if (table.canDiscard(i, riichi.value)) {
    if (table.rule === 'hongque') submit('discard', { tile: table.hand[i] })
    else submit(riichi.value ? 'riichi_cut' : 'cut', { TileId: table.hand[i], cutClass: table.drawn && i === table.hand.length - 1 })
  }
}
function choose({action, label, tiles, ...fields}) {
  if (action === 'riichi_cut') riichi.value = !riichi.value
  else submit(action, fields)
}
function submit(action, fields) {
  if (voteSuspended.value) return
  if (salasasaClient.send(table.command(action, fields))) sent.value = true
  else ElMessage.error('操作未发送，请重新连接')
}
function toggleWithdraw() {
  salasasaClient.send({ type: 'gamestate/unlimited_end', gamestate_id: table.id, withdrawn: !withdrawn.value })
}
let unsubscribe
let clock
let exiting = false
async function reconnect() {
  try { await session.reconnect(); if (salasasaClient.hasReconnectOffer) salasasaClient.acceptReconnect() }
  catch (error) { ElMessage.error(error.message) }
}
function receive(m) {
  if (m.type.startsWith('friend/')) return
  if (m.type === 'message' && m.message === 'reconnect_ask') { salasasaClient.acceptReconnect(); return }
  if (m.gamestate_id && table.id && m.gamestate_id !== table.id) return
  if (m.type === 'gamestate/vote_update') { applyVoteUpdate(m); return }
  if (m.type === 'gamestate/closed' || m.type === 'gamestate/vote_end') {
    clearVoteState()
    exiting = true
    void router.push('/2d')
    return
  }
  if (m.success === false && m.message) {
    if (m.type === 'error_message' && votePending.value) votePending.value = false
    else sent.value = false
    ElMessage.warning(m.message)
    return
  }
  const previous = table.prompt
  table.apply(m)
  if (isTableStart(m)) salasasaClient.drainGuobiaoBuffer()
  if (previous !== table.prompt || isTableStart(m)) {
    selected.value = []
    riichi.value = false
    sent.value = false
  }
  if (table.final) clearVoteState()
  if (m.game_end_info?.record_detail) void saveLocalGameRecord(m.game_end_info.record_detail)
}
onMounted(() => {
  clock = window.setInterval(() => { now.value = performance.now() }, 250)
  unsubscribe = salasasaClient.subscribe(receive)
  const pending = salasasaClient.drainGuobiaoBuffer()
  if (!pending.length && salasasaClient.lastGameStart) pending.push(salasasaClient.lastGameStart)
  pending.forEach(receive)
  if (table.id && !table.final) applyVoteUpdate(salasasaClient.lastVoteUpdate)
  if (!table.id && !session.player) void router.replace('/2d')
})
onBeforeUnmount(() => {
  clearVoteState()
  unsubscribe?.()
  window.clearInterval(clock)
})
function leave() { void router.push('/2d') }
onBeforeRouteLeave(async () => {
  if (!table.id || table.final || exiting) return true
  try { await ElMessageBox.confirm('离开后可从大厅重连本局。', '离开牌桌') }
  catch { return false }
  session.disconnectForGameExit()
  return true
})
</script>

<style scoped>
.ranked-table { min-height: 100dvh; padding: 12px clamp(8px, 2vw, 32px); box-sizing: border-box; background: #eef2ef; color: #203b33; font-family: inherit; }
header, .decision, .felt, .result-card { max-width: 1120px; margin: 0 auto; }
header, .choices, .round-result, .hand, .melds, .meld { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
header { padding: 6px 0 12px; gap: 14px; }
h1, h2 { font-size: 1.2rem; font-weight: 400; margin: 0; }
header h1 { margin-right: auto; }
button { font: inherit; font-weight: 400; color: inherit; border: 1px solid #b6c4bd; border-radius: 6px; background: #fff; padding: 6px 12px; cursor: pointer; }
button:disabled { cursor: default; }
.felt { background: var(--felt, #276854); color: white; border-radius: 12px; padding: clamp(8px, 2vw, 24px); display: grid; grid-template: 'a top b' minmax(84px,1fr) 'left middle right' minmax(100px,1.1fr) 'c bottom d' minmax(84px,1fr) / 1fr 1.2fr 1fr; gap: 6px; }
.ranked-table > .vote-panel { position: relative; top: auto; left: auto; transform: none; margin: 0 auto 10px; }
.felt { min-height: clamp(300px, 53vh, 610px); }
.center { grid-area: middle; align-self: center; text-align: center; }
.center small, .seat small { display: block; opacity: .85; }
.seat { min-width: 0; }
.seat-0 { grid-area: bottom; align-self: end; }
.seat-1 { grid-area: right; }
.seat-2 { grid-area: top; }
.seat-3 { grid-area: left; }
.seat-name { font-size: clamp(12px,1.6vw,16px); padding: 3px 5px; border-left: 3px solid transparent; overflow-wrap: anywhere; }
.seat-name.current { border-color: #ffe498; background: #0003; }
.river, .melds { display: flex; flex-wrap: wrap; align-content: start; gap: 2px; margin-top: 4px; }
.river img, .meld img, .melds > img, .center img, .choices img { width: clamp(15px,2.1vw,29px); aspect-ratio: 3 / 4; object-fit: contain; background: #fffdf1; border-radius: 2px; }
.river .horizontal { transform: rotate(90deg) scale(.8); }
.meld { gap: 1px; flex-wrap: nowrap; }
.decision, .result-card { background: white; padding: 14px; border-radius: 8px; box-sizing: border-box; }
.choices, .round-result { margin-bottom: 8px; justify-content: center; }
.team-results { display: flex; flex-wrap: wrap; gap: 12px; }
.choices img { vertical-align: middle; }
.hand { justify-content: center; flex-wrap: nowrap; gap: 2px; }
.hand button { padding: 0; width: min(5.85vw,52px); border: 0; border-bottom: 3px solid #998e72; background: #fffcf1; }
.hand button:not(:disabled):hover, .hand .chosen { transform: translateY(-5px); outline: 2px solid #398168; }
.hand .drawn { margin-left: 4px; }
.hand img { width: 100%; aspect-ratio: 3/4; object-fit: contain; vertical-align: middle; }
@media (max-width: 600px) { .felt { grid-template-columns: 1fr 1.1fr 1fr; } header { font-size: 13px; } }
</style>
