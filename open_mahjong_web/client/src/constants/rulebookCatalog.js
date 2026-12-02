import eventRoomCatalog from '../../../shared/eventRoomCatalog.json' with { type: 'json' }
import displayCatalog from '../../../shared/ruleDisplayCatalog.json' with { type: 'json' }

// The event room selector follows the Unity lobby order but only offers a subset.
// Insert the remaining lobby families before their next event room option.
const additionalRulesBefore = {
  hongque: ['shanghai'],
  guizhou: ['zhongyong', 'free'],
  new_chinese: ['vietnamese', 'filipino'],
}
const eventRules = eventRoomCatalog.rules.map(option => option.value)
const roomOrder = eventRules.flatMap(rule => [
  ...(additionalRulesBefore[rule] ?? []).filter(id => !eventRules.includes(id)),
  rule,
])
const positions = new Map(roomOrder.map((rule, index) => [rule, index]))
const positionOf = group => positions.get(group.rule) ?? roomOrder.length

export const rulebookGroups = displayCatalog.rules
  .map(group => group.rule === 'beijing' ? { ...group, label: '北京麻将' } : group)
  .sort((left, right) => positionOf(left) - positionOf(right))
