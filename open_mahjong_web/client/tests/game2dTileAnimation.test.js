import test from 'node:test'
import assert from 'node:assert/strict'
import { Assets, Container, Texture } from 'pixi.js'
import { Tile } from '../src/game2d/game/scene/Tile.ts'
import { Hand } from '../src/game2d/game/scene/Hand.ts'
import { MahjongScene } from '../src/game2d/game/scene/MahjongScene.ts'
import { TILE_HEIGHT } from '../src/game2d/game/scene/constants.ts'

function stubAnimationFrames(t) {
  const frames = []
  const previous = Object.getOwnPropertyDescriptor(globalThis, 'requestAnimationFrame')
  Object.defineProperty(globalThis, 'requestAnimationFrame', {
    configurable: true,
    value: callback => {
      frames.push(callback)
      return frames.length
    },
  })
  t.after(() => {
    if (previous) Object.defineProperty(globalThis, 'requestAnimationFrame', previous)
    else delete globalThis.requestAnimationFrame
  })
  return frames
}

test('replacing a table while a tile moves and fades settles both pending animations', async t => {
  const frames = []
  const previous = Object.getOwnPropertyDescriptor(globalThis, 'requestAnimationFrame')
  Object.defineProperty(globalThis, 'requestAnimationFrame', {
    configurable: true,
    value: callback => frames.push(callback),
  })
  t.after(() => {
    if (previous) Object.defineProperty(globalThis, 'requestAnimationFrame', previous)
    else delete globalThis.requestAnimationFrame
  })

  Assets.cache.set('regular-11', Texture.WHITE)
  const table = new Container()
  const river = table.addChild(new Container())
  const tile = table.addChild(new Tile(11))
  t.after(() => { if (!table.destroyed) table.destroy({ children: true }) })

  const move = tile.generalMove(river, 80, 30, 0, 500, true)
  const fade = tile.gradualAppear(500, true)
  assert.equal(tile.parent, river)
  assert.equal(frames.length, 2)
  for (const frame of frames.splice(0)) frame()

  table.destroy({ children: true })
  assert.equal(tile.destroyed, true)
  assert.equal(frames.length, 2)
  for (const frame of frames.splice(0)) frame()
  assert.equal(frames.length, 0)
  await Promise.all([move, fade])
})

test('settling an in-flight tile animation snaps move and fade to their end state', async t => {
  const frames = stubAnimationFrames(t)
  Assets.cache.set('regular-11', Texture.WHITE)
  const table = new Container()
  const river = table.addChild(new Container())
  const tile = table.addChild(new Tile(11))
  t.after(() => { if (!table.destroyed) table.destroy({ children: true }) })

  const move = tile.generalMove(river, 80, 30, 0, 500, true)
  const fade = tile.gradualAppear(500, true)
  assert.equal(frames.length, 2)

  tile.finishActiveAnimation()
  await Promise.all([move, fade])
  assert.equal(tile.x, 80)
  assert.equal(tile.y, 30)
  assert.equal(tile.rotation, 0)
  assert.equal(tile.visible, true)
  assert.equal(tile.alpha, 1)
  for (const frame of frames.splice(0)) frame()
  assert.equal(frames.length, 0, 'settled animations must not reschedule their cancelled frames')
})

test('settling pending hand updates cancels delayed gap-closing and snaps the layout', t => {
  t.mock.timers.enable({ apis: ['setTimeout'] })
  const frames = stubAnimationFrames(t)
  const parent = new Container()
  const hand = new Hand(0, parent)
  t.after(() => { if (!parent.destroyed) parent.destroy({ children: true }) })
  for (const tid of [11, 12, 13]) {
    Assets.cache.set(`regular-${tid}`, Texture.WHITE)
    const tile = new Tile(tid)
    tile.x = 999
    tile.y = 999
    hand.addRightList(tile)
  }

  hand.updateDisplay(true, false, false, false, true, true, true)
  assert.equal(frames.length, 0, 'discard layout waits for the delayed update')
  assert.equal(hand.rightList[0].x, 999)

  hand.settlePendingUpdates()
  const yRight = -TILE_HEIGHT * 0.5 * (hand.handScale - 1.0)
  hand.rightList.forEach((tile, index) => {
    assert.equal(tile.x, hand.getXRight(index))
    assert.equal(tile.y, yRight)
    assert.equal(tile.rotation, 0)
  })
  t.mock.timers.tick(1000)
  assert.equal(frames.length, 0, 'cancelled delayed updates must not start new animations')
})

test('replay fast-step settles a flying river tile and the pending hand layout together', async t => {
  t.mock.timers.enable({ apis: ['setTimeout'] })
  const frames = stubAnimationFrames(t)
  const parent = new Container()
  const hand = new Hand(0, parent)
  const handTile = new Tile(11)
  const riverTile = new Tile(21)
  Assets.cache.set('regular-11', Texture.WHITE)
  Assets.cache.set('regular-21', Texture.WHITE)
  hand.addRightList(handTile)
  handTile.x = 999
  parent.addChild(riverTile)
  t.after(() => { if (!parent.destroyed) parent.destroy({ children: true }) })

  const moving = riverTile.moveTo(120, 80, 0, 500)
  hand.updateDisplay(true, false, false, false, true, true, true)
  const scene = Object.create(MahjongScene.prototype)
  scene.center = parent
  scene.hands = [hand]
  scene.settleTileAnimations()
  await moving

  assert.equal(riverTile.x, 120)
  assert.equal(riverTile.y, 80)
  assert.equal(handTile.x, hand.getXRight(0))
  assert.equal(handTile.y, -TILE_HEIGHT * 0.5 * (hand.handScale - 1.0))
  for (const frame of frames.splice(0)) frame()
  t.mock.timers.tick(1000)
  assert.equal(frames.length, 0)
})
