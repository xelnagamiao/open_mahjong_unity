import test from 'node:test'
import assert from 'node:assert/strict'
import { Assets, Container, Texture } from 'pixi.js'
import { Tile } from '../src/game2d/game/scene/Tile.ts'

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
