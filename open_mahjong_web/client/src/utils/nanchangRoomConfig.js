export const NANCHANG_RULE = 'nanchang'
export const NANCHANG_SUB_RULE = 'nanchang/mil2026'
export const NANCHANG_STANDARD = 'nanchang/standard'
export const NANCHANG_NEW = 'nanchang/new'
export const NANCHANG_VERSION = 'mil-nanchang-2026'
export const NANCHANG_DESCRIPTION = "MIL《南昌麻将（推广）竞赛规则（试行2026版）》四人单打：136张，正副精万能牌，字牌可吃，支持十三烂、七对、精吊、德国及冲关、霸王精。1番起和、6番封顶，精分、杠分、和牌分分别结算。"
export const NANCHANG_NEW_DESCRIPTION = "新建麻将在南昌基本麻将的基础上去掉精牌功能，不含精吊、德国和其他精牌牌型。只可碰、杠，不可吃，可点炮或自摸和。平和、小七对、大七对、十三烂和七星烂按算子表结算，底分2子起，底子乘牌型倍分；庄家、自摸、抢杠、杠开分别翻倍，平和单家封顶16子，天和、地和固定20子。暗杠奖励2子，明杠奖励1子。"
export const NANCHANG_STANDARD_DESCRIPTION = '《南昌麻将地方规则》是有花有清香月有阴根据地方实际玩法结合MIL《南昌麻将竞赛规则》改良的规则，根据本地人的习惯，调整为按顺序上庄，可连庄，允许平和，无封顶限制，无飘精加番。天和精吊是指天和，且手牌中存在一张精牌，在去除该牌后手牌符合精吊牌型的要求。如对本规则感兴趣或有任何建议都可以添加906497522官方群进行交流讨论。可选上下翻精、埋地雷和同一首歌。'

export function loadNanchangForm(form, config = {}) {
  form.sub_rule = [NANCHANG_STANDARD,NANCHANG_NEW].includes(config.sub_rule) ? config.sub_rule : NANCHANG_SUB_RULE
  for (const [key, fallback] of Object.entries({
    game_round: 4, round_timer: 20, step_timer: 5, tips: true,
    count_tips: false, pointer_tips: true, tactical_call: true, tourist_limit: false, allow_spectator: true,
    upper_lower_jing: false, buried_mine: false, same_song: false,
  })) form[key] = config[key] ?? config.detailed_config?.[key] ?? fallback
  return form
}

export function buildNanchangRoomPayload(form) {
  const integer = (key, low, high, label) => {
    const value = form[key]
    if (!Number.isInteger(value) || value < low || value > high) throw new Error(`${label}须为 ${low}–${high} 之间的整数`)
    return value
  }
  const boolean = (key, fallback) => {
    const value = form[key] ?? fallback
    if (typeof value !== 'boolean') throw new Error(`${key}须为开关值`)
    return value
  }
  const standard = form.sub_rule === NANCHANG_STANDARD
  const newRule = form.sub_rule === NANCHANG_NEW
  if (!standard && !newRule && form.sub_rule !== NANCHANG_SUB_RULE) throw new Error('不支持的南昌麻将子规则')
  if (String(form.duplicate_key || '').trim()) throw new Error('复式房间仅支持国标麻将')
  const room_name = String(form.room_name || '').trim()
  return {
    room_rule: NANCHANG_RULE, password: String(form.password || '').trim(),
    room_config: {
      ...(room_name ? { room_name } : {}), sub_rule: form.sub_rule,
      game_round: standard ? 4 : integer('game_round', 1, 4, '圈数'),
      round_timer: integer('round_timer', 0, 1000, '局时'), step_timer: integer('step_timer', 0, 100, '步时'),
      tips: boolean('tips', true), count_tips: boolean('count_tips', false), pointer_tips: boolean('pointer_tips', true),
      tourist_limit: boolean('tourist_limit', false), allow_spectator: boolean('allow_spectator', true),
      use_flowers: false, open_cuohe: false, tactical_call: boolean('tactical_call', true), claim_protection: false, tian_di_ren_he: false,
      detailed_config: {
        rule_version: newRule ? 'nanchang-new' : standard ? 'nanchang-standard' : NANCHANG_VERSION,
        ...(newRule ? {} : {
          ...(boolean('buried_mine', false) ? { upper_lower_jing: true, buried_mine: true } : {}),
          ...(boolean('upper_lower_jing', false) ? { upper_lower_jing: true } : {}),
          ...(boolean('same_song', false) ? { same_song: true } : {}),
        }),
      },
    },
  }
}
