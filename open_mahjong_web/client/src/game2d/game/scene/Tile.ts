import { Container, Graphics, Sprite, Text } from 'pixi.js'
import {
  TILE_WIDTH, TILE_HEIGHT, TILE_RADIUS, LINE_WIDTH,
  FRONT_COLOR, BACK_COLOR, BORDER_COLOR, ANIMATION_TIME,
} from './constants'
import { getTexture, getTileFaceLabel, getTileFaceLabelColor, isBlackTileFaceTheme, isUnityFlowerFace, isGuobiaoTileFace } from './textures'
import { GUOBIAO_FACE_SCALE } from '../../lib/tileFaceAsset'

export const TILE_HOVER_TINT = 0xe0e0e0
export const TILE_SELECTED_TINT = 0xb8d9ff
/** 牌河同类牌高亮，对齐 3D Card3DHoverManager 的偏蓝叠加。 */
export const TILE_MATCH_TINT = 0xb8d9ff
export const FROM_DRAWN_TINT = 0xcccccc
export const RECORD_DANGER_TINT = 0xff9b9b
const BLACK_FRONT_COLOR = 0x1e1e1e

function shouldUseTimerFallback(): boolean {
  return typeof document !== 'undefined'
    && (document.visibilityState === 'hidden' || !document.hasFocus())
}

/** A single mahjong tile — can be face-up or face-down. */
export class Tile extends Container {
  tid: number
  shown: boolean

  /** Cumulative position in the left list (for meld layout). */
  pos = 0
  /** Stack offset for added-kong tiles. */
  posy = 0
  /** 备用 101/102 叠牌显式继承基础牌朝向，不能从叠牌偏移推断为横牌。 */
  meldStackRotation: number | null = null

  private readonly bg: Graphics
  private readonly cover: Graphics
  private readonly sprite: Sprite | null
  private readonly faceLabel: Text
  private coverColor = BACK_COLOR
  private onHoverIn: (() => void) | null = null
  private onHoverOut: (() => void) | null = null
  private persistentTint = 0xffffff
  private dangerTint: number | null = null
  private matchTint: number | null = null
  private selectionTint: number | null = null
  private hoverTint: number | null = null
  private hoverTintColor: number | null = TILE_HOVER_TINT
  private hoverVisualEnabled = true
  private inputEnabled = true
  private hoverWhileDisabled = false
  private concealedFaceDown = false
  private concealedPeekEnabled = false
  private concealedPeekActive = false
  /** Settle callbacks for every move/fade currently running on this tile. */
  private readonly animationSettles = new Set<() => void>()

  constructor(tid: number, shown = true) {
    super()
    this.tid = tid
    this.shown = shown && tid > 0

    // Background
    this.bg = new Graphics()
    this.redrawBackground()
    this.bg.visible = this.shown
    this.addChild(this.bg)

    // Texture
    const texture = getTexture(tid)
    if (texture) {
      this.sprite = new Sprite(texture)
      this.sprite.anchor.set(0.5)
      this.fitSpriteToTileFace()
      this.sprite.visible = this.shown
      this.addChild(this.sprite)
    } else {
      this.sprite = null
    }

    this.faceLabel = new Text({
      text: getTileFaceLabel(tid),
      style: {
        fontFamily: 'Arial, sans-serif', fontSize: 90, fontWeight: 'bold',
        fill: getTileFaceLabelColor(tid), stroke: { color: FRONT_COLOR, width: 6 },
      },
    })
    this.faceLabel.anchor.set(1, 0)
    this.faceLabel.position.set(TILE_WIDTH / 2 - 10, -TILE_HEIGHT / 2 + 8)
    this.refreshFaceLabel()
    this.addChild(this.faceLabel)

    // Cover (face-down)
    this.cover = new Graphics()
    this.redrawCover()
    this.cover.visible = !this.shown
    this.addChild(this.cover)

    // Interactive (hover + click)
    this.on('pointerover', () => {
      if (this.concealedPeekEnabled) {
        this.setConcealedPeekActive(true)
      }
      this.hoverTint = this.hoverVisualEnabled ? this.hoverTintColor : null
      this.applyTint()
      this.onHoverIn?.()
    })
    this.on('pointerout', () => {
      if (this.concealedPeekEnabled) {
        this.setConcealedPeekActive(false)
      }
      this.hoverTint = null
      this.applyTint()
      this.onHoverOut?.()
    })
    this.setHoverEnabled(this.shown)
  }

  private setTint(tint: number): void {
    this.bg.tint = tint
    this.cover.tint = tint
    if (this.sprite) this.sprite.tint = tint
    this.faceLabel.tint = tint
  }

  private redrawCover(): void {
    this.cover.clear()
    this.cover.roundRect(-TILE_WIDTH / 2, -TILE_HEIGHT / 2, TILE_WIDTH, TILE_HEIGHT, TILE_RADIUS)
    this.cover.fill({ color: this.coverColor })
    this.cover.stroke({ color: BORDER_COLOR, width: LINE_WIDTH })
  }

  private redrawBackground(): void {
    this.bg.clear()
    this.bg.roundRect(-TILE_WIDTH / 2, -TILE_HEIGHT / 2, TILE_WIDTH, TILE_HEIGHT, TILE_RADIUS)
    this.bg.fill({ color: isBlackTileFaceTheme() && !isUnityFlowerFace(this.tid) ? BLACK_FRONT_COLOR : FRONT_COLOR })
    this.bg.stroke({ color: BORDER_COLOR, width: LINE_WIDTH })
  }

  private applyTint(): void {
    this.setTint(this.hoverTint ?? this.selectionTint ?? this.matchTint ?? this.dangerTint ?? this.persistentTint)
  }

  setCoverColor(color: number): void {
    this.coverColor = color
    this.redrawCover()
    this.applyTint()
  }

  setPersistentTint(tint: number | null): void {
    this.persistentTint = tint ?? 0xffffff
    this.applyTint()
  }

  setSelectionTint(enabled: boolean): void {
    this.selectionTint = enabled ? TILE_SELECTED_TINT : null
    this.applyTint()
  }

  setMatchHighlight(enabled: boolean): void {
    if (this.destroyed) return
    this.matchTint = enabled ? TILE_MATCH_TINT : null
    this.applyTint()
  }

  setRecordDangerHighlighted(enabled: boolean): void {
    this.dangerTint = enabled ? RECORD_DANGER_TINT : null
    this.applyTint()
  }

  setHoverTintColor(tint: number | null): void {
    this.hoverTintColor = tint
    if (tint == null) {
      this.hoverTint = null
      this.applyTint()
    }
  }

  setHoverVisualEnabled(enabled: boolean): void {
    this.hoverVisualEnabled = enabled
    if (!enabled) {
      this.hoverTint = null
      this.applyTint()
    }
  }

  setInputEnabled(enabled: boolean): void {
    this.inputEnabled = enabled
    this.setHoverEnabled(this.shown)
  }

  setHoverWhileDisabled(enabled: boolean): void {
    this.hoverWhileDisabled = enabled
    this.setHoverEnabled(this.shown)
  }

  setHoverEnabled(enabled: boolean): void {
    const hoverActive = this.concealedPeekEnabled
      || (enabled && (this.inputEnabled || this.hoverWhileDisabled))
    this.eventMode = hoverActive ? 'static' : 'passive'
    this.cursor = enabled && this.inputEnabled ? 'pointer' : 'default'
    if (!hoverActive) {
      this.hoverTint = null
      this.applyTint()
    }
  }

  setHoverCallbacks(onHoverIn: (() => void) | null, onHoverOut: (() => void) | null): void {
    this.onHoverIn = onHoverIn
    this.onHoverOut = onHoverOut
  }

  /**
   * Keep a known concealed-kong tile face-down while retaining its real tile id.
   * The local player's tile may temporarily turn face-up on pointer hover.
   */
  setConcealedFaceDown(concealed: boolean, peekOnHover = false): void {
    this.concealedFaceDown = concealed
    this.concealedPeekEnabled = concealed && peekOnHover && this.tid > 0
    this.concealedPeekActive = false
    this.shown = !concealed
    this.applyConcealedFaceVisibility()
    this.setHoverEnabled(this.shown)
  }

  private setConcealedPeekActive(active: boolean): void {
    if (!this.concealedFaceDown || !this.concealedPeekEnabled) return
    this.concealedPeekActive = active
    this.applyConcealedFaceVisibility()
  }

  private applyConcealedFaceVisibility(): void {
    if (!this.concealedFaceDown) {
      if (this.sprite) this.sprite.visible = this.shown
      this.faceLabel.visible = this.shown && !!this.faceLabel.text
      this.bg.visible = this.shown
      this.cover.visible = !this.shown
      return
    }
    const faceUp = this.concealedPeekActive
    if (this.sprite) this.sprite.visible = faceUp
    this.faceLabel.visible = faceUp && !!this.faceLabel.text
    this.bg.visible = faceUp
    this.cover.visible = !faceUp
  }

  // ── Visibility ────────────────────────────────────────────────────

  hide(): void {
    if (this.tid === 0) return
    this.concealedFaceDown = false
    this.concealedPeekEnabled = false
    this.concealedPeekActive = false
    this.shown = false
    if (this.sprite) this.sprite.visible = false
    this.faceLabel.visible = false
    this.bg.visible = false
    this.cover.visible = true
    this.setHoverEnabled(false)
  }

  show(): void {
    if (this.tid === 0) return
    this.concealedFaceDown = false
    this.concealedPeekEnabled = false
    this.concealedPeekActive = false
    this.shown = true
    if (this.sprite) this.sprite.visible = true
    this.faceLabel.visible = !!this.faceLabel.text
    this.bg.visible = true
    this.cover.visible = false
    this.setHoverEnabled(true)
  }

  // ── Texture update ────────────────────────────────────────────────

  private fitSpriteToTileFace(): void {
    if (!this.sprite) return
    // Flower vectors already contain their optical margin; don't shrink them like a full tile image.
    if (isGuobiaoTileFace(this.tid)) {
      // The 400×532 table artwork includes its margins; use its calibrated display area.
      const texture = this.sprite.texture
      this.sprite.scale.set(Math.min(TILE_WIDTH / texture.width, TILE_HEIGHT / texture.height) * GUOBIAO_FACE_SCALE)
    } else {
      const faceScale = isUnityFlowerFace(this.tid) ? 0.94 : 5 / 6
      this.sprite.width = TILE_WIDTH * faceScale
      this.sprite.height = TILE_HEIGHT * faceScale
    }
    this.sprite.y = 0
  }

  private refreshFaceLabel(): void {
    this.faceLabel.text = getTileFaceLabel(this.tid)
    this.faceLabel.style.fill = getTileFaceLabelColor(this.tid)
    this.faceLabel.visible = this.shown && !!this.faceLabel.text
  }

  refreshTexture(): void {
    this.redrawBackground()
    this.refreshFaceLabel()
    if (!this.sprite) return
    this.sprite.texture = getTexture(this.tid)
    this.fitSpriteToTileFace()
    this.applyTint()
    this.applyConcealedFaceVisibility()
  }

  updateTid(newTid: number): void {
    if (newTid === 0) { this.hide(); this.tid = 0; return }
    this.tid = newTid
    this.redrawBackground()
    this.refreshFaceLabel()
    const texture = getTexture(newTid)
    if (texture && this.sprite) {
      this.sprite.texture = texture
      this.fitSpriteToTileFace()
    }
    this.applyConcealedFaceVisibility()
    this.setHoverEnabled(this.shown)
  }

  // ── Animation ─────────────────────────────────────────────────────

  /** Immediately snap every in-flight move/fade on this tile to its end state. */
  finishActiveAnimation(): void {
    for (const settle of [...this.animationSettles]) settle()
  }

  private runTimedAnimation(durationMs: number, apply: (t: number) => void): Promise<void> {
    return new Promise(resolve => {
      let settled = false
      let queuedFrame: number | null = null
      let queuedTimer: ReturnType<typeof setTimeout> | null = null
      let elapsedMs = 0
      let lastTickMs = performance.now()

      const cancelQueued = (): void => {
        if (queuedFrame !== null) {
          if (typeof cancelAnimationFrame === 'function') cancelAnimationFrame(queuedFrame)
          queuedFrame = null
        }
        if (queuedTimer !== null) {
          clearTimeout(queuedTimer)
          queuedTimer = null
        }
      }
      const finish = (snapToEnd: boolean): void => {
        if (settled) return
        settled = true
        cancelQueued()
        this.animationSettles.delete(settle)
        if (snapToEnd && !this.destroyed) apply(1)
        resolve()
      }
      const settle = (): void => finish(true)
      const queueNext = (): void => {
        if (shouldUseTimerFallback()) {
          queuedTimer = setTimeout(tick, 16)
        } else {
          queuedFrame = requestAnimationFrame(tick)
        }
      }
      const tick = (): void => {
        if (settled) return
        // A server snapshot or the next hand may replace tiles between frames.
        if (this.destroyed) { finish(false); return }
        const nowMs = performance.now()
        elapsedMs += Math.min(Math.max(0, nowMs - lastTickMs), 34)
        lastTickMs = nowMs
        const t = durationMs <= 0 ? 1 : Math.min(elapsedMs / durationMs, 1)
        apply(t)
        if (t < 1) queueNext()
        else finish(false)
      }
      this.animationSettles.add(settle)
      if (durationMs <= 0) tick()
      else queueNext()
    })
  }

  /** Animate to (x, y, rotation) over `time` ms. Returns a promise. */
  async moveTo(x: number, y: number, rotation: number, time = ANIMATION_TIME): Promise<void> {
    if (this.destroyed) return
    const sx = this.x, sy = this.y, sr = this.rotation
    const dx = x - sx, dy = y - sy, dr = rotation - sr
    if (Math.abs(dx) < 0.5 && Math.abs(dy) < 0.5 && Math.abs(dr) < 0.01) {
      this.x = x; this.y = y; this.rotation = rotation
      return
    }
    this.setHoverEnabled(false)
    await this.runTimedAnimation(time, t => {
      this.x = sx + dx * t
      this.y = sy + dy * t
      this.rotation = sr + dr * t
    })
    if (this.destroyed) return
    this.hoverTint = null
    this.applyTint()
    this.setHoverEnabled(this.shown)
  }

  /** Move across parents with coordinate conversion, then animate. */
  generalMove(
    target: Container, tx: number, ty: number, trot: number,
    time = ANIMATION_TIME, setVisible = false,
  ): Promise<void> {
    if (this.destroyed || target.destroyed) return Promise.resolve()
    const global = this.getGlobalPosition()
    const parentRot = this.parent?.rotation ?? 0
    const globalRot = this.rotation + parentRot
    this.parent?.removeChild(this)
    target.addChild(this)
    const local = target.toLocal(global)
    this.x = local.x
    this.y = local.y
    this.rotation = globalRot - (target.rotation ?? 0)
    return this.moveTo(tx, ty, trot, time).then(() => {
      if (setVisible && !this.destroyed) this.visible = true
    })
  }

  /** Fade in alpha 0→1 over `time` ms. */
  async gradualAppear(time = ANIMATION_TIME, flush = false): Promise<void> {
    if (this.destroyed || (this.visible && this.alpha >= 0.9 && !flush)) return
    if (this.concealedFaceDown) {
      this.applyConcealedFaceVisibility()
      this.setHoverEnabled(false)
    } else {
      this.show()
    }
    this.alpha = this.alpha <= 0.1 || this.alpha >= 0.9 ? 0 : this.alpha
    this.visible = true
    await this.runTimedAnimation(time, t => { this.alpha = t })
  }

  // ── Static ────────────────────────────────────────────────────────

  static newInvisible(tid: number): Tile {
    const tile = new Tile(tid, true)
    tile.visible = false
    return tile
  }
}
