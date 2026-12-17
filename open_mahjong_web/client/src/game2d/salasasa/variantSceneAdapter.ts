import { RankedTable } from './rankedTable.js'
import { tableRule, isTableStart } from './rankedQueues.js'
import { mmcrTileToSalasasa, parseMeld, salasasaTileToMmcr } from './gameAdapter'
import { hongqueSceneIdToTile, hongqueTileToSceneId } from '../lib/hongqueTiles'
import type { ActiveSessionSnapshot, GameEventPayload, MeldSnapshot, SeatSnapshot, ViewerAction, ViewerSnapshot } from '../lib/types'

const THREE_TILE_ACTIONS = new Set(['xueliu_exchange_three', 'xueliu_throw_three'])
const DRAW_ACTIONS = new Set(['deal_tile', 'deal_gang_tile', 'deal_buhua_tile', 'deal_nuki_tile'])
const PASS_ACTIONS = new Set(['pass', 'force_pass'])

function cleanNumber(value: unknown, fallback = 0): number {
  const number = Number(value)
  return Number.isFinite(number) ? number : fallback
}

function fanEntries(winner: any): Array<{ name: string; value: string | number }> {
  return (Array.isArray(winner?.fans) ? winner.fans : []).map((fan: any) => {
    if (typeof fan === 'string') return { name: fan, value: '' }
    const name = String(fan?.name ?? fan?.label ?? '')
    const value = fan?.total ?? fan?.value ?? fan?.points ?? ''
    return { name, value }
  }).filter((fan: { name: string }) => fan.name.length > 0)
}

function hongqueMeldMask(meld: any): number[] {
  const tiles = Array.isArray(meld?.tiles) ? meld.tiles : []
  const claimed = meld?.claimed_tile
  if (tiles.length === 4 && meld?.kind === 'kong') {
    const addedTile = meld.added_tiles?.[0] ?? tiles.at(-1)
    const baseTiles = [...tiles]
    const addedIndex = baseTiles.indexOf(addedTile)
    if (addedIndex >= 0) baseTiles.splice(addedIndex, 1)
    let claimedTileUsed = false
    return [
      ...baseTiles.flatMap((tile: string) => {
        const isClaimed = !claimedTileUsed && tile === claimed
        if (isClaimed) claimedTileUsed = true
        return [isClaimed ? 1 : 0, hongqueTileToSceneId(tile)]
      }),
      3,
      hongqueTileToSceneId(addedTile),
    ]
  }
  let claimedTileUsed = false
  return tiles.flatMap((tile: string) => {
    const isClaimed = !claimedTileUsed && tile === claimed
    if (isClaimed) claimedTileUsed = true
    return [isClaimed ? 1 : 0, hongqueTileToSceneId(tile)]
  })
}

function seatMelds(seat: any, rule: string): MeldSnapshot[] {
  const melds = Array.isArray(seat?.melds) ? seat.melds : []
  if (rule === 'hongque') {
    return melds.map((meld: any) => {
      const mask = hongqueMeldMask(meld)
      const kind = String(meld?.kind ?? '')
      return {
        tile: mask[1] ?? 0,
        type: kind === 'sequence' ? 'sequence' : kind === 'kong' ? 'kong' : 'triplet',
        concealed: kind === 'concealed_kong',
        chow_mode: 0,
        meld_from_rel: typeof meld?.from_player === 'number' ? (seat.index - meld.from_player + 4) % 4 : 0,
        physical_mask: mask,
      }
    })
  }

  return melds.map((meld: any) => {
    const mask = Array.isArray(meld?.slots)
      ? meld.slots.flatMap((slot: any) => [slot.mode ?? 0, slot.tile ?? 0])
      : []
    const parsed = parseMeld(String(meld?.target ?? ''), mask, seat.index)
    if (parsed) {
      if (rule === 'riichi' && (mask.length === 6 || mask.length === 8)) {
        parsed.physical_mask = mask.map((value: number, i: number) => i % 2 ? toSceneTile(value, rule) : value)
      }
      return parsed
    }
    const first = meld?.slots?.[0]?.tile ?? 0
    return {
      tile: toSceneTile(first, rule),
      type: 'triplet',
      chow_mode: 0,
      meld_from_rel: 0,
      physical_mask: mask.map((value: number, index: number) => index % 2 ? toSceneTile(value, rule) : value),
    }
  })
}

function toSceneTile(tile: unknown, rule: string): number {
  if (rule === 'hongque') return hongqueTileToSceneId(tile)
  return salasasaTileToMmcr(cleanNumber(tile))
}

function fromSceneTile(tile: unknown, rule: string): number | string {
  const id = cleanNumber(tile)
  if (rule === 'hongque') return hongqueSceneIdToTile(id) ?? ''
  return mmcrTileToSalasasa(id)
}

function playerTags(player: any, rule: string): string[] {
  const tags: string[] = []
  if (player?.suit) tags.push(`缺${['', '万', '筒', '条'][player.suit] ?? ''}`)
  if (player?.riichi || player?.riichi_accepted) tags.push('立直')
  if (player?.team != null || player?.team_id != null) tags.push(`队伍${Number(player.team ?? player.team_id) + 1}`)
  if (player?.won || player?.has_won || player?.is_hu) tags.push('已和')
  if (rule === 'hongque' && player?.online === false) tags.push('离线')
  return tags
}

function actionLabel(action: string): string {
  const labels: Record<string, string> = {
    sequence: '吃', triplet: '碰', rainbow: '虹', kong: '杠', win: '和',
    claim: '亮牌', dingque: '定缺', nuki: '拔北',
  }
  return labels[action] ?? action
}

function seatStatus(snapshot: ActiveSessionSnapshot): any[] {
  return snapshot.seats.map(seat => ({
    seat_index: seat.seat_index,
    duplicate_remaining_tile_count: seat.duplicate_remaining_tile_count,
    score: seat.score,
    afk: seat.afk,
    disconnected: seat.disconnected,
    hand_tile_count: seat.hand_tile_count,
    has_drawn_tile: seat.has_drawn_tile,
    username: seat.username,
    player_id: seat.player_id,
    rank: seat.rank,
    table_tags: seat.table_tags,
  }))
}

export class SalasasaVariantSceneAdapter {
  readonly table: any
  private readonly userId: number
  private rule = ''
  private snapshotValue: ActiveSessionSnapshot | null = null
  private gameInfoValue: any = null
  private lastDiscarder = 0
  private lastDiscardTile: number | string = 0
  private pendingRobKong = false
  private lastPresentedHongqueResultTick = -1
  readonly settlement: any

  constructor(userId: number) {
    this.userId = Number(userId)
    this.table = new RankedTable(this.userId)
    this.settlement = this.table.sync
  }

  get snapshot(): ActiveSessionSnapshot | null { return this.snapshotValue }
  get gameInfo(): any { return this.gameInfoValue }
  get gamestateId(): string | null { return this.table.id ?? null }
  get isExchangeSelectionActive(): boolean { return this.table.actions.some((action: string) => THREE_TILE_ACTIONS.has(action)) }

  accept(message: any): any | null {
    const incomingRule = tableRule(message?.type)
    if (!incomingRule || incomingRule === 'guobiao') return null
    const start = isTableStart(message)
    if (!start && this.table.id && message.gamestate_id && message.gamestate_id !== this.table.id) return null
    const accepted = this.table.apply(message)
    if (accepted === false) return null
    this.rule = this.table.rule ?? incomingRule
    this.refreshGameInfo(message)

    if (start) {
      const snapshot = this.makeSnapshot()
      const restoredResult = message.settlement_restore?.at(-1)?.show_result_info
      if (restoredResult) {
        const result = this.normalizeResult(restoredResult)
        return { snapshot, result, restored: true, sync: message.settlement_sync }
      }
      const result = this.rule === 'hongque' && this.table.result ? this.normalizeResult(this.table.result) : null
      if (result) {
        const restoreSync = message.settlement_restore?.at(-1)?.settlement_sync ?? message.settlement_sync
        this.table.sync.present(restoreSync, true)
        this.lastPresentedHongqueResultTick = Number(restoreSync?.sequence ?? this.table.tick)
      }
      return { snapshot, result: result ?? undefined, restored: Boolean(result), sync: message.settlement_sync }
    }

    const kind = String(message.type).split('/').at(-1)
    if (kind === 'xueliu_continue' && message.game_info) {
      const snapshot = this.makeSnapshot()
      return { snapshot, sync: message.settlement_sync }
    }

    if (this.rule === 'hongque' && message.hongque_state) {
      const events = this.fromHongqueEvents(this.table.lastHongqueEvents ?? [])
      const result = this.table.result ? this.normalizeResult(this.table.result) : null
      const resultTick = Number(message.settlement_sync?.sequence ?? this.table.tick)
      if (result && resultTick !== this.lastPresentedHongqueResultTick
        && this.table.sync.present(message.settlement_sync, Boolean(message.settlement_sync?.restore))) {
        this.lastPresentedHongqueResultTick = resultTick
        const resultEvent = this.fromResult(result)
        return { events: [...events, resultEvent], result, restored: Boolean(message.settlement_sync?.restore), sync: message.settlement_sync }
      }
      const state = message.hongque_state
      const inClaim = state.phase === 'claim'
      const viewer = this.makeViewerSnapshot(this.table.prompt, !inClaim)
      const kind = inClaim ? 'claim_prompt' : Number(state.current_player) === Number(this.table.me?.index)
        ? 'hand_prompt' : 'state_refresh'
      const actor = inClaim ? this.lastDiscarder : Number(state.current_player ?? 0)
      const control = this.event('control', kind, actor, state.action_tick, viewer, {
        tile: toSceneTile(this.lastDiscardTile, this.rule),
      })
      return { events: [...events, control], sync: message.settlement_sync }
    }

    if (message.ask_hand_action_info || message.ask_other_action_info) {
      const info = message.ask_hand_action_info ?? message.ask_other_action_info
      const handPrompt = Boolean(message.ask_hand_action_info)
      const viewer = this.makeViewerSnapshot(info, handPrompt)
      const event = this.event('control', handPrompt ? 'hand_prompt' : 'claim_prompt',
        handPrompt ? (info.player_index ?? this.table.current ?? 0) : this.lastDiscarder,
        info.action_tick, viewer, { tile: toSceneTile(info.cut_tile, this.rule) })
      return { event }
    }

    if (message.do_action_info) {
      const events = this.fromServerActions(message.do_action_info)
      return events.length ? { events } : null
    }

    if (kind === 'show_result' && message.show_result_info) {
      if (!this.table.sync.present(message.settlement_sync, Boolean(message.settlement_sync?.restore))) return null
      const result = this.normalizeResult(message.show_result_info)
      const event = message.settlement_sync?.restore ? undefined : this.fromResult(result)
      return { event, result, restored: Boolean(message.settlement_sync?.restore), sync: message.settlement_sync }
    }

    if (kind === 'ready_status' && message.ready_status_info) {
      return { ready: message.ready_status_info, sync: message.settlement_sync }
    }

    if (kind === 'game_end' && message.game_end_info) {
      const ended = message.game_end_info
      const scores = [0, 1, 2, 3].map(seat => ended.player_final_data?.[String(seat)]?.score ?? 0)
      return { event: this.event('transition', 'end', 0, this.table.tick + 1, this.emptyViewer(), { scores }), ended }
    }

    if (kind === 'riichi_accepted' || kind === 'update_dora' || kind === 'dingque_done' || kind === 'refresh_player_tag_list') {
      return { event: this.event('control', 'table_status', this.table.current ?? 0,
        this.table.tick, this.makeViewerSnapshot(this.table.prompt, true)) }
    }

    return message.settlement_sync ? { sync: message.settlement_sync } : null
  }

  private refreshGameInfo(message: any): void {
    if (message.game_info) {
      this.gameInfoValue = message.game_info
      return
    }
    if (this.rule !== 'hongque' || !message.hongque_state) return
    const state = message.hongque_state
    if (state.last_discard) {
      this.lastDiscarder = Number(state.last_discard.player ?? this.lastDiscarder)
      this.lastDiscardTile = state.last_discard.tile ?? this.lastDiscardTile
    }
    this.gameInfoValue = {
      room_id: state.room_id ?? this.table.roomId ?? 0,
      gamestate_id: message.gamestate_id ?? this.table.id,
      current_player_index: state.current_player ?? this.table.current ?? 0,
      action_tick: state.action_tick ?? this.table.tick,
      max_round: this.table.maxRound ?? 0,
      tile_count: state.wall_count ?? this.table.remaining ?? 0,
      current_round: state.round ?? this.table.round ?? 1,
      step_time: state.step_time ?? this.table.stepTime ?? 0,
      round_time: state.round_time ?? 0,
      room_type: state.room_type ?? this.table.roomType ?? 'match',
      room_rule: 'hongque',
      sub_rule: state.sub_rule ?? this.table.subRule ?? 'hongque/v1.6',
      tips: false,
      players_info: this.table.seats.map((seat: any) => ({
        user_id: seat.user_id,
        username: seat.username,
        player_index: seat.index,
        score: seat.score,
        hand_tiles_count: seat.count,
        hand_tiles: seat.index === this.table.me?.index ? [...this.table.hand] : undefined,
        score_history: seat.score_history ?? [],
        round_number_history: seat.round_number_history ?? [],
        team_id: seat.team,
      })),
    }
  }

  private makeSnapshot(): ActiveSessionSnapshot {
    const game = this.gameInfoValue ?? {}
    const selfSeat = this.table.me?.index ?? 0
    const seats: SeatSnapshot[] = this.table.seats.map((player: any) => {
      const count = Math.max(0, cleanNumber(player.count))
      const ownHand = player.index === selfSeat ? [...this.table.hand] : null
      const hasDrawn = ownHand ? Boolean(this.table.drawn) : count % 3 === 2
      const ownBody = ownHand ? (hasDrawn ? ownHand.slice(0, -1) : ownHand) : null
      const drawnRaw = ownHand && hasDrawn ? ownHand.at(-1) : null
      const hqMelds = player.melds?.some((meld: any) => Array.isArray(meld.tiles))
      const melds = seatMelds(player, this.rule)
      return {
        seat_index: player.index,
        score: cleanNumber(player.score),
        afk: player.online === false || player.afk === true,
        disconnected: player.online === false || player.disconnected === true,
        hand_tile_count: Math.max(0, count - (hasDrawn ? 1 : 0)),
        has_drawn_tile: hasDrawn,
        player_id: player.user_id ?? null,
        username: player.username ?? null,
        rank: player.guobiao_rank ?? null,
        table_tags: playerTags(player, this.rule),
        discard_pile: (player.river ?? []).map((tile: any) => toSceneTile(tile, this.rule)),
        discard_drawn_flags: player.horizontal ?? [],
        melds,
        flower_tiles: (player.flowers ?? []).map((tile: any) => toSceneTile(tile, this.rule)),
        hand_tiles: ownBody?.map((tile: any) => toSceneTile(tile, this.rule)),
        drawn_tile: drawnRaw == null ? null : toSceneTile(drawnRaw, this.rule),
        hand_revealed: Boolean(ownBody) || Boolean(hqMelds),
      }
    })
    const viewer = this.makeViewerSnapshot(this.table.prompt ?? {}, true)
    const result = this.table.result ? this.normalizeResult(this.table.result) : null
    this.snapshotValue = {
      phase: 'active',
      session_id: cleanNumber(game.room_id, cleanNumber(this.table.roomId)),
      state: {
        round_counter: cleanNumber(this.table.round, cleanNumber(game.current_round, 1)),
        stage_counter: Math.max(1, cleanNumber(this.table.tick, cleanNumber(game.action_tick, 1))),
        remaining_tile_count: cleanNumber(this.table.remaining, cleanNumber(game.tile_count)),
        current_player: this.table.current ?? game.current_player_index ?? 0,
        last_actor: this.lastDiscarder,
        last_event_kind: null,
        result_source_actor: this.lastDiscarder,
        ended: Boolean(this.table.final),
        dora_indicators: (this.table.dora ?? []).map((tile: number) => toSceneTile(tile, this.rule)),
      },
      seats,
      viewer,
      result_event: result ? this.toSceneResultEvent(result) : null,
    }
    return this.snapshotValue
  }

  private makeViewerSnapshot(info: any, handPrompt: boolean): ViewerSnapshot {
    const prompt = info ?? {}
    const promptSeat = prompt.player_index
    const isOwnAsk = promptSeat == null || Number(promptSeat) === Number(this.table.me?.index)
    const choices = isOwnAsk ? this.sceneActions(prompt) : []
    const forbidden = new Set<number>((prompt.forbidden_cut_tiles ?? []).map((tile: any) => toSceneTile(tile, this.rule)))
    if (handPrompt && choices.some(action => action.kind === 'discard_tile')) {
      // A drawn duplicate may be legal even when the copy in the hand is locked.
      const allowed = new Set(this.table.hand.filter((_: unknown, i: number) => this.table.canDiscard(i)))
      for (const tile of this.table.hand) {
        if (!allowed.has(tile)) forbidden.add(toSceneTile(tile, this.rule))
      }
    }
    const deadline = cleanNumber(this.table.deadline, NaN)
    return {
      seat_index: this.table.me?.index ?? 0,
      pending: choices.length ? 'decision' : 'none',
      decision_timer_ms: choices.length && Number.isFinite(deadline) ? Math.max(0, deadline - performance.now()) : null,
      forbidden_discard_tiles: [...forbidden],
      drawn_tile_only: Boolean(this.table.drawn && (this.table.me?.riichi || this.table.me?.locked)),
      available_actions: choices,
      wait_data: null,
    }
  }

  private sceneActions(prompt: any): ViewerAction[] {
    const rawActions: string[] = Array.isArray(prompt.action_list) ? prompt.action_list : []
    const choices = this.table.choices() as any[]
    const actions: ViewerAction[] = []
    if (rawActions.includes(this.rule === 'hongque' ? 'discard' : 'cut')) actions.push({ kind: 'discard_tile' })
    const riichiCandidates = Object.keys(prompt.riichi_candidate_cuts ?? {}).map(tile => toSceneTile(Number(tile), this.rule))
    for (const choice of choices) {
      const action = String(choice.action ?? '')
      if (action === 'cut' || action === 'discard') continue
      if (action === 'riichi_cut') {
        actions.push({ kind: 'riichi_mode', label: '立直', riichi_candidate_tiles: riichiCandidates })
        continue
      }
      if (THREE_TILE_ACTIONS.has(action)) {
        actions.push({ kind: 'exchange_three', label: action === 'xueliu_throw_three' ? '弃三张' : '换三张', server_action: action })
        continue
      }
      if (action === 'supplement') {
        actions.push({ kind: 'rule_action', label: '补牌', server_action: action })
        continue
      }
      if (action === 'dingque') {
        actions.push({ kind: 'rule_action', label: choice.label, server_action: action,
          target_tile: choice.targetTile })
        continue
      }
      if (['claim', 'kong', 'win'].includes(action)) {
        const previewTiles = (choice.tiles ?? []).map((tile: any) => toSceneTile(tile, this.rule))
        actions.push({ kind: 'rule_action', label: choice.label, server_action: action,
          candidate_id: choice.candidate_id, target_tile: toSceneTile(choice.targetTile ?? choice.tiles?.[0], this.rule),
          preview_tiles: previewTiles })
        continue
      }
      if (action.startsWith('chi_')) {
        const target = prompt.cut_tile ?? this.lastDiscardTile
        actions.push({ kind: 'rule_action', tile: toSceneTile(target, this.rule),
          target_tile: toSceneTile(target, this.rule), server_action: action, label: choice.label || '吃',
          preview_tiles: (choice.tiles ?? []).map((tile: any) => toSceneTile(tile, this.rule)),
          chi_combo_index: choice.chiComboIndex ?? 0 })
        continue
      }
      if (action === 'peng') {
        actions.push({ kind: 'pung', tile: toSceneTile(prompt.cut_tile ?? this.lastDiscardTile, this.rule), server_action: action })
        continue
      }
      if (action === 'gang') {
        actions.push({ kind: 'melded_kong', tile: toSceneTile(prompt.cut_tile ?? this.lastDiscardTile, this.rule), server_action: action })
        continue
      }
      if (action === 'angang' || action === 'jiagang') {
        actions.push({ kind: action === 'angang' ? 'concealed_kong' : 'added_kong',
          tile: toSceneTile(choice.targetTile, this.rule), server_action: action })
        continue
      }
      if (action === 'buhua' || action === 'nuki') {
        actions.push({ kind: action === 'buhua' ? 'flower' : 'rule_action',
          tile: toSceneTile(choice.targetTile, this.rule), target_tile: toSceneTile(choice.targetTile, this.rule),
          server_action: action, label: action === 'nuki' ? '拔北' : '补花' })
        continue
      }
      if (action === 'hu_self') actions.push({ kind: 'self_drawn_win', server_action: action })
      else if (action === 'hu_first' || action === 'hu_second' || action === 'hu_third') {
        actions.push({ kind: this.pendingRobKong ? 'rob_added_kong_win' : 'discard_win',
          tile: toSceneTile(prompt.cut_tile ?? this.lastDiscardTile, this.rule), server_action: action })
      } else if (PASS_ACTIONS.has(action)) actions.push({ kind: action })
      else if (action && action !== 'ready') actions.push({ kind: 'rule_action', label: choice.label || actionLabel(action), server_action: action,
        target_tile: toSceneTile(choice.targetTile, this.rule), candidate_id: choice.candidate_id })
    }
    if (rawActions.includes('riichi_cut') && !actions.some(action => action.kind === 'riichi_mode')) {
      actions.push({ kind: 'riichi_mode', label: '立直', riichi_candidate_tiles: riichiCandidates })
    }
    return actions
  }

  private fromServerActions(info: any): GameEventPayload[] {
    const actor = Number(info.action_player ?? 0)
    const rawActions: string[] = Array.isArray(info.action_list) ? info.action_list : []
    const entries = rawActions.length ? rawActions : ['']
    const events: GameEventPayload[] = []
    for (const action of entries) {
      if (action === 'cut' && Array.isArray(info.cut_tiles) && info.cut_tiles.length) {
        info.cut_tiles.forEach((tile: number, index: number) => events.push(this.event('transition', 'discard_tile', actor,
          info.action_tick, this.emptyViewer(), { tile: toSceneTile(tile, this.rule),
            use_drawn_tile: Boolean(info.cut_class) && index === info.cut_tiles.length - 1 })))
        continue
      }
      if (DRAW_ACTIONS.has(action)
        && Array.isArray(info.deal_tiles) && info.deal_tiles.length) {
        info.deal_tiles.forEach((tile: number) => events.push(this.event('transition', 'draw_tile', actor,
          info.action_tick, this.emptyViewer(), { tile: toSceneTile(tile, this.rule) })))
        continue
      }
      const event = this.actionEvent(action, info, actor)
      if (event) events.push(event)
    }
    if (rawActions.includes('cut')) {
      this.lastDiscarder = actor
      this.lastDiscardTile = info.cut_tile ?? info.cut_tiles?.at(-1) ?? this.lastDiscardTile
    }
    if (rawActions.includes('jiagang') || rawActions.includes('rob_kan')) this.pendingRobKong = true
    if (rawActions.some(action => DRAW_ACTIONS.has(action) || ['cut', 'hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action))) {
      this.pendingRobKong = false
    }
    return events
  }

  private actionEvent(action: string, info: any, actor: number): GameEventPayload | null {
    const target = info.cut_tile ?? info.deal_tile ?? info.buhua_tile ?? this.lastDiscardTile
    const claim = Boolean(info.is_claim)
    let kind = ''
    let extra: any = { tile: toSceneTile(target, this.rule), silent: Boolean(info.silent) }
    if (action === 'cut') {
      kind = 'discard_tile'
      this.lastDiscarder = actor
      this.lastDiscardTile = target
      extra.use_drawn_tile = Boolean(info.cut_class)
    } else if (DRAW_ACTIONS.has(action)) {
      kind = 'draw_tile'
      extra.tile = info.deal_tile == null ? undefined : toSceneTile(info.deal_tile, this.rule)
      extra.draw_source = action
    } else if (action === 'chi_left' || action === 'chi_mid' || action === 'chi_right') {
      kind = 'chow'
      const claimed = info.cut_tile ?? this.lastDiscardTile
      this.lastDiscarder = info.cut_from_player ?? this.lastDiscarder
      extra = { ...extra, tile: toSceneTile(claimed, this.rule), discarder_seat: this.lastDiscarder,
        ui64_value: action === 'chi_left' ? 3 : action === 'chi_mid' ? 2 : 1 }
    } else if (action === 'peng') {
      kind = 'pung'
      this.lastDiscarder = info.cut_from_player ?? this.lastDiscarder
      extra = { ...extra, tile: toSceneTile(info.cut_tile ?? this.lastDiscardTile, this.rule), discarder_seat: this.lastDiscarder }
    } else if (action === 'gang') {
      kind = 'melded_kong'
      this.lastDiscarder = info.cut_from_player ?? this.lastDiscarder
      extra = { ...extra, tile: toSceneTile(info.cut_tile ?? this.lastDiscardTile, this.rule), discarder_seat: this.lastDiscarder }
    } else if (action === 'angang' || action === 'jiagang') {
      kind = action === 'angang' ? 'concealed_kong' : 'added_kong'
      const mask: number[] = info.combination_mask ?? []
      const added = mask.findIndex((mode, i) => i % 2 === 0 && mode === 3)
      const base = Number(info.combination_target?.slice(1))
      extra.tile = toSceneTile(added >= 0 ? mask[added + 1] : base || target, this.rule)
      extra.use_drawn_tile = Boolean(info.is_mo_gang)
      if (action === 'angang' && mask.length === 8) {
        extra.concealed_face_down = mask.filter((_, i) => i % 2 === 0).map(mode => mode === 2)
        extra.physical_tiles = mask.filter((_, i) => i % 2 === 1).map(tile => toSceneTile(tile, this.rule))
      }
    } else if (action === 'rob_kan') {
      kind = 'rob_kong_tile'
      extra.use_drawn_tile = Boolean(info.is_mo_gang)
    } else if (action === 'buhua' || action === 'nuki') {
      kind = 'flower'
      extra.tile = toSceneTile(info.buhua_tile ?? target, this.rule)
      extra.use_drawn_tile = Boolean(info.is_mo_buhua)
    } else if (action === 'hu_self') kind = 'self_drawn_win'
    else if (action === 'hu_first' || action === 'hu_second' || action === 'hu_third') {
      kind = this.pendingRobKong ? 'rob_added_kong_win' : 'discard_win'
      extra.tile = toSceneTile(this.lastDiscardTile || target, this.rule)
      extra.discarder_seat = this.lastDiscarder
    }
    if (!kind) return null
    // Use the server's physical tiles for red fives instead of deriving them from the claimed tile.
    if (this.rule === 'riichi' && !claim && ['pung', 'chow', 'melded_kong'].includes(kind)
      && [6, 8].includes(info.combination_mask?.length)) {
      extra.physical_mask = info.combination_mask.map((value: number, i: number) => i % 2 ? toSceneTile(value, this.rule) : value)
    }
    const event = this.event(claim ? 'claim' : 'transition', kind, actor, info.action_tick, this.emptyViewer(), extra)
    if (action === 'hu_self' || action.startsWith('hu_')) this.pendingRobKong = false
    return event
  }

  private fromHongqueEvents(events: any[]): GameEventPayload[] {
    return events.flatMap((event: any) => {
      const actor = Number(event.player ?? 0)
      const tile = toSceneTile(event.tile, this.rule)
      const stage = Number(this.table.tick)
      if (event.type === 'draw' || event.type === 'supplement') {
        return [this.event('transition', 'draw_tile', actor, stage, this.emptyViewer(), {
          tile: event.tile == null ? undefined : tile,
          draw_source: event.type === 'supplement' ? 'deal_gang_tile' : 'deal_tile',
        })]
      }
      if (event.type === 'discard') {
        this.lastDiscarder = actor
        this.lastDiscardTile = event.tile
        return [this.event('transition', 'discard_tile', actor, stage, this.emptyViewer(), {
          tile, use_drawn_tile: Boolean(event.cut_class),
        })]
      }
      if (event.type === 'claim_apply') {
        const kind = this.hongqueSceneActionKind(event.kind)
        return [this.event('claim', kind, actor, stage, this.emptyViewer(), {
          tile, action_label: actionLabel(event.kind), silent: false,
        })]
      }
      if (event.type === 'kong' && Array.isArray(event.tiles)) {
        const addedTile = Array.isArray(event.hand_tiles) ? event.hand_tiles[0] : event.tiles.at(-1)
        return [this.event('transition', 'added_kong', actor, stage, this.emptyViewer(), {
          tile: toSceneTile(addedTile, this.rule), use_drawn_tile: false, silent: true,
        })]
      }
      if (['sequence', 'triplet', 'rainbow'].includes(event.type) && Array.isArray(event.tiles)) {
        const discarder = Number(event.from_player ?? this.lastDiscarder)
        let claimedTileUsed = false
        const mask = event.tiles.flatMap((code: string) => {
          const isClaimed = !claimedTileUsed && code === event.tile
          if (isClaimed) claimedTileUsed = true
          return [isClaimed ? 1 : 0, toSceneTile(code, this.rule)]
        })
        this.lastDiscarder = discarder
        return [this.event('transition', 'physical_meld', actor, stage, this.emptyViewer(), {
          tile, physical_mask: mask, discarder_seat: discarder, action_label: actionLabel(event.type), silent: Boolean(event.silent),
        })]
      }
      return []
    })
  }

  private hongqueSceneActionKind(kind: string): string {
    if (kind === 'sequence') return 'chow'
    if (kind === 'triplet' || kind === 'rainbow') return 'pung'
    if (kind === 'kong') return 'melded_kong'
    return kind === 'win' ? 'discard_win' : 'rule_action'
  }

  private emptyViewer(): ViewerSnapshot {
    return { seat_index: this.table.me?.index ?? 0, pending: 'none', decision_timer_ms: null, available_actions: [], wait_data: null }
  }

  private event(category: string, kind: string, actor: number, stageCounter: number, viewer: ViewerSnapshot, extra: any = {}): GameEventPayload {
    const snapshot = this.makeSnapshot()
    snapshot.state.stage_counter = Math.max(1, cleanNumber(stageCounter, snapshot.state.stage_counter))
    snapshot.state.last_actor = actor
    snapshot.state.last_event_kind = kind
    snapshot.state.current_player = this.table.current ?? actor
    snapshot.state.result_source_actor = this.lastDiscarder
    snapshot.viewer = viewer
    return {
      category,
      event: { kind, actor_seat: actor, stage_counter: snapshot.state.stage_counter, timestamp_ms: Date.now(), ...extra },
      state: { ...snapshot.state },
      viewer,
      seat_status: seatStatus(snapshot),
    }
  }

  private normalizeResult(raw: any): any {
    if (this.rule !== 'hongque') return { ...raw, rule: raw?.rule ?? this.table.subRule ?? this.rule }
    const winners = Array.isArray(raw?.winners) ? raw.winners : []
    const first = winners[0]
    const fanList = fanEntries(first)
    const melds = Array.isArray(first?.melds) ? first.melds : []
    const masks = melds.map((meld: any) => hongqueMeldMask(meld))
    return {
      rule: this.table.subRule ?? 'hongque/v1.6',
      reason: raw?.reason,
      hu_class: raw?.reason === 'self_draw' ? 'hu_self' : 'ron',
      hepai_player_index: first?.player ?? null,
      hepai_player_hand: (first?.hand ?? []).map((tile: string) => toSceneTile(tile, this.rule)),
      hepai_tile: first?.winning_tile ? toSceneTile(first.winning_tile, this.rule) : null,
      hepai_player_combination_mask: masks,
      hepai_player_huapai: [],
      hu_score: cleanNumber(first?.points),
      hu_fan: fanList.map(fan => fan.name),
      fan_entries: fanList,
      player_to_score: raw?.scores ?? {},
      score_changes: raw?.score_changes ?? {},
      variant_winners: winners.map((winner: any) => ({
        player: winner.player,
        points: winner.points,
        fan_entries: fanEntries(winner),
      })),
      multi_ron: Boolean(raw?.multi_ron),
      silent: Boolean(raw?.silent),
    }
  }

  private toSceneResultEvent(result: any): any {
    const winner = Number(result?.hepai_player_index ?? 0)
    const isDraw = result?.hepai_player_index == null
    const isSelfDraw = result?.hu_class === 'hu_self'
    // Hongque results are already converted in normalizeResult.
    const sceneTile = (tile: number) => this.rule === 'hongque' ? tile : toSceneTile(tile, this.rule)
    const hand = result?.hepai_player_hand?.map(sceneTile)
    const winningTile = result?.hepai_tile ? sceneTile(result.hepai_tile) : hand?.at(-1)
    return {
      kind: isDraw ? 'drawn_game' : isSelfDraw ? 'self_drawn_win' : this.pendingRobKong ? 'rob_added_kong_win' : 'discard_win',
      actor_seat: winner,
      stage_counter: this.table.tick,
      timestamp_ms: Date.now(),
      tile: isDraw ? null : winningTile ?? null,
      revealed_hand_tiles: hand,
      silent: Boolean(result?.silent),
      suppress_result_display: true,
      win: isDraw ? undefined : {
        win_fan: cleanNumber(result.hu_score),
        win_base_point: cleanNumber(result.hu_score),
        win_fan_codes: [],
        win_fans: result.hu_fan ?? [],
      },
    }
  }

  private fromResult(result: any): GameEventPayload {
    const normalized = result?.variant_winners ? result : this.normalizeResult(result)
    const event = this.toSceneResultEvent(normalized)
    const snapshot = this.makeSnapshot()
    snapshot.state.result_source_actor = this.lastDiscarder
    snapshot.viewer = this.emptyViewer()
    return {
      category: 'transition',
      event,
      state: { ...snapshot.state },
      viewer: snapshot.viewer,
      seat_status: seatStatus(snapshot),
    }
  }

  private makeFinalInfo(info: any): any {
    return info
  }

  private get syntheticGameInfo(): any {
    if (this.gameInfoValue) return this.gameInfoValue
    return {
      room_id: this.table.roomId ?? 0,
      gamestate_id: this.table.id,
      current_player_index: this.table.current ?? 0,
      action_tick: this.table.tick,
      current_round: this.table.round ?? 1,
      tile_count: this.table.remaining ?? 0,
      step_time: this.table.stepTime ?? 0,
      round_time: this.table.roundTime ?? 0,
      room_type: this.table.roomType ?? 'match',
      room_rule: this.rule,
      sub_rule: this.table.subRule,
      tips: false,
      players_info: this.table.seats.map((seat: any) => ({
        player_index: seat.index,
        user_id: seat.user_id,
        username: seat.username,
        score: seat.score,
        hand_tiles_count: seat.count,
        team_id: seat.team,
      })),
    }
  }

  encodeSceneInput(payload: Record<string, any>): Record<string, unknown> | null {
    if (!this.table.id) return null
    const kind = String(payload.kind ?? '')
    if (kind === 'discard_tile') {
      const tile = fromSceneTile(payload.tile, this.rule)
      if (this.rule === 'hongque') return this.table.command('discard', { tile })
      const fields = { TileId: tile, cutClass: Boolean(payload.use_drawn_tile) }
      return payload.declare_riichi
        ? this.table.command('riichi_cut', fields)
        : this.table.command('cut', fields)
    }
    if (kind === 'exchange_three') {
      const action = this.table.actions.find((name: string) => THREE_TILE_ACTIONS.has(name))
      if (!action || payload.tiles?.length !== 3) return null
      return this.table.command(action, {
        selectedTiles: (payload.tiles ?? []).map((tile: number) => fromSceneTile(tile, this.rule)),
      })
    }
    const actionMap: Record<string, string> = {
      pass: 'pass', force_pass: 'force_pass', flower: String(payload.server_action ?? 'buhua'),
      concealed_kong: String(payload.server_action ?? 'angang'), added_kong: String(payload.server_action ?? 'jiagang'),
      melded_kong: String(payload.server_action ?? 'gang'), pung: String(payload.server_action ?? 'peng'),
      self_drawn_win: String(payload.server_action ?? 'hu_self'),
      discard_win: String(payload.server_action ?? 'hu_first'),
      rob_added_kong_win: String(payload.server_action ?? 'hu_first'),
      chow: String(payload.server_action ?? 'chi_left'),
      rule_action: String(payload.server_action ?? ''),
    }
    const action = actionMap[kind]
    if (!action) return null
    const fields: any = {}
    if (payload.candidate_id) fields.candidate_id = payload.candidate_id
    if (payload.target_tile != null) {
      fields.targetTile = payload.server_action === 'dingque'
        ? payload.target_tile
        : fromSceneTile(payload.target_tile, this.rule)
    }
    if (payload.ui64_value != null) fields.ui64_value = payload.ui64_value
    if (payload.chi_combo_index != null) fields.chiComboIndex = payload.chi_combo_index
    if (payload.tile != null && !fields.targetTile) fields.targetTile = fromSceneTile(payload.tile, this.rule)
    return this.table.command(action, fields)
  }

  readyMessage(): Record<string, unknown> | null {
    return this.table.id ? this.table.command('ready') : null
  }
}
