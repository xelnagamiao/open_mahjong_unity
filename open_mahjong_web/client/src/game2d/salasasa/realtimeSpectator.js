const REQUEST_LIFETIME_MS = 10_000

function seatedGame(start, userId) {
  if (userId == null) return null
  const seats = start?.game_info?.players_info ?? start?.hongque_state?.players
  if (!seats?.some(seat => seat.user_id === userId)) return null
  return start.gamestate_id ?? start.game_info?.gamestate_id
}

// A game_start can arrive before the live page mounts or at the start of each new hand.
export function updateSpectatorRequests(requests, message, start, userId, now = performance.now()) {
  const gameId = seatedGame(start, userId)
  const type = message.type
  const closed = type === 'gamestate/closed' || type === 'gamestate/vote_end' || type.endsWith('/game_end')
  if (!gameId || (closed && (!message.gamestate_id || message.gamestate_id === gameId))) return []
  const remaining = requests.filter(request => request.gameId === gameId && request.expiresAt > now)
  const id = message.realtime_request_id
  if (!id) return remaining
  if (type === 'friend/realtime_request_revoked' || type === 'friend/realtime_request_respond_result') {
    return remaining.filter(request => request.id !== id)
  }
  if (type !== 'friend/realtime_request_incoming' || !message.success || message.realtime_gamestate_id !== gameId
      || remaining.some(request => request.id === id)) return remaining
  const expiresAt = (message.received_monotonic_ms ?? now) + REQUEST_LIFETIME_MS
  if (expiresAt <= now) return remaining
  const username = message.realtime_from_username || String(message.realtime_from_user_id ?? '')
  return [...remaining, { id, gameId, username, expiresAt }]
}

export function spectatorReply(request, accept, now = performance.now()) {
  if (!request || request.expiresAt <= now || typeof accept !== 'boolean') return null
  return { type: 'friend/respond_realtime', request_id: request.id, accept }
}
