import test from 'node:test'
import assert from 'node:assert/strict'
import { Assets, Container, Texture } from 'pixi.js'
import { SalasasaVariantSceneAdapter } from '../src/game2d/salasasa/variantSceneAdapter.ts'
import { MahjongScene } from '../src/game2d/game/scene/MahjongScene.ts'
import { Hand } from '../src/game2d/game/scene/Hand.ts'
import { Tile } from '../src/game2d/game/scene/Tile.ts'
import { salasasaTileToMmcr as face } from '../src/game2d/salasasa/gameAdapter.ts'

const tiles = [11, 12, 13, 15, 105, 21, 22, 23, 31, 32, 33, 44, 44, 45]

function table(subRule, hand = tiles) {
  const rule = subRule.split('/')[0]
  const adapter = new SalasasaVariantSceneAdapter(100)
  const send = (type, body) => adapter.accept({ type: 'gamestate/' + rule + '/' + type, ...body })
  const start = () => send('game_start', { game_info: {
    room_rule: rule, sub_rule: subRule, room_type: subRule === 'sichuan/xueliu' ? 'match' : 'custom', gamestate_id: 'game', room_id: 1,
    current_player_index: 0, action_tick: 1, max_round: 8, tile_count: 55, current_round: 1,
    players_info: Array.from({ length: subRule === 'riichi/sanma' ? 3 : 4 }, (_, player_index) => ({
      player_index, user_id: 100 + player_index, hand_tiles_count: player_index ? 13 : hand.length,
      hand_tiles: player_index ? undefined : [...hand],
    })),
  } })
  start()
  const ask = (action_list, fields = {}) => send('broadcast_hand_action', { ask_hand_action_info: {
    action_tick: 2, player_index: 0, action_list, ...fields,
  } }).event.viewer
  const act = (action, fields) => send('do_action', { do_action_info: {
    action_player: 0, action_list: [action], action_tick: adapter.table.tick + 1, ...fields,
  } }).events[0].event
  return { adapter, send, start, ask, act }
}

function sceneFor(hand, viewer, sendToServer) {
  const scene = Object.assign(Object.create(MahjongScene.prototype), {
    hands: [hand], appearance: {}, assist: {}, currentStageCounter: 2, sendToServer,
    countdown: { stop() {} }, clearMeldChoices() {}, tryAutoHelperAction: () => false,
  })
  scene.rememberViewer(viewer)
  return scene
}

test('riichi declaration restricts physical candidates and cancellation restores the original restrictions', () => {
  const { adapter, ask } = table('riichi/standard')
  const viewer = ask(['cut', 'riichi_cut'], { riichi_candidate_cuts: { 105: [44], 45: [15] }, forbidden_cut_tiles: [12] })
  const hand = { rightList: tiles.slice(0, -1).map(t => ({ tid: face(t) })), drawnTile: { tid: face(45) },
    waitDiscard(callback) { this.discard = callback }, unwaitDiscard() {} }
  let command
  const scene = sceneFor(hand, viewer, (_, payload) => { command = adapter.encodeSceneInput(payload) })
  const allowed = () => tiles.filter(t => !hand.forbiddenDiscards.has(face(t)))
  scene.setRiichiDeclarationMode(true)
  assert.deepEqual(allowed(), [105, 45])
  scene.setRiichiDeclarationMode(false)
  assert.deepEqual(allowed(), tiles.filter(t => t !== 12))
  scene.setRiichiDeclarationMode(true)
  hand.discard(face(105), false)
  assert.equal(command.type, 'gamestate/riichi/riichi_cut')
  assert.equal(command.TileId, 105)
})

test('exchange prompt after reconnect allows three same-suit tiles and ends on submission or expiry', t => {
  const raw = [11, 12, 13, 21, 22, 23, 31, 32, 33, 34, 35, 36, 37]
  const { adapter, start, ask } = table('sichuan/xueliu_exchange', raw)
  const parent = new Container()
  const hand = new Hand(0, parent, null, null, false)
  for (const id of raw) {
    Assets.cache.set('regular-' + id, Texture.WHITE)
    hand.addRightList(new Tile(face(id)))
  }
  t.after(() => parent.destroy({ children: true }))
  const messages = []
  const prompt = () => ask(['xueliu_exchange_three'])
  const scene = sceneFor(hand, prompt(), (type, data) => messages.push({ type, data }))
  scene.applyViewerInteractions(null, null)
  scene.clearViewerDecision()
  assert.equal(messages.at(-1).data.active, false)
  start()
  scene.rememberViewer(prompt())
  scene.applyViewerInteractions(null, null)
  for (const index of [0, 3, 1, 2]) hand.rightList[index].emit('pointerdown', { button: 0 })
  assert.equal(messages.at(-1).data.count, 3)
  scene.confirmExchangeSelection()
  assert.equal(scene.isExchangeSelectionActive, false)
  const command = adapter.encodeSceneInput(messages.at(-1).data)
  assert.equal(command.action, 'xueliu_exchange_three')
  assert.deepEqual(command.selectedTiles, [11, 12, 13])
})

test('nuki and its replacement produce matching scene events and restore the draw slot', () => {
  const { adapter, act } = table('riichi/sanma', [11, 11, 11, 19, 19, 21, 22, 23, 31, 32, 33, 45, 45, 44])
  const nuki = act('nuki', { buhua_tile: 44, is_mo_buhua: true })
  assert.deepEqual([nuki.kind, nuki.tile, nuki.use_drawn_tile], ['flower', face(44), true])
  assert.equal(adapter.table.hand.length, 13)
  const draw = act('deal_nuki_tile', { deal_tile: 29 })
  assert.deepEqual([draw.kind, draw.tile], ['draw_tile', face(29)])
  assert.equal(adapter.table.hand.length, 14)
  assert.equal(adapter.snapshot.seats[0].drawn_tile, face(29))
})

test('winning hand uses scene tile ids while the settlement keeps its server ids', () => {
  for (const hepai_tile of [45, undefined]) {
    const { send } = table('riichi/standard')
    const { event, result } = send('show_result', { show_result_info: {
      hepai_player_index: 0, hepai_player_hand: tiles, hepai_tile, hu_class: 'hu_self',
    } })
    assert.equal(event.event.tile, face(45))
    assert.deepEqual(event.event.revealed_hand_tiles, tiles.map(face))
    assert.deepEqual(result.hepai_player_hand, tiles)
  }
})

test('Xueliu discard-three keeps the action requested by the server', () => {
  const { adapter, ask } = table('sichuan/xueliu')
  const viewer = ask(['xueliu_throw_three'])
  assert.equal(viewer.available_actions[0].kind, 'exchange_three')
  assert.equal(viewer.available_actions[0].label, '弃三张')
  const command = adapter.encodeSceneInput({ kind: 'exchange_three', tiles: [11, 12, 13].map(face) })
  assert.equal(command.action, 'xueliu_throw_three')
  assert.deepEqual(command.selectedTiles, [11, 12, 13])
})

test('forced cuts, accepted riichi and kan dora are reflected immediately', () => {
  const { send, ask } = table('riichi/standard')
  const viewer = ask(['cut'], { forced_cut_tiles: [105] })
  assert.ok(viewer.forbidden_discard_tiles.includes(face(15)))
  assert.ok(!viewer.forbidden_discard_tiles.includes(face(105)))
  send('riichi_accepted', { refresh_player_tag_list_info: { riichi_accepted_player_index: 0 } })
  assert.equal(ask(['cut']).drawn_tile_only, true)
  const { event } = send('update_dora', { dora_indicators: [11], kan_dora_indicators: [19] })
  assert.deepEqual(event.state.dora_indicators, [face(11), face(19)])
})

test('red five is preserved in kan events and snapshot melds without double conversion', () => {
  const { adapter, act } = table('riichi/standard', [11, 12, 13, 15, 15, 21, 22, 23, 31, 32, 33, 44, 44, 105])
  const pung = act('peng', { cut_tile: 15, cut_from_player: 1, combination_target: 'k15',
    combination_mask: [1, 15, 0, 15, 0, 15] })
  assert.deepEqual(pung.physical_mask, [1, face(15), 0, face(15), 0, face(15)])
  const added = act('jiagang', { combination_target: 'k15', is_mo_gang: true,
    combination_mask: [3, 105, 1, 15, 0, 15, 0, 15] })
  assert.deepEqual([added.kind, added.tile, added.use_drawn_tile], ['added_kong', face(105), true])
  const meld = adapter.snapshot.seats[0].melds[0]
  assert.equal(meld.type, 'kong')
  assert.deepEqual(meld.physical_mask, [3, face(105), 1, face(15), 0, face(15), 0, face(15)])
  const concealed = table('riichi/standard', [11, 12, 13, 15, 15, 15, 21, 22, 23, 31, 32, 33, 44, 105])
    .act('angang', { combination_target: 'G15', is_mo_gang: true, combination_mask: [2, 15, 0, 105, 0, 15, 2, 15] })
  assert.deepEqual(concealed.physical_tiles, [15, 105, 15, 15].map(face))
  assert.deepEqual(concealed.concealed_face_down, [true, false, false, true])
})
