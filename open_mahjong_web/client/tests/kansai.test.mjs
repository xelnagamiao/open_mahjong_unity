import test from 'node:test'
import assert from 'node:assert/strict'
import { createRequire } from 'node:module'
import { createEventRoomForm, buildEventRoomSettings } from '../src/utils/eventRoomSettings.js'
import { changeRiichiMode, kansaiTiles } from '../src/utils/riichiRoomConfig.js'
import { analyzeRiichiRecord } from '../src/utils/riichiRecordStats.js'
const { readRoomSettings, applyRoomSettingsChange } = createRequire(import.meta.url)('../../server/utils/eventRoomSettings.js')

test('关西三人麻将使用独立东南战和彩牌设置', () => {
  const form = createEventRoomForm({ room_rule: 'riichi', room_config: {} })
  changeRiichiMode(form, 'riichi/kansai')
  assert.equal(Object.keys(kansaiTiles).length, 27)
  assert.deepEqual(buildEventRoomSettings(form).room_config.detailed_config, { kansai_color: 'blue', kansai_tile: 33 })
  const gold = { kansai_color: 'gold', kansai_tile: 25 }
  form.riichi_detailed_config = gold
  const payload = buildEventRoomSettings(form)
  const doc = readRoomSettings({})
  const stored = applyRoomSettingsChange(doc, { kind: 'preset-create', body: {
    ...payload, name: '关西三人麻将', revision: doc.revision }, userId: 10001, eventStatus: 'active' }, { id: 'kansai' }).settings
  assert.match(JSON.stringify(stored), /"kansai_color":"gold"/)
  assert.equal(payload.room_config.starting_score, 35000)
  assert.deepEqual(buildEventRoomSettings(createEventRoomForm(payload)).room_config.detailed_config, gold)
  form.riichi_detailed_config.kansai_tile = 12
  assert.throws(() => buildEventRoomSettings(form), /彩牌/)
  changeRiichiMode(form, 'riichi/standard')
  assert.equal(buildEventRoomSettings(form).room_config.detailed_config.kansai_tile, undefined)
})

test('关西自摸与流局役满分别计入三人统计', () => {
  const record = { game_title: { rule: 'riichi', sub_rule: 'riichi/kansai', starting_score: 35000 },
    game_round: {
      round_index_1: { action_ticks: [['d', 44], ['nuki', 0, 44, 'T'], ['nd', 7033],
        ['hu_riichi', 0, 'hu_self', 5, 30, ['平和', '蓝宝牌*1', '北宝牌*2', '赤宝牌*1'], [10000, -5000, -5000]], ['end']] },
      round_index_2: { action_ticks: [['ryuukyoku', [], [34000, -17000, -17000], 'nagashi_yakuman', [0]], ['end']] },
    } }
  const stats = analyzeRiichiRecord(record, 0, 79000, 1)
  assert.equal(stats.total_fan_score, 18)
  assert.equal(stats.fan_stats.nagashi_yakuman, 1)
  assert.equal(stats.fan_stats.north_dora, 2)
  assert.equal(stats.fan_stats.blue_dora, 1)
  assert.equal(analyzeRiichiRecord(record, 1, 0, 3).riichi_details.busted_count, 1)
  record.game_title.kansai_busted = [false, true, false]
  assert.equal(analyzeRiichiRecord(record, 1, 17000, 3).riichi_details.busted_count, 1)
  assert.equal(analyzeRiichiRecord(record, 2, 17000, 2).riichi_details.busted_count, 0)
})
