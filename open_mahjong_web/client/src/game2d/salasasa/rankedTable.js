import { SettlementSync } from './settlementSync.js'
import { isTableStart, tableRule } from './rankedQueues.js'

export const suits = ['', '万', '筒', '条']
export const actionNames = {
  pass: '过', force_pass: '强制过', hu_self: '自摸', hu_first: '和牌', hu_second: '和牌', hu_third: '和牌',
  chi_left: '吃', chi_mid: '吃', chi_right: '吃', peng: '碰', gang: '明杠', angang: '暗杠', jiagang: '加杠',
  nuki: '拔北', buhua: '补花', riichi_cut: '立直', kyuushu: '九种九牌', kyuushu_kyuuhai: '九种九牌',
  supplement: '补牌', claim: '亮牌', kong: '杠', win: '和牌', ready: '确认',
  sequence: '吃', triplet: '碰', rainbow: '虹', dingque: '定缺', xueliu_exchange_three: '换三张',
}
const normalTile = t => t >= 7011 && t <= 8047 ? t % 1000 : ({ 105: 15, 205: 25, 305: 35 })[t] ?? t
function pieces(mask = []) {
  const slots = []
  for (let i = 0; i + 1 < mask.length; i += 2) {
    if (mask[i] !== 4) slots.push({ mode: mask[i], tile: mask[i + 1] })
  }
  return slots
}

export class RankedTable {
  constructor(userId) {
    this.userId = userId
    this.gameInfo = null
    this.seats = []
    this.hand = []
    this.prompt = {}
    this.sync = new SettlementSync()
    this.tick = 0
    this.eventId = 0
    this.lastHongqueEvents = []
    this.ready = {}
  }
  get me() { return this.seats.find(p => p.user_id === this.userId) }
  get actions() { return this.prompt.action_list || [] }
  get scoreChanges() { return this.result?.sichuan_settlement?.changes ?? this.result?.score_changes }
  get teamResults() {
    const board = this.result?.sichuan_settlement
    return (board?.team_totals ?? []).map((score, team) => ({ team, score, change: board.team_changes[team] }))
  }

  apply(message) {
    const start = isTableStart(message)
    if (!start && (!this.id || (message.gamestate_id && message.gamestate_id !== this.id))) return false
    if (!this.sync.accept(message.settlement_sync, start, message.received_monotonic_ms)) return false
    const kind = message.type.split('/').at(-1)
    if (start) {
      this.id = message.gamestate_id || message.game_info.gamestate_id
      this.rule = tableRule(message.type)
      const snapshot = message.hongque_state || message.game_info
      this.roomType = snapshot.room_type
      this.subRule = snapshot.sub_rule
      this.final = null
      this.result = null
      this.dora = []
      this.ready = {}
      this.prompt = {}
    }
    if (message.hongque_state) {
      this.hongque(message.hongque_state)
      this.updateDeadline(message.hongque_state, message.received_monotonic_ms)
    }
    if (message.game_info && (start || kind === 'xueliu_continue')) this.snapshot(message.game_info)
    if (start && message.settlement_restore?.length) {
      for (const saved of message.settlement_restore) this.result = saved.show_result_info ?? this.result
    }
    const ask = message.ask_hand_action_info || message.ask_other_action_info
    if (ask) {
      this.tick = ask.action_tick
      this.prompt = ask.player_index == null || ask.player_index === this.me?.index ? ask : {}
      this.updateDeadline(ask, message.received_monotonic_ms)
      if (message.ask_hand_action_info) this.current = ask.player_index
      if (ask.remain_tiles != null) this.remaining = ask.remain_tiles
      if (ask.action_list?.length) this.result = null
    }
    if (message.do_action_info) this.action(message.do_action_info)
    if (kind === 'dingque_done') {
      for (const seat of this.seats) seat.suit = message.show_result_info?.player_to_dingque?.[seat.index]
      this.prompt = {}
    }
    if (kind === 'show_result') {
      this.result = message.show_result_info
      this.tick = this.result?.action_tick ?? this.tick
      const winner = this.seats.find(p => p.index === this.result?.hepai_player_index)
      if (winner && this.rule === 'sichuan') winner.won = true
      this.prompt = {}
    }
    const scores = message.show_result_info?.player_to_score || message.refresh_player_tag_list_info?.player_to_score
    for (const seat of this.seats) {
      seat.score = scores?.[seat.index] ?? seat.score
      if (message.refresh_player_tag_list_info?.riichi_accepted_player_index === seat.index) seat.riichi = true
    }
    if (message.unlimited_info) this.unlimited = message.unlimited_info
    if (message.dora_indicators) this.dora = [...message.dora_indicators, ...(message.kan_dora_indicators || [])]
    this.ready = message.ready_status_info?.player_to_ready ?? message.settlement_sync?.player_to_ready ?? this.ready
    if (message.game_end_info) {
      this.final = Object.values(message.game_end_info.player_final_data).sort((a,b) => a.rank - b.rank)
      this.prompt = {}
    }
    return true
  }

  updateDeadline(ask, received = performance.now()) {
    const bank = ask.remaining_time_ms ?? ask.remaining_time * 1000
    const step = ask.is_tactical_recheck ? 0 : ask.step_remaining_ms ?? (ask.step_remaining ?? this.stepTime ?? 0) * 1000
    this.deadline = Number.isFinite(bank) ? received + Math.max(0, bank + step) : null
  }

  snapshot(game) {
    this.gameInfo = game
    this.queue = game.match_queue_type
    this.stepTime = game.step_time
    this.round = game.current_round
    this.current = game.current_player_index
    this.remaining = game.tile_count
    this.tick = game.action_tick
    this.dora = [...(game.dora_indicators || []), ...(game.kan_dora_indicators || [])]
    this.unlimited = game.unlimited_info
    this.result = null
    this.prompt = {}
    this.seats = game.players_info.map(p => ({
      index: p.player_index, user_id: p.user_id, username: p.username, score: p.score,
      river: [...(p.discard_tiles || [])], horizontal: [...(p.discard_riichi_flags || [])],
      melds: (p.combination_tiles || []).map((target,i) => ({ target, slots: pieces(p.combination_mask?.[i]) })),
      flowers: [...(p.huapai_list || [])], team: p.team_id, suit: p.dingque_suit, riichi: p.riichi_accepted,
      won: p.is_hu || p.has_won, count: p.hand_tiles_count, locked: p.post_hu_lock,
    }))
    const own = game.players_info.find(p => p.user_id === this.userId)
    this.hand = [...(own?.hand_tiles || [])]
    this.drawn = own?.has_draw_slot ?? (this.hand.length % 3 === 2 && this.current === own?.player_index)
  }

  remove(seat, tiles) {
    seat.count = Math.max(0, seat.count - tiles.length)
    if (seat !== this.me) return
    for (const tile of tiles) {
      const i = this.hand.indexOf(tile)
      if (i >= 0) this.hand.splice(i,1)
    }
    this.drawn = false
  }
  draw(seat, tile) {
    seat.count++
    if (seat === this.me && tile) { this.hand.push(tile); this.drawn = true }
  }
  action(info) {
    const seat = this.seats.find(p => p.index === info.action_player)
    if (!seat || info.is_claim) return
    this.tick = info.action_tick
    this.prompt = {}
    for (const action of info.action_list) {
      if (action === 'cut') {
        this.remove(seat, [info.cut_tile])
        seat.river.push(info.cut_tile)
        seat.horizontal.push(!!info.is_riichi_horizontal)
        this.lastDiscarder = seat.index
      } else if (action.startsWith('deal_')) {
        this.draw(seat, info.deal_tile)
      } else if (action === 'buhua' || action === 'nuki' || action === 'rob_kan') {
        const tile = info.buhua_tile ?? info.cut_tile ?? 44
        this.remove(seat, [tile])
        if (action !== 'rob_kan') seat.flowers.push(tile)
      } else if (info.combination_mask && (action.startsWith('chi_') || ['peng','gang','jiagang','angang'].includes(action))) {
        const slots = pieces(info.combination_mask)
        const meld = { target: info.combination_target, slots }
        if (action === 'jiagang') {
          meld.target = meld.target?.replace(/^k/, 'g')
          const index = seat.melds.findIndex(m => m.target?.slice(1) === meld.target?.slice(1))
          if (index >= 0) seat.melds[index] = meld
          this.remove(seat, slots.filter(s => s.mode === 3).map(s => s.tile))
        } else {
          seat.melds.push(meld)
          this.remove(seat, slots.filter(s => s.mode !== 1).map(s => s.tile))
          if (action !== 'angang') {
            const from = this.seats.find(p => p.index === (info.cut_from_player ?? this.lastDiscarder))
            from?.river.pop()
            from?.horizontal.pop()
          }
        }
      }
    }
    for (const p of this.seats) p.score += info.gang_score_changes?.[p.index] || 0
  }

  hongque(state) {
    this.hongqueState = state
    this.lastHongqueEvents = []
    if (state.last_discard) {
      this.lastDiscarder = state.last_discard.player
      this.lastDiscardTile = state.last_discard.tile
    }
    if (state.players) {
      this.roomId = state.room_id
      this.gameInfo = null
      this.roomType = state.room_type
      this.subRule = state.sub_rule ?? 'hongque/v1.6'
      this.stepTime = state.step_time
      this.queue = state.match_queue_type
      this.hand = [...state.hand]
      this.drawn = state.pending_draw?.player === state.you
      this.seats = state.players.map(p => ({ ...p, count: p.hand_count, river: [...p.discards], flowers: [],
        melds: p.melds.map(m => ({ ...m, slots: m.tiles.map(tile => ({tile})) })) }))
      this.eventId = Math.max(0, ...(state.events || []).map(e => e.id))
    } else for (const e of state.events || []) {
      if (e.id <= this.eventId) continue
      this.eventId = e.id
      this.lastHongqueEvents.push(e)
      const seat = this.seats.find(p => p.index === e.player)
      if (!seat) continue
      if (e.type === 'draw' || e.type === 'supplement') this.draw(seat, e.tile)
      else if (e.type === 'discard') {
        this.remove(seat, [e.tile]); seat.river.push(e.tile)
        this.lastDiscarder = e.player
        this.lastDiscardTile = e.tile
      }
      else if (e.type !== 'claim_apply' && e.hand_tiles && e.tiles) {
        this.remove(seat, e.hand_tiles)
        const meld = { kind: e.type, tiles: [...e.tiles], from_player: e.from_player,
          claimed_tile: e.claimed_tile ?? e.tile, added_tiles: e.type === 'kong' ? [...(e.hand_tiles ?? [])] : [],
          slots: e.tiles.map(tile => ({tile})) }
        if (e.type === 'kong') seat.melds[e.meld_index] = meld
        else {
          seat.melds.push(meld)
          this.seats.find(p => p.index === e.from_player)?.river.pop()
        }
      }
    }
    this.tick = state.action_tick
    this.round = state.round
    this.current = state.current_player
    this.remaining = state.wall_count
    this.prompt = { action_list: state.legal_actions, candidates: state.candidates }
    this.result = state.round_result
    if (this.result?.scores) for (const p of this.seats) p.score = this.result.scores[p.index]
  }

  canDiscard(index, riichi = false) {
    if (!this.actions.includes(this.rule === 'hongque' ? 'discard' : 'cut')) return false
    const tile = this.hand[index]
    if (riichi && !this.prompt.riichi_candidate_cuts?.[tile]) return false
    if (this.prompt.forbidden_cut_tiles?.some(t => normalTile(t) === normalTile(tile))) return false
    if (this.prompt.forced_cut_tiles?.length && !this.prompt.forced_cut_tiles.includes(tile)) return false
    if ((this.me?.riichi || this.me?.locked) && this.drawn && index !== this.hand.length - 1) return false
    const suit = this.me?.suit
    return !suit || Math.floor(tile / 10) === suit || !this.hand.some(t => Math.floor(t / 10) === suit)
  }

  choices() {
    const out = []
    for (const action of new Set(this.actions)) {
      if (['cut','discard'].includes(action)) continue
      if (action === 'dingque') {
        for (const n of [1,2,3]) out.push({ action, label: '缺' + suits[n], targetTile: n })
      } else if (['claim','kong','win'].includes(action)) {
        for (const c of this.prompt.candidates.filter(c => action === 'claim' || c.kind === action)) {
          out.push({ action, candidate_id: c.id, label: actionNames[c.kind] || actionNames[action], tiles: c.tiles || c.hand_tiles })
        }
      } else if (action === 'angang' || action === 'jiagang' || action === 'buhua') {
        const tiles = this.hand.map(normalTile)
        const available = this.me?.suit ? tiles.filter(t => Math.floor(t / 10) !== this.me.suit) : tiles
        const targets = this.prompt.kong_candidates?.[action] || [...new Set(available)].filter(t =>
          action === 'buhua' ? t >= 51 && t <= 58 : action === 'angang' ? tiles.filter(v => v === t).length === 4
            : this.me.melds.some(m => m.target === 'k' + t))
        for (const targetTile of targets) out.push({ action, label: actionNames[action], targetTile, tiles: [targetTile] })
      } else if (action === 'nuki') {
        const targets = this.prompt.nuki_candidates || [...new Set(this.hand.filter(tile => normalTile(tile) === 44))]
        for (const targetTile of targets) out.push({ action, label: actionNames[action], targetTile, tiles: [targetTile] })
      } else if (action.startsWith('chi_')) {
        const t = normalTile(this.prompt.cut_tile)
        const offset = {chi_left: -2, chi_mid: -1, chi_right: 1}[action]
        const fallback = [t + offset, t + (action === 'chi_mid' ? 1 : offset + 1)]
        const options = this.prompt.chi_candidates?.[action] || [fallback]
        options.forEach((tiles, chiComboIndex) => out.push({ action, chiComboIndex, tiles, label: '吃' }))
      } else out.push({ action, label: actionNames[action] || action })
    }
    return out
  }

  command(action, fields = {}) {
    const base = { gamestate_id: this.id, action_tick: this.tick }
    if (action === 'ready' && this.sync.current?.result_id) base.settlement_id = this.sync.current.result_id
    if (this.rule === 'hongque') return { ...base, type: 'gamestate/hongque/action', action, ...fields }
    const prefix = this.rule === 'riichi' ? 'riichi' : 'GB'
    if (action === 'cut' || action === 'riichi_cut') return { ...base, type: 'gamestate/' + prefix + '/' + (action === 'cut' ? 'cut_tile' : action), ...fields }
    return { ...base, type: 'gamestate/' + prefix + '/send_action', action, ...fields }
  }
}
