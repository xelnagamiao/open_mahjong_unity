import { computed, ref } from 'vue'

export function useRoomVote({ gameId, custom, seat, online, unlimited, send, suspend, notice }) {
  const voteInfo = ref(null)
  const voteCountdown = ref(0)
  const pending = ref(false)
  const available = computed(() => custom() && online() && seat() >= 0)
  const voteIsBusy = computed(() => !available.value || pending.value || Boolean(voteInfo.value))
  const voteSuspended = computed(() => {
    const info = voteInfo.value
    return ['paused', 'resume_voting', 'resume_countdown'].includes(info?.phase)
      || (info?.phase === 'rejected' && info.vote_type === 'resume')
  })
  let timer = null

  function stopTimer() {
    if (timer !== null) clearInterval(timer)
    timer = null
  }

  function clearVoteState() {
    stopTimer()
    pending.value = false
    voteInfo.value = null
    voteCountdown.value = 0
  }

  function applyVoteUpdate(message) {
    if (!message || (message.gamestate_id && gameId() && message.gamestate_id !== gameId())) return
    clearVoteState()
    const info = message.vote_info
    if (!info || info.phase === 'idle') {
      if (info?.reason) notice?.(info.reason)
      return
    }
    voteInfo.value = info
    const received = message.received_monotonic_ms ?? performance.now()
    const deadline = received + Number(info.countdown || 0) * 1000
    function tick() {
      voteCountdown.value = Math.max(0, Math.ceil((deadline - performance.now()) / 1000))
      if (!voteCountdown.value) stopTimer()
    }
    tick()
    if (voteCountdown.value) timer = setInterval(tick, 200)
    if (voteSuspended.value) suspend?.()
  }

  function submit(message) {
    if (!available.value || pending.value || !gameId()) return false
    const sent = send({ ...message, gamestate_id: gameId() })
    pending.value = sent
    if (!sent) notice?.('投票操作未发送，请重新连接')
    return sent
  }

  function sendVoteStart(voteType) {
    if (voteIsBusy.value || !['pause', 'end'].includes(voteType) || (voteType === 'end' && unlimited())) return false
    return submit({ type: 'gamestate/vote_start', vote_type: voteType })
  }

  function sendVoteResponse(vote) {
    const info = voteInfo.value
    if (!['voting', 'resume_voting'].includes(info?.phase) || info.votes?.[seat()] !== 'none'
      || !['agree', 'refuse'].includes(vote)) return false
    return submit({ type: 'gamestate/vote_response', vote })
  }

  function sendVoteResume() {
    if (voteInfo.value?.phase !== 'paused') return false
    return submit({ type: 'gamestate/vote_resume' })
  }

  return { voteInfo, voteCountdown, voteIsBusy, voteSuspended, pending, available,
    clearVoteState, applyVoteUpdate, sendVoteStart, sendVoteResponse, sendVoteResume }
}
