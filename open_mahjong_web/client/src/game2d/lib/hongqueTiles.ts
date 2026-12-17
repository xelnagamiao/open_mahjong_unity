const HONGQUE_SCENE_TILE_BASE = 0x20000
const HONGQUE_SCENE_TILE_COUNT = 7 * 2 * 9

export const HONGQUE_ART_TILE_CODES = Array.from({ length: 7 }, (_, letterIndex) => {
  const letter = String.fromCharCode(65 + letterIndex)
  return ['X', 'Y'].flatMap(suit => Array.from({ length: 9 }, (_, rank) => `${letter}${suit}${rank + 1}`))
}).flat()

export function hongqueTileToSceneId(tile: unknown): number {
  if (typeof tile !== 'string') return 0
  const match = /^([A-Z])([XY])([1-9])$/.exec(tile)
  if (!match) return 0
  const letterIndex = match[1].charCodeAt(0) - 65
  const suitIndex = match[2] === 'Y' ? 1 : 0
  const rankIndex = Number(match[3]) - 1
  return HONGQUE_SCENE_TILE_BASE + (letterIndex * 2 + suitIndex) * 9 + rankIndex
}

export function hongqueSceneIdToTile(tile: number): string | null {
  const offset = tile - HONGQUE_SCENE_TILE_BASE
  if (!Number.isInteger(offset) || offset < 0 || offset >= HONGQUE_SCENE_TILE_COUNT) return null
  const group = Math.floor(offset / 9)
  const rank = offset % 9 + 1
  return `${String.fromCharCode(65 + Math.floor(group / 2))}${group % 2 ? 'Y' : 'X'}${rank}`
}

export function hongqueFaceIdToTile(faceId: number): string | null {
  if (faceId >= HONGQUE_SCENE_TILE_BASE && faceId < HONGQUE_SCENE_TILE_BASE + HONGQUE_SCENE_TILE_COUNT) {
    return hongqueSceneIdToTile(faceId)
  }
  if (faceId >= 0x10000 && faceId < 0x10000 + HONGQUE_SCENE_TILE_COUNT) {
    return hongqueSceneIdToTile(HONGQUE_SCENE_TILE_BASE + faceId - 0x10000)
  }
  return null
}

export function isHongqueSceneTile(tile: number): boolean {
  return hongqueSceneIdToTile(tile) !== null
}
