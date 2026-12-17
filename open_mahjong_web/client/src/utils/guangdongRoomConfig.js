export const GUANGDONG_MIL_SUB_RULE = 'guangdong/mil2023'
export const GUANGDONG_DOUBLES = 'guangdong/mil2023-doubles'
export const GUANGDONG_STANDARD = 'guangdong/standard'
export const TUIDAO_SUB_RULE = 'guangdong/tuidao_mil2024'
export const guangdongProfiles = Object.freeze([
  { value: TUIDAO_SUB_RULE, label: '推倒和（MIL 2024，无癞子）', description: '136张，报听可选，头跳，32番封顶，另加2底分。未启用地方附录的万能牌等补则。', book: '推倒和麻将（推广）竞赛规则（试行2024版）.pdf' },
  { value: GUANGDONG_MIL_SUB_RULE, label: '广东麻将（MIL 2023，花鬼）', description: '140张，梅兰竹菊为鬼牌，留手不补花；不吃，不报听，头跳。至少2番，默认同时满足4分起和；自摸翻剩余牌墙前4张奖马，流局退杠分。', book: '广东麻将（推广）竞赛规则（试行2023版）.pdf' },
  { value: GUANGDONG_DOUBLES, label: '广东麻将（推广）2V2 双打', description: '四人两队，对家为队友，每盘八副。门清鸡和可点和或自摸，每队每副限一次。允许一炮多响，队友出鬼合计翻倍，无奖马。', book: '广东麻将（推广）竞赛规则2V2双打补充细则.pdf' },
  { value: GUANGDONG_STANDARD, label: '广东麻将（标准）', description: '广东麻将（标准）是在广东通行的麻将规则，有别于mil的报听，并且小和限自摸，大和可点炮。番数经过了基本的平衡性调整，如在测试中发现设计问题或有任何建议，可以联系规则制作人Pride（Q号1371135404），提交bug可在群906497522提交。', book: '广东麻将（标准）规则书.docx' },
])

export function loadGuangdongForm(form, config = {}) {
  form.sub_rule = config.sub_rule || form.sub_rule || TUIDAO_SUB_RULE
  form.require_minimum_score = config.detailed_config?.require_minimum_score !== false
  form.pingji_zimo_no_chow = config.detailed_config?.pingji_zimo_no_chow ?? false
  form.disable_discard_win = config.detailed_config?.disable_discard_win ?? false
  form.disable_ready = config.detailed_config?.disable_ready ?? false
  form.tactical_call = config.tactical_call ?? true
  form.horse_count = config.detailed_config?.horse_count ?? 0
  form.discard_multiplier = config.detailed_config?.discard_multiplier ?? 1
  form.allow_chicken_discard = config.detailed_config?.allow_chicken_discard ?? false
  form.allow_chow = config.detailed_config?.allow_chow ?? true
  return form
}

export function guangdongDetail(form) {
  const { disable_discard_win = false, disable_ready = false } = form
  if (form.sub_rule === GUANGDONG_STANDARD) {
    const { horse_count = 0, discard_multiplier = 1, allow_chicken_discard = false, allow_chow = true } = form
    if (![0, 1, 2].includes(horse_count) || ![1, 2].includes(discard_multiplier)
      || typeof disable_discard_win !== 'boolean' || typeof allow_chicken_discard !== 'boolean' || typeof allow_chow !== 'boolean') throw new Error('广东麻将（标准）详细设置无效')
    return { edition: 'guangdong-standard', horse_count, discard_multiplier, allow_chicken_discard, allow_chow, disable_discard_win }
  }
  if (form.sub_rule === TUIDAO_SUB_RULE) {
    const { pingji_zimo_no_chow = false } = form
    if (![pingji_zimo_no_chow, disable_discard_win, disable_ready].every(value => typeof value === 'boolean')) throw new Error('推倒和开关必须是布尔值')
    return { edition: 'mil-tuidao-2024-om1', fan_cap: 32, wildcards: false, pingji_zimo_no_chow, disable_discard_win, disable_ready }
  }
  if (form.sub_rule === GUANGDONG_DOUBLES) return { edition: 'mil-guangdong-2v2-2023', wildcards: true, minimum_fan: 2, minimum_score: 4, horse_count: 0, require_minimum_score: true }
  if (form.sub_rule !== GUANGDONG_MIL_SUB_RULE) throw new Error('请选择广东麻将子规则')
  if (typeof form.require_minimum_score !== 'boolean') throw new Error('4分起和开关必须是布尔值')
  return { edition: 'mil-guangdong-2023-om1', wildcards: true, minimum_fan: 2, minimum_score: 4, horse_count: 4, require_minimum_score: form.require_minimum_score }
}

export function buildGuangdongRoomPayload(form) {
  if (form.sub_rule === GUANGDONG_DOUBLES && ![2, 4].includes(form.game_round)) throw new Error('广东双打每盘八副')
  if (String(form.duplicate_key || '').trim()) throw new Error('复式房间仅支持国标麻将')
  if (typeof form.tactical_call !== 'boolean') throw new Error('战术鸣牌开关必须是布尔值')
  return {
    room_rule: 'guangdong', password: String(form.password || '').trim(),
    room_config: {
      room_name: String(form.room_name || '').trim(), sub_rule: form.sub_rule, game_round: form.game_round,
      round_timer: form.round_timer, step_timer: form.step_timer, tips: form.tips,
      tourist_limit: form.tourist_limit, allow_spectator: form.allow_spectator,
      tactical_call: form.sub_rule !== GUANGDONG_STANDARD && form.tactical_call,
      detailed_config: guangdongDetail(form),
    },
  }
}

export function guangdongRows(form) {
  const discardRow = { label: '禁止点炮和牌', value: form.disable_discard_win ? '开启' : '关闭' }
  if (form.sub_rule === GUANGDONG_STANDARD) return [discardRow]
  if (form.sub_rule === GUANGDONG_DOUBLES) return [{ label: '规则底本', value: 'MIL 广东推广 2V2 双打' }, { label: '鸡和', value: '仅限门清，每队每副一次' }]
  return form.sub_rule === GUANGDONG_MIL_SUB_RULE
    ? [{ label: '规则底本', value: 'MIL 2023 花鬼标准本' }, { label: '起和条件', value: form.require_minimum_score ? '至少2番，同时至少4分' : '至少2番' }, { label: '鬼牌', value: '梅兰竹菊留手，不补花' }, { label: '奖马', value: '自摸翻前4马，不足不补' }, { label: '战术鸣牌', value: form.tactical_call !== false ? '开启（抢断5秒，有机器人时自动关闭）' : '关闭' }]
    : [{ label: '规则底本', value: 'MIL 2024 无癞子标准本' }, { label: '封顶', value: '32番，另加2底分' },
      { label: '平鸡自摸禁吃', value: form.pingji_zimo_no_chow ? '开启（不能吃，鸡胡只能自摸）' : '关闭' },
      discardRow, { label: '禁止报听', value: form.disable_ready ? '开启' : '关闭' },
      { label: '战术鸣牌', value: form.tactical_call !== false ? '开启（有机器人时自动关闭）' : '关闭' }]
}
