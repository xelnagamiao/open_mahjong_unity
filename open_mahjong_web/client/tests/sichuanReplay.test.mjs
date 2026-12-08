import test from 'node:test'
import assert from 'node:assert/strict'
import { build } from 'esbuild'
import {
  isSichuanBloodBattle, isSichuanBloodFlow,
  sichuanScoreChanges,
} from '../src/utils/sichuanReplay.js'
import { analyzeRecords, resolveRecordRank } from '../src/utils/recordAnalyzer.js'
import { sichuanOpeningFrames } from '../src/utils/sichuanOpeningReplay.js'
import { parseRecordShareInput, replaySharePath } from '../src/utils/recordShareLink.js'

const compiled = await build({ entryPoints: [new URL('../src/game2d/replay/recordReplay.ts', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')],
  bundle: true, platform: 'node', format: 'esm', write: false, logLevel: 'silent' })
const { RecordReplay } = await import(`data:text/javascript;base64,${Buffer.from(compiled.outputFiles[0].text).toString('base64')}`)
const round = (wall, ticks) => ({ tiles_list: wall, action_ticks: ticks })
const mm = tile => ({ 1: 0x40, 2: 0x60, 3: 0xc0 })[Math.floor(tile / 10)] + tile % 10
function detail(data, title = {}, rule = 'sichuan') {
  return { game_id: 'sichuan-contract', created_at: '', rule, players: [], record: {
    game_title: { rule, sub_rule: 'sichuan/standard', ...title }, game_round: { round_index_1: {
      seats: [0, 1, 2, 3], start_player_index: 0, ...data,
    } },
  } }
}

const outgoing = [[11, 11, 13], [21, 22, 23], [31, 31, 33], [15, 16, 17]]
const retained = [[24, 25, 26], [12, 17, 19], [13, 14, 16], [32, 34, 35]]
function openingFixture(direction) {
  const before = outgoing.map((tiles, seat) => [...retained[seat], ...tiles])
  const after = retained.map((tiles, seat) => [...tiles, ...outgoing[(seat - direction + 4) % 4]])
  return {
    before, after, data: {
      ...round([27, 28], [['c', after[0][0]], ['d', 27]]),
      p0_tiles: after[0], p1_tiles: after[1], p2_tiles: after[2], p3_tiles: after[3],
      exchange_start_hands: before, xueliu_throw_tiles: outgoing,
      xueliu_exchange_direction: direction, dingque_suits: { 0: 3, 1: 1, 2: 2, 3: 3 },
    },
  }
}

test('SBR opening restores hands before and after every direction and preserves normal seek indices', () => {
  for (const direction of [1, 2, 3]) {
    const { before, after, data } = openingFixture(direction)
    data.exchange_dice = [direction * 2, 5]
    data.seats = [2, 3, 0, 1]
    const archive = detail(data, { sub_rule: 'sichuan/xuezhan_exchange' })
    const replay = new RecordReplay(archive)
    const frames = sichuanOpeningFrames(archive, replay.rounds[0])
    assert.deepEqual(frames.map(frame => frame.label), ['换牌前', `掷骰 ${direction * 2}、5`, '换三张', '选定缺'])
    assert.deepEqual(frames[2].transfers.map(transfer => transfer.to), [0, 1, 2, 3].map(seat => (seat + direction) % 4))
    const restored = replay.build(0, -4, 0).snapshot
    assert.equal(restored.viewer.seat_index, 2)
    assert.deepEqual(restored.seats.map(seat => seat.hand_tiles), before.map(hand => hand.map(mm)))
    assert.deepEqual(replay.initialHandsAt(0, -4), before.map(hand => hand.map(mm)))
    assert.deepEqual(restored.seats.map(seat => seat.dingque_suit), [undefined, undefined, undefined, undefined])
    assert.deepEqual(replay.build(0, -1).snapshot.seats.map(seat => seat.hand_tiles), after.map(hand => hand.map(mm)))
    assert.deepEqual(replay.build(0, 0).snapshot.seats.map(seat => seat.dingque_suit), [3, 1, 2, 3])
    assert.deepEqual(replay.build(0, 1).snapshot.seats[0].discard_pile, [mm(after[0][0])])
    assert.deepEqual(replay.build(0, -4, 0).snapshot, restored)
    assert.deepEqual(replay.remainingWallAt(0, -4), [27, 28].map(mm))
  }
})

test('legacy blood-flow opening is reconstructed by tile multiplicity and team groups follow recorded order', () => {
  const { before, data } = openingFixture(2)
  delete data.exchange_start_hands
  data.xueliu_exchange_groups = [[3, 0], [1, 2]]
  const archive = detail(data, { sub_rule: 'sichuan/xueliu_doubles_duplicate' })
  const frames = sichuanOpeningFrames(archive, archive.record.game_round.round_index_1)
  const sortHands = hands => hands.map(hand => [...hand].sort((a, b) => a - b))
  assert.deepEqual(sortHands(frames[0].hands), sortHands(before))
  assert.deepEqual(frames.slice(1, 3).map(frame => frame.transfers.map(transfer => transfer.from)), [[3, 0], [1, 2]])
  delete data.xueliu_exchange_groups
  const invalid = detail({ ...data, p0_tiles: [] }, { sub_rule: 'sichuan/xueliu_exchange' })
  assert.deepEqual(sichuanOpeningFrames(invalid, invalid.record.game_round.round_index_1), [{ label: '选定缺' }])
})

test('legacy ordinary blood battle shows unknown by seat and non-dingque modes show no badge', () => {
  assert.deepEqual(new RecordReplay(detail(round([], []))).build(0, 0).snapshot.seats.map(seat => seat.dingque_suit), [-1, -1, -1, -1])
  for (const sub_rule of ['sichuan/doubles', 'sichuan/doubles_duplicate', 'sichuan/xueliu']) {
    const archive = detail({ ...round([], []), dingque_suits: { 0: 1 } }, { sub_rule })
    assert.ok(new RecordReplay(archive).build(0, 0).snapshot.seats.every(seat => seat.dingque_suit == null))
  }
  assert.equal(parseRecordShareInput(replaySharePath('3d-node', 'abc123', 1, -4)).node, -4)
})

test('doubles reserved kong settles at board end and void kong stays four open upright tiles across seeks', () => {
  const ticks = [
    ['ag', 11, 'F', 11, 11, 11, 11, 'gs', 0, 0, 0, 0],
    ['sichuan_kong_reveal', 0, 11],
    ['liuju', 'reveal_hu', '{}'],
    ['liuju', 'settle_gang', [0,0,0,0], ['清川 · 暗杠（未听退税） 0分']],
  ]
  const data=detail({...round([],ticks),p0_tiles:[11,11,11,11]}, {sub_rule:'sichuan/doubles'})
  const replay=new RecordReplay(data)
  for(const node of [1,2,4,1,4]) {
    const state=replay.build(0,node).snapshot
    assert.deepEqual(state.seats.map(s=>s.score),[0,0,0,0])
    if(node>=2) {
      assert.deepEqual(state.seats[0].melds[0].physical_mask,[0,mm(11),0,mm(11),0,mm(11),0,mm(11)])
      assert.deepEqual(state.seats[0].melds[0].concealed_face_down,[false,false,false,false])
    }
  }
  assert.deepEqual(sichuanScoreChanges(['liuju','settle_gang',[4,-2,0,-2],['暗杠 +4分']]),[4,-2,0,-2])
})
test('all Sichuan subrules supplement from the front through exhaustion and reverse seeks', () => {
  for (const sub_rule of ['sichuan/standard', 'sichuan/xueliu', 'sichuan/xueliu_exchange']) {
    const d = detail(round([11, 22, 33, 19], [['gd', 11], ['d', 22], ['gd', 33], ['gd', 19]]), { sub_rule })
    const before = structuredClone(d), r = new RecordReplay(d)
    for (const node of [0, 1, 2, 3, 4, 2, 1, 0, 4]) {
      const wall = [11, 22, 33, 19].slice(node)
      assert.deepEqual(r.remainingWallAt(0, node), wall.map(mm))
      assert.deepEqual(r.wallViewAt(0, node).filter(t => !t.consumed).map(t => t.tile), wall.map(mm))
      assert.deepEqual(r.wallViewAt(0, node).map(t => t.consumed), [0, 1, 2, 3].map(index => index < node))
      assert.equal(r.build(0, node).snapshot.state.remaining_tile_count, wall.length)
    }
    assert.deepEqual(d, before)
  }
})

test('appended draws, another round and title-only family identity preserve front positions', () => {
  const data = round([11, 22, 11], [['gd', 11]])
  const d = detail(data), r = new RecordReplay(d)
  assert.deepEqual(r.wallViewAt(0, 1).map(t => t.consumed), [true, false, false])
  data.action_ticks.push(['d', 22])
  assert.deepEqual(r.wallViewAt(0, 1).map(t => t.consumed), [true, false, false])
  assert.deepEqual(r.remainingWallAt(0, 2), [mm(11)])
  d.record.game_round.round_index_2 = round([33, 11, 22], [['gd', 33]])
  d.rule = ''
  const both = new RecordReplay(d)
  assert.deepEqual(both.remainingWallAt(1, 1), [mm(11), mm(22)])
  assert.deepEqual(both.remainingWallAt(0, 1), [mm(22), mm(11)])
  assert.deepEqual(new RecordReplay(detail(round([], []))).remainingWallAt(0, 0), [])
})

test('existing duplicate v2 wall retains its own physical layout', () => {
  const d = detail({ ...round([39], [['gd', 12], ['d', 11]]), duplicate_walls: [[11, 12, 13], [], [], []] },
    { duplicate_key: 'duplicate-wall-isolation-test', duplicate_rules_version: 2 }, 'guobiao')
  const r = new RecordReplay(d)
  assert.deepEqual(r.wallViewAt(0, 1).map(t => t.consumed), [false, true, false])
  assert.deepEqual(r.remainingWallAt(0, 1), [mm(11), mm(13)])
  assert.deepEqual(r.remainingWallAt(0, 2), [mm(13)])
})

test('other rules retain their existing replacement direction', () => {
  for (const rule of ['guobiao', 'riichi', 'hongzhong', 'guangdong', 'yixing', 'wenzhou']) {
    const r = new RecordReplay(detail(round([11, 22, 33, 19], [['gd', 33], ['gd', 19]]), {}, rule))
    assert.deepEqual(r.remainingWallAt(0, 1), [11, 22, 19].map(mm))
    assert.deepEqual(r.remainingWallAt(0, 2), [11, 22].map(mm))
  }
  for (const rule of ['hangzhou']) {
    const r = new RecordReplay(detail(round([11, 22, 33, 19], [['gd', 19]]), {}, rule))
    assert.deepEqual(r.remainingWallAt(0, 1), [11, 22, 33].map(mm))
  }
})

function hu(kind, winner, tile = 24, multi = 1, source = 0, recycle = 0, fan = []) {
  return [kind, winner, 1, fan, [0, 0, 0, 0], tile, multi, source, recycle]
}
const multiRound = () => ({ ...round([17, 28], [
  ['c', 24, 'F'], hu('hu_first', 2), hu('hu_second', 3, 24, 1, 0, 1),
  ['d', 17], ['c', 17, 'T'], ['d', 28],
]), p0_tiles: [11, 24], p1_tiles: [21], p2_tiles: [22], p3_tiles: [23] })

test('same discard stays until final winner, then last winner next active seat draws', () => {
  const r = new RecordReplay(detail(multiRound()))
  assert.deepEqual(r.build(0, 2).snapshot.seats[0].discard_pile, [mm(24)])
  assert.deepEqual(r.build(0, 3).snapshot.seats[0].discard_pile, [])
  assert.equal(r.build(0, 3).snapshot.state.current_player, 0)
  assert.equal(r.build(0, 4).snapshot.seats[0].drawn_tile, mm(17))
  assert.equal(r.eventForStep(0, 3).event.actor_seat, 0)
  assert.equal(r.build(0, 5).snapshot.state.current_player, 1)
  assert.equal(r.build(0, 6).snapshot.seats[1].drawn_tile, mm(28))
  assert.deepEqual(r.xunmuNodes(0, 0), [0, 4])
  assert.deepEqual(r.xunmuNodes(0, 2), [0])
})

test('blood battle skips prior winners, but blood-flow and disabled retirement retain every player', () => {
  const data = { ...round([11, 22], [hu('hu_self', 1), ['reset', 0], ['c', 24, 'F'], ['d', 11]]),
    p0_tiles: [24, 31], p1_tiles: [13, 14] }
  const battle = new RecordReplay(detail(data))
  assert.equal(battle.build(0, 4).snapshot.seats[2].drawn_tile, mm(11))
  for (const title of [{ blood_battle: false }, { blood_battle: 'false' }, { sub_rule: 'sichuan/xueliu' }, { sub_rule: 'sichuan/xueliu_exchange' }]) {
    const d = detail(data, title), r = new RecordReplay(d)
    assert.equal(isSichuanBloodBattle(d), false)
    assert.equal(r.build(0, 4).snapshot.seats[1].drawn_tile, mm(11))
  }
})

test('blood-flow self-win returns to fixed waiting hand and places won tile in public win area', () => {
  const d = detail({ ...round([17], [hu('hu_self', 0, 24, 0, -1), ['reset', 0], ['d', 17]]), p0_tiles: [11, 24] }, { sub_rule: 'sichuan/xueliu' })
  assert.equal(isSichuanBloodFlow(d), true)
  const r = new RecordReplay(d), seat = r.build(0, 3).snapshot.seats[0]
  assert.deepEqual(seat.hand_tiles, [mm(11)])
  assert.equal(seat.drawn_tile, mm(17))
  assert.deepEqual(seat.flower_tiles, [mm(24)])
})

test('explicit source seat owns the final river; mismatching tile and robbed kong never pop an unrelated river', () => {
  const d = detail({ ...round([], [
    ['reset', 1], ['c', 24, 'F'], ['reset', 0], ['c', 33, 'F'], hu('hu_first', 2, 24, 0, 1, 1),
  ]), p0_tiles: [33], p1_tiles: [24], p2_tiles: [22] })
  const seats = new RecordReplay(d).build(0, 5).snapshot.seats
  assert.deepEqual(seats[1].discard_pile, []); assert.deepEqual(seats[0].discard_pile, [mm(33)])
  d.record.game_round.round_index_1.action_ticks[4][5] = 29
  assert.deepEqual(new RecordReplay(d).build(0, 5).snapshot.seats[1].discard_pile, [mm(24)])
  const rob = detail({ ...round([], [
    ['c', 11, 'F'], ['p', 11, 1, 11, 11], ['c', 23, 'F'], ['reset', 1], ['d', 11], ['jg', 11, 'T'],
    hu('hu_first', 2, 11, 1, 1, 0, ['抢杠']), hu('hu_second', 3, 11, 1, 1, 1, ['抢杠']),
  ]), p0_tiles: [11], p1_tiles: [11, 11, 23] })
  const r = new RecordReplay(rob)
  for (const n of [7, 8]) {
    const source = r.build(0, n).snapshot.seats[1]
    assert.equal(source.melds[0].type, 'triplet')
    assert.deepEqual(source.discard_pile, [mm(23)])
  }
})

test('ordinary point-win defaults recycling, false win and other rule turn order remain isolated', () => {
  const data = { ...round([11], [['c', 24, 'F'], ['hu_first', 2, 1, [], [0, 0, 0, 0], 24], ['d', 11]]), p0_tiles: [24] }
  assert.deepEqual(new RecordReplay(detail(data)).build(0, 2).snapshot.seats[0].discard_pile, [])
  assert.equal(new RecordReplay(detail(data)).build(0, 3).snapshot.seats[3].drawn_tile, mm(11))
  data.action_ticks[1][3] = ['错和']
  assert.equal(new RecordReplay(detail(data)).build(0, 3).snapshot.seats[1].drawn_tile, mm(11))
  assert.deepEqual(new RecordReplay(detail(data)).build(0, 2).snapshot.seats[0].discard_pile, [mm(24)])
  const other = new RecordReplay(detail(multiRound(), {}, 'guobiao'))
  assert.equal(other.build(0, 4).snapshot.seats[1].drawn_tile, mm(17))
})

test('kong payments, refunds, deferred wins and chajiao agree at every seek and rotated round', () => {
  const first = {
    seats: [2, 3, 0, 1], start_player_index: 0, tiles_list: [],
    p0_tiles: [11, 11, 11, 11], p1_tiles: [], p2_tiles: [], p3_tiles: [],
    action_ticks: [
      ['ag', 11, 'F', 11, 11, 11, 11, 'gs', 6, -2, -2, -2],
      ['gr', 'gs', -6, 2, 2, 2],
      ['g', 22, 1, 22, 22, 22, 'gs', -2, 2, 0, 0],
      ['jg', 22, 'T', 'gs', -1, 3, -1, -1],
      ['hu_first', 1, 2, ['基本胡'], [0, 0, 0, 0], 24],
      ['liuju', 'reveal_hu', '{}'],
      ['liuju', 'settle_hu', 'hu_first', 1, 2, ['基本胡'], [-2, 2, 0, 0], 0],
      ['liuju', 'chajiao', 2, 'ting', '[]', [0, -2, 2, 0], 1],
      ['liuju', 'cha_refund', [1, -3, 1, 1]],
      ['end'],
    ],
  }
  const second = { seats: [1, 2, 3, 0], start_player_index: 0, tiles_list: [], action_ticks: [
    ['hu_self', 0, 1, ['基本胡'], [0, 0, 0, 0], 11],
    ['liuju', 'settle_hu', 'hu_self', 0, 1, ['基本胡'], [6, -2, -2, -2], 1],
    ['liuju', 'final', [-6, 2, -2, 6]], ['end'],
  ] }
  const expectedFirst = [2, 0, -4, 2]
  const expectedFinal = [0, -2, -6, 8]
  const d = detail(first)
  d.players = expectedFinal.map((score, original_player_index) => ({ original_player_index, score }))
  d.record.game_round.round_index_2 = second
  const before = structuredClone(d), r = new RecordReplay(d)
  const scores = (roundIndex, node) => {
    const seats = r.rounds[roundIndex].seats
    return seats.map(seat => r.build(roundIndex, node).snapshot.seats[seat].score)
  }
  assert.deepEqual(scores(0, 0), [0, 0, 0, 0])
  assert.deepEqual(scores(0, 1), [-2, -2, 6, -2])
  assert.deepEqual(scores(0, 2), [0, 0, 0, 0])
  assert.deepEqual(scores(0, 3), [0, 0, -2, 2])
  assert.deepEqual(scores(0, 4), [-1, -1, -3, 5])
  assert.deepEqual(scores(0, 5), scores(0, 4), 'deferred hu is not charged twice')
  assert.deepEqual(scores(0, 7), [-1, -1, -5, 7])
  assert.deepEqual(scores(0, 8), [1, -1, -5, 5])
  for (const node of [10, 4, 8, 2, 10]) {
    if (node === 10) assert.deepEqual(scores(0, node), expectedFirst)
    else scores(0, node)
  }
  assert.deepEqual(scores(1, 0), expectedFirst)
  for (const node of [2, 3, 4, 0, 4]) {
    assert.deepEqual(scores(1, node), node === 0 ? expectedFirst : expectedFinal)
  }
  assert.deepEqual(r.roundScoreChangesByOriginal(0), expectedFirst)
  assert.deepEqual(r.roundScoreChangesByOriginal(1), [-2, -2, -2, 6])
  assert.deepEqual(d, before)
})

test('Sichuan analysis score and rank include kong transfers and endgame settlement', () => {
  const d = detail({ seats: [2, 3, 0, 1], tiles_list: [], action_ticks: [
    ['ag', 11, 'F', 'gs', 6, -2, -2, -2],
    ['hu_first', 1, 2, ['平和'], [0, 0, 0, 0], 24],
    ['liuju', 'reveal_hu', '{}'],
    ['liuju', 'settle_hu', 'hu_first', 1, 2, ['平和'], [-2, 2, 0, 0], 1], ['end'],
  ] }, { p0_uid: 100, p1_uid: 101, p2_uid: 102, p3_uid: 103 })
  assert.deepEqual([100, 101, 102, 103].map(uid => analyzeRecords([d], uid).total_round_score), [-2, -2, 4, 0])
  assert.deepEqual([100, 101, 102, 103].map(uid => resolveRecordRank(d.record, uid)), [3, 3, 1, 2])
})

test('score reader accepts stored array strings and ignores absolute final scores and unscored kongs', () => {
  assert.deepEqual(sichuanScoreChanges(['liuju', 'chajiao', 1, 'no_ting', '[]', '[1,-3,1,1]', 1]), [1, -3, 1, 1])
  for (const tick of [['jg', 11, 'F'], ['ag', 11, 'T'], ['liuju', 'final', [100, 200, 300, 400]]]) {
    assert.equal(sichuanScoreChanges(tick), null)
  }
})
