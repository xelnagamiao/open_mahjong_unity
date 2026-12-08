const exchangeRules = new Set([
  'sichuan/xuezhan_exchange', 'sichuan/xueliu_exchange',
  'sichuan/xueliu_doubles', 'sichuan/xueliu_doubles_duplicate',
])
const seats = [0, 1, 2, 3]
const seatNames = ['东', '南', '西', '北']

export function usesSichuanDingque(detail) {
  if ((detail?.record?.game_title?.rule || detail?.rule) !== 'sichuan') return false
  const rule = detail.record?.game_title?.sub_rule || detail.sub_rule || 'sichuan/standard'
  return rule === 'sichuan/standard' || exchangeRules.has(rule)
}

export function recordedDingque(round, seat) {
  const suit = round?.dingque_suits?.[seat]
  return suit === 1 || suit === 2 || suit === 3 ? suit : -1
}

function removeTiles(hand, tiles) {
  const rest = [...hand]
  for (const tile of tiles) {
    const index = rest.indexOf(tile)
    if (index < 0) return null
    rest.splice(index, 1)
  }
  return rest
}

export function sichuanOpeningFrames(detail, round) {
  if (!round || !usesSichuanDingque(detail)) return []
  const frames = seats.some(seat => recordedDingque(round, seat) > 0) ? [{ label: '选定缺' }] : []
  const rule = detail.record?.game_title?.sub_rule || detail.sub_rule
  const direction = round.xueliu_exchange_direction
  const outgoing = seats.map(seat => round.xueliu_throw_tiles?.[seat])
  const after = seats.map(seat => round[`p${seat}_tiles`])
  if (!exchangeRules.has(rule) || ![1, 2, 3].includes(direction) ||
    outgoing.some(tiles => !Array.isArray(tiles) || tiles.length !== 3 ||
      tiles.some(tile => !Number.isInteger(tile) || tile < 11 || tile > 39 || tile % 10 === 0 ||
        Math.floor(tile / 10) !== Math.floor(tiles[0] / 10))) ||
    after.some(hand => !Array.isArray(hand))) return frames

  const before = seats.map(seat => {
    const retained = removeTiles(after[seat], outgoing[(seat - direction + 4) % 4])
    if (!retained) return null
    const restored = [...retained, ...outgoing[seat]]
    const recorded = round.exchange_start_hands?.[seat]
    if (recorded == null) return restored
    return Array.isArray(recorded) && recorded.length === restored.length &&
      removeTiles(recorded, restored)?.length === 0 ? recorded : null
  })
  if (before.some(hand => !hand)) return frames
  const teams = rule === 'sichuan/xueliu_doubles' || rule === 'sichuan/xueliu_doubles_duplicate'
  const first = (Math.max(1, round.current_round || round.round_index || 1) - 1) % 4
  const groups = teams ? round.xueliu_exchange_groups ??
    [[first, (first + 1) % 4], [(first + 2) % 4, (first + 3) % 4]] : [seats]
  if (!Array.isArray(groups) || groups.some(group => !Array.isArray(group) || group.length !== (teams ? 2 : 4)) ||
    new Set(groups.flat()).size !== 4 || groups.flat().some(seat => !seats.includes(seat)) ||
    groups.flat().length !== 4) return frames
  const exchange = groups.map((group, index) => ({
    label: teams ? `第${index + 1}组换三张` : '换三张',
    hands: before,
    transfers: group.map(from => ({
      from, to: (from + direction) % 4, tiles: outgoing[from],
      label: `${seatNames[from]} → ${seatNames[(from + direction) % 4]}`,
    })),
  }))
  const dice = round.exchange_dice
  return [
    { label: '换牌前', hands: before },
    ...(Array.isArray(dice) && dice.length === 2 && dice.every(value => [1, 2, 3, 4, 5, 6].includes(value))
      ? [{ label: `掷骰 ${dice.join('、')}`, hands: before }] : []),
    ...exchange,
    ...(frames.length ? frames : [{ label: '换牌后' }]),
  ]
}

export function sichuanOpeningAt(detail, round, node) {
  if (node >= 0) return null
  const frames = sichuanOpeningFrames(detail, round)
  return frames[Math.max(0, frames.length + node)] ?? null
}
