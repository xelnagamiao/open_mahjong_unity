const TUIDAO = 'guangdong/tuidao_mil2024';
const MIL2023 = 'guangdong/mil2023';
const DOUBLES = 'guangdong/mil2023-doubles';
const STANDARD = 'guangdong/standard';
const has = (value, key) => Object.prototype.hasOwnProperty.call(value, key);

function normalizeGuangdongDetails(subRule, detail = {}, SettingsError = Error) {
  const fail = message => { throw new SettingsError(400, message); };
  if (!detail || typeof detail !== 'object' || Array.isArray(detail)) fail('广东麻将详细设置必须是对象');
  if (subRule === STANDARD) {
    const defaults = { edition: 'guangdong-standard', horse_count: 0, discard_multiplier: 1, allow_chicken_discard: false, allow_chow: true, disable_discard_win: false };
    if (Object.keys(detail).some(key => !has(defaults, key) || typeof detail[key] !== typeof defaults[key])) fail('广东麻将（标准）详细设置无效');
    const settings = { ...defaults, ...detail };
    if (settings.edition !== defaults.edition || ![0, 1, 2].includes(settings.horse_count) || ![1, 2].includes(settings.discard_multiplier)) {
      fail('广东麻将（标准）版本、买马数或点炮倍率不正确');
    }
    return settings;
  }
  const fixed = subRule === TUIDAO
    ? { edition: 'mil-tuidao-2024-om1', fan_cap: 32, wildcards: false }
    : subRule === MIL2023
      ? { edition: 'mil-guangdong-2023-om1', wildcards: true, minimum_fan: 2, minimum_score: 4, horse_count: 4 }
      : subRule === DOUBLES ? { edition: 'mil-guangdong-2v2-2023', wildcards: true, minimum_fan: 2, minimum_score: 4, horse_count: 0, require_minimum_score: true } : null;
  if (!fixed) fail('不支持的广东麻将子规则');
  for (const [key, value] of Object.entries(detail)) {
    if (subRule === MIL2023 && key === 'require_minimum_score') {
      if (typeof value !== 'boolean') fail('4分起和开关必须是布尔值');
    } else if (subRule === TUIDAO && ['pingji_zimo_no_chow', 'disable_discard_win', 'disable_ready'].includes(key)) {
      if (typeof value !== 'boolean') fail('推倒和开关必须是布尔值');
    } else if (!has(fixed, key) || value !== fixed[key]) {
      fail('广东麻将固定规则项不能覆盖，请选择对应子规则');
    }
  }
  if (subRule === DOUBLES) return fixed;
  return subRule === MIL2023 ? { ...fixed, require_minimum_score: detail.require_minimum_score ?? true }
    : { ...fixed, pingji_zimo_no_chow: false, disable_discard_win: false, disable_ready: false, ...detail };
}

module.exports = { normalizeGuangdongDetails, GUANGDONG_SUB_RULES: Object.freeze([TUIDAO, MIL2023, DOUBLES, STANDARD]) };
