export function roomCapacity(room) {
  return room.max_player || (['riichi/sanma', 'riichi/kansai'].includes(room.sub_rule) ? 3 : 4)
}

export function canStartCustomRoom(room, userId) {
  if (!room || room.is_game_running) return false
  const players = room.player_list || []
  const host = Number(room.host_user_id ?? players[0])
  if (host !== Number(userId) || players.length !== roomCapacity(room)) return false
  if (room.sub_rule === 'sichuan/doubles') {
    const teams = room.team_by_seat || []
    if (![0, 1].every(team => teams.filter(value => value === team).length === 2)) return false
  }
  const ready = (room.ready_list || []).map(Number)
  return players.map(Number).every(id => id === host || id <= 10 || ready.includes(id))
}

export function roomRosterRequest(type, room, fields = {}) {
  const message = { type, room_id: String(room.room_id), ...fields }
  if (room.sub_rule === 'sichuan/doubles') message.roster_revision = room.roster_revision
  return message
}
