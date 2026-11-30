import test from 'node:test'
import assert from 'node:assert/strict'
import { customRoomDefaults, customRoomMode, customRoomModes, customRoomRequest } from '../src/game2d/salasasa/customRooms.js'
import { isTableStart } from '../src/game2d/salasasa/rankedQueues.js'

test('all eight playable custom modes open their own server room and restore their table', () => {
  assert.equal(customRoomModes.length, 8)
  for (const mode of customRoomModes) {
    const form = { ...customRoomDefaults(mode.key), room_name: '牌友桌', password: ' test ' }
    const request = customRoomRequest(mode.key, form)
    assert.equal(request.rule, mode.rule)
    assert.equal(request.sub_rule, mode.subRule)
    assert.equal(request.roomname, '牌友桌')
    assert.equal(request.password, ' test ')
    const snapshot = { room_type: 'custom', room_rule: mode.rule, sub_rule: mode.subRule }
    assert.equal(customRoomMode(snapshot), mode)
    const field = mode.rule === 'hongque' ? 'hongque_state' : 'game_info'
    assert.ok(isTableStart({ type: 'gamestate/' + mode.rule + '/game_start', [field]: snapshot }))
    if (mode.rule === 'hongque') assert.ok(isTableStart({type:'gamestate/hongque/reconnect',hongque_state:snapshot}))
  }
  assert.equal(isTableStart({type:'gamestate/riichi/game_start',game_info:{room_type:'custom', sub_rule:'riichi/washizu'}}),false)
})

test('room requests keep sanma points, Hongque hand count, Sichuan subrules and Qingque unlimited', () => {
  const make = (key, fields = {}) => customRoomRequest(key, { ...customRoomDefaults(key), room_name:'测试', ...fields })
  assert.equal(make('riichi').starting_score, 25000)
  assert.equal(make('riichi_sanma').starting_score, 35000)
  assert.equal(make('riichi_sanma').type, 'room/create_Riichi_room')
  assert.equal(make('hongque', {game_round:16}).gameround, 4)
  assert.equal(make('hongque', {game_round:8}).gameround, 2)
  assert.equal(make('qingque', {unlimited_rounds:true}).unlimited_rounds, true)
  assert.equal(make('sichuan_xueliu_exchange').blood_battle, false)
  for (const mode of customRoomModes.filter(item => item.rule === 'sichuan')) {
    assert.equal(make(mode.key, {hepai_limit:4}).hepai_limit, 0)
    assert.equal(make(mode.key, {custom_hepai_limit:true, hepai_limit:4}).hepai_limit, 4)
  }
  assert.equal(make('sichuan_doubles').blood_battle, true)
  assert.equal(make('guobiao', {sub_rule:'guobiao/huahun', duplicate_key:'old', use_flowers:false}).use_flowers, true)
  assert.equal(make('guobiao', {sub_rule:'guobiao/four_jokers', joker_multi_wait:true}).joker_multi_wait, true)
  assert.equal(make('guobiao', {duplicate_key:'shared-wall'}).use_flowers, undefined)
  assert.throws(() => make('sichuan', {sub_rule:'sichuan/doubles'}))
})
