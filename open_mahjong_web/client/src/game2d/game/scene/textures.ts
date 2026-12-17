import { Assets, Texture } from 'pixi.js'
import { isFlowerFaceId, tileIdToAlias, TILE_TEXTURE_PATHS } from './constants'
import { HONGQUE_ART_TILE_CODES, hongqueSceneIdToTile } from '../../lib/hongqueTiles'
import type { FlowerFaceTheme, TileFaceTheme } from '../../lib/sceneAppearance'
import { tileFaceAssetVariant } from '../../lib/tileFaceAsset'
import { shouldShowTileLabels, tileFaceLabel, tileFaceLabelColor, type TileLabelMode } from '../../lib/tileLabels'
import { locale } from '../../../i18n'

let loaded = false
let loadPromise: Promise<void> | null = null
let tileFaceTheme: TileFaceTheme = 'regular'
let flowerFaceTheme: FlowerFaceTheme = 'unity'
let tileLabelMode: TileLabelMode = 'auto'
let hongqueLoadPromise: Promise<void> | null = null

export function setTileThemes(tileTheme: TileFaceTheme, flowerTheme: FlowerFaceTheme, labelMode: TileLabelMode): void {
  tileFaceTheme = tileTheme
  flowerFaceTheme = flowerTheme
  tileLabelMode = labelMode
}

export function getTileFaceLabel(tid: number): string {
  const hongqueTile = hongqueSceneIdToTile(tid)
  if (hongqueTile) return ''
  return shouldShowTileLabels(tileLabelMode, locale.value)
    ? tileFaceLabel(Number(tileIdToAlias(tid)))
    : ''
}

export function getTileFaceLabelColor(tid: number): string {
  return tileFaceLabelColor(Number(tileIdToAlias(tid)))
}

export function isBlackTileFaceTheme(): boolean {
  return tileFaceTheme === 'black'
}

export function isUnityFlowerFace(tid: number): boolean {
  return flowerFaceTheme === 'unity' && isFlowerFaceId(Number(tileIdToAlias(tid)))
}

function faceVariant(faceId: number) {
  return tileFaceAssetVariant(faceId, {
    black: tileFaceTheme === 'black', guobiao: tileFaceTheme === 'guobiao', unityFlower: flowerFaceTheme === 'unity',
  })
}

export function isGuobiaoTileFace(tid: number): boolean {
  return faceVariant(Number(tileIdToAlias(tid))) === 'guobiao'
}

/** Ensure all tile textures are loaded. Safe to call multiple times. */
export function ensureTexturesLoaded(): Promise<void> {
  if (loaded) return Promise.resolve()
  if (loadPromise) return loadPromise
  loadPromise = Assets.load(TILE_TEXTURE_PATHS).then(() => { loaded = true })
  return loadPromise
}

export function ensureHongqueTexturesLoaded(): Promise<void> {
  if (hongqueLoadPromise) return hongqueLoadPromise
  const baseUrl = import.meta.env.BASE_URL
  hongqueLoadPromise = Promise.all(HONGQUE_ART_TILE_CODES.map(tile => Assets.load({
    alias: `hongque-${tile}`,
    src: `${baseUrl}game2d-assets/hongque-hand/${tile}.png`,
  }))).then(() => undefined)
  return hongqueLoadPromise
}

/** Get a cached tile texture by numeric tile id. */
export function getTexture(tid: number): Texture {
  const hongqueTile = hongqueSceneIdToTile(tid)
  if (hongqueTile) {
    return (Assets.get(`hongque-${hongqueTile}`) as Texture | undefined) ?? Texture.WHITE
  }
  const faceId = tid > 0 ? Number(tileIdToAlias(tid)) : 0
  const alias = faceId || 'Back'
  const texture = Assets.get(`${faceVariant(faceId)}-${alias}`) as Texture | undefined
  if (texture) return texture
  const fallback = Assets.get(`regular-${alias}`) as Texture | undefined
  return fallback ?? Texture.WHITE
}
