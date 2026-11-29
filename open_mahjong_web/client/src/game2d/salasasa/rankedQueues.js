// Queue availability comes from match/queue_status (also exposed to guests over HTTP).
export const customRoomModes = [
  { key: 'guobiao', title: '国标麻将', rule: 'guobiao', subRule: 'guobiao/standard' },
  { key: 'riichi', title: '四人立直', rule: 'riichi', subRule: 'riichi/standard' },
  { key: 'riichi_sanma', title: '立直三麻', rule: 'riichi', subRule: 'riichi/sanma' },
  { key: 'qingque', title: '青雀', rule: 'qingque', subRule: 'qingque/standard' },
  { key: 'hongque', title: '虹雀', rule: 'hongque', subRule: 'hongque/v1.6' },
  { key: 'sichuan', title: '川麻血战', rule: 'sichuan', subRule: 'sichuan/standard' },
  { key: 'sichuan_xueliu_exchange', title: '川麻血流换三张', rule: 'sichuan', subRule: 'sichuan/xueliu_exchange' },
  { key: 'sichuan_doubles', title: '川双 · 血战 2V2', rule: 'sichuan', subRule: 'sichuan/doubles' },
]

export const guobiaoRoomVariants = ['guobiao/standard', 'guobiao/huahun', 'guobiao/four_jokers', 'guobiao/sixteen']

export function customRoomMode(room) {
  const rule = room?.room_rule
  const subRule = room?.sub_rule
  if (rule === 'guobiao' && guobiaoRoomVariants.includes(subRule || 'guobiao/standard')) return customRoomModes[0]
  return customRoomModes.find(mode => mode.rule === rule && (!subRule || subRule === mode.subRule)) ?? null
}
export const tierNames = { beginner: '初级场', intermediate: '中级场', advanced: '高级场', mcrpl: 'MCRPL', elo: 'Elo 匹配' }
const formats = { dongfeng: '东风局', banzhuang: '半庄', quanzhuang: '全庄', unlimited: '无固定时限', xuezhan: '半庄' }

export function rankedPools(status) {
  const groups = customRoomModes.map(({ key, title }) => ({ key, title, queues: [] }))
  for (const [queueKey, counts] of Object.entries(status)) {
    const parts = queueKey.split('_')
    const mode = parts.pop()
    const tier = parts.pop()
    const pool = groups.find(item => item.key === (parts.join('_') || 'guobiao'))
    if (!pool || !tierNames[tier] || !formats[mode]) continue
    const title = pool.key === 'hongque' ? (mode === 'banzhuang' ? '8 局战' : '16 局战') : formats[mode]
    const rounds = pool.key === 'guobiao' ? ({ dongfeng: '4 小局', banzhuang: '8 小局', quanzhuang: '16 小局' })[mode]
      : pool.key === 'sichuan_doubles' ? '双人组队' : pool.key === 'riichi_sanma' ? '三人' : '四人'
    pool.queues.push({ queueKey, tier, title, rounds, status: counts, label: [pool.title, tierNames[tier], title].join(' · ') })
  }
  return groups.filter(pool => pool.queues.length)
}

export function tableRule(type) {
  const [, rule] = String(type).split('/')
  return /^gamestate\/(guobiao|riichi|qingque|sichuan|hongque)\//.test(type) ? rule : null
}

export function isTableStart(message) {
  const rule = tableRule(message.type)
  if (!rule) return false
  const hongque = rule === 'hongque'
  const snapshot = hongque ? message.hongque_state : message.game_info
  if (!snapshot || !(message.type.endsWith('/game_start') || (hongque && message.type.endsWith('/reconnect')))) return false
  if (rule === 'guobiao' || snapshot.room_type === 'match') return true
  return snapshot.room_type === 'custom' && !!customRoomMode({ room_rule: rule, sub_rule: snapshot.sub_rule })
}
