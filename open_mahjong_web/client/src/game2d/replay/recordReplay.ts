import {duocaiInfoAt,duocaiWallAt,applyDuocaiAction} from '../../utils/duocaiReplay.js'
import {applyBeijingAction} from '../../utils/beijingReplay.js'
import {shangraoWallAt} from '../../utils/shangraoReplay.js'
import {nanchangInfoAt} from '../../utils/nanchangReplay.js'
import type {
  ActiveSessionSnapshot,
  MeldSnapshot,
  SeatSnapshot,
} from '../game/scene/types'
import { salasasaTileToMmcr, duocaiTileToMmcr, mmcrTileToSalasasa } from '../salasasa/gameAdapter'
import { hongzhongHintsAt as selectHongzhongHints } from '../../utils/hongzhongReplay.js'
import { duplicateReplayWall } from '../../utils/duplicateReplayWall.js'
import { isExternalRecord } from '../../utils/recordConvert/externalPlayers.js'
import { guangdongScoreChanges, isGuangdongDoublesRecord, isGuangdongMilRecord, isGuangdongStandardRecord, usesGuangdongLedger } from '../../utils/guangdongReplay.js'
import { hangzhouActionLabel } from '../../utils/hangzhouReplay.js'
import { specialDrawCaption } from '../../utils/specialDrawCaptions.js'
import { fuzhouInfoAt, applyFuzhouPhysical, fuzhouReserve, fuzhouActionLabel, isFuzhouV2 } from '../../utils/fuzhouReplay.js'
import { recordHandJokers, jokerFirstSortKey } from '../lib/handJokers.js'
import { mmcrSettlementSortKey } from '../lib/settlementHand.js'
import { isSichuanRecord, isSichuanBloodBattle, isSichuanBloodFlow, nextSichuanPlayer, sichuanScoreChanges } from '../../utils/sichuanReplay.js'
import { recordedDingque, sichuanOpeningAt, usesSichuanDingque } from '../../utils/sichuanOpeningReplay.js'
import { isChangchunRecord, changchunWallAt, applyChangchunPhysical, CHANGCHUN_EVENT_NAMES } from '../../utils/changchunReplay.js'
import { isChangshaRecord, isChangshaPublicDraw, isChangshaBatchDraw, changshaRon, changshaWinningHand, changshaWallAt, changshaKongDeclarations } from '../../utils/changshaReplay.js'

import { isExchangeSix, applyExchangeSixTick, exchangeSixInfoAt, exchangeSixScoreChanges, exchangeSixActionNames } from '../../utils/changshaExchangeSixReplay.js'

export type RecordTick = unknown[]

export interface PublicRecordPlayer {
  user_id: number
  username: string
  score: number
  rank: number
  original_player_index: number | null
  voice_used?: number | null
}

export interface RecordRound {
  changsha_open_kong_batches?: { sequence: number; player: number; dice: number[]; positions: number[]; tiles: number[] }[]
  fuzhou?: Record<string, any>
  malaysia?: Record<string, any>
  guizhou?: Record<string, unknown>
  yixing?: Record<string, unknown>
  beijing?: Record<string, any>
  beijing_hints?: Record<string, any>
  duocai?: Record<string, any>
  duocai_hints?: Record<string, any>
  shangrao?: Record<string, any>
  shangrao_hints?: Record<string, any>
  nanchang?: Record<string, any>
  nanchang_hints?: Record<string, Record<string, unknown[]>>
  wenzhou?: Record<string, unknown>
  wenzhou_waits?: Record<string, Record<string, unknown[]>>
  hangzhou?: Record<string, unknown>
  round_index?: number
  current_round?: number
  seats?: number[]
  dealer_index?: number
  start_player_index?: number
  p0_tiles?: number[]
  p1_tiles?: number[]
  p2_tiles?: number[]
  p3_tiles?: number[]
  tiles_list?: number[]
  duplicate_walls?: number[][]
  duplicate_wall_layout?: string
  duplicate_common_wall?: number[]
  dingque_suits?: Record<string, number>
  exchange_start_hands?: number[][]
  exchange_dice?: number[]
  xueliu_throw_tiles?: Record<string, number[]>
  xueliu_exchange_direction?: number
  xueliu_exchange_groups?: number[][]
  action_ticks?: RecordTick[]
}

export interface PublicGameRecord {
  cloud_saved?: boolean
  selected_table_id?: string
  round_meta?: Record<string, { legacy_node_map?: number[] }>
  game_id: string
  created_at: string
  rule: string
  sub_rule?: string | null
  room_type?: string | null
  match_type?: string | null
  players: PublicRecordPlayer[]
  record: {
    game_title?: Record<string, unknown>
    game_round?: Record<string, RecordRound>
  }
}

interface ReplaySeatState {
  publicKong: number[]
  hand: number[]
  drawn: number | null
  score: number
  river: number[]
  riverDrawn: boolean[]
  melds: MeldSnapshot[]
  flowers: number[]
}

export interface ReplayPosition {
  snapshot: ActiveSessionSnapshot
  actionLabel: string
}

export interface ReplayWallTile {
  tile: number
  consumed: boolean
  originalPlayer?: number
  shared?: boolean
  commonActive?: boolean
}

const FLOWER_MIN = 51
const FLOWER_MAX = 58

function int(value: unknown, fallback = 0): number {
  const parsed = Number(value)
  return Number.isFinite(parsed) ? Math.trunc(parsed) : fallback
}

function bool(value: unknown): boolean {
  return value === true || String(value).toUpperCase() === 'T' || value === 1 || value === '1'
}

function normalizedTile(tile: number): number {
  if (tile >= 7011 && tile <= 8047) return tile % 1000
  return tile === 105 ? 15 : tile === 205 ? 25 : tile === 305 ? 35 : tile
}

function removeExactOrNormalized(tiles: number[], tile: number): number | null {
  let index = tiles.indexOf(tile)
  if (index < 0) index = tiles.findIndex((item) => normalizedTile(item) === normalizedTile(tile))
  if (index < 0) return null
  return tiles.splice(index, 1)[0] ?? null
}

function takeForClaim(tick: RecordTick, action: string, claimedTile: number, hand: number[]): number[] {
  const count = action === 'g' ? 3 : 2
  const explicit = tick.slice(3, 3 + count).map((value) => int(value)).filter((value) => value > 0)
  if (explicit.length === count) {
    return explicit.map((tile) => removeExactOrNormalized(hand, tile) ?? tile)
  }
  let wanted: number[]
  if (action === 'cl') wanted = [normalizedTile(claimedTile) - 2, normalizedTile(claimedTile) - 1]
  else if (action === 'cm') wanted = [normalizedTile(claimedTile) - 1, normalizedTile(claimedTile) + 1]
  else if (action === 'cr') wanted = [normalizedTile(claimedTile) + 1, normalizedTile(claimedTile) + 2]
  else wanted = Array(count).fill(normalizedTile(claimedTile))
  return wanted.map((tile) => removeExactOrNormalized(hand, tile) ?? tile)
}

function scoreChangeFromTick(tick: RecordTick): number[] | null {
  const action = String(tick[0] ?? '')
  let value: unknown
  if (action === 'riichi') {
    const result = [0, 0, 0, 0]
    const seat = int(tick[1], -1)
    if (seat >= 0 && seat < 4) result[seat] = -1000
    return result
  }
  if (['hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action)) value = tick[4]
  else if (action === 'hu_riichi') value = tick[6]
  else if (action === 'ryuukyoku') value = tick[2]
  else if (['shangrao', 'beijing'].includes(String(action)) && tick[1] === 'payment') value = (tick[2] as any)?.changes
  else if (action === 'malaysia' && tick[1] === 'payment') value = tick[2]
  else if (action === 'kawuxing' && (tick[1] === 'kong' || tick[1] === 'ready_payment')) value = tick.at(-1)
  else if (action === 'tuidao' && tick[1] === 'kong_score') value = tick[2]
  else if (action === 'hongzhong' && ['kong_score', 'kong_refund'].includes(String(tick[1]))) value = tick[2]
  else if (action === 'guangdong') value = guangdongScoreChanges(tick)
  else if (action === 'guizhou' && tick[1] === 'draw_score') value = tick[2]
  else value = sichuanScoreChanges(tick)
  if (action === 'cc' && (tick[1] as any)?.kind === 'kong_score') value = [0, 1, 2, 3].map(i => (tick[1] as any).delta?.[i] ?? 0)
  if (!Array.isArray(value) || value.length < 3) return null
  return value.slice(0, 4).map((item) => int(item))
}

function actionName(tick: RecordTick | undefined, rule: string): string {
  if (!tick?.length) return '局初'
  if (tick[0] === 'nanchang' && tick[1] === 'jingdiao') return '精吊'
  if (tick[0] === 'ca' && rule === 'nanchang') return actionName([tick[2]], rule)
  if(tick[0]==='beijing')return tick[1]==='action'?({tianting:'天听',declare_kan:'补杠宣告',rob_kan:'抢杠'} as Record<string,string>)[(tick[2] as any).action]??'北京操作':tick[1]==='payment'?'盯庄结算':'北京状态'
  if(tick[0]==='duocai')return tick[1]==='action'?({riichi:'立直',declare_kan:'杠宣告',rob_kan:'抢杠',chi_left:'吃',peng:'碰',gang:'明杠',angang:'暗杠',jiagang:'扩杠'} as Record<string,string>)[(tick[2] as any).action]??'夺彩操作':'夺彩状态'
  const drawCaption = specialDrawCaption(String(tick[0]), rule)
  if (drawCaption) return drawCaption
    if (exchangeSixActionNames[String(tick[0])]) return exchangeSixActionNames[String(tick[0])]
  if (tick[0] === 'shangrao') return ({burnt:'杠弃',payment:'即时结算',state:'本副结算'} as Record<string,string>)[String(tick[1])] || '上饶状态'
  if (tick[0] === 'fuzhou') return fuzhouActionLabel(tick)
  if (tick[0] === 'hangzhou') return hangzhouActionLabel(tick) || '杭州状态'
  if (tick[0] === 'cc') return CHANGCHUN_EVENT_NAMES[(tick[1] as any)?.kind] || '长春状态'
  const names: Record<string, string> = {
    d: '摸牌', gd: '杠后摸牌', bd: '补花摸牌', c: '出牌', bh: '补花', reset: '跳转',
    cl: '吃', cm: '吃', cr: '吃', p: '碰', g: '明杠', ag: '暗杠', jg: '加杠', rk: '抢杠',
    hu_self: '自摸', hu_first: '和牌', hu_second: '和牌', hu_third: '和牌',
    nuki: '拔北', nd: '补摸', hu_riichi: tick[2] === 'hu_self' ? '自摸' : '荣和', riichi: '立直', dora: '翻宝牌',
    liuju: '流局', ryuukyoku: '流局', end: '本局结束',
  }
  return names[String(tick[0])] || String(tick[0])
}

function sceneKindForAction(action: string): string {
  const kinds: Record<string, string> = {
    d: 'draw_tile', gd: 'draw_tile', bd: 'draw_tile', c: 'discard_tile', bh: 'flower',
    cl: 'chow', cm: 'chow', cr: 'chow', p: 'pung', g: 'melded_kong',
    ag: 'concealed_kong', jg: 'added_kong', rk: 'rob_kong_tile', hu_self: 'self_drawn_win',
    hu_first: 'discard_win', hu_second: 'discard_win', hu_third: 'discard_win',
    liuju: 'drawn_game', ryuukyoku: 'drawn_game', end: 'end',
  }
  return kinds[action] || action
}

export const RECORD_SILENT_ACTIONS = new Set(['wuhan', 'sanhua', 'new_chinese', 'kawuxing', 'beijing', 'duocai', 'fuzhou', 'malaysia', 'reset', 'ask_hand', 'ask_other', 'ca', 'tuidao', 'state', 'guizhou', 'yixing', 'wenzhou', 'nanchang', 'shangrao', 'hangzhou', 'hongzhong', 'guangdong', 'jiujiang'])

export function isRecordSilentTick(tick?: RecordTick, rule?: string): boolean {
  const action = String(tick?.[0] ?? '')
  if (rule === 'nanchang' && (action === 'ca' || action === 'nanchang' && tick?.[1] === 'jingdiao')) return false
  if(action==='duocai'||action==='beijing')return tick?.[1]!=='action'
  return !action || RECORD_SILENT_ACTIONS.has(action)
}

function hasResetBefore(ticks: RecordTick[], node: number): boolean {
  for (let index = 0; index < node; index += 1) {
    if (String(ticks[index]?.[0] ?? '') === 'reset') return true
  }
  return false
}

export class RecordReplay {
  private tileToMmcr=(tile:number)=>this.detail.rule==='duocai'?duocaiTileToMmcr(tile):salasasaTileToMmcr(tile)
  readonly detail: PublicGameRecord
  readonly playerCount: number
  private get seatIndices(): number[] { return Array.from({length: this.playerCount}, (_, i) => i) }
  readonly rounds: RecordRound[]
  readonly roundKeys: string[]
  private readonly startingScoresByOriginal: number[]

  constructor(detail: PublicGameRecord) {
    this.detail = detail
    this.playerCount = detail.rule === 'malaysia' || detail.record.game_title?.rule === 'malaysia'
      || ['kawuxing/three_player','riichi/kansai'].includes(detail.record.game_title?.sub_rule ?? '') ? 3 : 4
    const entries = Object.entries(detail.record.game_round || {})
      .sort((left, right) => {
        const li = int(left[1].round_index, int(left[0].match(/\d+$/)?.[0]))
        const ri = int(right[1].round_index, int(right[0].match(/\d+$/)?.[0]))
        return li - ri
      })
    this.rounds = entries.map(entry => entry[1])
    this.roundKeys = entries.map(entry => entry[0])
    if (!this.rounds.length) throw new Error('这份牌谱没有可播放的小局')
    this.startingScoresByOriginal = this.computeStartingScores()
  }

  /** 以开局席位消除 UID 0 / 外部玩家的歧义；无效链接保留原默认视角。 */
  sharedViewerOriginal(userId: number | undefined, original: number | undefined, fallback: number): number {
    if (original != null && Number.isInteger(original) && original >= 0 && original < this.playerCount) {
      const uid = this.userIdForOriginal(original)
      if (userId == null || uid === userId) return original
    }
    if (userId != null && userId > 0) {
      const matches = this.seatIndices.filter(index => this.userIdForOriginal(index) === userId)
      if (matches.length === 1) return matches[0]
    }
    return fallback
  }

  userIdForOriginal(original: number): number | undefined {
    const raw = this.detail.record.game_title?.[`p${original}_uid`]
      ?? this.detail.players.find(player => player.original_player_index === original)?.user_id
    if (raw == null || raw === '') return undefined
    const uid = Number(raw)
    return Number.isInteger(uid) && uid >= 0 ? uid : undefined
  }

  /** 只在打开牌谱时选默认玩家；后续切局由 seats 映射跟随该玩家。 */
  defaultViewerOriginal(userId: unknown): number {
    const uid = Number(userId)
    const title = this.detail.record.game_title
    if (!Number.isInteger(uid) || uid <= 0 || isExternalRecord(title)) return 0
    for (let original = 0; original < this.playerCount; original += 1) {
      if (Number(title?.[`p${original}_uid`]) === uid) return original
    }
    const player = this.detail.players.find(item => Number(item.user_id) === uid)
    const original = player?.original_player_index
    return typeof original === 'number' && Number.isInteger(original) && original >= 0 && original < this.playerCount
      ? original : 0
  }

  private seatsOf(round: RecordRound): number[] {
    const seats = Array.isArray(round.seats) ? round.seats.map((value) => int(value, -1)) : this.seatIndices
    return seats.length === this.playerCount && new Set(seats).size === this.playerCount && seats.every((seat) => seat >= 0 && seat < this.playerCount)
      ? seats
      : this.seatIndices
  }

  private scoreChangesByOriginal(round: RecordRound, endNode = round.action_ticks?.length ?? 0): number[] {
    const seats = this.seatsOf(round)
    if (isExchangeSix(this.detail.record.game_title)) return exchangeSixScoreChanges(round, endNode, seats)
    const result = this.seatIndices.map(() => 0)
    for (const tick of (round.action_ticks || []).slice(0, endNode)) {
      if (tick[0] === 'malaysia' && tick[1] === 'state' && Array.isArray(tick[3]) && round.malaysia?.start_scores) {
        const scores = tick[3] as number[], start = round.malaysia.start_scores
        for (let original = 0; original < this.playerCount; original++) result[original] = int(scores[seats[original]]) - int(start[original])
        continue
      }
      if (tick[0] === 'fuzhou' && tick[1] === 'state' && Array.isArray(tick[3]) && Array.isArray(round.fuzhou?.start_scores)) {
        const scores = tick[3] as number[], start = round.fuzhou.start_scores as number[]
        for (let original = 0; original < this.playerCount; original++) result[original] = int(scores[seats[original]]) - int(start[seats[original]])
        continue
      }
      if (tick[0] === 'wenzhou' && tick[1] === 'state' && Array.isArray(tick[3]) && Array.isArray(round.wenzhou?.start_scores)) {
        const scores = tick[3] as number[], start = round.wenzhou.start_scores as number[]
        for (let original = 0; original < this.playerCount; original++) result[original] = int(scores[seats[original]]) - int(start[seats[original]])
        continue
      }
      if (tick[0] === 'beijing' && tick[1] === 'state' && Array.isArray(tick[3]) && round.beijing?.start_scores) {
        const scores=tick[3] as number[],start=round.beijing.start_scores
        for(let original=0;original<this.playerCount;original++)result[original]=int(scores[seats[original]])-int(start[seats[original]])
        continue
      }
      if (tick[0] === 'duocai' && tick[1] === 'state' && Array.isArray(tick[3]) && round.duocai?.start_scores) {
        const scores=tick[3] as number[],start=round.duocai.start_scores
        for(let original=0;original<this.playerCount;original++)result[original]=int(scores[seats[original]])-int(start[seats[original]])
        continue
      }
      if (tick[0] === 'shangrao' && tick[1] === 'state' && Array.isArray(tick[3]) && Array.isArray(round.shangrao?.start_scores)) {
        const scores = tick[3] as number[], start = round.shangrao.start_scores as number[]
        for (let original = 0; original < this.playerCount; original++) result[original] = int(scores[seats[original]]) - int(start[seats[original]])
        continue
      }
      if (tick[0] === 'nanchang' && tick[1] === 'state' && Array.isArray(tick[3]) && Array.isArray(round.nanchang?.start_scores)) {
        const scores = tick[3] as number[], start = round.nanchang.start_scores as number[]
        for (let original = 0; original < this.playerCount; original++) result[original] = int(scores[seats[original]]) - int(start[seats[original]])
        continue
      }
      const bySeat = scoreChangeFromTick(tick)
      if (!bySeat) continue
      for (let original = 0; original < this.playerCount; original += 1) result[original] += bySeat[seats[original]] || 0
    }
    return result
  }

  private computeStartingScores(): number[] {
    const title = this.detail.record.game_title
    if (title?.rule === 'riichi' || this.detail.rule === 'riichi' || title?.rule === 'hongkong' || this.detail.rule === 'hongkong') {
      const fallback = title?.rule === 'riichi' || this.detail.rule === 'riichi' ? 25000 : 0
      if (Array.isArray(title?.starting_scores) && title.starting_scores.length === 4) {
        return title.starting_scores.map(value => int(value, fallback))
      }
      if (title?.starting_score != null) return Array(4).fill(int(title.starting_score, fallback))
    }
    const finalByOriginal = this.seatIndices.map(() => 0)
    for (let original = 0; original < this.playerCount; original += 1) {
      const player = this.detail.players.find((item) => item.original_player_index === original)
        || this.detail.players[original]
      finalByOriginal[original] = int(player?.score)
    }
    const totalChanges = this.seatIndices.map(() => 0)
    for (const round of this.rounds) {
      const changes = this.scoreChangesByOriginal(round)
      for (let original = 0; original < this.playerCount; original += 1) totalChanges[original] += changes[original]
    }
    return finalByOriginal.map((score, original) => score - totalChanges[original])
  }

  private scoresAt(roundIndex: number, node: number): number[] {
    const finalScores = this.detail.record.game_title?.riichi_final_scores
    const ticks = this.rounds[roundIndex].action_ticks || []
    if (roundIndex === this.rounds.length - 1 && node === ticks.length && ticks.at(-1)?.[0] === 'end'
      && Array.isArray(finalScores) && finalScores.length === 4) {
      return finalScores.map(value => int(value))
    }
    const byOriginal = [...this.startingScoresByOriginal]
    for (let index = 0; index < roundIndex; index += 1) {
      const changes = this.scoreChangesByOriginal(this.rounds[index])
      for (let original = 0; original < this.playerCount; original += 1) byOriginal[original] += changes[original]
    }
    const current = this.scoreChangesByOriginal(this.rounds[roundIndex], node)
    for (let original = 0; original < this.playerCount; original += 1) byOriginal[original] += current[original]
    return byOriginal
  }

  playerForSeat(round: RecordRound, seat: number): PublicRecordPlayer | undefined {
    const original = this.seatsOf(round).findIndex((mappedSeat) => mappedSeat === seat)
    return this.detail.players.find((player) => player.original_player_index === original)
      || this.detail.players[original]
  }

  roundScoreChangesByOriginal(roundIndex: number): number[] {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    return this.scoreChangesByOriginal(this.rounds[safeRoundIndex])
  }

  initialHandsAt(roundIndex: number, node = 0): number[][] {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const jokers = recordHandJokers(this.detail, round, node).map(this.tileToMmcr)
    const opening = sichuanOpeningAt(this.detail, round, node)
    const key = (tile: number) => jokerFirstSortKey(tile, jokers, mmcrSettlementSortKey)
    return this.seatIndices.map((seat) => {
      const hand = (opening?.hands?.[seat] ?? (round[`p${seat}_tiles` as keyof RecordRound] as number[] | undefined) ?? [])
        .map(this.tileToMmcr)
      return jokers.length ? hand.sort((a, b) => key(a) - key(b)) : hand
    })
  }

  xunmuNodes(roundIndex: number, viewerOriginal = 0): number[] {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const ticks = round.action_ticks || []
    const selectedSeat = this.seatsOf(round)[Math.max(0, Math.min(this.playerCount - 1, viewerOriginal))] ?? 0
    if (isChangshaRecord(this.detail)) {
      const nodes = [0]
      for (let index = 1; index < ticks.length; index++) {
        if (ticks[index]?.[0] !== 'c') continue
        const before = this.build(safeRoundIndex, index).snapshot
        if (before.state.current_player === selectedSeat
          && !(ticks[index - 1]?.[0] === 'c' && before.seats[selectedSeat].public_kong_tiles?.length)) nodes.push(index)
      }
      return nodes
    }
    let currentPlayer = int(round.start_player_index, 0)
    const sichuan = isSichuanRecord(this.detail)
    const guangdongDoubles = isGuangdongDoublesRecord(this.detail)
    const bloodBattle = isSichuanBloodBattle(this.detail) || guangdongDoubles
    const retired = new Set<number>()
    const nodes = [0]
    for (let node = 0; node < ticks.length; node += 1) {
      const tick = ticks[node]
      const action = String(tick?.[0] ?? '')
      if (!action) continue
      if (action === 'reset') {
        currentPlayer = int(tick[1], currentPlayer)
        continue
      }
      if (action === 'bh' || action === 'bd') {
        currentPlayer = tick.length >= 3 ? int(tick[2], currentPlayer) : currentPlayer
        continue
      }
      if (action === 'c') {
        if (currentPlayer === selectedSeat && node > 0) nodes.push(node)
        currentPlayer = sichuan || guangdongDoubles ? nextSichuanPlayer(currentPlayer, retired) : (currentPlayer + 1) % this.playerCount
      } else if ((sichuan || guangdongDoubles) && ['hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action)
        && !(Array.isArray(tick[3]) && tick[3].includes('错和'))) {
        const winner = int(tick[1], currentPlayer)
        if (bloodBattle) retired.add(winner)
        currentPlayer = nextSichuanPlayer(winner, retired)
      } else if (['cl', 'cm', 'cr', 'p', 'g'].includes(action)) {
        currentPlayer = int(tick[2], currentPlayer)
      }
    }
    return nodes
  }

  /** Convert one stored record node to the same event shape used by a live 2D game. */
  eventForStep(
    roundIndex: number,
    currentNode: number,
    viewerOriginal = 0,
    revealAllHands = true,
  ): Record<string, any> | null {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const ticks = round.action_ticks || []
    if (currentNode < 0 || currentNode >= ticks.length) return null
    const tick = ticks[currentNode]
    const action = String(tick?.[0] ?? '')
    if (!action) return null

    const before = this.build(safeRoundIndex, currentNode, viewerOriginal, revealAllHands)
    const after = this.build(safeRoundIndex, currentNode + 1, viewerOriginal, revealAllHands)
    if (this.detail.rule === 'nanchang' && action === 'ca') {
      return {category:'claim', event:{kind:sceneKindForAction(String(tick[2])),actor_seat:int(tick[1]),silent:false},
        viewer:after.snapshot.viewer,state:after.snapshot.state}
    }
    const changsha = isChangshaRecord(this.detail)
    const explicitActorActions = ['bh', 'bd', 'cl', 'cm', 'cr', 'p', 'g']
    let actorSeat = explicitActorActions.includes(action) && tick.length >= 3
      ? int(tick[2], before.snapshot.state.current_player ?? 0)
      : int(before.snapshot.state.current_player, 0)
    if (changsha && isChangshaPublicDraw(tick)) actorSeat = int(tick[2], actorSeat)
    if (['hu_self', 'hu_first', 'hu_second', 'hu_third', 'hu_riichi', 'riichi', 'rk', 'nuki'].includes(action)) {
      actorSeat = int(tick[1], actorSeat)
    }
    if (actorSeat < 0 || actorSeat > 3) actorSeat = 0

    const kind = sceneKindForAction(action === 'hu_riichi' ? String(tick[2]) : action)
    if (RECORD_SILENT_ACTIONS.has(action)) return null
    // 暗扣切牌直接呈现后快照，不能用实际牌值播放普通亮牌动画。
    if (action === 'c' && tick[3] === 'C') return null

    const event: Record<string, any> = {
      kind,
      actor_seat: actorSeat,
      silent: false,
    }
    if (action === 'rk') { event.tile = this.tileToMmcr(int(tick[2])); event.use_drawn_tile = int(tick[3]) !== 0; event.silent = true }
    if (tick.length > 1 && ['d', 'gd', 'nd', 'bd', 'c', 'bh', 'cl', 'cm', 'cr', 'p', 'g', 'ag', 'jg'].includes(action)) {
      event.tile = this.tileToMmcr(int(tick[1]))
    }
    // chowFromRiver receives the sequence's central tile, while a stored
    // cl/cm/cr tick records the claimed discard. Convert the latter just as
    // the live Salasasa adapter does, otherwise it searches the hand for the
    // wrong two tiles and aborts without creating a meld.
    if (action === 'cl') event.tile = this.tileToMmcr(normalizedTile(int(tick[1])) - 1)
    if (action === 'cr') event.tile = this.tileToMmcr(normalizedTile(int(tick[1])) + 1)
    if (action === 'c') event.use_drawn_tile = bool(tick[2])
    if (action === 'bh') event.use_drawn_tile = tick.length >= 4 && bool(tick[3])
    if (['cl', 'cm', 'cr', 'p', 'g'].includes(action)) {
      event.discarder_seat = before.snapshot.state.last_discarder
    }
    if (action === 'bd') {
      const startPlayer = int(round.start_player_index, 0)
      event.settle_drawn_tile = !hasResetBefore(ticks, currentNode)
        && actorSeat !== startPlayer
    }
    if (action === 'cl') event.ui64_value = 3
    if (action === 'cm') event.ui64_value = 2
    if (action === 'cr') event.ui64_value = 1
    if (action === 'ag' || action === 'jg') {
      const actorState = before.snapshot.seats.find((seat) => seat.seat_index === actorSeat)
      event.use_drawn_tile = actorState?.drawn_tile != null
        && actorState.drawn_tile === event.tile
    }
    if (action === 'ag') {
      const meld = after.snapshot.seats.find((seat) => seat.seat_index === actorSeat)?.melds.at(-1)
      if (meld?.concealed_face_down) event.concealed_face_down = meld.concealed_face_down
      if (meld?.physical_mask) {
        event.physical_tiles = meld.physical_mask.filter((_,i)=>i%2===1)
        const actorState = before.snapshot.seats.find(seat=>seat.seat_index===actorSeat)
        event.use_drawn_tile = actorState?.drawn_tile != null && event.physical_tiles.includes(actorState.drawn_tile)
      }
    }
    if (kind === 'self_drawn_win' || kind === 'discard_win') {
      const beforeActor = before.snapshot.seats.find((seat) => seat.seat_index === actorSeat)
      const afterActor = after.snapshot.seats.find((seat) => seat.seat_index === actorSeat)
      const rule = this.detail.record.game_title?.rule || this.detail.rule
      const recordedTile = action === 'hu_riichi' ? 0 : int(tick[rule === 'classical' ? 7 : 5])
      // The win owns its tile. Do not infer it from the sorted hand or leave
      // ron events without a tile while only the settlement panel knows it.
      event.tile = recordedTile > 0 ? this.tileToMmcr(recordedTile)
        : kind === 'self_drawn_win' ? beforeActor?.drawn_tile ?? undefined
          : afterActor?.drawn_tile ?? undefined
      event.revealed_hand_tiles = [
        ...(afterActor?.hand_tiles || beforeActor?.hand_tiles || []),
        ...(afterActor?.drawn_tile != null ? [afterActor.drawn_tile] : []),
      ]
    }
    if (kind === 'drawn_game') event.suppress_result_display = false

    const nextState = { ...after.snapshot.state }
    const seatStatus = after.snapshot.seats.map((seat) => ({
      seat_index: seat.seat_index,
      duplicate_remaining_tile_count: seat.duplicate_remaining_tile_count,
      user_id: seat.player_id,
      username: seat.username,
      score: seat.score,
      rank: seat.rank,
      afk: false,
      disconnected: false,
    }))
    return {
      category: 'transition',
      replay_snapshot_required: changsha && (isExchangeSix(this.detail.record.game_title) || isChangshaBatchDraw(ticks, currentNode)
        || before.snapshot.seats.some(seat => seat.public_kong_tiles?.length)
        || ['cl', 'cm', 'cr', 'p', 'g', 'hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action)),
      event,
      viewer: after.snapshot.viewer,
      seat_status: seatStatus,
      state: nextState,
      reveal_all_hands: revealAllHands,
    }
  }

  build(
    roundIndex: number,
    requestedNode: number,
    viewerOriginal = 0,
    revealAllHands = true,
  ): ReplayPosition {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const ticks = round.action_ticks || []
    const node = Math.max(0, Math.min(ticks.length, requestedNode))
    const opening = sichuanOpeningAt(this.detail, round, requestedNode)
    const seatMap = this.seatsOf(round)
    const scoresByOriginal = this.scoresAt(safeRoundIndex, node)
    const states: ReplaySeatState[] = this.seatIndices.map((seat) => {
      const initial = opening?.hands?.[seat] ?? (round[`p${seat}_tiles` as keyof RecordRound] as number[] | undefined) ?? []
      const startHasDrawn = !opening?.hands && initial.length % 3 === 2
      const original = seatMap.findIndex((mappedSeat) => mappedSeat === seat)
      return {
        publicKong: [],
        hand: startHasDrawn ? initial.slice(0, -1) : [...initial],
        drawn: startHasDrawn ? initial.at(-1) ?? null : null,
        score: scoresByOriginal[original] || 0,
        river: [],
        riverDrawn: [],
        melds: [],
        flowers: [],
      }
    })
    const startPlayer = int(round.start_player_index, 0)
    let currentPlayer = startPlayer
    let lastActor: number | null = null
    let lastDiscardPlayer = -1
    let lastWinnableTile: number | null = null
    let remaining = Array.isArray(round.duplicate_walls) ? round.duplicate_walls.flat().length + (round.duplicate_common_wall?.length || 0) : (round.tiles_list || []).length
    const changchun = isChangchunRecord(this.detail)
    const standardZhongyong = this.detail.record.game_title?.sub_rule === 'zhongyong/standard'
    const changsha = isChangshaRecord(this.detail)
    const exchangeSix = isExchangeSix(this.detail.record.game_title)
    const exchangeContext = { hidden: null, settled: false }
    const exchangeInfo = exchangeSix ? exchangeSixInfoAt(round, node) : null
    const changshaBatches = changsha ? changshaKongDeclarations(round) : new Map()
    const shanxi = this.detail.record.game_title?.rule === 'shanxi' || this.detail.rule === 'shanxi'
    const guizhou = this.detail.record.game_title?.rule === 'guizhou' || this.detail.rule === 'guizhou'
    const fuzhou = this.detail.rule === 'fuzhou' || this.detail.record.game_title?.rule === 'fuzhou'
    const qingque = this.detail.rule === 'qingque' || this.detail.record.game_title?.rule === 'qingque'
    const malaysia = this.detail.rule === 'malaysia' || this.detail.record.game_title?.rule === 'malaysia'
    const kawuxing = this.detail.rule === 'kawuxing' || this.detail.record.game_title?.rule === 'kawuxing'
    const yixing = this.detail.record.game_title?.rule === 'yixing' || this.detail.rule === 'yixing'
    const wenzhou = this.detail.record.game_title?.rule === 'wenzhou' || this.detail.rule === 'wenzhou'
    const sanhua = this.detail.record.game_title?.sub_rule === 'new_chinese/sanhua'
    const newChinese = this.detail.rule === 'new_chinese' || this.detail.record.game_title?.rule === 'new_chinese'
    const beijing = this.detail.rule === 'beijing'
    const duocai = this.detail.rule === 'duocai'
    const shangrao = this.detail.record.game_title?.rule === 'shangrao' || this.detail.rule === 'shangrao'
    const burntIndices = [[],[],[],[]] as number[][]
    const nanchang = this.detail.record.game_title?.rule === 'nanchang' || this.detail.rule === 'nanchang'
    const hangzhou = this.detail.record.game_title?.rule === 'hangzhou' || this.detail.rule === 'hangzhou'
    const jiujiang = this.detail.rule === 'jiujiang' || this.detail.record.game_title?.rule === 'jiujiang'
    const hongzhong = this.detail.record.game_title?.rule === 'hongzhong' || this.detail.rule === 'hongzhong'
    const sichuan = isSichuanRecord(this.detail)
    const guangdongDoubles = isGuangdongDoublesRecord(this.detail)
    const bloodBattle = isSichuanBloodBattle(this.detail) || guangdongDoubles
    const bloodFlow = isSichuanBloodFlow(this.detail)
    const retired = new Set<number>()
    const firstDiscards = [false, false, false, false]
    const initialQuads = states.map((state) => {
      const hand = [...state.hand, ...(state.drawn == null ? [] : [state.drawn])]
      return new Set(hand.filter((tile) => hand.filter((t) => t === tile).length === 4))
    })
    const wuhan = this.detail.rule === 'wuhan' || this.detail.record.game_title?.rule === 'wuhan'
    let wuhanReserve = 10
    let shanxiTailSingle = false
    let seenReset = false
    const guangdongMil = isGuangdongMilRecord(this.detail)
    const guangdongStandard = isGuangdongStandardRecord(this.detail)
    const guangdongLedger = guangdongMil || guangdongStandard
    const isGuangdong = this.detail.rule === 'guangdong' || this.detail.record.game_title?.rule === 'guangdong'
    const isTuidao = isGuangdong && !guangdongLedger
    if (isTuidao) remaining = Math.max(0, remaining - 13)
    if (guangdongStandard) remaining = Math.max(0, remaining - 2)
    const title = this.detail.record.game_title
    const ruleId = title?.rule || this.detail.rule
    const taiwanConfig = ruleId === 'taiwan' ? title?.detailed_config : undefined
    const kansai = title?.sub_rule === 'riichi/kansai'
    let regionalReserve = kansai ? 10 : ruleId === 'taiwan' ? int(taiwanConfig?.dead_wall_count, 16)
      : ruleId === 'singapore' ? 15 : ruleId === 'vietnamese' ? 26 : 0
    let pendingTaiwanAddedKong = false
    let addedKongSeat = -1

    for (let tickIndex = 0; tickIndex < node; tickIndex++) {
      const tick = ticks[tickIndex]
      const action = String(tick[0] ?? '')
      if (exchangeSix && action.startsWith('changsha_')) {
        const event = applyExchangeSixTick(states, tick, exchangeContext)
        if (event.actor != null) lastActor = event.actor
        if (event.next != null) currentPlayer = event.next
        if (event.discarder != null) { lastDiscardPlayer = event.discarder; lastWinnableTile = Number((tick[2] as number[]).at(-1)) }
        continue
      }
      if (exchangeSix && exchangeContext.settled && action.startsWith('hu_')) continue
      if ((action === 'd' || action === 'gd') && tick[2] === 'dw' && tick.length >= 6) currentPlayer = int(tick[5], currentPlayer)
      if (!action || ['ask_hand', 'ask_other', 'ca', 'tuidao', 'state'].includes(action)) continue
      if (taiwanConfig?.dead_wall_mode === 'kong_expands_tail') {
        if (action === 'ag' || action === 'g') {
          const kongs = states.reduce((count, seat) => count + seat.melds.filter(meld => meld.type === 'kong').length, 0)
          if (!taiwanConfig.four_kongs_abort || kongs < 3) regionalReserve++
        } else if (action === 'jg') pendingTaiwanAddedKong = true
        else if (action === 'gd' && pendingTaiwanAddedKong) {
          regionalReserve++
          pendingTaiwanAddedKong = false
        } else if (action.startsWith('hu')) pendingTaiwanAddedKong = false
      }
      if (action === 'cc' && changchun) {
        const event = tick[1] as any
        if (event && typeof event === 'object') {
          applyChangchunPhysical(states, event, this.tileToMmcr)
          if (event.kind === 'rob_claim') { lastDiscardPlayer = event.player; lastWinnableTile = event.tile }
          if (event.kind === 'added_robbed') { addedKongSeat = event.player; lastWinnableTile = event.tile; lastDiscardPlayer = -1 }
          if (['special', 'added_offer', 'added_commit'].includes(event.kind)) currentPlayer = event.player
          if (event.kind === 'tail_pass') currentPlayer = (event.player + 1) % 4
          if (Number.isInteger(event.player)) lastActor = event.player
        }
        continue
      }
      if (guangdongDoubles && action === 'blood' && tick[1] === 'reveal_hu') {
        const hands = tick[2] as Record<number, number[]> | undefined
        for (let seat = 0; seat < states.length; seat++) {
          const hand = hands?.[seat]
          if (!Array.isArray(hand)) continue
          states[seat].hand = hand.map(Number)
          states[seat].drawn = null
          states[seat].flowers = []
        }
        continue
      }
      if (wuhan && action === 'wuhan') {
        if (tick[1] === 'indicator') remaining = Math.max(0, remaining - 1)
        if (tick[1] === 'sea') wuhanReserve = Math.max(0, Number(tick[2]) - 4)
        continue
      }
      if (action === 'guangdong') {
        if (guangdongLedger && tick[1] === 'horses') {
          const horses = tick[2] as { tiles?: unknown[] } | null
          remaining = Math.max(0, remaining - (Array.isArray(horses?.tiles) ? horses.tiles.length : 0))
        }
        continue
      }
      if (action === 'reset') {
        currentPlayer = int(tick[1], currentPlayer)
        seenReset = true
        continue
      }
      if (action === 'hongzhong') {
        if (hongzhong && tick[1] === 'birds') {
          const birds = tick[2] as { tiles?: unknown[] } | null
          remaining = Math.max(0, remaining - (Array.isArray(birds?.tiles) ? birds.tiles.length : 0))
        }
        continue
      }
      if (action === 'jiujiang') {
        if (jiujiang && tick[1] === 'reveal_kongs' && Array.isArray(tick[2])) {
          const masks = tick[2] as number[][][]
          states.forEach((seat, index) => seat.melds.forEach((meld, pos) => {
            if (meld.concealed && masks[index]?.[pos])
              meld.concealed_face_down = masks[index][pos].filter((_, i) => i % 2 === 0).map(flag => flag === 2)
          }))
        }
        continue
      }
      if (action === 'hangzhou') {
        if (hangzhou && tick[1] === 'tail_burn') remaining = Math.max(0, remaining - 1)
        continue
      }
      if (action === 'fuzhou') {
        remaining = Math.max(0, remaining - applyFuzhouPhysical(states,tick))
        if (['kaijin','kaijin_flower','qiangjin_take','youjin','tingjin','win_source'].includes(String(tick[1]))) lastActor = int(tick[2])
        continue
      }
      if (action === 'sanhua') {
        if (tick[1] === 'rob') {
          const owner = int(tick[2])
          const tile = int(tick[3])
          const player = states[owner]
          if (player.drawn !== tile) {
            removeExactOrNormalized(player.hand, tile)
            if (player.drawn != null) player.hand.push(player.drawn)
          }
          player.drawn = null
          addedKongSeat = owner
          lastWinnableTile = tile
          currentPlayer = lastActor = owner
        }
        continue
      }
      if (action === 'kawuxing') {
        if (tick[1] === 'rob_kan') {
          const owner = int(tick[2]), tile = int(tick[3]), player = states[owner]
          if (player.drawn === tile) player.drawn = null
          else removeExactOrNormalized(player.hand, tile)
          addedKongSeat = owner
          lastWinnableTile = tile
          currentPlayer = lastActor = owner
        }
        continue
      }
      if (action === 'new_chinese') {
        if (tick[1] === 'exchange') {
          for (const [seat, tiles] of Object.entries(tick[2] as Record<string, number[]>)) {
            const player = states[Number(seat)]
            const drawn = tiles.length % 3 === 2
            player.hand = drawn ? tiles.slice(0, -1) : [...tiles]
            player.drawn = drawn ? tiles.at(-1)! : null
          }
        } else if (tick[1] === 'seen_win') {
          states[int(tick[2])].drawn = int(tick[3])
        } else if (tick[1] === 'declare_kan' || tick[1] === 'rob_kan') {
          const owner = int(tick[2]), tile = int(tick[3]), player = states[owner]
          lastWinnableTile = tile
          currentPlayer = lastActor = owner
          if (tick[1] === 'rob_kan') {
            if (tick[4] === 'jiagang') {
              if (player.drawn !== tile) {
                removeExactOrNormalized(player.hand, tile)
                if (player.drawn != null) player.hand.push(player.drawn)
              }
              player.drawn = null
            } else {
              const source = states[int(tick[5])]
              const index = source.river.lastIndexOf(tile)
              if (index >= 0) { source.river.splice(index, 1); source.riverDrawn.splice(index, 1) }
            }
            if (bool(tick[6])) {
              player.river.push(tile)
              player.riverDrawn.push(false)
              lastDiscardPlayer = owner
            }
          }
        }
        continue
      }
      if(action==='beijing') {
        if(tick[1]==='action') {
          const event=applyBeijingAction(states,tick[2])
          if(event.actor!=null){lastActor=event.actor;currentPlayer=event.actor}
          if(event.robTile!=null){lastWinnableTile=event.robTile;lastDiscardPlayer=-1;addedKongSeat=event.actor}
        } else if(tick[1]==='state'&&Array.isArray(tick[3])) {
          if((tick[2] as any)?.ledger) states.forEach(s=>s.melds.forEach(m=>{if(m.concealed)m.concealed_face_down=[false,false,false,false]}))
        }
        continue
      }
      if(action==='duocai') {
        if(tick[1]==='action') {
          const event=applyDuocaiAction(states,tick[2],this.tileToMmcr)
          if(event.actor!=null){lastActor=event.actor;currentPlayer=event.actor}
          if(event.robTile!=null){lastWinnableTile=event.robTile;lastDiscardPlayer=-1;addedKongSeat=event.actor}
        } else if(tick[1]==='state'&&Array.isArray(tick[3])) states.forEach((s,i)=>s.score=int(tick[3][i]))
        continue
      }
      if (action === 'shangrao') {
        if(tick[1]==='burnt' && int(tick[2])!==int(round.shangrao?.bao)) {
          const actor=int(tick[3],-1),state=states[actor]
          if(state){burntIndices[actor].push(state.river.length);state.river.push(int(tick[2]));state.riverDrawn.push(false)}
        } else if(tick[1]==='win_source') {lastWinnableTile=int(tick[5]);lastDiscardPlayer=-1;addedKongSeat=-1}
        continue
      }
      if (action === 'sichuan_kong_reveal') {
        const owner = states[int(tick[1])], tile = this.tileToMmcr(int(tick[2]))
        const meld = owner?.melds.find(item => item.type === 'kong' && item.tile === tile)
        if (meld) {
          meld.physical_mask = [0, tile, 0, tile, 0, tile, 0, tile]
          meld.concealed_face_down = [false, false, false, false]
        }
        continue
      }
      if (action === 'wenzhou' || action === 'nanchang') {
        if (tick[1] === 'meld') {
          const actor = int(tick[2]), mask = tick[3] as number[], code = String(tick[4] || '')
          const state = states[actor], rawTile = code[0] === 's' && code.length === 7 ? int(code.slice(3,5)) : int(code.slice(1))
          if (state && Array.isArray(mask) && state.melds.length) {
            const prefix = code[0]
            const logical = this.tileToMmcr(rawTile)
            let index = prefix === 'g' ? state.melds.findIndex(m => m.tile === logical && (m.type === 'kong' || m.type === 'triplet')) : -1
            if (index < 0) index = state.melds.length - 1
            const previous = state.melds[index]
            state.melds[index] = { ...previous, tile: this.tileToMmcr(rawTile),
              type: prefix === 's' ? 'sequence' : prefix === 'k' ? 'triplet' : 'kong',
              concealed: prefix === 'G', physical_mask: mask.map((value, i) => i % 2 ? this.tileToMmcr(value) : value),
              concealed_face_down: mask.filter((_, i) => i % 2 === 0).map(flag => flag === 2),
            }
          }
        } else if (tick[1] === 'kong_claim_source') {
          const actor = int(tick[2]), tile = int(tick[3]), source = states[actor]
          if (source) {
            if (source.drawn === tile && bool(tick[4])) source.drawn = null
            else removeExactOrNormalized(source.hand, tile)
            if (source.drawn != null) { source.hand.push(source.drawn); source.drawn = null }
            source.river.push(tile); source.riverDrawn.push(bool(tick[4]))
            lastDiscardPlayer = actor; lastWinnableTile = tile; addedKongSeat = -1
          }
        } else if (tick[1] === 'win_source') {
          const payer = int(tick[3], -1), tile = int(tick[5])
          lastWinnableTile = tile
          if (payer >= 0 && payer < 4 && tick[4] === 'rob_kong') {
            const source = states[payer]
            if (source.drawn === tile) source.drawn = null
            else removeExactOrNormalized(source.hand, tile)
            addedKongSeat = payer
          }
        }
        continue
      }
      if (action === 'malaysia' && tick[1] === 'redeem') {
        const actor = int(tick[2]), tile = int(tick[3]), index = int(tick[4]), slot = int(tick[5])
        const state = states[actor], mask = state?.melds[index]?.physical_mask
        if (state && state.drawn === tile) state.drawn = 81
        if (mask && slot >= 0 && slot * 2 + 1 < mask.length) mask[slot * 2 + 1] = this.tileToMmcr(tile)
        continue
      }
      if (action === 'yixing' || action === 'malaysia') {
        if (tick[1] === 'win_source') {
          const payer = int(tick[3], -1), tile = int(tick[5])
          lastWinnableTile = tile
          if (payer >= 0 && payer < 4 && tick[4] === 'rob_kong') {
            const source = states[payer]
            if (source.drawn === tile) source.drawn = null
            else removeExactOrNormalized(source.hand, tile)
            addedKongSeat = payer
          }
        }
        continue
      }
      if (action === 'guizhou') {
        if (tick[1] === 'reveal_kongs' && Array.isArray(tick[2])) {
          const masks = tick[2] as number[][][]
          states.forEach((state, seat) => state.melds.forEach((meld, index) => {
            if (meld.concealed && masks[seat]?.[index])
              meld.concealed_face_down = masks[seat][index].filter((_, i) => i % 2 === 0).map((flag) => flag === 2)
          }))
        }
        if (tick[1] === 'win_source') {
          const winner = int(tick[2], -1), payer = tick[3] == null ? -1 : int(tick[3], -1), tile = int(tick[5])
          lastWinnableTile = tile
          if (payer >= 0 && payer < 4 && bool(tick[6])) {
            const source = states[payer]
            if (tick[4] === 'rob_kong') {
              if (source.drawn === tile) source.drawn = null
              else removeExactOrNormalized(source.hand, tile)
            } else if (tick[4] === 'discard') {
              source.river.pop(); source.riverDrawn.pop()
            }
          }
          lastActor = payer >= 0 ? payer : winner
        }
        continue
      }
      if (kansai && action === 'dora') regionalReserve += 2
      if (kansai && (action === 'gd' || action === 'nd')) regionalReserve--
      const explicitActorActions = ['bh', 'bd', 'cl', 'cm', 'cr', 'p', 'g']
      let actor = explicitActorActions.includes(action) && tick.length >= 3
        ? int(tick[2], currentPlayer)
        : currentPlayer
      if (changsha && isChangshaPublicDraw(tick)) actor = int(tick[2], currentPlayer)
      if (['hu_self', 'hu_first', 'hu_second', 'hu_third', 'hu_riichi', 'riichi', 'rk', 'nuki'].includes(action)) actor = int(tick[1], currentPlayer)
      if (actor < 0 || actor > 3) actor = currentPlayer
      const state = states[actor]
      lastActor = actor

      if (changsha && isChangshaBatchDraw(ticks, tickIndex)) {
        if (state.drawn != null) { state.hand.push(state.drawn); state.drawn = null }
        const tile = int(tick[1])
        state.publicKong.push(tile)
        lastWinnableTile = tile
        remaining = Math.max(0, remaining - 1)
        currentPlayer = actor
        addedKongSeat = -1
      } else if (['d', 'gd', 'nd', 'bd'].includes(action)) {
        addedKongSeat = -1
        if (state.drawn != null) state.hand.push(state.drawn)
        const drawnTile = int(tick[1])
        lastWinnableTile = drawnTile
        if (action === 'bd' && !seenReset && actor !== startPlayer && !jiujiang) {
          state.hand.push(drawnTile)
          state.drawn = null
        } else {
          state.drawn = drawnTile
        }
        if (sanhua || !newChinese || action !== 'gd') remaining = Math.max(0, remaining - 1)
        if (wuhan && action === 'gd') wuhanReserve = wuhanReserve === 10 ? 9 : 10
        if (shanxi && action === 'gd') shanxiTailSingle = !shanxiTailSingle
        currentPlayer = actor
      } else if (action === 'c') {
        firstDiscards[actor] = true
        initialQuads[actor].clear()
        addedKongSeat = -1
        const tile = int(tick[1])
        const fromDraw = bool(tick[2])
        lastWinnableTile = tile
        const drawnMatches = state.drawn != null
          && normalizedTile(state.drawn) === normalizedTile(tile)
        const publicCut = changsha && removeExactOrNormalized(state.publicKong, tile) != null
        if (publicCut) {
          // Public replacement tiles never entered the concealed hand/draw slot.
        } else if (fromDraw && drawnMatches) {
          state.drawn = null
        } else {
          const removed = removeExactOrNormalized(state.hand, tile)
          // Same opening-dealer case as buhua: the 2D snapshot parks tile 14
          // in the draw slot, while the first cut is recorded as a hand cut (F).
          if (removed == null && drawnMatches) state.drawn = null
          else if (state.drawn != null) {
            state.hand.push(state.drawn)
            state.drawn = null
          }
        }
        state.river.push(tick[3] === 'C' ? 0 : tile)
        state.riverDrawn.push(fromDraw)
        lastDiscardPlayer = actor
        currentPlayer = publicCut && (state.publicKong.length || ['ag', 'jg'].includes(ticks[tickIndex + 1]?.[0])) ? actor
          : sichuan || guangdongDoubles ? nextSichuanPlayer(actor, retired) : (actor + 1) % this.playerCount
      } else if (action === 'bh' || action === 'nuki') {
        const tile = int(tick[action === 'nuki' ? 2 : 1])
        const fromDraw = tick.length >= 4 && bool(tick[3])
        const drawnMatches = state.drawn != null
          && normalizedTile(state.drawn) === normalizedTile(tile)
        if (fromDraw && drawnMatches) {
          state.drawn = null
        } else {
          const removed = removeExactOrNormalized(state.hand, tile)
          // The opening dealer starts with 14 tiles. The 2D snapshot separates
          // tile 14 into the draw slot, while opening buhua is recorded as a
          // hand replacement (F). Unity keeps all 14 tiles in one list, so its
          // fallback removal also finds a flower in the final slot. Mirror that
          // behavior when rebuilding a replay node.
          if (removed == null && drawnMatches) state.drawn = null
        }
        const recipient = tick.length >= 5 ? int(tick[4], actor) : actor
        if (recipient >= 0 && recipient < 4) states[recipient].flowers.push(tile)
        currentPlayer = actor
      } else if (['cl', 'cm', 'cr', 'p', 'g'].includes(action)) {
        const tile = int(tick[1])
        initialQuads[actor].clear()
        const physical = takeForClaim(tick, action, tile, state.hand)
        if (state.drawn != null) {
          state.hand.push(state.drawn)
          state.drawn = null
        }
        if (lastDiscardPlayer >= 0) {
          const source = states[lastDiscardPlayer]
          const index = changsha ? source.river.lastIndexOf(tile) : source.river.length - 1
          if (index >= 0) { source.river.splice(index, 1); source.riverDrawn.splice(index, 1) }
        }
        const type = action === 'p' ? 'triplet' : action === 'g' ? 'kong' : 'sequence'
        const meldTile = action === 'cl'
          ? normalizedTile(tile) - 1
          : action === 'cr'
            ? normalizedTile(tile) + 1
            : normalizedTile(tile)
        // Three logical seats leave the opposite visual seat empty.
        const fromRel = lastDiscardPlayer < 0 ? 1 : malaysia
          ? ((actor - lastDiscardPlayer + 3) % 3 === 1 ? 1 : 3)
          : (actor - lastDiscardPlayer + 4) % 4
        state.melds.push({
          tile: this.tileToMmcr(meldTile),
          type,
          chow_mode: action === 'cl' ? 3 : action === 'cm' ? 2 : action === 'cr' ? 1 : 0,
          meld_from_rel: fromRel || 1,
          ...(malaysia ? {physical_mask: [1, this.tileToMmcr(tile), ...physical.flatMap(t => [0, this.tileToMmcr(t)])]} : {}),
        })
        lastDiscardPlayer = -1
        currentPlayer = actor
      } else if (action === 'ag') {
        const tile = int(tick[1])
        const hiddenOpening = guizhou && !firstDiscards[actor] && initialQuads[actor].has(tile)
          && firstDiscards.some((discarded, seat) => seat !== actor && !discarded)
        initialQuads[actor].delete(tile)
        const explicit = tick.slice(3, 7).map((value) => int(value)).filter((value) => value > 0)
        const removed = explicit.length === 4 ? explicit : Array(4).fill(tile)
        for (const item of removed) {
          if (changsha && removeExactOrNormalized(state.publicKong, item) != null) continue
          if (state.drawn != null && normalizedTile(state.drawn) === normalizedTile(item)) state.drawn = null
          else removeExactOrNormalized(state.hand, item)
        }
        // A kong made from the old hand ends the current draw slot too. Keep
        // that unrelated physical draw in the hand until the supplement arrives.
        if ((kawuxing || newChinese || beijing || shangrao || fuzhou || hongzhong || jiujiang || malaysia || changsha || this.detail.record.game_title?.sub_rule === 'guobiao/huahun') && state.drawn != null) {
          state.hand.push(state.drawn)
          state.drawn = null
        }
        state.melds.push({
          tile: this.tileToMmcr(normalizedTile(tile)),
          type: 'kong',
          concealed: true,
          ...(tile === 51 && removed.length === 4 && [51,52,53,54].every(t=>removed.includes(t)) ? { physical_mask: removed.flatMap(t=>[0,this.tileToMmcr(t)]), concealed_face_down: [false,false,false,false] } : {}),
          ...(shangrao ? {concealed_face_down:[false,false,false,false]} : fuzhou || qingque ? { concealed_face_down: [true,false,false,true] } : guizhou ? { concealed_face_down: [true, hiddenOpening, hiddenOpening, true] } : (beijing || changchun || wenzhou || nanchang || jiujiang || malaysia || guangdongStandard) ? { concealed_face_down: [true, true, true, true] } : yixing ? { concealed_face_down: [true, false, true, true] } : (hangzhou || hongzhong || guangdongMil) ? { concealed_face_down: [true, false, false, true] } : {}),
          chow_mode: 0,
          meld_from_rel: 0,
        })
        currentPlayer = actor
      } else if (action === 'rk') {
        const tile = int(tick[2])
        lastWinnableTile = tile
        if (sichuan) addedKongSeat = actor
        if (int(tick[3]) !== 0 && state.drawn === tile) state.drawn = null
        else removeExactOrNormalized(state.hand, tile)
        currentPlayer = actor
      } else if (action === 'jg') {
        const physical = wenzhou ? int(tick[3], int(tick[1])) : int(tick[1])
        const tile = wenzhou && int(tick[1]) === 46 && int(round.wenzhou?.caishen) !== 46 ? int(round.wenzhou?.white_natural) : int(tick[1])
        if (isGuangdong || wenzhou || sichuan || jiujiang || changsha) { lastWinnableTile = physical; addedKongSeat = actor }
        const publicAdded = changsha && removeExactOrNormalized(state.publicKong, physical) != null
        if (!publicAdded) {
          if (state.drawn != null && normalizedTile(state.drawn) === normalizedTile(physical)) state.drawn = null
          else removeExactOrNormalized(state.hand, physical)
        }
        if ((kawuxing || newChinese || beijing || shangrao || fuzhou || hongzhong || jiujiang || malaysia || changsha || this.detail.record.game_title?.sub_rule === 'guobiao/huahun') && state.drawn != null) {
          state.hand.push(state.drawn)
          state.drawn = null
        }
        const meld = state.melds.find((item) =>
          item.type === 'triplet' && item.tile === this.tileToMmcr(normalizedTile(tile)))
        if (meld) {
          meld.type = 'kong'
          meld.meld_from_rel += 4
          if (malaysia) meld.physical_mask = [1, physical, 3, physical, 0, physical, 0, physical]
            .map((value, i) => i % 2 ? this.tileToMmcr(value) : value)
        }
        currentPlayer = actor
      } else if (changsha && ['hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action)) {
        if (Array.isArray(tick[3]) && tick[3].includes('错和')) continue
        const tile = int(tick[5], lastWinnableTile ?? 0)
        const winningHand = changshaWinningHand(tick)
        if (winningHand) {
          state.hand = winningHand
          removeExactOrNormalized(state.hand, tile)
          state.drawn = tile
        } else if (action === 'hu_self' && state.publicKong.length && tile > 0) {
          state.drawn = tile
        } else if (action !== 'hu_self') {
          // A repeated win by this same player replaces the previous display tile.
          state.drawn = tile > 0 ? tile : null
          const ron = changshaRon(tick)
          const source = ron?.discarder ?? (addedKongSeat >= 0 ? addedKongSeat : lastDiscardPlayer)
          if (source >= 0 && source < 4 && addedKongSeat === source) {
            const meld = states[source].melds.find(m => m.type === 'kong' && m.meld_from_rel >= 4 && m.tile === this.tileToMmcr(normalizedTile(tile)))
            if (meld) { meld.type = 'triplet'; meld.meld_from_rel -= 4 }
          } else if (source >= 0 && source < 4 && (ron?.recycle ?? true)) {
            const index = states[source].river.lastIndexOf(tile)
            if (index >= 0) { states[source].river.splice(index, 1); states[source].riverDrawn.splice(index, 1) }
          }
        }
        for (const seat of states) seat.publicKong = []
      } else if ((sichuan || guangdongDoubles) && ['hu_self', 'hu_first', 'hu_second', 'hu_third'].includes(action)) {
        const fans = Array.isArray(tick[3]) ? tick[3] : []
        if (fans.includes('错和')) continue
        const selfDrawn = action === 'hu_self'
        const tile = int(tick[5], lastWinnableTile ?? 0)
        if (!selfDrawn) {
          const source = int(tick[7], addedKongSeat >= 0 ? addedKongSeat : lastDiscardPlayer)
          const multi = bool(tick[6])
          const recycle = tick.length >= 9 ? bool(tick[8]) : !multi
          const robbed = addedKongSeat >= 0 && addedKongSeat === source
            || fans.some(fan => ['抢杠', '抢杠和', 'chankan'].includes(String(fan)))
          if (source >= 0 && source < 4 && robbed) {
            // The committed fourth tile is restored to a pung once; subsequent
            // winners must not consume an unrelated river tile instead.
            const meld = states[source].melds.find(item => item.type === 'kong'
              && item.meld_from_rel >= 4 && item.tile === this.tileToMmcr(normalizedTile(tile)))
            if (meld) { meld.type = 'triplet'; meld.meld_from_rel -= 4 }
          } else if (source >= 0 && source < 4 && recycle) {
            const river = states[source].river
            if (river.at(-1) === tile) {
              river.pop(); states[source].riverDrawn.pop()
              if (lastDiscardPlayer === source) lastDiscardPlayer = -1
            }
          }
        }
        if (bloodFlow) {
          // Blood-flow wins keep the waiting hand active. Winning tiles live in
          // the public win/flower area instead of becoming another held draw.
          if (selfDrawn) state.drawn = null
          if (tile > 0) state.flowers.push(tile)
        }
        if (guangdongDoubles) {
          state.drawn = null
          if (!selfDrawn && tile > 0) state.flowers.push(tile)
        }
        if (bloodBattle) retired.add(actor)
        currentPlayer = nextSichuanPlayer(actor, retired)
      } else if (newChinese && ['hu_first', 'hu_second', 'hu_third'].includes(action)) {
        const tile = int(tick[5], lastWinnableTile ?? 0)
        if (tile > 0 && state.drawn == null) state.drawn = tile
        if (bool(tick[8])) {
          const payer = states[int(tick[7], lastDiscardPlayer)]
          const index = payer?.river.lastIndexOf(tile) ?? -1
          if (index >= 0) { payer.river.splice(index, 1); payer.riverDrawn.splice(index, 1) }
        }
      } else if (beijing && ['hu_first', 'hu_second', 'hu_third'].includes(action)) {
        const tile=int(tick[5],lastWinnableTile??0)
        if(tile>0&&state.drawn==null)state.drawn=tile
        if(addedKongSeat<0&&lastDiscardPlayer>=0){
          const source=states[lastDiscardPlayer],index=source.river.lastIndexOf(tile)
          if(index>=0){source.river.splice(index,1);source.riverDrawn.splice(index,1)}
          lastDiscardPlayer=-1
        }
      } else if ((kawuxing || duocai || isGuangdong || shanxi || yixing || wenzhou || nanchang || changchun || jiujiang || malaysia) && ['hu_first', 'hu_second', 'hu_third'].includes(action)) {
        const tile = int(tick[5], lastWinnableTile ?? 0)
        if (tile > 0 && state.drawn == null) state.drawn = tile
        if (addedKongSeat >= 0 && (guangdongLedger || yixing || wenzhou || malaysia || (Array.isArray(tick[3]) && tick[3].some(fan => String(fan).startsWith('抢杠'))))) {
          const meld = states[addedKongSeat].melds.find(item => item.type === 'kong'
            && item.meld_from_rel >= 4 && item.tile === this.tileToMmcr(normalizedTile(tile)))
          if (meld) { meld.type = 'triplet'; meld.meld_from_rel -= 4 }
        } else if (lastDiscardPlayer >= 0) {
          states[lastDiscardPlayer].river.pop(); states[lastDiscardPlayer].riverDrawn.pop()
        }
        addedKongSeat = -1
      } else if (guizhou && ['hu_first', 'hu_second', 'hu_third'].includes(action)) {
        // Source metadata can precede the visible win by one replay node.
        // Add the display tile when that winner's hu tick is consumed.
        if (lastWinnableTile != null && state.drawn == null) state.drawn = lastWinnableTile
      } else if (action === 'hu_riichi' && !tick[16] && ['hu_first', 'hu_second', 'hu_third'].includes(String(tick[2]))) {
        const yaku = Array.isArray(tick[5]) ? tick[5] : []
        if (!yaku.includes('错和') && lastWinnableTile != null && state.hand.length % 3 === 1 && state.drawn == null) {
          state.drawn = lastWinnableTile
        }
      } else if (['hu_first', 'hu_second', 'hu_third'].includes(action)) {
        const fans = Array.isArray(tick[3]) ? tick[3] : []
        const rule = this.detail.record.game_title?.rule || this.detail.rule
        const recordedTile = int(tick[rule === 'classical' ? 7 : 5])
        const tile = recordedTile > 0 ? recordedTile : lastWinnableTile
        // Common replay/observer path: receive the discard exactly once,
        // independently of concealed-hand size or same-face copies in hand.
        // Flower wins have no extra concealed winning tile.
        if (!fans.includes('错和') && tile != null && tile > 0
          && !(tile >= FLOWER_MIN && tile <= FLOWER_MAX) && state.drawn == null) {
          state.drawn = tile
        }
      }
      if (changshaBatches.get(tickIndex)?.tiles.length === 0) currentPlayer = (actor + 1) % this.playerCount
    }

    const viewerSeat = seatMap[Math.max(0, Math.min(this.playerCount - 1, viewerOriginal))] ?? 0
    const duplicateWall = duplicateReplayWall(round, node, this.detail.record.game_title?.duplicate_rules_version)
    const duplicateRemaining = duplicateWall ? [0, 0, 0, 0] : undefined
    if (duplicateRemaining) {
      for (const item of duplicateWall!) {
        if (!item.consumed && !item.shared && item.originalPlayer >= 0) duplicateRemaining[item.originalPlayer] += 1
      }
    }
    const nanchangInfo = nanchang ? nanchangInfoAt(round, node) : null
    const covered = nanchangInfo && !nanchangInfo.ledger ? nanchangInfo.reserved_jings : null
    const seats: SeatSnapshot[] = states.map((state, seat) => {
      const player = this.playerForSeat(round, seat)
      return {
        seat_index: seat,
        duplicate_remaining_tile_count: duplicateRemaining?.[seatMap.indexOf(seat)],
        score: state.score,
        afk: false,
        hand_tile_count: state.hand.length,
        has_drawn_tile: state.drawn != null,
        player_id: player?.user_id ?? null,
        username: player?.username ?? `玩家 ${seat + 1}`,
        ...(usesSichuanDingque(this.detail) && !opening ? { dingque_suit: recordedDingque(round, seat) } : {}),
        voice_id: int(player?.voice_used, 1),
        discard_pile: state.river.map(this.tileToMmcr),
        discard_drawn_flags: state.riverDrawn,
        ...(shangrao ? {discard_blue_flags:state.river.map((_,i)=>burntIndices[seat].includes(i))}:{}),
        melds: state.melds,
        flower_tiles: state.flowers.map(this.tileToMmcr),
        ...(changsha ? { public_kong_tiles: state.publicKong.map(this.tileToMmcr) } : {}),
        ...(exchangeInfo ? { hand_revealed: exchangeInfo.open.includes(seat) || exchangeInfo.settlements.some(win => win.winner === seat) } : {}),
        hand_tiles: state.hand.map(this.tileToMmcr),
        ...(covered?.[seat] > 0 ? { reserved_hand_tile:this.tileToMmcr(covered[seat]) } : {}),
        drawn_tile: state.drawn == null ? null : this.tileToMmcr(state.drawn),
      }
    })
    return {
      actionLabel: opening?.label ?? (node === 0 && usesSichuanDingque(this.detail) &&
        this.seatIndices.some(seat => recordedDingque(round, seat) > 0) ? '定缺完成' :
        actionName(node > 0 ? ticks[node - 1] : undefined, this.detail.record.game_title?.rule || this.detail.rule)),
      snapshot: {
        phase: 'active',
        session_id: safeRoundIndex + 1,
        state: {
          round_counter: int(round.current_round, safeRoundIndex + 1),
          stage_counter: node,
          remaining_tile_count: duocai ? duocaiWallAt(round,node).playable : shangrao ? shangraoWallAt(round,node).playable : changsha ? changshaWallAt(round, node).remaining.length : changchun ? changchunWallAt(round, node).playable : Math.max(0, remaining - (standardZhongyong ? 14 : wuhan ? wuhanReserve : shanxi ? 14 + Number(shanxiTailSingle) : wenzhou ? 4 : hangzhou ? 20 : fuzhou ? fuzhouReserve(states, fuzhouInfoAt(round, node)?.rule_version ?? this.detail.record.game_title?.rule_version) : regionalReserve)),
          current_player: currentPlayer,
          last_actor: lastActor,
          last_discarder: lastDiscardPlayer >= 0 ? lastDiscardPlayer : null,
          last_event_kind: node > 0 ? sceneKindForAction(String(ticks[node - 1]?.[0] ?? '')) : 'round_start',
        },
        seats,
        viewer: {
          seat_index: viewerSeat,
          pending: undefined,
          decision_timer_ms: null,
          available_actions: [],
        },
        reveal_all_hands: revealAllHands,
        hand_joker_tiles: recordHandJokers(this.detail, round, node).map(this.tileToMmcr),
      },
    }
  }

  private replacementTileIndex(length: number, secondFromBack: boolean): number {
    if (this.detail.rule === 'hangzhou' || this.detail.record.game_title?.rule === 'hangzhou') return length - 1
    return secondFromBack && length > 1 ? length - 2 : length - 1
  }

  hongzhongHintsAt(roundIndex: number, requestedNode: number, seat: number): Record<string, unknown> | null {
    if ((this.detail.rule !== 'hongzhong' && this.detail.record.game_title?.rule !== 'hongzhong') || !Number.isInteger(seat) || seat < 0 || seat > 3) return null
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const state = this.build(safeRoundIndex, requestedNode).snapshot.seats.find(item => item.seat_index === seat)
    if (!state || state.melds.some(meld => meld.type === 'sequence')) return null
    const hand = [...(state.hand_tiles || []), ...(state.drawn_tile == null ? [] : [state.drawn_tile])].map(mmcrTileToSalasasa)
    const melds = state.melds.map(meld => `${meld.type === 'triplet' ? 'k' : meld.concealed ? 'G' : 'g'}${mmcrTileToSalasasa(meld.tile)}`)
    return selectHongzhongHints(round, requestedNode, seat, hand, melds)
  }

  remainingWallAt(roundIndex: number, requestedNode: number): number[] {
    return this.wallViewAt(roundIndex, requestedNode).filter(tile => !tile.consumed).map(tile => tile.tile)
  }

  wallViewAt(roundIndex: number, requestedNode: number): ReplayWallTile[] {
    const safeRoundIndex = Math.max(0, Math.min(this.rounds.length - 1, roundIndex))
    const round = this.rounds[safeRoundIndex]
    const duplicate = duplicateReplayWall(round, requestedNode, this.detail.record.game_title?.duplicate_rules_version)
    if (duplicate) return duplicate.map(item => ({ ...item, tile: this.tileToMmcr(item.tile) }))
    const ticks = round.action_ticks || []
    const node = Math.max(0, Math.min(ticks.length, requestedNode))
    if (isChangchunRecord(this.detail)) return changchunWallAt(round, node).wall.map(item => ({ ...item, tile: this.tileToMmcr(item.tile) }))
    if (isChangshaRecord(this.detail)) return changshaWallAt(round, node).wall.map(item => ({ ...item, tile: this.tileToMmcr(item.tile) }))
    if(this.detail.rule==='duocai')return duocaiWallAt(round,node).wall.map(t=>({...t,tile:this.tileToMmcr(t.tile)}))
    if (this.detail.rule === 'shangrao' || this.detail.record.game_title?.rule === 'shangrao') return shangraoWallAt(round, node).wall.map(item=>({...item,tile:this.tileToMmcr(item.tile)}))
    const sichuan = isSichuanRecord(this.detail)
    const original = round.tiles_list || []
    const remainingIndices = original.map((_, index) => index)
    const consumed = new Set<number>()
    let useSecondFromBack = true
    for (const tick of ticks.slice(0, node)) {
      const action = String(tick?.[0] ?? '')
      const frontDraw = action === 'd' || (action === 'wuhan' && tick[1] === 'indicator')
      if (frontDraw && remainingIndices.length) {
        consumed.add(remainingIndices.shift()!)
      } else if (action === 'guangdong' && tick[1] === 'horses' && usesGuangdongLedger(this.detail)) {
        const horses = tick[2] as { tiles?: unknown[] } | null
        if (Array.isArray(horses?.tiles)) for (const index of remainingIndices.splice(0, horses.tiles.length)) consumed.add(index)
      } else if (action === 'hongzhong' && tick[1] === 'birds' && (this.detail.rule === 'hongzhong' || this.detail.record.game_title?.rule === 'hongzhong')) {
        const birds = tick[2] as { tiles?: unknown[] } | null
        if (Array.isArray(birds?.tiles)) for (const index of remainingIndices.splice(0, birds.tiles.length)) consumed.add(index)
      } else if (action === 'hangzhou' && tick[1] === 'tail_burn' && (this.detail.rule === 'hangzhou' || this.detail.record.game_title?.rule === 'hangzhou')) {
        if (remainingIndices.length > 1) consumed.add(remainingIndices.splice(remainingIndices.length - 2, 1)[0])
      } else if (action === 'fuzhou' && ['kaijin','kaijin_flower'].includes(String(tick[1])) && remainingIndices.length) {
        consumed.add(isFuzhouV2(tick[4]?.rule_version ?? round.fuzhou?.rule_version ?? this.detail.record.game_title?.rule_version)
          ? remainingIndices.shift()! : remainingIndices.pop()!)
      } else if ((action === 'gd' || action === 'nd') && this.detail.record.game_title?.sub_rule === 'riichi/kansai' && remainingIndices.length) {
        consumed.add(remainingIndices.pop()!)
      } else if ((action === 'gd' || action === 'bd') && remainingIndices.length) {
        if (action === 'gd' && this.detail.rule === 'new_chinese' && this.detail.record.game_title?.sub_rule !== 'new_chinese/sanhua') continue
        const index = action === 'gd' && sichuan ? 0
          : this.replacementTileIndex(remainingIndices.length, useSecondFromBack)
        consumed.add(remainingIndices.splice(index, 1)[0])
        useSecondFromBack = !useSecondFromBack
      }
    }
    return original.map((tile, index) => ({
      tile: this.tileToMmcr(tile),
      consumed: consumed.has(index),
    }))
  }
}
