import test from 'node:test'
import assert from 'node:assert/strict'
import { Assets, Container, Texture } from 'pixi.js'
import { Hand } from '../src/game2d/game/scene/Hand.ts'
import { Tile } from '../src/game2d/game/scene/Tile.ts'
import { salasasaTileToMmcr as sceneId } from '../src/game2d/salasasa/gameAdapter.ts'

function makeHand(t, faces) {
  const parent = new Container()
  t.after(() => parent.destroy({ children: true }))
  const hand = new Hand(0, parent)
  for (const face of faces) {
    Assets.cache.set(`regular-${face}`, Texture.WHITE)
    hand.addRightList(new Tile(sceneId(face)))
  }
  return hand
}

test('9p sorts after 8p and red fives follow their ordinary fives', t => {
  const expected = [15, 105, 17, 19, 19, 21, 25, 205, 28, 29, 31, 31, 33, 35, 305, 37, 37, 45]
  const hand = makeHand(t, [29, ...expected.filter(face => face !== 29)])
  hand.sortRightList()
  assert.deepEqual(hand.rightList.map(tile => tile.tid).reverse(), expected.map(sceneId))
})

test('9p accepts red 5p and 8p but rejects 5m during same-suit selection', t => {
  const hand = makeHand(t, [29, 15, 205, 28])
  hand.beginTileSelection(3, true, () => {})
  for (const face of [29, 15, 205, 28]) {
    hand.rightList.find(tile => tile.tid === sceneId(face)).emit('pointerdown', { button: 0 })
  }
  assert.deepEqual(hand.getSelectedTileIds(), [29, 205, 28].map(sceneId))
})
