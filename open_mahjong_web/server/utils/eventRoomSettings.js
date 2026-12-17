const { normalizeHongqueRoomConfig } = require('./hongqueRoomSettings');
const washizuCaptain = require('../../shared/washizuDoubles.json');
const { normalizeSceneSeed, normalizeTaiwanDetails, normalizeShangraoRoomConfig } = require('./eventRoomExtensions');
const { normalizeWuhanRoomConfig } = require('./wuhanRoomSettings');
const { randomUUID, createHash } = require('node:crypto');
const { normalizeGuizhouRoomConfig } = require('./guizhouRoomSettings');
const { normalizeYixingRoomConfig } = require('./yixingRoomSettings');
const { normalizeMalaysiaRoomConfig } = require('./malaysiaRoomSettings');
const { normalizeShenyangRoomConfig } = require('./shenyangRoomSettings');
const { normalizeNanjingRoomConfig } = require('./nanjingRoomSettings');
const { normalizeFuzhouRoomConfig } = require('./fuzhouRoomSettings');
const { normalizeWenzhouRoomConfig } = require('./wenzhouRoomSettings');
const { normalizeNanchangRoomConfig } = require('./nanchangRoomSettings');
const { normalizeDuocaiRoomConfig } = require('./duocaiRoomSettings');
const { normalizeNewChineseRoomConfig } = require('./newChineseRoomSettings');
const { normalizeBeijingRoomConfig } = require('./beijingRoomSettings');
const { normalizeHangzhouRoomConfig } = require('./hangzhouRoomSettings');
const { normalizeSingaporeRoomConfig } = require('./singaporeRoomSettings');
const { normalizeJiujiangRoomConfig } = require('./jiujiangRoomSettings');
const { normalizeHongzhongRoomConfig } = require('./hongzhongRoomSettings');
const { normalizeGuangdongDetails, GUANGDONG_SUB_RULES } = require('./guangdongRoomSettings');

const { normalizeChangchunRoomConfig } = require('./changchunRoomSettings');
const kansai = require('../../shared/riichiKansai.json');
const riichiRules = require('../../shared/riichiRuleOptions.json');

const MAX_PRESETS = 50;
// A v1 custom automatic setting may need one extra row during migration.
const MAX_STORED_PRESETS = MAX_PRESETS + 1;
const DEFAULT_SUB_RULES = Object.freeze({
  hongque: 'hongque/v1.6',
  new_chinese: 'new_chinese/standard',
  beijing: 'beijing/chipengti',
  duocai: 'duocai/guobiao',
  guobiao: 'guobiao/standard',
  qingque: 'qingque/standard',
  classical: 'classical/standard',
  riichi: 'riichi/standard',
  sichuan: 'sichuan/standard',
  changsha: 'changsha/classic_double_bird',
  taiwan: 'taiwan/standard',
  hongkong: 'hongkong/qingzhang',
  guangdong: 'guangdong/tuidao_mil2024',
  guizhou: 'guizhou/standard',
  yixing: 'yixing/standard',
  malaysia: 'malaysia/traditional84',
  shenyang: 'shenyang/mil2025',
  nanjing: 'nanjing/mil2024',
  fuzhou: 'fuzhou/standard',
  wuhan: 'wuhan/mil2025',
  wenzhou: 'wenzhou/mil2024',
  nanchang: 'nanchang/mil2026',
  hangzhou: 'hangzhou/mil2025',
  hongzhong: 'hongzhong/mil2024',
  singapore: 'singapore/spgg2024',
  jiujiang: 'jiujiang/standard',
  changchun: 'changchun/mil2024',
  shanxi: 'shanxi/mil2023',
  shangrao: 'shangrao/standard',
});
const GUOBIAO_SUB_RULES = new Set([
  'guobiao/sixteen', 'guobiao/standard', 'guobiao/xiaolin', 'guobiao/kshen', 'guobiao/lanshi',
  'guobiao/huahun', 'guobiao/four_jokers', 'guobiao/transparent', 'guobiao/transparent_realtime',
  'guobiao/blood_battle', 'guobiao/sanma',
]);
const has = (value, key) => Object.prototype.hasOwnProperty.call(value, key);
const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const isRevision = (value) => Number.isSafeInteger(value) && value >= 0;
const isId = (value) => typeof value === 'string' && /^[A-Za-z0-9][A-Za-z0-9_-]{0,79}$/.test(value);

class SettingsError extends Error {
  constructor(statusCode, message, data) {
    super(message);
    this.name = 'SettingsError';
    this.statusCode = statusCode;
    if (data !== undefined) this.data = data;
  }
}

const changshaOptions = require('../../shared/changshaRoomOptions.json');
const exchangeOptions = require('../../shared/changshaExchangeSixOptions.json');

function defaultConfig(rule = 'guobiao') {
  if (rule === 'shangrao') return normalizeShangraoRoomConfig({}, SettingsError);
  if (rule === 'hongque') return normalizeHongqueRoomConfig({}, SettingsError);
  if (rule === 'new_chinese') return normalizeNewChineseRoomConfig({}, SettingsError);
  if (rule === 'beijing') return normalizeBeijingRoomConfig({}, SettingsError);
  if (rule === 'duocai') return normalizeDuocaiRoomConfig({}, SettingsError);
  if (rule === 'wuhan') return normalizeWuhanRoomConfig({}, SettingsError);
  if (rule === 'guizhou') return normalizeGuizhouRoomConfig({}, SettingsError);
  if (rule === 'yixing') return normalizeYixingRoomConfig({}, SettingsError);
  if (rule === 'malaysia') return normalizeMalaysiaRoomConfig({}, SettingsError);
  if (rule === 'shenyang') return normalizeShenyangRoomConfig({}, SettingsError);
  if (rule === 'nanjing') return normalizeNanjingRoomConfig({}, SettingsError);
  if (rule === 'fuzhou') return normalizeFuzhouRoomConfig({}, SettingsError);
  if (rule === 'wenzhou') return normalizeWenzhouRoomConfig({}, SettingsError);
  if (rule === 'nanchang') return normalizeNanchangRoomConfig({}, SettingsError);
  if (rule === 'hangzhou') return normalizeHangzhouRoomConfig({}, SettingsError);
  if (rule === 'singapore') return normalizeSingaporeRoomConfig({}, SettingsError);
  if (rule === 'jiujiang') return normalizeJiujiangRoomConfig({}, SettingsError);
  if (rule === 'hongzhong') return normalizeHongzhongRoomConfig({}, SettingsError);
  if (rule === 'changchun') return normalizeChangchunRoomConfig({}, SettingsError);
  const common = {
    room_name: '',
    sub_rule: DEFAULT_SUB_RULES[rule],
    game_round: 4,
    round_timer: 20,
    step_timer: 5,
    tips: false,
    tourist_limit: false,
    allow_spectator: true,
    count_tips: false,
    pointer_tips: true,
  };
  if (rule === 'hongkong') return { ...common, detailed_config: { flowers: false, new13_full_shoot: true } };
  if (rule === 'guangdong') return { ...common, tactical_call: true, detailed_config: { edition: 'mil-tuidao-2024-om1', fan_cap: 32, wildcards: false } };
  if (rule === 'shanxi') return { ...common, detailed_config: { rule_version: 'mil-shanxi-2023-om1' } };
  if (rule === 'riichi') return { ...common, starting_score: 25000, hepai_limit: 1,
    red_dora: true, allow_kuikae: false, open_xiru: true, open_tobi: true,
    hepai_way: 'multi_ron', open_cuohe: false, claim_protection:false, detailed_config: {} };
  if (rule === 'sichuan') return { ...common, tactical_call:true, claim_protection:true, blood_battle:true, hepai_limit:0, real_time:false, tactical_grace_seconds:5, hide_moqie:false };
  if (rule === 'qingque') return { ...common, tactical_call:true, claim_protection:true };
  if (rule === 'taiwan') return { ...common, open_cuohe:false, cuohe_type:0, detailed_config:{} };
  if (rule === 'changsha') return { ...common, ...Object.fromEntries(Object.entries(changshaOptions).map(([key, option]) => [key, option.default])) };
  if (rule !== 'guobiao') return common;
  return {
    ...common,
    hepai_limit: 8,
    open_cuohe: false,
    cuohe_type: 0,
    tactical_call: true,
    claim_protection: true,
    use_flowers: true,
    tian_di_ren_he: false,
    jinluo_mode: false,
    jinluo_weather: 'dragon_pairs',
    joker_multi_wait: false,
    no_joker_bonus: "add8", black_flower_progressive: true,
  };
}

function normalizeRule(rule) {
  if (typeof rule !== 'string' || !has(DEFAULT_SUB_RULES, rule.trim())) {
    throw new SettingsError(400, '不支持的对局规则');
  }
  return rule.trim();
}

function integerField(config, key, min, max, label) {
  const value = config[key];
  if (!Number.isSafeInteger(value) || value < min || value > max) {
    throw new SettingsError(400, `${label}必须是 ${min}–${max} 之间的整数`);
  }
}

/** Persist only settings understood by the current room editor and game server. */
function normalizeRoomConfig(rule, raw) {
  if (!isObject(raw)) throw new SettingsError(400, '对局设置必须是对象');
  const { random_seed, ...ordinary } = raw;
  const seed = normalizeSceneSeed(random_seed, SettingsError);
  if (seed && ordinary.duplicate_key) throw new SettingsError(400, '场景复现与复式密钥不能同时使用');
  const config = normalizeBaseRoomConfig(rule, ordinary);
  if (config.duplicate_key) config.allow_spectator = false;
  if (seed) config.random_seed = seed;
  return config;
}

function normalizeBaseRoomConfig(rule, raw) {
  if (rule === 'shangrao') return normalizeShangraoRoomConfig(raw, SettingsError);
  if (rule === 'hongque') return normalizeHongqueRoomConfig(raw, SettingsError);
  if (rule === 'new_chinese') return normalizeNewChineseRoomConfig(raw, SettingsError);
  if (rule === 'beijing') return normalizeBeijingRoomConfig(raw, SettingsError);
  if (rule === 'duocai') return normalizeDuocaiRoomConfig(raw, SettingsError);
  if (rule === 'wuhan') return normalizeWuhanRoomConfig(raw, SettingsError);
  if (rule === 'guizhou') return normalizeGuizhouRoomConfig(raw, SettingsError);
  if (rule === 'yixing') return normalizeYixingRoomConfig(raw, SettingsError);
  if (rule === 'malaysia') return normalizeMalaysiaRoomConfig(raw, SettingsError);
  if (rule === 'shenyang') return normalizeShenyangRoomConfig(raw, SettingsError);
  if (rule === 'nanjing') return normalizeNanjingRoomConfig(raw, SettingsError);
  if (rule === 'fuzhou') return normalizeFuzhouRoomConfig(raw, SettingsError);
  if (rule === 'wenzhou') return normalizeWenzhouRoomConfig(raw, SettingsError);
  if (rule === 'nanchang') return normalizeNanchangRoomConfig(raw, SettingsError);
  if (rule === 'hangzhou') return normalizeHangzhouRoomConfig(raw, SettingsError);
  if (rule === 'singapore') return normalizeSingaporeRoomConfig(raw, SettingsError);
  if (rule === 'jiujiang') return normalizeJiujiangRoomConfig(raw, SettingsError);
  if (rule === 'hongzhong') return normalizeHongzhongRoomConfig(raw, SettingsError);
  if (rule === 'changchun') return normalizeChangchunRoomConfig(raw, SettingsError);
  if (!isObject(raw)) throw new SettingsError(400, '对局设置必须是对象');
  // Keep the accepted fields and switch validation in sync with each rule's defaults.
  const defaults = defaultConfig(rule);
  const allowed = [...Object.keys(defaults), 'duplicate_key', ...(rule === 'sichuan' ? ['wall_source', 'reuse_training_room', 'duplicate_round_count', 'duplicate_sync_mode', 'random_seed'] : []), ...(rule === 'changsha' ? ['exchange_selection_seconds', 'exchange_round_count'] : [])];
  for (const key of Object.keys(raw)) {
    if (!allowed.includes(key)) throw new SettingsError(400, `不支持的对局设置字段：${key}`);
  }
  const config = { ...defaults, ...raw };
  if (rule === 'changsha' && config.sub_rule === 'changsha/exchange_six') {
    Object.assign(config, exchangeOptions);
    if (!has(raw, 'exchange_selection_seconds')) config.exchange_selection_seconds = 30;
    integerField(config, 'exchange_selection_seconds', 10, 60, '换牌时间');
    if (has(raw, 'exchange_round_count')) {
      integerField(config, 'exchange_round_count', 1, 99, '换六张局数');
      config.game_round = [4, 8, 16].includes(config.exchange_round_count) ? config.exchange_round_count / 4 : 4;
    }
  } else if (rule === 'changsha' && has(raw, 'exchange_round_count')) {
    throw new SettingsError(400, '自定义局数仅支持换六张');
  }
  if (typeof config.room_name !== 'string' || config.room_name.trim().length > 128) {
    throw new SettingsError(400, '房间名必须是最多 128 字的文本');
  }
  config.room_name = config.room_name.trim();
  if (has(config, 'duplicate_key')) {
    if (typeof config.duplicate_key !== 'string' || (config.duplicate_key.trim() && !/^dup_[a-f0-9]{32}$/.test(config.duplicate_key.trim()))) {
      throw new SettingsError(400, '复式密钥格式不正确');
    }
    config.duplicate_key = config.duplicate_key.trim();
    if (!supportsWall(rule, config.sub_rule) && config.duplicate_key) {
      throw new SettingsError(400, '此入口的复式密钥仅支持国标标准、小林、K神、蓝十；川麻双打复式请在赛事或基地中成对创建');
    }
  }
  const validSubRule = rule === 'guobiao'
    ? GUOBIAO_SUB_RULES.has(config.sub_rule)
    : rule === 'changsha' ? ['changsha/classic_double_bird', 'changsha/exchange_six'].includes(config.sub_rule)
    : rule === 'riichi' ? ['riichi/standard', 'riichi/aotenjou', 'riichi/sanma', 'riichi/kansai', 'riichi/langyong', 'riichi/washizu', 'riichi/washizu_realtime', washizuCaptain.sub_rule].includes(config.sub_rule)
    : rule === 'sichuan' ? ['sichuan/standard', 'sichuan/xuezhan_exchange', 'sichuan/xueliu', 'sichuan/xueliu_exchange', 'sichuan/doubles', 'sichuan/xueliu_doubles', 'sichuan/doubles_duplicate', 'sichuan/xueliu_doubles_duplicate'].includes(config.sub_rule)
    : rule === 'hongkong' ? ['hongkong/qingzhang', 'hongkong/new13', 'hongkong/new16', 'hongkong/new13_gametower', 'hongkong/new13_lianhuise', 'hongkong/qingzhang_lianhuise'].includes(config.sub_rule)
      : rule === 'guangdong' ? GUANGDONG_SUB_RULES.includes(config.sub_rule) : config.sub_rule === DEFAULT_SUB_RULES[rule];
  if (!validSubRule) throw new SettingsError(400, '不支持的对局子规则');
  const duplicate = config.sub_rule === 'sichuan/doubles_duplicate' || config.sub_rule === 'sichuan/xueliu_doubles_duplicate';
  const doubles = config.sub_rule === 'sichuan/doubles' || config.sub_rule === 'sichuan/xueliu_doubles';
  if (rule === 'sichuan') {
    if (!has(raw, 'round_timer')) config.round_timer = duplicate ? 120 : doubles ? 30 : config.round_timer;
    if (!has(raw, 'step_timer')) config.step_timer = duplicate || doubles ? 10 : config.step_timer;
    if (!has(raw, 'pointer_tips') && duplicate) config.pointer_tips = false;
  }
  if (rule === 'taiwan') {
    config.detailed_config = normalizeTaiwanDetails(config.detailed_config, SettingsError);
    integerField(config, 'cuohe_type', 0, 1, '错和形式');
  }
  if (rule === 'sichuan') {
    integerField(config, 'hepai_limit', 0, 64, '起和番');
    if (!Number.isSafeInteger(config.tactical_grace_seconds) || ![3, 5, 8, 10, 15, 20].includes(config.tactical_grace_seconds)) throw new SettingsError(400, '第二等待时间必须为 3、5、8、10、15 或 20 秒');
    if (typeof config.real_time !== 'boolean') throw new SettingsError(400, '真实时间必须是布尔值');
    if (config.real_time && !duplicate) throw new SettingsError(400, '真实时间仅支持川麻双打复式');
    if (typeof config.hide_moqie !== 'boolean') throw new SettingsError(400, '不区分手摸切必须是布尔值');
    if (config.hide_moqie && config.sub_rule !== 'sichuan/doubles_duplicate') throw new SettingsError(400, '不区分手摸切仅支持川麻血战复式');
    if (!duplicate && config.tactical_grace_seconds !== 5) throw new SettingsError(400, '第二等待时间仅支持川麻双打复式');
    if (duplicate && config.wall_source !== undefined && !['training', 'key', 'seed', 'manual'].includes(config.wall_source)) throw new SettingsError(400, '牌山来源无效');
    if (duplicate && config.reuse_training_room !== undefined && typeof config.reuse_training_room !== 'boolean') throw new SettingsError(400, '重复使用必须是布尔值');
    if (duplicate && config.duplicate_sync_mode !== undefined && typeof config.duplicate_sync_mode !== 'boolean') throw new SettingsError(400, '复式同步模式必须是布尔值');
    if (duplicate && config.duplicate_round_count !== undefined && ![1, 4, 8, 12, 16].includes(config.duplicate_round_count)) throw new SettingsError(400, '复式副数必须为 1、4、8、12 或 16');
    if (config.sub_rule.includes('doubles')) config.blood_battle = !config.sub_rule.includes('xueliu');
    if (config.sub_rule === 'sichuan/xuezhan_exchange') config.blood_battle = true;
  }
  if (rule === 'shanxi') {
    const detail = has(raw, 'detailed_config') ? raw.detailed_config : {};
    if (!isObject(detail) || Object.keys(detail).some(key => key !== 'rule_version')
      || (has(detail, 'rule_version') && detail.rule_version !== 'mil-shanxi-2023-om1')) {
      throw new SettingsError(400, '山西麻将只支持 MIL 2023 标准规');
    }
    config.detailed_config = { rule_version: 'mil-shanxi-2023-om1' };
  }
  if (rule === 'hongkong') {
    const detail = has(raw, 'detailed_config') ? raw.detailed_config : {};
    const defaults = { new13_version: 'gametower', new13_full_shoot: true, self_draw_only: false, win_claim: 'default', dealer_mode: 'default', liability_twelve: true, liability_dragons: true, liability_kong: true, liability_limit: true };
    if (!isObject(detail) || Object.keys(detail).some(key => !['flowers', ...Object.keys(defaults)].includes(key))) {
      throw new SettingsError(400, '不支持的香港麻将设置');
    }
    const values = { ...defaults, ...detail };
    for (const key of ['flowers', 'new13_full_shoot', 'self_draw_only', 'liability_twelve', 'liability_dragons', 'liability_kong', 'liability_limit']) {
      if (has(values, key) && typeof values[key] !== 'boolean') throw new SettingsError(400, '香港麻将开关必须是布尔值');
    }
    for (const [key, choices] of Object.entries({ new13_version: ['gametower', 'lianhuise'], win_claim: ['default', 'head_bump', 'multiple'], dealer_mode: ['default', 'rotate', 'win_or_draw'] })) {
      if (!choices.includes(values[key])) throw new SettingsError(400, `无效的香港麻将设置：${key}`);
    }
    if (config.sub_rule === 'hongkong/new13_lianhuise') values.new13_version = 'lianhuise';
    if (config.sub_rule === 'hongkong/new13_gametower') values.new13_version = 'gametower';
    const lianhuise = config.sub_rule === 'hongkong/new13_lianhuise' || (config.sub_rule === 'hongkong/new13' && values.new13_version === 'lianhuise');
    if (['hongkong/new13', 'hongkong/new13_gametower'].includes(config.sub_rule) && !lianhuise && detail.flowers === true) throw new SettingsError(400, 'Wiki版本不使用花牌');
    values.flowers = ['hongkong/new16', 'hongkong/qingzhang_lianhuise'].includes(config.sub_rule) || (has(detail, 'flowers') ? detail.flowers : lianhuise);
    config.detailed_config = values;
  }
  if (rule === 'guangdong') {
    const detail = has(raw, 'detailed_config') ? raw.detailed_config : {};
    config.detailed_config = normalizeGuangdongDetails(config.sub_rule, detail, SettingsError);
    if (config.sub_rule === 'guangdong/standard') config.tactical_call = false;
  }
  if (config.sub_rule === 'guangdong/mil2023-doubles' && ![2, 4].includes(config.game_round)) throw new SettingsError(400, '广东双打每盘八副');
  integerField(config, 'game_round', 1, 4, '圈数');
  if (rule === 'changsha' && ![1, 2, 4].includes(config.game_round)) {
    throw new SettingsError(400, '长沙麻将圈数必须为 1、2 或 4');
  }
  if (rule === 'changsha') {
    if ([1, 3].includes(config.open_kong_replacement_count)) config.open_kong_replacement_count = 2;
    if (config.score_cap_type === 'none') config.score_cap_value = 0;
    for (const [key, option] of Object.entries(changshaOptions)) {
      if (key === 'score_cap_value' && config.score_cap_type === 'none') continue;
      if (option.values && !option.values.includes(config[key])) throw new SettingsError(400, `无效的长沙设置：${option.label}`);
      if (option.min !== undefined) integerField(config, key, option.min, option.max, option.label);
    }
  }
  integerField(config, 'round_timer', 0, 1000, '局时');
  integerField(config, 'step_timer', 0, 100, '步时');
  const booleanKeys = Object.keys(defaults).filter(key => typeof defaults[key] === 'boolean');
  if (rule === 'riichi' && config.sub_rule === 'riichi/kansai') {
    const detail = config.detailed_config;
    if (!isObject(detail) || Object.keys(detail).some(k => !['kansai_color', 'kansai_tile'].includes(k))) {
      throw new SettingsError(400, '无效的关西三人麻将配置');
    }
    const { kansai_color = 'blue', kansai_tile = 33 } = detail;
    if (!['blue', 'gold'].includes(kansai_color) || !Number.isInteger(kansai_tile) || !kansai.tiles[kansai_tile]) {
      throw new SettingsError(400, '无效的彩牌');
    }
    Object.assign(config, kansai.room, { detailed_config: { kansai_color, kansai_tile } });
  } else if (rule === 'riichi') {
    if (!has(raw, 'starting_score') && config.sub_rule === 'riichi/sanma') config.starting_score = 35000;
    if (!has(raw, 'starting_score') && config.sub_rule === 'riichi/langyong') config.starting_score = 50000;
    const aotenjou = config.sub_rule === 'riichi/aotenjou';
    if (!has(raw, 'starting_score') && aotenjou) config.starting_score = 120000;
    integerField(config, 'starting_score', 1000, aotenjou ? 500000000 : 1000000, '起始点数');
    if (config.starting_score % 100 !== 0) throw new SettingsError(400, '起始点数必须为 100 的倍数');
    integerField(config, 'hepai_limit', 1, 64, '起和番（不含宝牌）');
    const detail = config.detailed_config;
    if (!isObject(detail) || Object.keys(detail).some(key => !riichiRules.options.some(o => o.key === key))) {
      throw new SettingsError(400, '无效的日麻详细规则或起和线');
    }
    const sanma = config.sub_rule === 'riichi/sanma' ? riichiRules.presets.find(p => p.id === 'sanma_majsoul').values : {};
    config.detailed_config = Object.fromEntries(riichiRules.options.map(o => {
      const value = has(detail, o.key) ? detail[o.key] : (sanma[o.key] ?? o.default);
      if (!o.values.includes(value)) throw new SettingsError(400, `无效的日麻${o.label}`);
      return [o.key, value];
    }));
    if (config.sub_rule !== 'riichi/sanma' && (config.detailed_config.rank_points.startsWith('sanma_') || config.detailed_config.noten_penalty === 2000)) {
      throw new SettingsError(400, '三人顺位点和2000点不听罚符仅适用于三人立直');
    }
    if (config.sub_rule === 'riichi/sanma' && config.detailed_config.noten_penalty === 'fixed_gap_2000') {
      throw new SettingsError(400, '固定分差2000点不听罚符仅适用于四人立直');
    }
    if (!['multi_ron', 'three_ron_abort', 'head_bump'].includes(config.hepai_way)) throw new SettingsError(400, '无效的多家荣和方式');
    if (config.sub_rule === washizuCaptain.sub_rule) {
      Object.assign(config, washizuCaptain.room);
      Object.assign(config.detailed_config, washizuCaptain.detailed_config);
    }
    if (config.sub_rule.startsWith('riichi/washizu')) { config.red_dora=false; config.open_xiru=false; config.hepai_way='head_bump'; }
    if (config.sub_rule === 'riichi/langyong') config.allow_kuikae=true;
  }
  if (rule === 'guobiao') {
    integerField(config, 'hepai_limit', 1, 64, '起和番');
    integerField(config, 'cuohe_type', 0, 1, '错和形式');
  }
  for (const key of booleanKeys) {
    if (typeof config[key] !== 'boolean') throw new SettingsError(400, `${key}必须是布尔值`);
  }
  if (rule === 'guobiao' && config.sub_rule === 'guobiao/lanshi') config.use_flowers = false;
  if (rule === 'guobiao') {
    if (config.sub_rule === 'guobiao/blood_battle') Object.assign(config, { hepai_limit: 8, open_cuohe: false, cuohe_type: 0, tactical_call: false });
    if (!['add8', 'double', 'none'].includes(config.no_joker_bonus)) throw new SettingsError(400, '无癞子奖励必须为+8分、翻倍或不额外加分');
    if (!['dragon_pairs', 'seat_round_winds', 'terminal_pairs', 'all_simples', 'missing_suit', 'consecutive_pairs', 'same_rank_pairs', 'four_of_a_kind'].includes(config.jinluo_weather)) {
      throw new SettingsError(400, '请选择有效的金锣赛七对天气');
    }
    if (config.jinluo_mode) {
      if (config.sub_rule !== 'guobiao/standard') throw new SettingsError(400, '金锣赛仅适用于标准国标');
      config.hepai_limit = 8; config.open_cuohe = true; config.tian_di_ren_he = true;
    }
    if (config.sub_rule === 'guobiao/sixteen' && config.duplicate_key) throw new SettingsError(400, '国标十六张不能使用普通复式牌墙');
    if (config.sub_rule === 'guobiao/huahun') {
      config.hepai_limit = 8; config.use_flowers = true;
      if (config.duplicate_key) throw new SettingsError(400, '花混癞子不能使用普通复式牌墙');
    }
  }
  if (rule === 'guobiao' && !['guobiao/huahun', 'guobiao/four_jokers'].includes(config.sub_rule)) config.joker_multi_wait = false;
  if (config.tips && config.open_cuohe && !(rule === 'guobiao' && config.jinluo_mode)) {
    throw new SettingsError(400, '提示与错和不能同时开启');
  }
  if (rule === 'guobiao' && !config.open_cuohe) config.cuohe_type = 0;
  return config;
}

function defaultSnapshot() {
  return { room_rule: 'guobiao', room_config: defaultConfig(), preset_id: null };
}

function normalizeSnapshot(source, fallback = defaultSnapshot()) {
  if (!isObject(source)) throw new SettingsError(400, '对局设置必须是对象');
  const rule = normalizeRule(has(source, 'room_rule') ? source.room_rule : fallback.room_rule);
  const config = has(source, 'room_config')
    ? normalizeRoomConfig(rule, source.room_config)
    : normalizeRoomConfig(rule, rule === fallback.room_rule ? fallback.room_config : {});
  const reference = has(source, 'preset_id') ? source.preset_id : fallback.preset_id;
  if (reference != null && reference !== '' && !isId(reference)) {
    throw new SettingsError(400, '预设 ID 无效');
  }
  return { room_rule: rule, room_config: config, preset_id: reference || null };
}

function normalizeName(name) {
  if (typeof name !== 'string') throw new SettingsError(400, '请填写预设名称');
  const normalized = name.trim();
  if (!normalized || normalized.length > 40 || /[\u0000-\u001f\u007f]/.test(normalized)) {
    throw new SettingsError(400, '预设名称须为 1–40 字，不能包含换行或控制字符');
  }
  return normalized;
}

function readTimestamp(value) {
  if (typeof value !== 'string' || !value.trim()) return '';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '' : date.toISOString();
}

function sameConfig(left, right) {
  return left.room_rule === right.room_rule && JSON.stringify(left.room_config) === JSON.stringify(right.room_config);
}

function configFields(snapshot) {
  return { room_rule: snapshot.room_rule, room_config: { ...snapshot.room_config } };
}

function selectedSnapshot(settings, presetId) {
  if (presetId == null || presetId === '') return { ...configFields(settings.manual), preset_id: null, preset_name: '默认配置' };
  if (!isId(presetId)) throw new SettingsError(400, '预设 ID 无效');
  const preset = settings.presets.find((item) => item.preset_id === presetId);
  if (!preset) throw new SettingsError(400, '所选预设不存在，请重新选择');
  return { ...configFields(preset), preset_id: preset.preset_id, preset_name: preset.name };
}

function preserveLegacyAuto(settings, snapshot) {
  if (sameConfig(settings.manual, snapshot)) return null;
  const matching = settings.presets.find((preset) => preset.preset_id === snapshot.preset_id && sameConfig(preset, snapshot))
    || settings.presets.find((preset) => sameConfig(preset, snapshot));
  if (matching) return matching.preset_id;
  const digest = createHash('sha256').update(JSON.stringify(configFields(snapshot))).digest('hex').slice(0, 20);
  const baseId = `legacy-auto-${digest}`;
  let presetId = baseId;
  let suffix = 2;
  while (settings.presets.some((item) => item.preset_id === presetId)) presetId = `${baseId}-${suffix++}`;
  let name = '原自动匹配设置';
  suffix = 2;
  while (settings.presets.some((item) => item.name.toLowerCase() === name.toLowerCase())) name = `原自动匹配设置 ${suffix++}`;
  settings.presets.push({
    preset_id: presetId, name, ...configFields(snapshot), created_at: '', updated_at: '',
  });
  return presetId;
}

function supportsWall(rule, subRule) {
  return rule === 'guobiao' && ['guobiao/standard', 'guobiao/xiaolin', 'guobiao/kshen', 'guobiao/lanshi'].includes(subRule || DEFAULT_SUB_RULES.guobiao);
}

function hasRetiredDuplicate(snapshot) {
  return isObject(snapshot) && !supportsWall(snapshot.room_rule, snapshot.room_config?.sub_rule) && Boolean(snapshot.room_config?.duplicate_key);
}

function readStoredSnapshot(snapshot) {
  if (!isObject(snapshot) || supportsWall(snapshot.room_rule, snapshot.room_config?.sub_rule) || !isObject(snapshot.room_config)) return snapshot;
  const room_config = { ...snapshot.room_config };
  delete room_config.duplicate_key;
  return { ...snapshot, room_config };
}

/** Return a fresh canonical document; incomplete legacy rows retain safe defaults. */
function readRoomSettings(raw) {
  let source = raw;
  if (typeof source === 'string') {
    try { source = JSON.parse(source); } catch (_) { source = {}; }
  }
  if (!isObject(source)) source = {};
  const settings = {
    version: 2,
    revision: isRevision(source.revision) ? source.revision : 0,
    manual: defaultSnapshot(),
    auto_match: { enabled: false, ...defaultSnapshot(), updated_by: null },
    presets: [],
  };
  const ids = new Set();
  const names = new Set();
  for (const item of Array.isArray(source.presets) ? source.presets : []) {
    if (settings.presets.length === (source.version === 2 ? MAX_STORED_PRESETS : MAX_PRESETS)) break;
    if (!isObject(item) || !isId(item.preset_id) || ids.has(item.preset_id)) continue;
    try {
      const name = normalizeName(item.name);
      if (names.has(name.toLowerCase())) continue;
      const snapshot = normalizeSnapshot(readStoredSnapshot({ room_rule: item.room_rule, room_config: item.room_config }));
      settings.presets.push({
        preset_id: item.preset_id,
        name,
        room_rule: snapshot.room_rule,
        room_config: snapshot.room_config,
        created_at: readTimestamp(item.created_at),
        updated_at: readTimestamp(item.updated_at),
      });
      ids.add(item.preset_id);
      names.add(name.toLowerCase());
    } catch (_) { /* Discard unusable stored presets without exposing arbitrary fields. */ }
  }
  try { settings.manual = normalizeSnapshot({ ...readStoredSnapshot(source.manual || {}), preset_id: null }); } catch (_) { /* Keep defaults. */ }
  try {
    const auto = source.auto_match || {};
    let presetId = auto.preset_id || null;
    if (source.version !== 2) {
      // v1 allowed a detached auto snapshot. Make it a visible shared preset without changing its rules.
      presetId = isObject(source.auto_match) ? preserveLegacyAuto(settings, normalizeSnapshot(readStoredSnapshot(auto))) : null;
    }
    const snapshot = selectedSnapshot(settings, presetId);
    // An obsolete non-Guobiao duplicate default must not silently become a normal automatic table.
    const retiredDuplicateDefault = hasRetiredDuplicate(auto) || (!presetId && hasRetiredDuplicate(source.manual))
      || (Array.isArray(source.presets) && source.presets.some((item) => item?.preset_id === presetId && hasRetiredDuplicate(item)));
    settings.auto_match = {
      enabled: auto.enabled === true && !retiredDuplicateDefault,
      ...configFields(snapshot),
      preset_id: snapshot.preset_id,
      updated_by: Number.isSafeInteger(auto.updated_by) && auto.updated_by > 0 ? auto.updated_by : null,
    };
  } catch (_) {
    settings.auto_match = { enabled: false, ...configFields(settings.manual), preset_id: null, updated_by: null };
  }
  return settings;
}

function assertRevision(settings, revision) {
  if (!isRevision(revision) || revision !== settings.revision) {
    throw new SettingsError(409, '对局设置已更新，请确认最新设置后重试', settings);
  }
}

/** Resolve a confirmed table selection without changing the venue's default settings. */
function resolveRoomSelection(doc, { revision, preset_id = null } = {}) {
  const settings = readRoomSettings(doc);
  assertRevision(settings, revision);
  return { revision: settings.revision, ...selectedSnapshot(settings, preset_id) };
}

function normalizeSeatUserIds(userIds) {
  if (!Array.isArray(userIds) || userIds.length !== 4
    || userIds.some((id) => !Number.isSafeInteger(id) || id <= 0) || new Set(userIds).size !== 4) {
    throw new SettingsError(400, '请恰好选择 4 名不同的准备中玩家');
  }
  return [...userIds];
}

function updateAutoSnapshot(settings, userId) {
  const snapshot = selectedSnapshot(settings, settings.auto_match.preset_id);
  if (!sameConfig(snapshot, settings.auto_match)) {
    if (!Number.isSafeInteger(userId) || userId <= 0) throw new SettingsError(400, '缺少有效的操作管理员');
    settings.auto_match = { ...settings.auto_match, ...configFields(snapshot), updated_by: userId };
  }
}

function assertUniqueName(settings, name, exceptId) {
  if (settings.presets.some((preset) => preset.preset_id !== exceptId && preset.name.toLowerCase() === name.toLowerCase())) {
    throw new SettingsError(400, '预设名称已存在');
  }
}

function changeTimestamp(options) {
  const value = typeof options.now === 'function' ? options.now() : options.now;
  return new Date(value === undefined ? Date.now() : value).toISOString();
}

/** Apply one revision-checked mutation without sharing mutable settings with the input. */
function applyRoomSettingsChange(doc, { kind, body = {}, presetId, userId, eventStatus }, options = {}) {
  const settings = readRoomSettings(doc);
  assertRevision(settings, isObject(body) ? body.revision : undefined);
  if (settings.revision === Number.MAX_SAFE_INTEGER) throw new SettingsError(409, '对局设置版本超出范围', settings);
  let savedPresetId;
  if (kind === 'manual' || kind === 'auto') {
    if (kind === 'manual') {
      if (body.preset_id != null && body.preset_id !== '') throw new SettingsError(400, '默认配置不能引用预设，请直接修改默认配置');
      settings.manual = { ...normalizeSnapshot(body, settings.manual), preset_id: null };
    } else {
      if (has(body, 'room_rule') || has(body, 'room_config')) throw new SettingsError(400, '自动匹配请选择默认配置或已有预设');
      const current = settings.auto_match;
      const snapshot = selectedSnapshot(settings, has(body, 'preset_id') ? body.preset_id : current.preset_id);
      const enabled = has(body, 'enabled') ? body.enabled : current.enabled;
      if (typeof enabled !== 'boolean') throw new SettingsError(400, '自动匹配开关必须是布尔值');
      if (enabled && eventStatus !== 'active') throw new SettingsError(400, '仅已开启的赛事或基地可启用自动匹配');
      if (!Number.isSafeInteger(userId) || userId <= 0) throw new SettingsError(400, '缺少有效的操作管理员');
      settings.auto_match = { enabled, ...configFields(snapshot), preset_id: snapshot.preset_id, updated_by: userId };
    }
  } else if (kind === 'preset-create' || kind === 'preset-update') {
    const existing = kind === 'preset-update'
      ? settings.presets.find((preset) => preset.preset_id === presetId)
      : null;
    if (kind === 'preset-update' && !existing) throw new SettingsError(404, '预设不存在');
    if (!existing && settings.presets.length >= MAX_PRESETS) throw new SettingsError(400, '最多可创建 50 个对局设置预设');
    const name = normalizeName(has(body, 'name') ? body.name : existing?.name);
    assertUniqueName(settings, name, existing?.preset_id);
    const snapshot = normalizeSnapshot({
      ...(has(body, 'room_rule') ? { room_rule: body.room_rule } : {}),
      ...(has(body, 'room_config') ? { room_config: body.room_config } : {}),
    }, existing ? { ...existing, preset_id: null } : defaultSnapshot());
    const now = changeTimestamp(options);
    savedPresetId = existing?.preset_id || (typeof options.id === 'function' ? options.id() : options.id) || randomUUID();
    if (!isId(savedPresetId) || (!existing && settings.presets.some((preset) => preset.preset_id === savedPresetId))) {
      throw new SettingsError(409, '预设 ID 重复或无效，请重试');
    }
    const preset = {
      preset_id: savedPresetId,
      name,
      room_rule: snapshot.room_rule,
      room_config: snapshot.room_config,
      created_at: existing?.created_at || now,
      updated_at: now,
    };
    if (existing) settings.presets[settings.presets.indexOf(existing)] = preset;
    else settings.presets.push(preset);
  } else if (kind === 'preset-delete') {
    const index = settings.presets.findIndex((preset) => preset.preset_id === presetId);
    if (index === -1) throw new SettingsError(404, '预设不存在');
    if (settings.auto_match.preset_id === presetId) throw new SettingsError(400, '自动匹配正在使用该预设，请先切换到其他设置再删除');
    settings.presets.splice(index, 1);
  } else {
    throw new SettingsError(400, '不支持的对局设置操作');
  }
  updateAutoSnapshot(settings, userId);
  settings.revision += 1;
  return { settings, ...(savedPresetId ? { savedPresetId } : {}) };
}

module.exports = { readRoomSettings, applyRoomSettingsChange, resolveRoomSelection, normalizeSeatUserIds, SettingsError };
