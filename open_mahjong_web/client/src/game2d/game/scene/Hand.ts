import { Container, FederatedPointerEvent } from 'pixi.js'
import {
  TILE_WIDTH, TILE_HEIGHT, TILE_SEP, SCALE_FACTOR,
  ANIMATION_TIME, SELF_HAND_SCALE, IS_MOBILE_PHONE,
} from './constants'
import { Tile, TILE_HOVER_TINT } from './Tile'
import { River } from './River'
import { matchFace, type RiverMatchHighlight } from './RiverMatchHighlight'
import { DiscardHelper } from './DiscardHelper'
import { WaitDisplay } from './WaitDisplay'
import { splitWinningTileFromRevealedHand } from '../../lib/settlementHand.js'
import { buildMeldStacks, hasMeldStacks, isMeldStack } from '../../lib/meldStack.js'
import { jokerFirstSortKey } from '../../lib/handJokers.js'

export type MeldType = 'chow' | 'pung' | 'kong'

type SnapshotMeldSpec = {
  physicalMask?: number[]
  physicalTiles?: number[]
  chowMode?: number
  meldFromRel?: number
  concealed?: boolean
  concealedFaceDown?: boolean[]
  claimedFromDrawnDiscard?: boolean
  addedFromDrawnTile?: boolean
  concealedFromDrawnTile?: boolean
}

function handSortWeight(tid: number): number {
  const face = matchFace(tid)
  if (face !== tid) return face + 0.1
  const suit = tid & 0xe0
  if (suit === 0xe0) return tid + 2000
  if (suit === 0xa0) return tid + 1000
  return tid
}

export class Hand extends Container {
  readonly direction: number
  readonly leftList: Tile[] = []
  readonly publicKongTiles: Tile[] = []
  rightList: Tile[] = []
  drawnTile: Tile | null = null
  leftListLength = 0
  discardIndex = -1
  private readonly river: River | null
  readonly waitDisplay: WaitDisplay | null
  private readonly discardHelperList: DiscardHelper[] = []
  private pendingDiscardTile: Tile | null = null
  private pendingDiscardHelper: DiscardHelper | null = null
  private readonly tileSelectionHandlers = new Map<Tile, (event: FederatedPointerEvent) => void>()
  private readonly selectedTiles = new Set<Tile>()
  private tileSelectionCount = 0
  private tileSelectionSameSuit = false
  private tileSelectionListener: ((tiles: number[]) => void) | null = null
  private hoveredHandTile: Tile | null = null
  private requireDiscardConfirmation = false
  private readonly handScale: number
  private readonly replayStyle: boolean
  private readonly matchHighlight: RiverMatchHighlight | null
  private jokerTiles: number[] = []
  private readonly pendingLayoutTimers = new Set<ReturnType<typeof setTimeout>>()
  private pendingDrawSettle: { timer: ReturnType<typeof setTimeout>; tile: Tile } | null = null

  setJokerTiles(tiles: number[]): void {
    this.jokerTiles = [...tiles]
  }

  private sortWeight(tile: number): number {
    return jokerFirstSortKey(tile, this.jokerTiles, handSortWeight)
  }

  constructor(
    direction: number,
    parent: Container,
    river: River | null = null,
    assocWaitDisplay: WaitDisplay | null = null,
    replayStyle = false,
    matchHighlight: RiverMatchHighlight | null = null,
  ) {
    super()
    this.direction = direction
    this.river = river
    this.waitDisplay = assocWaitDisplay
    this.handScale = direction === 0 ? SELF_HAND_SCALE : 1.0
    this.replayStyle = replayStyle
    this.matchHighlight = matchHighlight

    const offsets: readonly [number, number][] = [
      [0, SCALE_FACTOR / 2 - TILE_HEIGHT / 2],
      [SCALE_FACTOR / 2 - TILE_HEIGHT / 2, 0],
      [0, -SCALE_FACTOR / 2 + TILE_HEIGHT / 2],
      [-SCALE_FACTOR / 2 + TILE_HEIGHT / 2, 0],
    ]
    this.x = offsets[direction]?.[0] ?? 0
    this.y = offsets[direction]?.[1] ?? 0
    this.rotation = (-Math.PI / 2) * direction
    if (direction !== 0) this.zIndex = -1

    this.eventMode = 'passive'
    this.on('pointerout', () => {
      this.hoveredHandTile = null
      if (this.pendingDiscardTile) {
        this.waitDisplay?.loadData(this.pendingDiscardTile.tid)
      } else {
        this.waitDisplay?.reset()
      }
      this.restoreMatchHighlight()
    })
    parent.addChild(this)
  }

  private releaseHoveredTile(tile: Tile | null): void {
    if (!tile || this.hoveredHandTile !== tile) return
    this.hoveredHandTile = null
    this.restoreMatchHighlight()
  }

  // ── Tile lookup ──────────────────────────────────────────────────

  private popFromHand(tid: number, checkDrawn: boolean = false): Tile | null {
    if (checkDrawn && this.drawnTile && this.drawnTile.tid === tid) {
      const tile = this.drawnTile
      this.drawnTile = null
      this.discardIndex = -1
      this.releaseHoveredTile(tile)
      return tile
    }
    let idx = -1
    if (this.discardIndex >= 0) {
      if (this.rightList[this.discardIndex]?.tid === tid) {
        idx = this.discardIndex
      }
      this.discardIndex = -1
    }
    if (idx < 0) {
      idx = this.rightList.findIndex((t) => t.tid === tid)
    }

    if (idx < 0 && this.direction !== 0) {
      // randomly pick one from all not shown tiles in hand
      const candidates = this.rightList.filter((t) => !t.shown)
      if (candidates.length > 0) {
        idx = this.rightList.indexOf(candidates[Math.floor(Math.random() * candidates.length)])
      }
    }

    if (idx < 0) {
      return null
    }
    const tile = this.rightList.splice(idx, 1)[0] ?? null
    this.releaseHoveredTile(tile)
    return tile
  }

  private popMultiple(tid: number, count: number): Tile[] {
    const result: Tile[] = []
    for (let i = 0; i < count; i += 1) {
      const tile = this.popFromHand(tid)
      if (!tile) break
      result.push(tile)
    }
    return result
  }

  private restoreHand(tiles: Tile[]): void {
    for (const t of tiles) this.rightList.push(t)
  }

  private static getChowTilesFromCentral(centralTid: number, chowMode: number): [number, number, number] | null {
    switch (chowMode) {
      case 1:
        return [centralTid - 1, centralTid, centralTid + 1]
      case 2:
        return [centralTid, centralTid - 1, centralTid + 1]
      case 3:
        return [centralTid + 1, centralTid - 1, centralTid]
      default:
        return null
    }
  }

  private static normalizeOpenMeldFromRel(meldFromRel: number): 1 | 2 | 3 | null {
    if (meldFromRel >= 5 && meldFromRel <= 7) {
      return (meldFromRel - 4) as 1 | 2 | 3
    }
    if (meldFromRel >= 1 && meldFromRel <= 3) {
      return meldFromRel as 1 | 2 | 3
    }
    return null
  }

  private applyTileStyle(tile: Tile): void {
    tile.setHoverVisualEnabled(!this.replayStyle)
  }

  private createVisibleTile(tid: number): Tile {
    const tile = Tile.newInvisible(tid)
    tile.updateTid(tid)
    tile.show()
    return tile
  }

  private appendOpenTriplet(claimed: Tile, handA: Tile, handB: Tile, meldFromRel: number): void {
    const normalized = Hand.normalizeOpenMeldFromRel(meldFromRel)
    switch (normalized) {
      case 1:
        this.appendLeftList(claimed, true)
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        return
      case 2:
        this.appendLeftList(handA, false)
        this.appendLeftList(claimed, true)
        this.appendLeftList(handB, false)
        return
      case 3:
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        this.appendLeftList(claimed, true)
        return
      default:
        return
    }
  }

  private appendAddedKong(
    tid: number,
    meldFromRel: number,
    claimedFromDrawnDiscard = false,
    addedFromDrawnTile = false,
  ): void {
    const normalized = Hand.normalizeOpenMeldFromRel(meldFromRel)
    if (!normalized) return

    const claimed = this.createVisibleTile(tid)
    const handA = this.createVisibleTile(tid)
    const handB = this.createVisibleTile(tid)
    const stacked = this.createVisibleTile(tid)
    if (addedFromDrawnTile) {
      stacked.setPersistentTint(TILE_HOVER_TINT)
    }
    const baseIndex = this.leftList.length

    switch (normalized) {
      case 1:
        this.appendLeftList(claimed, true)
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        this.addKongOn(stacked, baseIndex)
        return
      case 2:
        this.appendLeftList(handA, false)
        this.appendLeftList(claimed, true)
        this.appendLeftList(handB, false)
        this.addKongOn(stacked, baseIndex + 1)
        return
      case 3:
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        this.appendLeftList(claimed, true)
        this.addKongOn(stacked, baseIndex + 2)
        return
      default:
        return
    }
  }

  private appendMeldedKong(
    tid: number,
    meldFromRel: number,
    claimedFromDrawnDiscard = false,
  ): void {
    const normalized = Hand.normalizeOpenMeldFromRel(meldFromRel)
    if (!normalized) return

    const claimed = this.createVisibleTile(tid)
    const handA = this.createVisibleTile(tid)
    const handB = this.createVisibleTile(tid)
    const handC = this.createVisibleTile(tid)
    switch (normalized) {
      case 1:
        this.appendLeftList(claimed, true)
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        this.appendLeftList(handC, false)
        return
      case 2:
        this.appendLeftList(handA, false)
        this.appendLeftList(claimed, true)
        this.appendLeftList(handB, false)
        this.appendLeftList(handC, false)
        return
      case 3:
        this.appendLeftList(handA, false)
        this.appendLeftList(handB, false)
        this.appendLeftList(handC, false)
        this.appendLeftList(claimed, true)
        return
      default:
        return
    }
  }

  // ── Melds (left list) building ───────────────────────────────────

  appendLeftList(tile: Tile, rotated: boolean): void {
    this.applyTileStyle(tile)
    tile.pos = this.leftListLength + 0.5 * (rotated ? TILE_HEIGHT : TILE_WIDTH)
    tile.rotation = rotated ? -Math.PI / 2 : 0
    this.leftListLength += rotated ? TILE_HEIGHT : TILE_WIDTH
    tile.posy = rotated ? TILE_HEIGHT / 2 - TILE_WIDTH / 2 : 0
    this.leftList.push(tile)
    this.matchHighlight?.syncTile(tile)
  }

  addKongOn(tile: Tile, idx: number): void {
    const base = this.leftList[idx]
    if (!base) return
    this.applyTileStyle(tile)
    tile.pos = base.pos
    tile.posy = base.posy - TILE_WIDTH
    tile.rotation = base.rotation
    this.leftList.push(tile)
    this.matchHighlight?.syncTile(tile)
  }

  private bindWaitHover(tile: Tile): void {
    if (this.direction !== 0) return
    tile.setHoverCallbacks(
      () => {
        this.hoveredHandTile = tile
        this.waitDisplay?.loadData(tile.tid)
        this.matchHighlight?.highlight(tile.tid)
      },
      () => {
        if (this.hoveredHandTile === tile) this.hoveredHandTile = null
        if (this.pendingDiscardTile) {
          this.waitDisplay?.loadData(this.pendingDiscardTile.tid)
        } else {
          this.waitDisplay?.restoreDefault()
        }
        this.restoreMatchHighlight()
      },
    )
  }

  private restoreMatchHighlight(): void {
    const tid = this.hoveredHandTile?.tid ?? 0
    if (tid > 0) this.matchHighlight?.highlight(tid)
    else this.matchHighlight?.clear()
  }

  addRightList(tile: Tile): void {
    this.applyTileStyle(tile)
    this.bindWaitHover(tile)
    this.rightList.push(tile)
  }

  /** Replay-only public replacement row; these tiles cannot be removed from the concealed hand. */
  setPublicKongTiles(tiles: number[]): void {
    for (const tile of this.publicKongTiles.splice(0)) { tile.removeFromParent(); tile.destroy({ children: true }) }
    for (let index = 0; index < tiles.length; index++) {
      const tile = this.createVisibleTile(tiles[index])
      this.publicKongTiles.push(tile)
      this.matchHighlight?.syncTile(tile)
      this.applyTileStyle(tile)
      tile.scale.set(this.handScale)
      tile.generalMove(this, (index - (tiles.length - 1) / 2) * (TILE_WIDTH + TILE_SEP) * this.handScale,
        -(TILE_HEIGHT + TILE_SEP) * this.handScale, 0, 0, true).catch(() => {})
    }
  }

  // ── Display geometry ─────────────────────────────────────────────

  getDisplayLength(): number {
    const leftPart = this.leftListLength === 0
      ? 0 : this.leftListLength + TILE_SEP * (this.handScale * 5 - 4)
    const rightPart = TILE_WIDTH * (this.rightList.length - 1) * this.handScale
    return leftPart + rightPart
  }

  private get bias(): number {
    return this.direction === 0 && this.rightList.length % 3 === 1
      ? (TILE_WIDTH + TILE_SEP) * this.handScale * 0.5 : 0
  }

  getXLeft(pos: number): number {
    return pos - this.getDisplayLength() / 2 - TILE_WIDTH / 2 - this.bias
  }

  getXRight(idx: number): number {
    return this.getDisplayLength() / 2 - TILE_WIDTH * idx * this.handScale - this.bias
  }

  sortRightList(): void {
    this.rightList.sort((a, b) => this.sortWeight(b.tid) - this.sortWeight(a.tid))
  }

  revealHand(tiles: number[], drawnTile: number | null = null): void {
    this.discardIndex = -1
    const sorted = [...tiles].sort((left, right) => this.sortWeight(right) - this.sortWeight(left))

    while (this.rightList.length > sorted.length) {
      const extra = this.rightList.pop()
      if (!extra) break
      extra.removeFromParent()
      extra.destroy({ children: true })
    }
    while (this.rightList.length < sorted.length) {
      this.addRightList(Tile.newInvisible(0))
    }

    for (let i = 0; i < sorted.length; i += 1) {
      const tile = this.rightList[i]
      tile.updateTid(sorted[i])
      tile.show()
    }

    if (drawnTile != null) {
      if (!this.drawnTile) {
        const tile = Tile.newInvisible(drawnTile)
        tile.updateTid(drawnTile)
        tile.show()
        this.applyTileStyle(tile)
        this.bindWaitHover(tile)
        this.drawnTile = tile
      } else {
        this.drawnTile.updateTid(drawnTile)
        this.drawnTile.show()
      }
    } else if (this.drawnTile) {
      this.drawnTile.removeFromParent()
      this.drawnTile.destroy({ children: true })
      this.drawnTile = null
    }

    this.updateDisplay(false, false, false, false, false)
  }

  revealWinningHand(tiles: number[], winningTile: number | null): void {
    const concealedTiles = splitWinningTileFromRevealedHand(
      tiles,
      winningTile,
      this.rightList.length,
    )
    this.revealHand(concealedTiles, winningTile)
  }

  private clearPendingLayoutTimers(): void {
    for (const timer of this.pendingLayoutTimers) clearTimeout(timer)
    this.pendingLayoutTimers.clear()
  }

  private clearPendingDrawSettle(): void {
    if (!this.pendingDrawSettle) return
    clearTimeout(this.pendingDrawSettle.timer)
    this.pendingDrawSettle = null
  }

  private scheduleLayoutUpdate(delay: number, run: () => void): void {
    const timer = setTimeout(() => {
      this.pendingLayoutTimers.delete(timer)
      if (!this.destroyed) run()
    }, delay)
    this.pendingLayoutTimers.add(timer)
  }

  private snapLayoutTargets(): void {
    const yRight = -TILE_HEIGHT * 0.5 * (this.handScale - 1.0)
    for (const tile of this.leftList) {
      tile.finishActiveAnimation()
      tile.scale.set(1.0)
      tile.x = this.getXLeft(tile.pos)
      tile.y = tile.posy
      tile.rotation = tile.meldStackRotation ?? (tile.posy === 0 ? 0 : -Math.PI / 2)
    }
    for (let i = 0; i < this.rightList.length; i += 1) {
      const tile = this.rightList[i]
      tile.finishActiveAnimation()
      tile.scale.set(this.handScale)
      tile.x = this.getXRight(i)
      tile.y = yRight
      tile.rotation = 0
      tile.pos = -i
    }
    if (this.drawnTile) {
      const tile = this.drawnTile
      tile.finishActiveAnimation()
      tile.scale.set(this.handScale)
      tile.x = this.getXRight(0) + (TILE_WIDTH + TILE_SEP) * this.handScale
      tile.y = yRight
      tile.rotation = 0
      tile.pos = -1000
    }
  }

  /**
   * Replay fast-step: finish delayed gap-closing and draw-settle updates so the
   * next step never overlaps animations scheduled by the previous one.
   */
  settlePendingUpdates(): void {
    const pendingDraw = this.pendingDrawSettle
    this.clearPendingDrawSettle()
    if (pendingDraw && this.drawnTile === pendingDraw.tile) {
      this.settleDrawnTile(true)
      return
    }
    if (this.pendingLayoutTimers.size > 0) {
      this.clearPendingLayoutTimers()
      this.snapLayoutTargets()
    }
  }

  override destroy(options?: any): void {
    this.clearPendingLayoutTimers()
    this.clearPendingDrawSettle()
    super.destroy(options)
  }

  // ── Display update ───────────────────────────────────────────────

  updateDisplay(
    mergeDraw = false, setVisible = false,
    gradualAppear = false, flush = false, sort = true, delayRight = false, delayLeft = false
  ): void {
    this.clearPendingLayoutTimers()
    this.clearPendingDrawSettle()
    const yRight = -TILE_HEIGHT * 0.5 * (this.handScale - 1.0)
    const movementTime = gradualAppear || flush ? 0 : ANIMATION_TIME
    const rightListDelay = delayRight ? movementTime * 4 : 0
    const drawnTileDelay = delayRight ? movementTime * 4 : 0
    const leftListDelay = delayLeft ? movementTime * 4 : 0

    if (mergeDraw && this.drawnTile) {
      // push drawnTile to front of the right list (container operation only)
      this.rightList.unshift(this.drawnTile)
      this.drawnTile = null
    }
    if (sort) {
      this.sortRightList()
    }
    if (leftListDelay === 0) {
      for (const t of this.leftList) {
        t.scale.set(1.0)
        t.generalMove(this, this.getXLeft(t.pos), t.posy,
          t.meldStackRotation ?? (t.posy === 0 ? 0 : -Math.PI / 2),
          movementTime, setVisible)
          .then(() => { if (gradualAppear) t.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
      }
    } else this.scheduleLayoutUpdate(leftListDelay, () => {
      for (const t of this.leftList) {
        t.scale.set(1.0)
        t.generalMove(this, this.getXLeft(t.pos), t.posy,
          t.meldStackRotation ?? (t.posy === 0 ? 0 : -Math.PI / 2),
          movementTime, setVisible)
          .then(() => { if (gradualAppear) t.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
      }
    })

    if (rightListDelay === 0) {
      for (let i = 0; i < this.rightList.length; i += 1) {
        const t = this.rightList[i]; t.scale.set(this.handScale)
        t.generalMove(this, this.getXRight(i), yRight, 0,
          movementTime, setVisible)
          .then(() => { if (gradualAppear) t.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
        t.pos = -i
      }
    } else this.scheduleLayoutUpdate(rightListDelay, () => {
      for (let i = 0; i < this.rightList.length; i += 1) {
        const t = this.rightList[i]; t.scale.set(this.handScale)
        t.generalMove(this, this.getXRight(i), yRight, 0,
          movementTime, setVisible)
          .then(() => { if (gradualAppear) t.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
        t.pos = -i
      }
    })

    if (drawnTileDelay === 0) {
      if (this.drawnTile) {
        this.drawnTile.scale.set(this.handScale)
        this.drawnTile.generalMove(this,
          this.getXRight(0) + (TILE_WIDTH + TILE_SEP) * this.handScale,
          yRight, 0, movementTime, setVisible)
          .then(() => { if (gradualAppear) this.drawnTile!.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
        this.drawnTile.pos = -1000
      }
    } else this.scheduleLayoutUpdate(drawnTileDelay, () => {
      if (this.drawnTile) {
        this.drawnTile.scale.set(this.handScale)
        this.drawnTile.generalMove(this,
          this.getXRight(0) + (TILE_WIDTH + TILE_SEP) * this.handScale,
          yRight, 0, movementTime, setVisible)
          .then(() => { if (gradualAppear) this.drawnTile!.gradualAppear(ANIMATION_TIME, flush) })
          .catch(() => {})
        this.drawnTile.pos = -1000
      }
    })
  }

  // ── Discard interaction ──────────────────────────────────────────

  forbiddenDiscards = new Set<number>()
  drawnTileOnly = false

  waitDiscard(
    onDiscard: (tid: number, useDrawnTile: boolean) => void,
    requireConfirmation = false,
  ): void {
    this.unwaitDiscard()
    this.requireDiscardConfirmation = requireConfirmation

    if (this.drawnTile && !this.forbiddenDiscards.has(this.drawnTile.tid)) {
      const dt = this.drawnTile
      this.bindClick(dt, () => {
        this.discardIndex = -1
        onDiscard(dt.tid, true)
      },
        this.getXRight(0) + TILE_WIDTH + TILE_SEP, TILE_HEIGHT / 2 + TILE_WIDTH * 4)
    }

    if (this.drawnTileOnly) return
    for (let i = 0; i < this.rightList.length; i += 1) {
      const t = this.rightList[i]
      if (this.forbiddenDiscards.has(t.tid)) continue
      let hy = TILE_HEIGHT / 2 + TILE_WIDTH * 1.5
      if (i % 2 === 1) hy += 2.5 * TILE_WIDTH
      this.bindClick(t, () => {
        this.discardIndex = i
        onDiscard(t.tid, false)
      }, this.getXRight(i), hy)
    }
  }

  beginTileSelection(count: number, sameSuit: boolean, onChange: (tiles: number[]) => void): void {
    this.unwaitDiscard()
    this.tileSelectionCount = Math.max(1, Math.trunc(count))
    this.tileSelectionSameSuit = sameSuit
    this.tileSelectionListener = onChange
    for (const tile of [...this.rightList, ...(this.drawnTile ? [this.drawnTile] : [])]) {
      const handler = (event: FederatedPointerEvent): void => {
        if (event.button !== 0) return
        this.toggleSelectedTile(tile)
      }
      this.tileSelectionHandlers.set(tile, handler)
      tile.eventMode = 'static'
      tile.cursor = 'pointer'
      tile.on(IS_MOBILE_PHONE ? 'pointertap' : 'pointerdown', handler)
    }
    this.notifyTileSelection()
  }

  getSelectedTileIds(): number[] {
    return [...this.selectedTiles].map(tile => tile.tid)
  }

  clearTileSelection(): void {
    for (const [tile, handler] of this.tileSelectionHandlers) {
      tile.off(IS_MOBILE_PHONE ? 'pointertap' : 'pointerdown', handler)
      tile.setSelectionTint(false)
      tile.setHoverEnabled(tile.shown)
    }
    this.tileSelectionHandlers.clear()
    this.selectedTiles.clear()
    this.tileSelectionCount = 0
    this.tileSelectionListener = null
  }

  private toggleSelectedTile(tile: Tile): void {
    if (!this.tileSelectionHandlers.has(tile)) return
    if (this.selectedTiles.has(tile)) {
      this.selectedTiles.delete(tile)
      tile.setSelectionTint(false)
      this.notifyTileSelection()
      return
    }
    if (this.selectedTiles.size >= this.tileSelectionCount) return
    if (this.tileSelectionSameSuit && this.selectedTiles.size > 0) {
      const suit = Hand.selectionSuit(this.selectedTiles.values().next().value?.tid ?? 0)
      if (Hand.selectionSuit(tile.tid) !== suit) return
    }
    this.selectedTiles.add(tile)
    tile.setSelectionTint(true)
    this.notifyTileSelection()
  }

  private notifyTileSelection(): void {
    this.tileSelectionListener?.(this.getSelectedTileIds())
  }

  private static selectionSuit(tile: number): number {
    const face = matchFace(tile)
    const normalized = face >= 0x10000 ? face - 0x10000 : face
    const suitCode = normalized & 0xe0
    const suit = ({ 0x40: 1, 0x60: 2, 0xc0: 3, 0xa0: 4, 0xe0: 5 } as Record<number, number>)[suitCode]
    return suit ?? Math.floor(normalized / 10)
  }

  private bindClick(
    tile: Tile,
    fire: () => void,
    hx: number,
    hy: number,
  ): void {
    let helper: DiscardHelper | null = null
    const activate = (): void => {
      if (!this.requireDiscardConfirmation || this.pendingDiscardTile === tile) {
        this.unwaitDiscard()
        fire()
        return
      }
      this.clearPendingDiscardSelection()
      this.pendingDiscardTile = tile
      this.pendingDiscardHelper = helper
      tile.setSelectionTint(true)
      helper?.setSelected(true)
      this.waitDisplay?.loadData(tile.tid)
      this.restoreMatchHighlight()
    }

    if (IS_MOBILE_PHONE) {
      const h = new DiscardHelper(this, hx, hy)
      helper = h
      this.discardHelperList.push(h)
      h.eventMode = 'static'; h.cursor = 'pointer'
      tile.eventMode = 'static'; tile.cursor = 'pointer'
      const onTap = (e: FederatedPointerEvent): void => {
        if (e.button !== 0) return
        activate()
      }
      h.on('pointertap', onTap)
      tile.on('pointertap', onTap)
    } else {
      tile.eventMode = 'static'; tile.cursor = 'pointer'
      tile.on('pointerdown', (e: FederatedPointerEvent) => {
        if (e.button !== 0) return
        activate()
      })
    }
  }

  private clearPendingDiscardSelection(): void {
    const wasSelected = this.pendingDiscardTile != null
    this.pendingDiscardTile?.setSelectionTint(false)
    this.pendingDiscardHelper?.setSelected(false)
    this.pendingDiscardTile = null
    this.pendingDiscardHelper = null
    if (wasSelected) this.restoreMatchHighlight()
  }

  setDiscardConfirmationRequired(required: boolean): void {
    this.requireDiscardConfirmation = required
    if (!required) this.clearPendingDiscardSelection()
  }

  unwaitDiscard(): void {
    this.clearTileSelection()
    if (this.hoveredHandTile && !this.rightList.includes(this.hoveredHandTile)
      && this.hoveredHandTile !== this.drawnTile) {
      this.hoveredHandTile = null
    }
    this.clearPendingDiscardSelection()
    this.restoreMatchHighlight()
    for (const t of this.rightList) { t.off('pointerdown'); t.off('pointertap'); t.setHoverEnabled(t.shown) }
    if (this.drawnTile) {
      this.drawnTile.off('pointerdown'); this.drawnTile.off('pointertap')
      this.drawnTile.setHoverEnabled(this.drawnTile.shown)
    }
    for (const h of this.discardHelperList) { h.visible = false; this.removeChild(h); h.destroy() }
    this.discardHelperList.length = 0
  }

  // ── Meld from snapshot ───────────────────────────────────────────

  addMeld(type: MeldType, middleTid: number, spec: SnapshotMeldSpec = {}): void {
    if (hasMeldStacks(spec.physicalMask)) {
      this.appendStackedPhysicalMeld(spec.physicalMask!)
      return
    }
    if (spec.physicalMask && [6, 8].includes(spec.physicalMask.length)) {
      const mask = spec.physicalMask
      let claimedIndex = this.leftList.length
      for (let i = 0; i < mask.length; i += 2) {
        const flag = mask[i]!, face = mask[i + 1]!
        if (flag === 3) continue
        const tile = this.createVisibleTile(face)
        if (flag === 1) claimedIndex = this.leftList.length
        if (flag === 2) tile.setConcealedFaceDown(true, this.direction === 0 && !this.replayStyle)
        this.appendLeftList(tile, flag === 1)
      }
      for (let i = 0; i < mask.length; i += 2)
        if (mask[i] === 3) this.addKongOn(this.createVisibleTile(mask[i + 1]!), claimedIndex)
      return
    }
    if (spec.physicalTiles?.length) {
      for (const tile of spec.physicalTiles) this.appendLeftList(this.createVisibleTile(tile), false)
      return
    }
    const chowMode = spec.chowMode ?? 0
    const meldFromRel = spec.meldFromRel ?? 0
    const concealed = spec.concealed ?? false
    const claimedFromDrawnDiscard = spec.claimedFromDrawnDiscard ?? false
    const addedFromDrawnTile = spec.addedFromDrawnTile ?? false
    const concealedFromDrawnTile = spec.concealedFromDrawnTile ?? false

    // added_kong: backend sets meldFromRel >= 4 to indicate this was a pung
    // that was later upgraded to a kong. Render as pung + stacked tile.
    const isAddedKong = type === 'kong' && meldFromRel >= 4 && meldFromRel <= 7

    if (type === 'chow') {
      const chowTiles = Hand.getChowTilesFromCentral(middleTid, chowMode)
      if (!chowTiles) return
      const [claimedTid, handTidA, handTidB] = chowTiles
      const claimed = this.createVisibleTile(claimedTid)
      this.appendLeftList(claimed, true)
      this.appendLeftList(this.createVisibleTile(handTidA), false)
      this.appendLeftList(this.createVisibleTile(handTidB), false)
      return
    }
    if (type === 'pung') {
      if (!Hand.normalizeOpenMeldFromRel(meldFromRel)) return
      const claimed = this.createVisibleTile(middleTid)
      this.appendOpenTriplet(
        claimed,
        this.createVisibleTile(middleTid),
        this.createVisibleTile(middleTid),
        meldFromRel,
      )
      return
    }
    if (isAddedKong) {
      this.appendAddedKong(middleTid, meldFromRel, claimedFromDrawnDiscard, addedFromDrawnTile)
      return
    }
    if (concealed) {
      const concealedTiles = [
        this.createVisibleTile(middleTid),
        this.createVisibleTile(middleTid),
        this.createVisibleTile(middleTid),
        this.createVisibleTile(middleTid),
      ]
      if (concealedFromDrawnTile) {
        concealedTiles[3].setPersistentTint(TILE_HOVER_TINT)
      }
      for (const [index, tile] of concealedTiles.entries()) {
        tile.setConcealedFaceDown(spec.concealedFaceDown?.[index] ?? true, this.direction === 0 && !this.replayStyle)
        this.appendLeftList(tile, false)
      }
      return
    }
    this.appendMeldedKong(middleTid, meldFromRel, claimedFromDrawnDiscard)
  }

  /** 备用 101/102 的显示路径，基础牌仍复用原有横向槽位和加杠布局。 */
  private appendStackedPhysicalMeld(mask: number[]): void {
    const anchors = new Map<number, Tile>()
    let claimedIndex = this.leftList.length
    for (let index = 0; index + 1 < mask.length; index += 2) {
      const sign = mask[index]!, face = mask[index + 1]!
      if (isMeldStack(sign) || sign < 0 || sign > 2 || (face !== 0 && face <= 10)) continue
      const tile = this.createVisibleTile(face)
      if (sign === 1) claimedIndex = this.leftList.length
      if (sign === 2) tile.setConcealedFaceDown(true, this.direction === 0 && !this.replayStyle)
      this.appendLeftList(tile, sign === 1)
      anchors.set(index / 2, tile)
    }
    for (let index = 0; index + 1 < mask.length; index += 2) {
      if (mask[index] !== 3) continue
      const tile = this.createVisibleTile(mask[index + 1]!)
      if (!this.leftList[claimedIndex]) { tile.destroy(); continue }
      this.addKongOn(tile, claimedIndex)
      anchors.set(index / 2, tile)
    }
    for (const stack of buildMeldStacks(mask)) {
      const anchor = anchors.get(stack.anchorIndex)
      if (!anchor) continue
      const tile = this.createVisibleTile(stack.tile)
      this.applyTileStyle(tile)
      if (stack.faceDown) tile.setConcealedFaceDown(true, this.direction === 0 && !this.replayStyle)
      tile.pos = anchor.pos
      tile.posy = anchor.posy - stack.layer * (anchor.rotation === 0 ? TILE_HEIGHT : TILE_WIDTH)
      tile.rotation = anchor.rotation
      tile.meldStackRotation = anchor.rotation
      this.leftList.push(tile)
      this.matchHighlight?.syncTile(tile)
    }
  }

  /** 国标花牌：放入牌河右下侧的独立补花区。 */
  addFlower(tid: number): void {
    const tile = Tile.newInvisible(tid)
    tile.updateTid(tid)
    tile.show()
    if (this.river) this.river.addFlower(tile)
    else this.appendLeftList(tile, false)
  }

  /** 从手牌/摸牌区移出花牌，并立即加入公开花牌区。 */
  flowerFromHand(tid: number, useDrawnTile: boolean): void {
    let tile: Tile | null = null
    const drawnTileMatches = this.drawnTile
      && (this.direction !== 0 || this.drawnTile.tid === tid)
    if (useDrawnTile && drawnTileMatches) {
      tile = this.drawnTile
      this.drawnTile = null
    } else {
      tile = this.popFromHand(tid)
      // 服务器的摸补标记与画面刚好错开一帧时，仍按实际牌 ID 从摸牌区兜底。
      // 这与 Unity RemoveBuhuaCard 的“先检查摸牌区同 ID”行为一致。
      if (!tile && this.drawnTile?.tid === tid) {
        tile = this.drawnTile
        this.drawnTile = null
      }
    }
    if (!tile) return
    this.unwaitDiscard()
    tile.updateTid(tid)
    tile.show()
    tile.scale.set(1.0)
    if (this.river) this.river.addFlower(tile, true)
    else this.appendLeftList(tile, false)
    this.updateDisplay(true)
  }

  // ── Runtime melds (tid-based) ────────────────────────────────────

  chowFromRiver(river: River, centralTid: number, chowMode: number): void {
    const chowTiles = Hand.getChowTilesFromCentral(centralTid, chowMode)
    if (!chowTiles) return

    const [claimedTid, handTidA, handTidB] = chowTiles
    const claimed = river.tileList[river.num - 1] ?? null
    const handA = this.popFromHand(handTidA)
    const handB = this.popFromHand(handTidB)

    if (!claimed || !handA || !handB) {
      if (handA) this.restoreHand([handA])
      if (handB) this.restoreHand([handB])
      return
    }

    claimed.updateTid(claimedTid)
    claimed.setPersistentTint(null)
    claimed.setRecordDangerHighlighted(false)
    handA.setRecordDangerHighlighted(false)
    handB.setRecordDangerHighlighted(false)
    claimed.show()
    handA.updateTid(handTidA)
    handA.show()
    handB.updateTid(handTidB)
    handB.show()

    this.appendLeftList(claimed, true)
    this.appendLeftList(handA, false)
    this.appendLeftList(handB, false)
    this.updateDisplay(true)
  }

  pungFromRiver(river: River, meldFromRel: number, tid: number): void {
    if (!Hand.normalizeOpenMeldFromRel(meldFromRel)) return

    const claimed = river.tileList[river.num - 1] ?? null
    const tiles = this.popMultiple(tid, 2)
    if (!claimed || tiles.length < 2) {
      this.restoreHand(tiles)
      return
    }
    const [handA, handB] = tiles
    claimed.setPersistentTint(null)
    claimed.setRecordDangerHighlighted(false)
    handA.setRecordDangerHighlighted(false)
    handB.setRecordDangerHighlighted(false)
    for (const current of [claimed, handA, handB]) {
      current.updateTid(tid)
      current.show()
    }

    this.appendOpenTriplet(claimed, handA, handB, meldFromRel)
    this.updateDisplay(true)
  }

  /** Render a rule-specific open meld using its exact physical tile order. */
  physicalMeldFromRiver(river: River, physicalMask: number[]): void {
    const entries: Array<{ mode: number; tile: number }> = []
    for (let index = 0; index + 1 < physicalMask.length; index += 2) {
      entries.push({ mode: physicalMask[index], tile: physicalMask[index + 1] })
    }
    if (!entries.length) return

    this.unwaitDiscard()
    for (const entry of entries) {
      const tile = entry.mode === 1
        ? river.popTile() ?? this.createVisibleTile(entry.tile)
        : this.popFromHand(entry.tile) ?? this.createVisibleTile(entry.tile)
      tile.setRecordDangerHighlighted(false)
      tile.updateTid(entry.tile)
      tile.show()
      this.appendLeftList(tile, entry.mode === 1)
    }
    this.updateDisplay(true)
  }

  meldedKongFromRiver(river: River, meldFromRel: number, tid: number): void {
    const normalized = Hand.normalizeOpenMeldFromRel(meldFromRel)
    if (!normalized) return

    const hts = this.popMultiple(tid, 3)
    if (hts.length < 3) { this.restoreHand(hts); return }
    const [handA, handB, handC] = hts
    const claimed = river.tileList[river.num - 1] ?? null
    if (!claimed) { this.restoreHand(hts); return }
    claimed.setPersistentTint(null)
    claimed.setRecordDangerHighlighted(false)
    for (const current of [handA, handB, handC, claimed]) {
      current.setRecordDangerHighlighted(false)
      current.updateTid(tid)
      current.show()
    }

    if (normalized === 1) {
      this.appendLeftList(claimed, true)
      this.appendLeftList(handA, false)
      this.appendLeftList(handB, false)
      this.appendLeftList(handC, false)
    } else if (normalized === 2) {
      this.appendLeftList(handA, false)
      this.appendLeftList(claimed, true)
      this.appendLeftList(handB, false)
      this.appendLeftList(handC, false)
    } else if (normalized === 3) {
      this.appendLeftList(handA, false)
      this.appendLeftList(handB, false)
      this.appendLeftList(handC, false)
      this.appendLeftList(claimed, true)
    } else {
      this.restoreHand(hts)
      return
    }

    this.updateDisplay(true)
  }

  cKongFromHand(tid: number, useDrawnTile: boolean, faceDown?: boolean[], physicalTiles?: number[]): void {
    if (physicalTiles?.length === 4) {
      const removed: Tile[] = []
      const drawn = this.drawnTile
      const usesDrawn = useDrawnTile && drawn != null
      let usedDrawn = false
      for (const face of physicalTiles) {
        if (usesDrawn && !usedDrawn && (drawn!.tid === face || !drawn!.shown)) {
          removed.push(drawn!); this.drawnTile = null; usedDrawn = true
        } else {
          const found = this.popMultiple(face, 1)
          if (!found.length) {
            this.restoreHand(removed.filter(t => t !== drawn)); this.drawnTile = drawn; return
          }
          removed.push(found[0]!)
        }
      }
      this.unwaitDiscard()
      removed.forEach((tile,index)=>{
        tile.setRecordDangerHighlighted(false); tile.updateTid(physicalTiles[index]!)
        tile.setConcealedFaceDown(faceDown?.[index] ?? false, this.direction === 0 && !this.replayStyle)
        this.appendLeftList(tile, false)
      })
      this.settleDrawnTile(); this.updateDisplay(true); return
    }
    const need = useDrawnTile ? 3 : 4
    let fd: Tile | null = null
    if (useDrawnTile && this.drawnTile) {
      fd = this.drawnTile
      this.drawnTile = null
    }
    const fh = this.popMultiple(tid, need)
    if (fh.length < need || (useDrawnTile && !fd)) { this.restoreHand(fh); if (fd) this.drawnTile = fd; return }
    this.unwaitDiscard()
    const all = fd ? [fd, ...fh] : [...fh]
    for (const t of all) {
      t.setRecordDangerHighlighted(false)
      t.updateTid(tid)
    }
    if (this.replayStyle && useDrawnTile && fd) {
      fd.setPersistentTint(TILE_HOVER_TINT)
    }
    for (const [index, tile] of all.entries()) {
      tile.setConcealedFaceDown(faceDown?.[index] ?? true, this.direction === 0 && !this.replayStyle)
    }
    this.appendLeftList(all[3], false); this.appendLeftList(all[2], false)
    this.appendLeftList(all[1], false); this.appendLeftList(all[0], false)
    this.updateDisplay(true)
  }

  mKongFromHand(tid: number, useDrawnTile: boolean): void {
    let tile: Tile | null = null
    if (useDrawnTile && this.drawnTile) { tile = this.drawnTile; this.drawnTile = null }
    else tile = this.popFromHand(tid)
    if (!tile) return
    this.unwaitDiscard(); tile.setRecordDangerHighlighted(false); tile.updateTid(tid); tile.show()
    if (this.replayStyle && useDrawnTile) {
      tile.setPersistentTint(TILE_HOVER_TINT)
    }
    let ti = -1
    for (let i = 0; i < this.leftList.length; i += 1) {
      if (matchFace(this.leftList[i].tid) === matchFace(tid) && this.leftList[i].posy !== 0) { ti = i; break }
    }
    if (ti >= 0) this.addKongOn(tile, ti)
    this.updateDisplay(true)
  }

  // ── Draw / Discard ───────────────────────────────────────────────

  drawTile(tile: Tile, settleAfterDraw = false): void {
    this.discardIndex = -1
    // A replacement/next draw can arrive while the previous replacement tile is
    // still rendered in the draw slot (most notably during the opening flower
    // round).  Never overwrite the reference: doing so leaves an orphaned,
    // unclickable tile on the table.
    this.settleDrawnTile()
    this.applyTileStyle(tile)
    this.bindWaitHover(tile)
    this.drawnTile = tile
    this.updateDisplay(false, false, true)
    if (settleAfterDraw) {
      // Let the draw-slot movement finish first. Starting both movements in the
      // same frame lets the earlier animation win and leaves a permanent gap.
      const timer = setTimeout(() => {
        if (this.pendingDrawSettle?.timer === timer) this.pendingDrawSettle = null
        if (this.drawnTile === tile) this.settleDrawnTile()
      }, ANIMATION_TIME)
      this.pendingDrawSettle = { timer, tile }
    }
  }

  /** Merge the current draw-slot tile into the concealed hand. */
  settleDrawnTile(flush = false): void {
    if (!this.drawnTile) return
    this.clearPendingDrawSettle()
    this.updateDisplay(true, false, false, flush, true)
  }

  discardTile(tid: number, useDrawnTile: boolean): void {
    const river = this.river; if (!river) return
    const inHand = this.rightList.some((item) => item.tid === tid)
    const drawnMatches = this.drawnTile != null && this.drawnTile.tid === tid
    // 开局庄家第 14 张在摸牌区，但牌谱记手切。与 flowerFromHand / Unity 跨切兜底一致。
    const fromDrawn = (useDrawnTile && this.drawnTile != null) || (!inHand && drawnMatches)
    let tile: Tile | null = null
    if (fromDrawn && this.drawnTile) {
      this.discardIndex = -1
      tile = this.drawnTile
      this.drawnTile = null
    } else {
      tile = this.popFromHand(tid)
      if (!tile && this.drawnTile?.tid === tid) {
        tile = this.drawnTile
        this.drawnTile = null
      }
    }
    if (!tile) return
    this.releaseHoveredTile(tile)
    tile.setRecordDangerHighlighted(false)
    tile.updateTid(tid); tile.show(); tile.scale.set(1.0)
    river.waiting = true
    const [rx, ry] = [river.getX(river.num), river.getY(river.num)]
    tile.generalMove(river as Container, rx, ry, 0).catch(() => {})
    this.updateDisplay(true, false, false, false, true, true, true)
  }
}
