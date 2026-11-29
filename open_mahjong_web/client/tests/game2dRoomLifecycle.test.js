import test from 'node:test'
import assert from 'node:assert/strict'
import { salasasaClient as client } from '../src/game2d/salasasa/client.ts'

test('退房保留对局；当前对局关闭才清空重连状态，迟到的旧局通知不影响新局', async () => {
  const originalWindow = globalThis.window
  const originalSocket = globalThis.WebSocket
  let socket
  class TestSocket {
    static OPEN = 1
    readyState = 1
    send() {}
    close() { this.readyState = 3; this.onclose?.({ code: 1000 }) }
    constructor() { socket = this }
    receive(message) { this.onmessage({ data: JSON.stringify(message) }) }
  }
  globalThis.WebSocket = TestSocket
  globalThis.window = {
    location: { origin: 'http://localhost' },
    setTimeout, clearTimeout, setInterval, clearInterval,
  }
  const delivered = []
  const unsubscribe = client.subscribe(message => delivered.push(message))
  try {
    const connecting = client.connect('test-player', 'test-only')
    socket.onopen()
    socket.receive({ type: 'login', success: true, login_info: { user_id: 101, username: 'test-player' } })
    await connecting
    const start = { type: 'gamestate/guobiao/game_start', game_info: { room_id: 7, gamestate_id: 'current-game' } }
    socket.receive(start)
    socket.receive({ type: 'room/leave_room_done', success: true, room_id: '7', room_instance_id: 'removed-lobby' })
    assert.equal(typeof client.lastGameStart.received_monotonic_ms, 'number')
    const wireOnly = ({ received_monotonic_ms, ...wire }) => wire
    assert.deepEqual(wireOnly(client.lastGameStart), start)
    assert.equal(client.isLoggedIn, true)

    const vote = { type: 'gamestate/vote_update', vote_info: { phase: 'end' } }
    socket.receive(vote)
    socket.receive(start)
    assert.deepEqual(wireOnly(client.lastVoteUpdate), vote)
    const count = delivered.length
    socket.receive({ type: 'gamestate/closed', gamestate_id: 'older-game' })
    socket.receive({ type: 'gamestate/vote_end', gamestate_id: 'older-game' })
    for (const type of ['game_start', 'reconnect', 'do_action', 'show_result', 'ready_status', 'game_end']) {
      socket.receive({ type: `gamestate/guobiao/${type}`, gamestate_id: 'older-game',
        game_info: { room_id: 6, gamestate_id: 'older-game' } })
    }
    socket.receive({ type: 'switch_seat', gamestate_id: 'older-game' })
    socket.receive({ type: 'refresh_player_tag_list', gamestate_id: 'older-game' })
    assert.equal(delivered.length, count)
    assert.deepEqual(wireOnly(client.lastVoteUpdate), vote)
    assert.deepEqual(wireOnly(client.lastGameStart), start)

    socket.receive({ type: 'message', message: 'reconnect_ask' })
    assert.equal(client.hasReconnectOffer, true)
    socket.receive({ type: 'gamestate/closed', gamestate_id: 'current-game', reason: 'all_humans_offline' })
    assert.equal(client.lastGameStart, null)
    assert.equal(client.lastVoteUpdate, null)
    assert.equal(client.hasReconnectOffer, false)
    assert.deepEqual(client.drainGuobiaoBuffer(), [])
    assert.equal(client.isLoggedIn, true)
    assert.equal(delivered.at(-1).type, 'gamestate/closed')
    socket.receive({ ...start, game_info: { room_id: 8, gamestate_id: 'next-game' } })
    assert.equal(client.lastGameStart.game_info.gamestate_id, 'next-game')
    socket.receive(vote)
    socket.receive({ type: 'gamestate/vote_end', gamestate_id: 'next-game' })
    assert.equal(client.lastGameStart, null)
    assert.equal(client.lastVoteUpdate, null)
    assert.deepEqual(client.drainGuobiaoBuffer(), [])
    socket.receive({ ...start, game_info: { room_id: 8, gamestate_id: 'next-game' } })
    socket.receive(vote)
    socket.onmessage({data:'{"type":"gamestate/guobiao/game_end","gamestate_id":"next-game","game_end_info":{"record_detail":{"record":{"seed":18446744073709551615}}}}'})
    assert.equal(delivered.at(-1).game_end_info.record_detail.record.seed, 18446744073709551615n)
    assert.equal(client.lastVoteUpdate, null)
    assert.equal(client.lastGameStart, null)
    assert.deepEqual(client.drainGuobiaoBuffer(), [])
  } finally {
    unsubscribe()
    client.logout()
    globalThis.window = originalWindow
    globalThis.WebSocket = originalSocket
  }
})
