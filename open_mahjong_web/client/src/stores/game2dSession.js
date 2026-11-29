import { defineStore } from 'pinia'
import { ElMessage } from 'element-plus'
import { getPlayerToken } from '@/api/playerClient'
import { salasasaClient } from '@/game2d/salasasa/client'
import { preloadGame2dResources } from '@/game2d/game/resources'
import { tableRule, isTableStart } from '@/game2d/salasasa/rankedQueues'
import { updateSpectatorRequests } from '@/game2d/salasasa/realtimeSpectator'

let stateSubscribed = false
let matchSubscribed = false
let restorePromise = null
let matchCountdownTimer = null
const MATCH_FOUND_DELAY_SECONDS = 5

export const useGame2dSessionStore = defineStore('game2dSession', {
  state: () => ({
    status: salasasaClient.status,
    player: salasasaClient.loginInfo,
    rank: salasasaClient.rankData,
    restoring: true,
    joinedQueue: null,
    matchRevision: -1,
    committed: false,
    party: null,
    invites: [],
    liveRule: null,
    spectatorRequests: [],
    matchFound: false,
    matchFoundRemaining: 0,
    matchFoundAt: null,
    joinPending: false,
  }),
  actions: {
    syncFromClient() {
      const prevStatus = this.status
      this.status = salasasaClient.status
      this.player = salasasaClient.loginInfo
      this.rank = salasasaClient.rankData
      if (this.status !== 'online') {
        this.clearMatch()
        this.matchRevision = -1
        this.spectatorRequests = []
        this.party = null
        this.invites = []
        return
      }
      if (prevStatus !== 'online') {
        salasasaClient.send({ type: 'match/get_queue_status' })
        salasasaClient.send({ type: 'party/get' })
      }
    },
    ensureSubscriptions() {
      if (!stateSubscribed) {
        salasasaClient.subscribeState(() => this.syncFromClient())
        stateSubscribed = true
      }
      if (!matchSubscribed) {
        salasasaClient.subscribe((message) => this.handleMatchMessage(message))
        matchSubscribed = true
      }
    },
    clearMatch() {
      clearInterval(matchCountdownTimer)
      matchCountdownTimer = null
      this.joinedQueue = null
      this.committed = false
      this.matchFound = false
      this.matchFoundRemaining = 0
      this.matchFoundAt = null
      this.joinPending = false
    },
    startMatchCountdown() {
      this.matchFoundAt = Date.now()
      this.matchFoundRemaining = MATCH_FOUND_DELAY_SECONDS
      matchCountdownTimer = setInterval(() => {
        this.matchFoundRemaining = Math.max(0, Math.ceil(
          MATCH_FOUND_DELAY_SECONDS - (Date.now() - this.matchFoundAt) / 1000,
        ))
        if (this.matchFoundRemaining === 0) {
          clearInterval(matchCountdownTimer)
          matchCountdownTimer = null
        }
      }, 100)
    },
    beginJoin() {
      this.joinPending = true
    },
    applyServerQueue(message) {
      if (message.match_revision < this.matchRevision) return
      if (Number.isInteger(message.match_revision)) this.matchRevision = message.match_revision
      if (this.matchFound && !message.match_committed) return
      this.committed = !!message.match_committed
      this.joinedQueue = message.match_queue_type || message.my_queue || null
    },
    handleMatchMessage(message) {
      if (this.spectatorRequests.length || message.type === 'friend/realtime_request_incoming') {
        this.spectatorRequests = updateSpectatorRequests(this.spectatorRequests, message, salasasaClient.lastGameStart, this.player?.user_id)
      }
      if (message.type.startsWith('party/')) {
        if (message.party) this.party = message.party
        if (message.match_revision != null) this.applyServerQueue(message)
        if (message.type === 'party/get' && Array.isArray(message.party_invites)) {
          this.invites = message.party_invites
        }
        if (message.type === 'party/incoming' && message.party_invite?.kind === 'party') {
          const invite = message.party_invite
          if (!this.invites.some(pending => pending.invite_id === invite.invite_id)) this.invites.push(invite)
        }
        if ((message.type === 'party/respond' || message.type === 'party/invite_closed') && message.party_invite) {
          this.invites = this.invites.filter(item => item.invite_id !== message.party_invite.invite_id)
        }
        if (message.type === 'party/queue') this.joinPending = false
        if (message.success === false) ElMessage.warning(message.message)
        else if (message.type === 'party/invite') ElMessage.success('已发送组队邀请')
        return
      }
      if (message.type === 'match/queue_status') {
        this.applyServerQueue(message)
        return
      }
      if (message.type === 'match/join_queue_done') {
        this.joinPending = false
        this.applyServerQueue(message)
        if (message.success) {
          ElMessage.success(message.message || '已加入匹配')
        } else if (message.message) ElMessage.warning(message.message)
        return
      }
      if (message.type === 'match/leave_queue_done') {
        this.applyServerQueue(message)
        if (message.success) ElMessage.success(message.message || '已取消匹配')
        else if (message.message) ElMessage.warning(message.message)
        return
      }
      if (message.type === 'match/match_found') {
        this.applyServerQueue(message)
        this.joinPending = false
        if (!this.matchFound) {
          this.matchFound = true
          this.startMatchCountdown()
          ElMessage.success(message.message || '匹配成功，即将开局')
        }
        return
      }
      if (message.type === 'match/failed') {
        this.clearMatch()
        ElMessage.warning(message.message || '匹配开局失败，请重新匹配')
        return
      }
      if (this.joinPending && (message.type === 'tips' || message.type === 'error_message') && message.success === false) {
        this.joinPending = false
        return
      }
      if (isTableStart(message)) {
        this.liveRule = tableRule(message.type)
        this.clearMatch()
        void this.navigateToGameIfNeeded()
      }
    },
    async navigateToGameIfNeeded() {
      const { default: router } = await import('@/router')
      if (router.currentRoute.value.path !== '/2d/game') {
        router.push('/2d/game')
      }
    },
    async init() {
      this.ensureSubscriptions()
      const websiteToken = getPlayerToken()
      if (!restorePromise || (websiteToken && !salasasaClient.loginInfo)) {
        this.restoring = true
        restorePromise = preloadGame2dResources()
          .then(() => salasasaClient.restore(websiteToken))
          .finally(() => {
            this.restoring = false
            this.syncFromClient()
          })
      }
      await restorePromise
    },
    async loginWithWebsiteToken(token) {
      this.ensureSubscriptions()
      await preloadGame2dResources()
      await salasasaClient.connectWithToken(token)
      this.syncFromClient()
    },
    async login(username, password) {
      this.ensureSubscriptions()
      await preloadGame2dResources()
      await salasasaClient.connect(username, password)
      this.syncFromClient()
    },
    async reconnect() {
      const token = getPlayerToken()
      if (!token) throw new Error('网站登录状态已失效，请重新登录')
      restorePromise = null
      this.ensureSubscriptions()
      await preloadGame2dResources()
      await salasasaClient.connectWithToken(token)
      this.syncFromClient()
    },
    disconnectForGameExit() {
      this.clearMatch()
      salasasaClient.disconnectForGameExit()
      restorePromise = null
      this.syncFromClient()
    },
    logout() {
      this.clearMatch()
      salasasaClient.logout()
      restorePromise = null
      this.syncFromClient()
    },
  },
})
