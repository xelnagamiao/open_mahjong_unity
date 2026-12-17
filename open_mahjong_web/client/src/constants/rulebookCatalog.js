import displayCatalog from '../../../shared/ruleDisplayCatalog.json' with { type: 'json' }

// Unity CreateRoomRuleTextConfigCatalog includes rules unavailable in event rooms.
const roomOrder = [
  'guobiao', 'riichi', 'qingque', 'sichuan', 'changsha', 'taiwan',
  'classical', 'hongkong', 'shanghai', 'hongque', 'zhongyong', 'guizhou',
  'yixing', 'shanxi', 'hangzhou', 'hongzhong', 'guangdong', 'changchun',
  'jiujiang', 'nanjing', 'malaysia', 'shenyang', 'wenzhou', 'wuhan',
  'nanchang', 'shangrao', 'duocai', 'beijing', 'fuzhou', 'singapore',
  'vietnamese', 'filipino', 'xiangshan', 'kawuxing', 'free', 'new_chinese',
]

const roomLabels = {
  'shangrao/standard': '飞宝麻将',
  'fuzhou/standard': '福州十六张',
  'kawuxing/standard': '四人制',
  'kawuxing/three_player': '三人制',
}

const groups = new Map(displayCatalog.rules.map(group => [group.rule, group]))
export const rulebookGroups = roomOrder.map(rule => {
  const group = groups.get(rule)
  return {
    rule,
    label: rule === 'beijing' ? '北京麻将' : group.label,
    subRules: group.subRules.map(sub => ({
      ...sub,
      label: roomLabels[sub.sub_rule] ?? sub.label,
    })),
  }
})
