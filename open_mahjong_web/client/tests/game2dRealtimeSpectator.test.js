import test from 'node:test'
import assert from 'node:assert/strict'
import { updateSpectatorRequests, spectatorReply } from '../src/game2d/salasasa/realtimeSpectator.js'

const numeric = { game_info: { gamestate_id: 'table', players_info: [{ user_id: 42 }] } }
const rainbow = { gamestate_id: 'table', hongque_state: { players: [{ user_id: 42 }] } }
const incoming = { type: 'friend/realtime_request_incoming', success: true, realtime_request_id: 'A',
  realtime_from_username: '好友', realtime_from_user_id: 7, realtime_gamestate_id: 'table', received_monotonic_ms: 100 }

test('real-time consent is scoped to the host seat and the active table, including Hongque', () => {
  for (const start of [numeric, rainbow]) {
    const pending = updateSpectatorRequests([], incoming, start, 42, 101)
    assert.equal(pending[0].username, '好友')
    assert.deepEqual(updateSpectatorRequests(pending, incoming, start, 42, 150), pending)
    assert.deepEqual(updateSpectatorRequests([], incoming, start, 99, 101), [])
    assert.deepEqual(updateSpectatorRequests([], {...incoming, realtime_gamestate_id: 'other'}, start, 42, 101), [])
    assert.deepEqual(spectatorReply(pending[0], true, 150), { type: 'friend/respond_realtime', request_id: 'A', accept: true })
    assert.deepEqual(spectatorReply(pending[0], false, 150), { type: 'friend/respond_realtime', request_id: 'A', accept: false })
    assert.equal(spectatorReply(pending[0], true, 10_100), null)
  }
})

test('independent invitations expire or close by ID and never carry over to another table', () => {
  const pending = updateSpectatorRequests([], incoming, numeric, 42, 100)
  const second = {...incoming, realtime_request_id:'B', received_monotonic_ms: 500}
  const both = updateSpectatorRequests(pending, second, numeric, 42, 500)
  for (const type of ['friend/realtime_request_revoked', 'friend/realtime_request_respond_result']) {
    const left = updateSpectatorRequests(both, {type, realtime_request_id:'A'}, numeric, 42, 550)
    assert.deepEqual(left.map(request => request.id), ['B'])
  }
  assert.deepEqual(updateSpectatorRequests(both, {type:'ping'}, numeric, 42, 10_110).map(request => request.id), ['B'])
  assert.deepEqual(updateSpectatorRequests(both, {type:'gamestate/vote_end', gamestate_id:'table'}, numeric, 42, 700), [])
  assert.deepEqual(updateSpectatorRequests(both, {type:'gamestate/riichi/game_end'}, numeric, 42, 700), [])
  assert.deepEqual(updateSpectatorRequests(both, {type:'login'}, null, 42, 700), [])
})
