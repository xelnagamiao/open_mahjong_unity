import test from 'node:test'
import assert from 'node:assert/strict'
import { reactive } from 'vue'
import { useRoomVote } from '../src/game2d/salasasa/roomVote.js'

function setup(t) {
  const state = reactive({ game: 'current', custom: true, online: true, seat: 2, unlimited: false })
  const sent = []
  const notices = []
  const vote = useRoomVote({
    gameId: () => state.game, custom: () => state.custom, online: () => state.online,
    seat: () => state.seat, unlimited: () => state.unlimited,
    send: message => { sent.push(message); return true }, notice: message => notices.push(message),
  })
  t.after(vote.clearVoteState)
  function update(phase, vote_type, fields = {}, envelope = {}) {
    vote.applyVoteUpdate({ type: 'gamestate/vote_update', gamestate_id: 'current', ...envelope,
      vote_info: { phase, vote_type, countdown: 20, votes: { 1: 'bot', 2: 'none' }, ...fields } })
  }
  return { state, sent, notices, vote, update }
}

test('发起者需要投票，局中等待暂停仍可操作，恢复被拒时保持暂停', t => {
  const { vote, sent, update } = setup(t)
  assert.equal(vote.sendVoteStart('pause'), true)
  assert.equal(vote.sendVoteStart('end'), false)
  assert.deepEqual(sent[0], { type: 'gamestate/vote_start', vote_type: 'pause', gamestate_id: 'current' })
  update('voting', 'pause')
  assert.equal(vote.sendVoteResponse('agree'), true)
  assert.equal(vote.sendVoteResponse('agree'), false)
  update('voting', 'pause', { votes: { 2: 'agree' } })
  assert.equal(vote.sendVoteResponse('refuse'), false)
  update('pause_pending', 'pause')
  assert.equal(vote.voteSuspended.value, false)
  update('paused', 'pause')
  assert.equal(vote.voteSuspended.value, true)
  assert.equal(vote.sendVoteResume(), true)
  assert.deepEqual(sent.at(-1), { type: 'gamestate/vote_resume', gamestate_id: 'current' })
  update('resume_voting', 'resume')
  assert.equal(vote.sendVoteResponse('refuse'), true)
  update('rejected', 'resume')
  assert.equal(vote.voteSuspended.value, true)
  assert.equal(vote.sendVoteResume(), false)
  update('paused', 'pause')
  assert.equal(vote.sendVoteResume(), true)
  update('resume_countdown', 'resume')
  assert.equal(vote.voteSuspended.value, true)
  update('idle', '')
  assert.equal(vote.voteSuspended.value, false)
  assert.equal(vote.voteIsBusy.value, false)
})

test('服务端票数、迟到消息与断线重连倒计时', t => {
  const { vote, state, notices, update } = setup(t)
  update('voting', 'end', { countdown: 19 }, { received_monotonic_ms: performance.now() - 8000 })
  assert.equal(vote.voteCountdown.value, 11)
  update('idle', '', {}, { gamestate_id: 'old' })
  assert.equal(vote.voteInfo.value.vote_type, 'end')
  state.online = false
  assert.equal(vote.sendVoteResponse('agree'), false)
  vote.clearVoteState()
  state.online = true
  update('voting', 'end', { votes: { 2: 'agree' } })
  assert.equal(vote.sendVoteResponse('agree'), false)
  update('end_countdown', 'end')
  assert.equal(vote.sendVoteStart('end'), false)
  update('idle', 'end', { reason: '投票超时' })
  assert.deepEqual(notices, ['投票超时'])
  assert.equal(vote.sendVoteStart('end'), true)
})

test('排位、无座位、机器人以及不限局数的结束限制', t => {
  const { vote, state, sent, update } = setup(t)
  state.custom = false
  assert.equal(vote.sendVoteStart('pause'), false)
  update('paused', 'pause')
  assert.equal(vote.sendVoteResume(), false)
  update('resume_voting', 'resume')
  assert.equal(vote.sendVoteResponse('agree'), false)
  state.custom = true
  for (const seat of [-1, 1, 3]) {
    state.seat = seat
    assert.equal(vote.sendVoteResponse('agree'), false)
  }
  vote.clearVoteState()
  state.seat = 2
  state.unlimited = true
  assert.equal(vote.sendVoteStart('end'), false)
  assert.deepEqual(sent, [])
  assert.equal(vote.sendVoteStart('pause'), true)
})
