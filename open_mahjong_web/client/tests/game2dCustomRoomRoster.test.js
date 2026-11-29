import test from 'node:test'
import assert from 'node:assert/strict'
import { canStartCustomRoom, roomCapacity, roomRosterRequest } from '../src/game2d/salasasa/customRoomRoster.js'

test('sanma host can start with three seats after the human guest is ready', () => {
  const room = { room_id: 9, sub_rule: 'riichi/sanma', host_user_id: 101, player_list: [101, 102, 3] }
  assert.equal(roomCapacity(room), 3)
  assert.equal(canStartCustomRoom(room, 101), false)
  room.ready_list = [102]
  assert.equal(canStartCustomRoom(room, 101), true)
  assert.equal(canStartCustomRoom(room, 102), false)
  assert.equal(canStartCustomRoom({ ...room, is_game_running: true }, 101), false)
  assert.equal(canStartCustomRoom({ ...room, sub_rule: 'riichi/standard' }, 101), false)
})

test('Sichuan doubles requires two balanced teams and submits the current roster revision', () => {
  const room = { room_id: 9, sub_rule: 'sichuan/doubles', roster_revision: 4, host_user_id: 101,
    player_list: [101,102,0,0], ready_list: [102], team_by_seat: [0,1,0,1] }
  assert.equal(canStartCustomRoom(room, 101), true)
  assert.equal(canStartCustomRoom({ ...room, team_by_seat: [0,-1,0,1] }, 101), false)
  assert.deepEqual(roomRosterRequest('room/set_team',room,{seat_index:1,team_id:-1}),
    {type:'room/set_team',room_id:'9',seat_index:1,team_id:-1,roster_revision:4})
  assert.equal(roomRosterRequest('room/set_ready',room,{ready:true}).roster_revision,4)
  assert.equal(roomRosterRequest('room/start_game',room).roster_revision,4)
  assert.deepEqual(roomRosterRequest('room/start_game',{...room,sub_rule:'sichuan/standard'}),{type:'room/start_game',room_id:'9'})
})
