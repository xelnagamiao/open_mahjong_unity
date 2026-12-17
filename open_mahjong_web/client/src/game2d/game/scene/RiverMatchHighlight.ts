import type { River } from './River'
import type { Hand } from './Hand'
import type { Tile } from './Tile'

// Keep physical tile IDs for play, but compare red fives by face on hover.
export function matchFace(tid: number): number {
  switch (tid) {
    case 0x10000 + 105: return 0x45
    case 0x10000 + 205: return 0x65
    case 0x10000 + 305: return 0xc5
    default: return tid
  }
}

/**
 * Unity Card3DHoverManager 的 2D 对应：悬停手牌时，高亮四家牌河和副露中的同类牌。
 */
export class RiverMatchHighlight {
  private rivers: readonly River[] = []
  private hands: readonly Hand[] = []
  private currentTid = 0

  bind(rivers: readonly River[], hands: readonly Hand[] = []): void {
    this.clear()
    this.rivers = rivers
    this.hands = hands
    for (const river of rivers) {
      river.onTileRegistered = (tile) => this.syncTile(tile)
    }
    this.apply()
  }

  highlight(tid: number): void {
    const key = tid > 0 ? matchFace(tid) : 0
    if (this.currentTid === key) {
      this.apply()
      return
    }
    this.currentTid = key
    this.apply()
  }

  clear(): void {
    if (this.currentTid === 0) {
      this.apply()
      return
    }
    this.currentTid = 0
    this.apply()
  }

  syncTile(tile: Tile): void {
    if (tile.destroyed) return
    tile.setMatchHighlight(this.currentTid > 0 && matchFace(tile.tid) === this.currentTid)
  }

  private apply(): void {
    for (const river of this.rivers) {
      for (const tile of river.tileList) {
        this.syncTile(tile)
      }
    }
    for (const hand of this.hands) {
      for (const tile of [...hand.leftList, ...hand.publicKongTiles]) {
        this.syncTile(tile)
      }
    }
  }
}
