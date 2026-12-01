import catalog from '../../../shared/statisticsRules.json' with { type: 'json' };
export const STATISTICS_RULES = catalog.rules.filter(row => row.basic_stats);
export const STATISTIC_VALUE_UNITS = catalog.stat_value_units;
const canonicalKey = key => key;
export const statisticsSelection = key => STATISTICS_RULES.find(row => row.key === canonicalKey(key) || row.sub_rule === key);
export function statisticsFanDictionary(key, dictionaries) {
  const definition = statisticsSelection(key);
  if (!definition?.fan_stats) return null;
  // Older servers key fan names by fan_key; prefer the exact subrule on newer servers.
  return dictionaries?.[definition.sub_rule] ?? dictionaries?.[definition.fan_key] ?? null;
}
export const statisticRuleKey = row => row.sub_rule
  ? statisticsSelection(row.sub_rule)?.key
  : statisticsSelection(row.rule)?.key;

export function statisticsGameType(key, mode) {
  if (statisticsSelection(key)?.rule === 'qingque' && mode === 'unlimited/4_rank') return 'unlimited';
  const customHands = /^([1-9][0-9]*)h\/4(?:_rank)?$/.exec(String(mode || ''));
  if (customHands) return `hands${customHands[1]}`;
  const hongque = statisticsSelection(key)?.rule === 'hongque';
  const length = Number.parseInt(mode, 10);
  if (hongque || statisticsSelection(key)?.key === 'sanhua') return [4,8,12,16].includes(length) ? `hands${length}` : null;
  return ({1:'dongfeng',2:'banzhuang',3:'xifeng',4:'quanzhuang'})[length] || null;
}

export function statisticsModeLabel(key, mode) {
  if (!mode) return '-';
  const type = statisticsGameType(key, mode);
  if (type === 'unlimited') return '无固定时限';
  if (type?.startsWith('hands') && statisticsSelection(key)?.key === 'sanhua') return `${type.slice(5)}副`;
  if (type?.startsWith('hands')) return `${type.slice(5)}局`;
  return ({dongfeng:'东风战',banzhuang:'半庄战',xifeng:'东西战',quanzhuang:'全庄战'})[type] || mode;
}
