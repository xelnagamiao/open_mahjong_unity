<template>
  <div class="lobby-page">
    <header class="lobby-header">
      <div class="lobby-brand">
        <strong>Salasasa 2D</strong>
        <a
          class="lobby-table-credit"
          href="https://mmcr.online/"
          target="_blank"
          rel="noopener noreferrer"
          aria-label="牌桌设计鸣谢 mmcr.online"
        >牌桌设计鸣谢：mmcr.online</a>
      </div>
      <el-space wrap class="lobby-header__actions">
        <LanguageSelect variant="lobby" />
        <el-button @click="router.push('/2d/demo')">设定牌桌</el-button>
        <el-icon v-if="session.restoring" class="is-loading"><Loading /></el-icon>
        <template v-if="session.player">
          <el-tag :type="session.status === 'online' ? 'success' : 'warning'">
            {{ session.status === 'online' ? '已连接' : '重连中' }}
          </el-tag>
          <el-button :icon="User" data-no-translate @click="router.push(`/2d/player/${session.player.user_id}`)">
            {{ session.player.username }}
          </el-button>
          <el-button :icon="SwitchButton" @click="handleLogout">退出登录</el-button>
        </template>
        <template v-else>
          <el-button v-if="auth.isLoggedIn" type="primary" :loading="loginBusy" @click="connectWithWebsite">
            以 {{ auth.username || '网站账号' }} 连接
          </el-button>
          <el-button v-else type="primary" :icon="User" @click="goWebsiteLogin">网站登录</el-button>
        </template>
        <el-button text @click="router.push('/')">返回主站</el-button>
      </el-space>
    </header>

    <nav class="lobby-subheader" aria-label="2D 大厅功能">
      <div class="lobby-subheader__inner">
        <button :class="['lobby-subheader__unit', { active: activeSection === 'battle' }]" @click="activeSection = 'battle'">
          <span>对战</span><small>BATTLE</small>
        </button>
        <button :class="['lobby-subheader__unit', { active: activeSection === 'record' }]" @click="activeSection = 'record'">
          <span>牌谱阅览</span><small>RECORD</small>
        </button>
        <button class="lobby-subheader__unit lobby-subheader__data" @click="openDataStation">
          <span>前往数据站</span><small>DATA</small>
        </button>
      </div>
    </nav>

    <main class="lobby-main">
      <section v-show="activeSection === 'battle'" class="battle-mode">
      <section class="lobby-summary">
        <div class="lobby-summary__copy">
          <h1>Salasasa 对战大厅</h1>
        </div>
        <div class="rank-summary">
          <span>{{ activePool?.title }} · {{ isEloPool ? 'Elo' : '当前段位' }}</span>
          <strong>{{ session.rank ? (isEloPool ? selectedRating?.elo ?? '—' : selectedRank) : '—' }}</strong>
          <small v-if="session.rank && !isEloPool">{{ activeRule === 'guobiao' ? formatRankPt(session.rank) : formatPt(selectedRating?.rank_score ?? 0) }} PT</small>
        </div>
      </section>
      <section class="custom-room-section">
        <CustomRoomPanel
          ref="roomPanelRef"
          :initial-mode-key="activeRule"
          :online="session.status === 'online'"
          :my-user-id="session.player?.user_id"
          :joined-queue="roomOccupyQueue"
          expanded
          @occupy-changed="inCustomRoom = $event"
        />
      </section>

      <div v-if="joinedQueue || matchFound" class="queue-banner">
        <div>
          <el-icon class="is-loading"><Loading /></el-icon>
          <span>{{ matchFound
            ? (session.matchFoundRemaining > 0
              ? `匹配成功，${session.matchFoundRemaining} 秒后进入游戏`
              : '匹配成功，正在准备牌桌')
            : session.committed ? '对局进行中' : '正在匹配' }}</span>
          <strong>{{ joinedQueueLabel }}</strong>
        </div>
        <el-button v-if="!matchFound && !session.committed" @click="leaveQueue">取消匹配</el-button>
        <el-button v-if="!matchFound && session.committed && salasasaClient.hasReconnectOffer" @click="promptReconnectOffer">返回牌桌</el-button>
      </div>

      <div class="lobby-grid">
        <section class="match-section">
          <div class="section-title">
            <div class="match-title-row">
              <h2>匹配场</h2>
              <el-button v-if="activeRule === 'guobiao'"
                class="match-help-button"
                text
                circle
                :icon="QuestionFilled"
                aria-label="查看匹配场说明"
                title="查看匹配场说明"
                @click="matchHelpVisible = true"
              />
            </div>
            <div class="population-summary">
              <span>等待：<b>{{ totalWaiting }}</b></span>
              <span>对局：<b>{{ totalPlaying }}</b></span>
            </div>
          </div>
          <nav class="rule-picker" aria-label="匹配规则">
            <button v-for="pool in availablePools" :key="pool.key" type="button" :data-rule="pool.key"
              :aria-pressed="activeRule === pool.key" @click="activeRule = pool.key">{{ pool.title }}</button>
          </nav>
          <div v-for="invite in currentInvites" :key="invite.invite_id" class="party-row">
            <span><span data-no-translate>{{ invite.from_username }}</span> 邀请你参加川双</span>
            <el-button @click="respondInvite(invite, true)">接受</el-button>
            <el-button @click="respondInvite(invite, false)">拒绝</el-button>
          </div>
          <div v-if="activeRule === 'sichuan_doubles' || session.party?.party_id" class="party-row">
            <span>川双队伍 {{ session.party?.members?.length || 1 }}/2</span>
            <span v-for="member in session.party?.members" :key="member.user_id" data-no-translate>{{ member.username }}</span>
            <template v-if="activeRule === 'sichuan_doubles' && !inTeam">
              <select v-model="friendId" aria-label="选择在线好友" @focus="refreshFriends">
                <option :value="null">选择在线好友</option>
                <option v-for="friend in onlineFriends" :key="friend.user_id" :value="friend.user_id" data-no-translate>{{ friend.username }}</option>
              </select>
              <el-button :disabled="!friendId || matchBusy || inCustomRoom" @click="sendParty('invite', {target_user_id: friendId})">邀请好友</el-button>
            </template>
            <el-button v-if="session.party?.party_id" :disabled="matchBusy" @click="sendParty('leave')">离开队伍</el-button>
          </div>
          <div class="tier-grid">
            <article
              v-for="tier in tierGroups"
              :key="tier.key"
              :class="['tier-card', `tier-${tier.key}`]"
            >
              <header class="tier-card__header">
                <span class="tier-mark" />
                <strong>{{ tier.title }}</strong>
              </header>
              <div class="match-list">
                <div
                  v-for="queue in tier.queues"
                  :key="queue.queueKey"
                  class="match-row"
                >
                  <div class="match-row__name">
                    <strong>{{ queue.title }}</strong>
                    <small>{{ queue.rounds }}</small>
                  </div>
                  <div class="match-row__counts" aria-label="匹配人数">
                    <span>等待：<b>{{ queue.status?.waiting ?? 0 }}</b></span>
                    <span>对局：<b>{{ queue.status?.playing ?? 0 }}</b></span>
                  </div>
                  <el-button
                    type="primary"
                    size="small"
                    :class="{ 'match-button--unqualified': !canEnterTier(tier.key) }"
                    :data-queue="queue.queueKey"
                    :disabled="matchBusy || inCustomRoom || session.status !== 'online' || (activeRule === 'sichuan_doubles' ? !inTeam : inTeam)"
                    @click="joinQueue(queue.queueKey, tier.key)"
                  >匹配</el-button>
                </div>
              </div>
            </article>
          </div>
        </section>

        <aside>
          <el-card class="leaderboard-card" shadow="never">
            <template #header>
              <div class="leaderboard-title">
                <span>国标排行榜</span>
                <el-button text :loading="leadersBusy" @click="refreshLeaderboard">刷新</el-button>
              </div>
            </template>
            <el-table
              v-loading="leadersBusy"
              :data="leaders"
              size="small"
              class="leaderboard-table"
              @row-click="openPlayer"
            >
              <el-table-column prop="rank_position" label="排名" :width="['fr', 'de', 'ru', 'es'].includes(locale) ? 118 : 56" align="center" />
              <el-table-column prop="username" label="玩家" show-overflow-tooltip>
                <template #default="{ row }"><span data-no-translate>{{ row.username }}</span></template>
              </el-table-column>
              <el-table-column label="PT" width="92" align="right">
                <template #default="{ row }">
                  <span class="leaderboard-pt">{{ formatRankPt(row) }}</span>
                </template>
              </el-table-column>
              <el-table-column prop="guobiao_rank" label="段位" width="68" align="center" />
            </el-table>
          </el-card>
        </aside>
      </div>
      </section>

      <LobbyRecordPanel v-if="activeSection === 'record'" />
    </main>

    <el-dialog
      v-model="matchHelpVisible"
      class="match-help-dialog"
      title="匹配场说明"
      width="min(960px, calc(100vw - 28px))"
      append-to-body
    >
      <div class="match-help-content">
        <el-tabs v-model="activeHelpTier" class="match-help-tabs">
          <el-tab-pane
            v-for="tier in MATCH_HELP_TIERS"
            :key="tier.key"
            :label="tier.title"
            :name="tier.key"
          >
            <dl class="match-help-meta">
              <div><dt>入场门槛</dt><dd>{{ tier.admission }}</dd></div>
              <div><dt>对局设置</dt><dd>{{ tier.settings }}</dd></div>
              <div><dt>分配比例</dt><dd>+0.8 / +0.2 / -0.3 / -0.7</dd></div>
            </dl>
            <div class="match-help-table-wrap">
              <table class="match-help-table">
                <thead>
                  <tr>
                    <th>局制</th>
                    <th>小局数</th>
                    <th>场得 PT</th>
                    <th>第一名</th>
                    <th>第二名</th>
                    <th>第三名</th>
                    <th>第四名</th>
                    <th>时间限制</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="format in tier.formats" :key="format.key">
                    <td>{{ format.title }}</td>
                    <td>{{ format.rounds }}</td>
                    <td>{{ format.gain }}</td>
                    <td>{{ format.first }}</td>
                    <td>{{ format.second }}</td>
                    <td>{{ format.third }}</td>
                    <td>{{ format.fourth }}</td>
                    <td>{{ tier.time }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </el-tab-pane>
        </el-tabs>

        <section class="match-loss-section">
          <h3>扣减分逻辑</h3>
          <p>第三名扣除“段位均失 PT × 0.3 × 局制系数”，第四名扣除“段位均失 PT × 0.7 × 局制系数”。东风 0.49、半庄 0.7、全庄 1。</p>
          <div class="match-help-table-wrap match-loss-table-wrap">
            <table class="match-help-table match-loss-table">
              <thead>
                <tr>
                  <th rowspan="2">段位</th>
                  <th rowspan="2">段位均失 PT</th>
                  <th colspan="3">第三名</th>
                  <th colspan="3">第四名</th>
                </tr>
                <tr>
                  <th>全庄</th>
                  <th>半庄</th>
                  <th>东风</th>
                  <th>全庄</th>
                  <th>半庄</th>
                  <th>东风</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in RANK_LOSS_ROWS" :key="row.rank">
                  <td>{{ row.rank }}</td>
                  <td>{{ row.loss }}</td>
                  <td>{{ formatLoss(row.loss, 0.3, 1) }}</td>
                  <td>{{ formatLoss(row.loss, 0.3, 0.7) }}</td>
                  <td>{{ formatLoss(row.loss, 0.3, 0.49) }}</td>
                  <td>{{ formatLoss(row.loss, 0.7, 1) }}</td>
                  <td>{{ formatLoss(row.loss, 0.7, 0.7) }}</td>
                  <td>{{ formatLoss(row.loss, 0.7, 0.49) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      </div>
    </el-dialog>

  </div>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Loading, QuestionFilled, SwitchButton, User } from '@element-plus/icons-vue'
import { useGame2dSessionStore } from '@/stores/game2dSession'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { getPlayerToken } from '@/api/playerClient'
import { leaderboardUrl, publicApiGet, queueStatusUrl } from '@/game2d/salasasa/api'
import { salasasaClient } from '@/game2d/salasasa/client'
import { rankedPools, tierNames } from '@/game2d/salasasa/rankedQueues'
import { getRankEntry, getPromotionProgress } from '@/constants/rankTable'
import { locale, tr } from '@/i18n'
import CustomRoomPanel from './CustomRoomPanel.vue'
import LobbyRecordPanel from './LobbyRecordPanel.vue'
import LanguageSelect from '@/components/LanguageSelect.vue'

const FORMATS = [
  { key: 'dongfeng', title: '东风局', rounds: '4 小局' },
  { key: 'banzhuang', title: '半庄', rounds: '8 小局' },
  { key: 'quanzhuang', title: '全庄', rounds: '16 小局' },
]

const FORMAT_GAIN_MULTIPLIER = {
  quanzhuang: 1,
  banzhuang: 0.7,
  dongfeng: 0.49,
}

function formatHelpNumber(value) {
  return Number(Number(value).toFixed(2))
}

function formatGainPt(base, formatKey) {
  const multiplier = FORMAT_GAIN_MULTIPLIER[formatKey] ?? 1
  const actual = formatHelpNumber(base * multiplier)
  if (multiplier === 1) return String(actual)
  return `${actual}（${base} × ${multiplier}）`
}

function formatPlaceGain(base, formatKey, placeCoeff) {
  const multiplier = FORMAT_GAIN_MULTIPLIER[formatKey] ?? 1
  return String(formatHelpNumber(base * multiplier * placeCoeff))
}

function formatLossFormula(placeCoeff, formatKey) {
  const multiplier = FORMAT_GAIN_MULTIPLIER[formatKey] ?? 1
  return `-${placeCoeff} × 均失 × ${multiplier}`
}

const MATCH_HELP_TIERS = [
  {
    key: 'beginner', title: '初级场', admission: '无', base: 30, time: '20+5',
    settings: '有提示、无错和、战术鸣牌',
  },
  {
    key: 'intermediate', title: '中级场', admission: '1级及以上，七段及以上不可进入', base: 65, time: '20+8',
    settings: '无提示、错和、战术鸣牌',
  },
  {
    key: 'advanced', title: '高级场', admission: '四段及以上', base: 105, time: '20+5',
    settings: '无提示、无指针提示、错和、战术鸣牌',
  },
  {
    key: 'mcrpl', title: 'MCRPL', admission: 'Salasasa七段及以上', base: 135, time: '20+5',
    settings: '无提示、无指针提示、错和、战术鸣牌、禁止聊天、仅 PC 端',
  },
].map((tier) => ({
  ...tier,
  formats: FORMATS.map((format) => ({
    ...format,
    gain: formatGainPt(tier.base, format.key),
    first: formatPlaceGain(tier.base, format.key, 0.8),
    second: formatPlaceGain(tier.base, format.key, 0.2),
    third: formatLossFormula(0.3, format.key),
    fourth: formatLossFormula(0.7, format.key),
  })),
}))

const RANK_LOSS_ROWS = [
  { rank: '10级－3级', loss: 0 },
  { rank: '2级', loss: 15 },
  { rank: '1级', loss: 35 },
  { rank: '初段', loss: 45 },
  { rank: '二段', loss: 55 },
  { rank: '三段', loss: 65 },
  { rank: '四段', loss: 95 },
  { rank: '五段', loss: 105 },
  { rank: '六段', loss: 120 },
  { rank: '七段', loss: 135 },
  { rank: '八段', loss: 165 },
  { rank: '九段', loss: 180 },
  { rank: '十段（固定 PT）', loss: 0 },
]

const router = useRouter()
const session = useGame2dSessionStore()
const auth = usePlayerAuthStore()
const roomPanelRef = ref(null)
const loginBusy = ref(false)
const queueStatus = ref({})
const joinedQueue = computed(() => session.joinedQueue)
const matchFound = computed(() => session.matchFound)
const matchBusy = computed(() => Boolean(joinedQueue.value || matchFound.value || session.joinPending))
const inTeam = computed(() => session.party?.members?.length > 1)
const roomOccupyQueue = computed(() => joinedQueue.value || (matchBusy.value || inTeam.value ? 'matching' : null))
const inCustomRoom = ref(false)
const leaders = ref([])
const leadersBusy = ref(true)
const activeSection = ref('battle')
const matchHelpVisible = ref(false)
const activeHelpTier = ref('beginner')
let unsubscribe = null
let queueTimer = null
let reconnectPromptOpen = false

function promptReconnectOffer() {
  if (reconnectPromptOpen || !salasasaClient.hasReconnectOffer) return
  reconnectPromptOpen = true
  void ElMessageBox.confirm(
    tr('您有一场正在对局的游戏，是否重连？'),
    tr('对局重连'),
    {
      confirmButtonText: tr('返回牌桌'),
      cancelButtonText: tr('暂不重连'),
      type: 'warning',
      closeOnClickModal: false,
    },
  ).then(() => {
    if (!salasasaClient.acceptReconnect()) {
      ElMessage.error(tr('重连请求发送失败，请重新连接后再试'))
    }
  }).catch(() => {
    // Keep the pending offer so entering or refreshing the 2D lobby asks again.
  }).finally(() => {
    reconnectPromptOpen = false
  })
}

const availablePools = computed(() => rankedPools(queueStatus.value))
const activeRule = ref('guobiao')
const activePool = computed(() => availablePools.value.find(p => p.key === activeRule.value))
const isEloPool = computed(() => activePool.value?.queues.some(queue => queue.tier === 'elo'))
const selectedRating = computed(() => session.rank?.ratings?.[activeRule.value])
const selectedRank = computed(() => activeRule.value === 'guobiao' ? session.rank?.guobiao_rank : selectedRating.value?.rank_name || '10级')
const tierGroups = computed(() => Object.entries(tierNames).map(([key, title]) => ({
  key, title, queues: (activePool.value?.queues || []).filter(q => q.tier === key),
})).filter(tier => tier.queues.length))
const onlineFriends = ref([])
const friendId = ref(null)
const now = ref(Date.now())
const currentInvites = computed(() => session.invites.filter(item => item.expires_at * 1000 > now.value))
function refreshFriends() {
  if (session.status === 'online') salasasaClient.send({ type: 'friend/list_friends' })
}
watch([activeRule, () => session.status], () => {
  if (activeRule.value === 'sichuan_doubles') refreshFriends()
})
function sendParty(op, fields = {}) {
  if (!salasasaClient.send({ type: `party/${op}`, ...fields })) ElMessage.error('游戏连接尚未就绪')
}
function respondInvite(invite, accept) {
  sendParty('respond', { invite_id: invite.invite_id, accept })
  if (accept) activeRule.value = 'sichuan_doubles'
}

const totalWaiting = computed(() => Object.values(queueStatus.value)
  .reduce((total, status) => total + Number(status?.waiting ?? 0), 0))
const totalPlaying = computed(() => Object.values(queueStatus.value)
  .reduce((total, status) => total + Number(status?.playing ?? 0), 0))
const joinedQueueLabel = computed(() => {
  for (const pool of availablePools.value) {
    const queue = pool.queues.find((item) => item.queueKey === joinedQueue.value)
    if (queue) return queue.label
  }
  return joinedQueue.value || '排位场'
})

function formatPt(value) {
  const score = Number(value)
  if (!Number.isFinite(score)) return '—'
  return new Intl.NumberFormat('zh-CN', { maximumFractionDigits: 2 }).format(score)
}

function formatRankPt(row) {
  const progress = getPromotionProgress(row?.guobiao_rank, row?.guobiao_score)
  const current = formatPt(progress?.current ?? row?.guobiao_score)
  const target = progress?.target
  return target == null ? current : `${current}/${formatPt(target)}`
}

function canEnterTier(tierKey) {
  if (tierKey === 'elo') return true
  const rankIndex = getRankEntry(selectedRank.value)?.index ?? 0
  if (tierKey === 'mcrpl') return rankIndex >= 16 || Boolean(session.rank?.is_mcrpl_qualified)
  if (tierKey === 'intermediate' && rankIndex >= 16) return false
  if (tierKey === 'beginner') return true
  if (tierKey === 'intermediate') {
    return rankIndex >= 9 || Boolean(session.rank?.is_intermediate_qualified)
  }
  if (tierKey === 'advanced') {
    return rankIndex >= 13 || Boolean(session.rank?.is_advanced_qualified)
  }
  return false
}

async function refreshLeaderboard() {
  leadersBusy.value = true
  try {
    leaders.value = await publicApiGet(leaderboardUrl(20))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : '排行榜加载失败')
  } finally {
    leadersBusy.value = false
  }
}

function handleResponse(response) {
  if (response.type === 'friend/list_friends') onlineFriends.value = (response.friend_list || []).filter(f => f.state === 'online')
  roomPanelRef.value?.handleResponse?.(response)
  if (response.type === 'message' && response.message === 'login_kickout') {
    void ElMessageBox.alert(
      response.message_info?.content || '当前 2D 连接已失效，该账号刚刚在另一个 2D 或 3D 客户端登录。',
      response.message_info?.title || '账号已在其他客户端登录',
      {
        type: 'warning',
        confirmButtonText: '知道了',
        closeOnClickModal: false,
        closeOnPressEscape: false,
      },
    )
    return
  }
  if (response.type === 'message' && response.message === 'reconnect_ask') {
    promptReconnectOffer()
    return
  }
  if (response.type === 'match/queue_status' && response.queue_status) queueStatus.value = response.queue_status
  if (response.type === 'tips' && response.message) {
    ElMessage[response.success === false ? 'error' : 'info'](response.message)
  }
  if (response.type === 'error_message' && response.message) {
    ElMessage.error(response.message)
  }
}

async function refreshQueueStatus() {
  now.value = Date.now()
  if (session.status === 'online') {
    salasasaClient.send({ type: 'match/get_queue_status' })
    return
  }
  try {
    const status = await publicApiGet(queueStatusUrl())
    if (session.status !== 'online') queueStatus.value = status
  } catch (error) {
    console.warn('[2D] 公开匹配人数加载失败', error)
  }
}

function formatLoss(loss, placeCoeff, formatMult = 1) {
  const value = formatHelpNumber(loss * placeCoeff * formatMult)
  return value ? `-${value}` : '0'
}

watch(() => session.status, (status) => {
  if (queueTimer) window.clearInterval(queueTimer)
  void refreshQueueStatus()
  queueTimer = window.setInterval(() => void refreshQueueStatus(), 5_000)
}, { immediate: true })

function ensureConnected() {
  if (session.player && session.status === 'online') return true
  if (auth.isLoggedIn) {
    void connectWithWebsite()
    return false
  }
  goWebsiteLogin()
  return false
}

function joinQueue(queueKey, tierKey) {
  if (!ensureConnected()) return
  if (inCustomRoom.value) {
    ElMessage.warning('请先离开自定义房间再匹配')
    return
  }
  if (session.joinPending || session.joinedQueue || session.matchFound) return
  if (!canEnterTier(tierKey)) {
    ElMessage.warning('段位不足，无法进入该场次')
    return
  }
  session.beginJoin()
  const request = activeRule.value === 'sichuan_doubles' ? { type: 'party/queue' } : { type: 'match/join_queue', queue_type: queueKey }
  if (!salasasaClient.send(request)) {
    session.clearMatch()
    ElMessage.error('游戏连接尚未就绪')
  }
}

function leaveQueue() {
  if (!salasasaClient.send({ type: 'match/leave_queue' })) ElMessage.error('游戏连接尚未就绪')
}

function goWebsiteLogin() {
  router.push({ path: '/login', query: { redirect: '/2d' } })
}

async function connectWithWebsite({ silent = false } = {}) {
  if (!auth.loaded) await auth.fetchMe()
  const token = getPlayerToken()
  if (!token || !auth.isLoggedIn) {
    goWebsiteLogin()
    return
  }
  loginBusy.value = true
  try {
    await session.loginWithWebsiteToken(token)
    if (!silent) ElMessage.success('已使用网站登录态连接游戏')
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : '连接游戏失败')
  } finally {
    loginBusy.value = false
  }
}

function handleLogout() {
  inCustomRoom.value = false
  auth.logout()
}

function openPlayer(row) {
  router.push({ path: '/player-data', query: { player: String(row.user_id) } })
}

function openDataStation() {
  const userId = session.player?.user_id ?? auth.userId
  if (userId != null) {
    router.push({ path: '/player-data', query: { player: String(userId) } })
    return
  }
  router.push('/player-data/platform')
}

onMounted(async () => {
  unsubscribe = salasasaClient.subscribe(handleResponse)
  try {
    await Promise.all([
      import('./Game.vue'),
      auth.loaded ? Promise.resolve() : auth.fetchMe(),
    ])
    await Promise.all([session.init(), refreshLeaderboard()])
    promptReconnectOffer()
  } catch (error) {
    console.error('[2D] 资源预加载失败', error)
    const detail = error instanceof Error && error.message
      ? error.message
      : '请检查网络后刷新页面'
    ElMessage.error(`2D 资源加载失败：${detail}`)
  }
})

onBeforeUnmount(() => {
  unsubscribe?.()
  if (queueTimer) window.clearInterval(queueTimer)
})
</script>

<style scoped src="./Lobby.css"></style>
