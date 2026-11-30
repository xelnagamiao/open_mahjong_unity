import test from 'node:test'
import assert from 'node:assert/strict'
import { build } from 'esbuild'

// Bundle TypeScript with the project's Vite compiler, without a browser or DOM.
const compiled = await build({
  entryPoints: [new URL('../src/game2d/replay/recordReplay.ts', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')],
  bundle: true, platform: 'node', format: 'esm', write: false, logLevel: 'silent',
})
const { RecordReplay } = await import(`data:text/javascript;base64,${Buffer.from(compiled.outputFiles[0].text).toString('base64')}`)

function replay(rule, ticks, titleRule = rule, wall = [11, 12, 13, 41, 46], subRule) {
  return new RecordReplay({
    game_id: 'wall-contract', created_at: '', rule,
    players: (rule === "malaysia" ? [0, 1, 2] : [0, 1, 2, 3]).map(i => ({ user_id: i + 100, username: String(i), score: 0, rank: 1, original_player_index: i })),
    record: { game_title: { rule: titleRule, sub_rule: subRule }, game_round: { round_index_1: {
      seats: rule === "malaysia" ? [0, 1, 2] : [0, 1, 2, 3], tiles_list: wall, action_ticks: ticks,
    } } },
  })
}

test('MIL推倒和补牌先上后下，余牌和牌墙染色一致', () => {
  const r = replay('guangdong', [['gd', 41], ['bd', 46]])
  for (const node of [1, 2, 0, 1, 2]) {
    const expected = node === 0 ? [0x41, 0x42, 0x43, 0xa1, 0xa6]
      : node === 1 ? [0x41, 0x42, 0x43, 0xa6] : [0x41, 0x42, 0x43]
    assert.deepEqual(r.remainingWallAt(0, node), expected)
    assert.deepEqual(r.wallViewAt(0, node).filter(t => !t.consumed).map(t => t.tile), expected)
  }
})

test('规则可从旧牌谱标题解析，普通摸牌仍从牌头取', () => {
  const r = replay('', [['d', 11], ['gd', 41]], 'guangdong')
  assert.deepEqual(r.remainingWallAt(0, 2), [0x42, 0x43, 0xa6])
  assert.deepEqual(r.wallViewAt(0, 2).map(t => t.consumed), [true, false, false, true, false])
})

test('国标保留既有的尾墩上下张交替顺序', () => {
  const r = replay('guobiao', [['gd', 41], ['bd', 46]])
  assert.deepEqual(r.remainingWallAt(0, 1), [0x41, 0x42, 0x43, 0xa6])
  assert.deepEqual(r.wallViewAt(0, 1).map(t => t.consumed), [false, false, false, true, false])
  assert.deepEqual(r.remainingWallAt(0, 2), [0x41, 0x42, 0x43])
})

test('散花杠补、普通摸牌与最后一张在跳转和回退时使用相同的实体牌位', () => {
  const order = [3, 0, 4, 1, 2]
  const tiles = [11, 12, 13, 41, 46]
  const ticks = order.map((slot, i) => [i === 1 ? 'd' : 'gd', tiles[slot]])
  const r = replay('new_chinese', ticks, 'new_chinese', tiles, 'new_chinese/sanhua')
  const original = r.remainingWallAt(0, 0)
  for (const node of [1, 3, 5, 2, 0, 4, 5]) {
    const consumed = tiles.map((_, i) => order.indexOf(i) < node)
    assert.deepEqual(r.wallViewAt(0, node).map(t => t.consumed), consumed)
    assert.deepEqual(r.remainingWallAt(0, node), original.filter((_, i) => !consumed[i]))
  }
})

test('武汉翻指示牌消耗墙头，跨普通摸牌的两次杠补共用一个尾墩', () => {
  const tiles = [11, 12, 13, 14, 15]
  const r = replay('wuhan', [['wuhan','indicator',11], ['gd',14], ['d',12], ['gd',15]], 'wuhan', tiles)
  for (const node of [1, 4, 0, 3, 2]) {
    const removed = [0, 3, 1, 4].slice(0, node)
    assert.deepEqual(r.wallViewAt(0, node).map(t => t.consumed), tiles.map((_, i) => removed.includes(i)))
  }
})


for (const subRule of ['beijing/chipengti','shanghai/qiaoma','shanghai/qinghunpeng','shanghai/lajihe',
  'nanjing/mil2024','wenzhou/mil2024','shenyang/mil2025','guangdong/tuidao_mil2024','yixing/standard',
  'zhongyong/nanque','taiwan/standard','singapore/spgg2024','filipino/classic16','vietnamese/classic160',
  'malaysia/traditional84']) {
  test(subRule + ' 尾补、普通摸牌、单张及回退的原始牌位', () => {
    const rule = subRule.split('/')[0]
    const order = [3,0,4,1,2], tiles = [11,12,13,14,15]
    const flower = ['taiwan','singapore','filipino','vietnamese','malaysia','nanjing','yixing'].includes(rule)
    const actions = ['gd','d',flower ? 'bd' : 'gd','gd','gd']
    const r = replay(rule, order.map((slot,i) => [actions[i],tiles[slot]]), rule, tiles, subRule)
    for (const node of [3,1,5,2,0,4,5]) {
      assert.deepEqual(r.wallViewAt(0,node).map(t => t.consumed), tiles.map((_,i) => order.slice(0,node).includes(i)))
    }
  })
}
