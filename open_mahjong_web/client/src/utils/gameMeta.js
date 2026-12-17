import catalog from '../../../shared/statisticsRules.json' with { type: 'json' }

const CATALOG_RULE_LABELS = Object.fromEntries(catalog.rules.map(row => [row.rule, row.family_name]))
const CATALOG_SUB_RULE_LABELS = Object.fromEntries(catalog.rules.map(row => [row.sub_rule, row.stats_name]))

const ROOM_TYPE_LABELS = {
  custom: '自定义房',
  match: '排位匹配',
}

const RULE_LABELS = {
  hongque: '虹雀',
  new_chinese: '自定义规则',
  kawuxing: '卡五星麻将',
  beijing: '北京麻将（吃碰提）',
  duocai: '夺彩麻将',
  shenyang: '沈阳麻将',
  nanchang: '南昌麻将',
  shangrao: '上饶麻将',
  wuhan: '武汉麻将',
  singapore: '新加坡麻将',
  jiujiang: '九江麻将',
  guobiao: '国标',
  riichi: '立直',
  qingque: '青雀',
  classical: '古典',
  shanghai: '上海麻将',
  sichuan: '四川',
}

const SUB_RULE_LABELS = {
  'hongque/w-v1.0': '虹雀 W（v1.0）',
  'new_chinese/standard': '新中式麻将',
  'new_chinese/four_seas': '四海麻将',
  'new_chinese/sanhua': '散花天才麻将',
  'xiangshan/standard': '象山麻将',
  'kawuxing/standard': '卡五星麻将（四人）',
  'kawuxing/three_player': '卡五星麻将（三人）',
  'beijing/chipengti': '北京麻将（吃碰提）',
  'duocai/guobiao': '夺彩·国标',
  'duocai/riichi': '夺彩·立直',
  'shenyang/mil2025': '沈阳麻将（MIL 2025）',
  'nanchang/standard': '南昌麻将（标准）',
  'nanchang/mil2026': '南昌麻将（MIL 2026 四人单打）',
  'nanchang/new': '南昌麻将（新建）',
  'shangrao/standard': '上饶麻将',
  'wuhan/mil2025': '武汉麻将（MIL 2025）',
  'singapore/spgg2024': '新加坡麻将',
  'jiujiang/standard': '九江麻将',
  'shanghai/lajihe': '上海垃圾和',
  'guobiao/standard': '国标麻将(标准)',
  'guobiao/xiaolin': '国标麻将(小林改)',
  'guobiao/kshen': 'K神麻将',
  'guobiao/lanshi': '国标麻将(蓝十改)',
  'guobiao/transparent': '透明国标麻将',
  'guobiao/transparent_realtime': '国标透明（实时手牌）',
  'guobiao/huahun': '国标（花混癞子）',
  'guobiao/sixteen': '国标麻将（十六张）',
  'guobiao/four_jokers': '国标麻将(四癞子)',
  'qingque/standard': '青雀',
  'classical/standard': '古典麻雀',
  'sichuan/standard': '四川麻将(血战到底)',
  'sichuan/xuezhan_exchange': '血战到底·换三张',
  'guangdong/mil2023-doubles': '广东麻将（推广）2V2 双打',
  'guangdong/standard': '广东麻将（标准）',
  'sichuan/doubles': '血战双打·2V2', 'sichuan/xueliu_doubles': '血流双打·2V2',
  'riichi/standard': '立直麻将(标准)',
}

export function formatRoomType(roomType) {
  if (!roomType) return '-'
  return ROOM_TYPE_LABELS[roomType] || roomType
}

export function formatRule(rule) {
  if (!rule) return '-'
  return RULE_LABELS[rule] || CATALOG_RULE_LABELS[rule] || rule
}

export function formatSubRule(subRule) {
  if (!subRule) return '-'
  return SUB_RULE_LABELS[subRule] || CATALOG_SUB_RULE_LABELS[subRule] || subRule
}

export function pickGameMeta(players = []) {
  const first = players[0] || {}
  return {
    room_type: first.room_type || '',
    rule: first.rule || '',
    sub_rule: first.sub_rule || '',
    match_type: first.match_type || '',
  }
}
