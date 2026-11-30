import { buildGuobiaoRoomPayload, createDefaultGuobiaoRoomConfig } from '../../utils/guobiaoRoomConfig.js'
import { buildRiichiRoomPayload, loadRiichiForm } from '../../utils/riichiRoomConfig.js'
import { buildHongqueRoomPayload, loadHongqueForm } from '../../utils/hongqueRoomConfig.js'
import { customRoomMode, customRoomModes } from './rankedQueues.js'

export { customRoomMode, customRoomModes }

const createTypes = {
  guobiao: 'room/create_GB_room', riichi: 'room/create_Riichi_room', qingque: 'room/create_Qingque_room',
  hongque: 'room/create_Hongque_room', sichuan: 'room/create_Sichuan_room',
}

export function customRoomDefaults(modeKey) {
  const mode = customRoomModes.find(item => item.key === modeKey)
  if (!mode) throw new Error('请选择支持的房间规则')
  if (mode.rule === 'guobiao') return { ...createDefaultGuobiaoRoomConfig(), tips: true }
  const form = {
    sub_rule: mode.subRule, room_name: '', password: '', game_round: mode.rule === 'qingque' ? 4 : 2,
    round_timer: 20, step_timer: 5, tips: true, allow_spectator: true, tourist_limit: false,
    count_tips: false, pointer_tips: true, tactical_call: true, claim_protection: mode.rule !== 'riichi',
  }
  if (mode.rule === 'riichi') loadRiichiForm(form, { sub_rule: mode.subRule })
  if (mode.rule === 'hongque') loadHongqueForm(form, { sub_rule: mode.subRule, game_round: 8 })
  if (mode.rule === 'qingque') form.unlimited_rounds = false
  if (mode.rule === 'sichuan') Object.assign(form, { blood_battle: mode.key !== 'sichuan_xueliu_exchange', hepai_limit: 0, custom_hepai_limit: false })
  return form
}

export function customRoomRequest(modeKey, form) {
  const mode = customRoomModes.find(item => item.key === modeKey)
  if (!mode || customRoomMode({ room_rule: mode.rule, sub_rule: form.sub_rule })?.key !== modeKey) {
    throw new Error('房间规则与所选玩法不一致')
  }
  if (!String(form.room_name || '').trim()) throw new Error('请填写房间名')
  let config
  if (mode.rule === 'guobiao') {
    config = buildGuobiaoRoomPayload({
      ...form, duplicate_key: form.sub_rule === 'guobiao/standard' ? form.duplicate_key : '',
    }).room_config
  } else if (mode.rule === 'riichi') {
    config = { ...buildRiichiRoomPayload(form).room_config, claim_protection: !!form.claim_protection }
  } else if (mode.rule === 'hongque') {
    config = buildHongqueRoomPayload(form).room_config
  } else {
    config = { ...form }
    if (mode.rule === 'sichuan') {
      config.blood_battle = mode.key !== 'sichuan_xueliu_exchange'
      config.hepai_limit = form.custom_hepai_limit ? form.hepai_limit : 0
      delete config.custom_hepai_limit
      if (!Number.isInteger(config.hepai_limit) || config.hepai_limit < 0 || config.hepai_limit > 64) {
        throw new Error('起和番须为 0–64 的整数')
      }
    }
  }
  const { room_name, game_round, round_timer, step_timer, password, ...settings } = config
  return {
    ...settings, type: createTypes[mode.rule], rule: mode.rule, sub_rule: form.sub_rule,
    roomname: room_name.trim(), password: String(form.password || ''),
    gameround: mode.rule === 'hongque' ? game_round / 4 : Number(game_round),
    roundTimerValue: Number(round_timer), stepTimerValue: Number(step_timer),
    count_tips: !!form.count_tips, pointer_tips: form.pointer_tips !== false, random_seed: 0,
  }
}
