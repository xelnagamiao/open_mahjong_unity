import { parseReplayJSON } from '../../utils/browserRecordMigration.js'
import { tableRule, isTableStart } from './rankedQueues.js'
import type {
  ConnectionStatus,
  SalasasaLoginInfo,
  SalasasaRankData,
  SalasasaResponse,
  StoredCredentials,
} from './types'

type MessageListener = (message: SalasasaResponse) => void
type StateListener = () => void

function makeConnectionId(): string {
  return crypto.randomUUID()
}

function buildSocketUrl(connectionId: string): string {
  const origin = window.location.origin.replace(/^http/, 'ws')
  return new URL(`/2d/ws/${connectionId}`, origin).toString()
}

class SalasasaClient {
  private socket: WebSocket | null = null
  private statusValue: ConnectionStatus = 'idle'
  private loginValue: SalasasaLoginInfo | null = null
  private rankValue: SalasasaRankData | null = null
  private lastGameStartValue: SalasasaResponse | null = null
  private lastVoteUpdateValue: SalasasaResponse | null = null
  private reconnectOfferValue = false
  /**
   * Ordered table messages since the latest game_start, kept only until the
   * Game page drains them. Survives Lobby→Game navigation where Lobby
   * unsubscribes before Game subscribes (first hand ask is otherwise lost when
   * nobody needs opening flowers).
   */
  private guobiaoBuffer: SalasasaResponse[] = []
  private guobiaoBufferActive = false
  private credentials: StoredCredentials | null = null
  private listeners = new Set<MessageListener>()
  private stateListeners = new Set<StateListener>()
  private connectPromise: Promise<SalasasaLoginInfo> | null = null
  private heartbeatTimer: number | null = null
  private heartbeatLastPongAt = 0
  private restoreBlockedToken: string | null = null
  private intentionalClose = false

  get status(): ConnectionStatus { return this.statusValue }
  get loginInfo(): SalasasaLoginInfo | null { return this.loginValue }
  get rankData(): SalasasaRankData | null { return this.rankValue }
  get lastGameStart(): SalasasaResponse | null { return this.lastGameStartValue }
  get lastVoteUpdate(): SalasasaResponse | null { return this.lastVoteUpdateValue }
  get hasReconnectOffer(): boolean { return this.reconnectOfferValue }
  get isLoggedIn(): boolean { return this.loginValue !== null && this.statusValue === 'online' }

  /**
   * Take the buffered game_start…ask stream for the Game page, then stop
   * buffering until the next game_start (live subscribe owns the rest).
   */
  drainGuobiaoBuffer(): SalasasaResponse[] {
    const buffered = this.guobiaoBuffer
    this.guobiaoBuffer = []
    this.guobiaoBufferActive = false
    return buffered
  }

  subscribe(listener: MessageListener): () => void {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }

  subscribeState(listener: StateListener): () => void {
    this.stateListeners.add(listener)
    return () => this.stateListeners.delete(listener)
  }

  private emitState(): void {
    for (const listener of this.stateListeners) listener()
  }

  private setStatus(status: ConnectionStatus): void {
    if (status !== 'online') this.lastVoteUpdateValue = null
    this.statusValue = status
    this.emitState()
  }

  async restore(preferredToken?: string | null): Promise<SalasasaLoginInfo | null> {
    const token = (preferredToken || '').trim()
    if (!token) return null
    if (token === this.restoreBlockedToken) return null
    try {
      return await this.connectWithToken(token)
    } catch {
      this.logout()
      return null
    }
  }

  connectWithToken(token: string): Promise<SalasasaLoginInfo> {
    const cleanToken = token.trim()
    this.restoreBlockedToken = null
    if (!cleanToken) return Promise.reject(new Error('缺少网站登录凭证'))
    return this.openConnection({ mode: 'token', token: cleanToken })
  }

  connect(username: string, password: string): Promise<SalasasaLoginInfo> {
    const cleanUsername = username.trim()
    if (!cleanUsername || !password) return Promise.reject(new Error('请输入用户名和密码'))
    return this.openConnection({ mode: 'password', username: cleanUsername, password })
  }

  private openConnection(credentials: StoredCredentials): Promise<SalasasaLoginInfo> {
    if (this.connectPromise) return this.connectPromise

    this.intentionalClose = false
    this.credentials = credentials
    this.setStatus('connecting')

    this.connectPromise = new Promise<SalasasaLoginInfo>((resolve, reject) => {
      const socket = new WebSocket(buildSocketUrl(makeConnectionId()))
      let authenticationFailed = false
      this.socket = socket
      const timeout = window.setTimeout(() => {
        reject(new Error('连接服务器超时'))
        socket.close()
      }, 12_000)

      socket.onopen = () => {
        if (credentials.mode === 'token') {
          socket.send(JSON.stringify({
            type: 'login',
            token: credentials.token,
            is_tourist: false,
          }))
        } else {
          socket.send(JSON.stringify({
            type: 'login',
            username: credentials.username,
            password: credentials.password,
            is_tourist: false,
          }))
        }
      }

      socket.onmessage = (event) => {
        if (this.socket !== socket) return
        let message: SalasasaResponse
        try {
          const parse = typeof event.data === 'string' && event.data.includes('"record_detail"')
            ? parseReplayJSON : JSON.parse
          message = parse(event.data) as SalasasaResponse
        }
        catch { return }
        message.received_monotonic_ms = performance.now()
        const loginKickedOut = message.type === 'message' && message.message === 'login_kickout'
        if (tableRule(message.type)
          || ['gamestate/closed', 'gamestate/timeout_auto_moqie', 'gamestate/vote_end', 'gamestate/vote_update',
            'switch_seat', 'refresh_player_tag_list'].includes(message.type)) {
          const activeId = this.lastGameStartValue?.gamestate_id ?? this.lastGameStartValue?.game_info?.gamestate_id
          const originId = message.gamestate_id ?? message.game_info?.gamestate_id
          // Filter before changing buffers or notifying the page. A stale end
          // or reconnect snapshot must not replace a different active table.
          if (activeId && originId && originId !== activeId) return
        }

        if (message.type === 'login') {
          window.clearTimeout(timeout)
          if (message.success && message.login_info) {
            this.loginValue = message.login_info
            this.rankValue = message.rank_data ?? null
            this.setStatus('online')
            this.startHeartbeat()
            resolve(message.login_info)
          } else {
            authenticationFailed = true
            this.credentials = null
            reject(new Error(message.message || '登录失败'))
            socket.close()
          }
        }

        if (
          !this.loginValue
          && this.statusValue === 'connecting'
          && message.type !== 'login'
          && message.success === false
          && ['tips', 'error_message', 'message'].includes(message.type)
        ) {
          window.clearTimeout(timeout)
          authenticationFailed = true
          this.credentials = null
          reject(new Error(message.message || '登录失败'))
          socket.close()
        }

        if (message.type === 'message' && message.message === 'reconnect_ask') {
          this.reconnectOfferValue = true
        }
        if (message.type === 'pong') {
          this.heartbeatLastPongAt = Date.now()
        }
        if (isTableStart(message)) {
          this.reconnectOfferValue = false
          if (!this.lastGameStartValue) this.lastVoteUpdateValue = null
          this.lastGameStartValue = message
          this.guobiaoBuffer = [message]
          this.guobiaoBufferActive = true
        } else if (
          this.guobiaoBufferActive
          && typeof message.type === 'string'
          && tableRule(message.type)
        ) {
          this.guobiaoBuffer.push(message)
        }
        if (message.type === 'gamestate/closed' || message.type === 'gamestate/vote_end') {
          this.reconnectOfferValue = false
          this.lastGameStartValue = null
          this.lastVoteUpdateValue = null
          this.guobiaoBuffer = []
          this.guobiaoBufferActive = false
        }
        if (tableRule(message.type) && message.type.endsWith('/game_end')) {
          const own = Object.values(message.game_end_info?.player_final_data ?? {}).find(p => p.user_id === this.loginValue?.user_id)
          if (this.rankValue && own?.rating_rule) {
            const previous = this.rankValue.ratings?.[own.rating_rule]
            const rating = {
              ...previous, rank_name: own.rank_after ?? previous?.rank_name,
              rank_score: own.score_after ?? previous?.rank_score, elo: own.elo_after ?? previous?.elo,
              games: own.rating_games ?? previous?.games,
            }
            this.rankValue = { ...this.rankValue, ratings: { ...this.rankValue.ratings, [own.rating_rule]: rating } }
            if (own.rating_rule === 'guobiao') {
              this.rankValue.guobiao_rank = own.rank_after ?? this.rankValue.guobiao_rank
              this.rankValue.guobiao_score = own.score_after ?? this.rankValue.guobiao_score
            }
            this.emitState()
          }
          this.reconnectOfferValue = false
          this.lastGameStartValue = null
          this.lastVoteUpdateValue = null
          this.guobiaoBuffer = []
          this.guobiaoBufferActive = false
        }
        if (message.type === 'gamestate/vote_update') {
          this.lastVoteUpdateValue = message.vote_info?.phase === 'idle' ? null : message

        }
        for (const listener of this.listeners) listener(message)
        if (loginKickedOut) {
          // A newer 2D/3D login owns the account now. Keep the website token,
          // but terminate this game connection and suppress automatic reconnect.
          const kickedToken = this.credentials?.mode === 'token' ? this.credentials.token : null
          this.logout()
          this.restoreBlockedToken = kickedToken
        }
      }

      socket.onerror = () => {
        window.clearTimeout(timeout)
        reject(new Error('无法连接游戏服务器'))
      }

      socket.onclose = () => {
        // A deliberately closed socket may finish its close handshake after a
        // replacement connection has already been opened. It must not reset
        // the state of that newer connection.
        if (this.socket !== socket) return
        window.clearTimeout(timeout)
        this.stopHeartbeat()
        this.socket = null
        this.connectPromise = null
        if (!authenticationFailed && !this.intentionalClose && this.credentials) {
          this.loginValue = null
          this.setStatus('offline')
        } else {
          this.setStatus('idle')
        }
      }
    }).finally(() => {
      this.connectPromise = null
    })

    return this.connectPromise
  }

  private startHeartbeat(): void {
    this.stopHeartbeat()
    this.heartbeatLastPongAt = Date.now()
    this.heartbeatTimer = window.setInterval(() => {
      if (Date.now() - this.heartbeatLastPongAt > 12_000) {
        const staleSocket = this.socket
        this.socket = null
        this.stopHeartbeat()
        this.connectPromise = null
        this.loginValue = null
        this.setStatus('offline')
        staleSocket?.close(4000, 'heartbeat-timeout')
        return
      }
      this.send({ type: 'ping', client_ts: Date.now() })
    }, 5_000)
  }

  private stopHeartbeat(): void {
    if (this.heartbeatTimer !== null) window.clearInterval(this.heartbeatTimer)
    this.heartbeatTimer = null
    this.heartbeatLastPongAt = 0
  }

  send(message: Record<string, unknown>): boolean {
    if (!this.socket || this.socket.readyState !== WebSocket.OPEN) return false
    this.socket.send(JSON.stringify(message))
    return true
  }

  acceptReconnect(): boolean {
    const sent = this.send({ type: 'reconnect_response', reconnect: true })
    if (sent) this.reconnectOfferValue = false
    return sent
  }

  /**
   * Leave an active table without logging out of the website account.
   * The next lobby/session initialization opens a fresh connection, at which
   * point the server may offer the unfinished game for explicit reconnection.
   */
  disconnectForGameExit(): void {
    this.intentionalClose = true
    this.stopHeartbeat()
    this.loginValue = null
    this.rankValue = null
    this.lastGameStartValue = null
    this.lastVoteUpdateValue = null
    this.guobiaoBuffer = []
    this.guobiaoBufferActive = false
    this.reconnectOfferValue = false
    const socket = this.socket
    this.socket = null
    socket?.close(1000, 'leave-active-game')
    this.connectPromise = null
    this.setStatus('idle')
  }

  logout(): void {
    this.intentionalClose = true
    this.stopHeartbeat()
    this.credentials = null
    this.loginValue = null
    this.rankValue = null
    this.lastGameStartValue = null
    this.lastVoteUpdateValue = null
    this.guobiaoBuffer = []
    this.guobiaoBufferActive = false
    this.reconnectOfferValue = false
    this.socket?.close(1000, 'logout')
    this.socket = null
    this.setStatus('idle')
  }
}

export const salasasaClient = new SalasasaClient()
