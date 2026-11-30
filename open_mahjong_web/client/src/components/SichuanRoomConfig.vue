<template>
  <div>
    <el-form-item label="四川子规则" class="room-sub-rule-field">
      <el-select v-model="form.sub_rule" aria-label="四川子规则">
        <el-option label="四川麻将（血战到底）" value="sichuan/standard" />
        <el-option label="血战到底·换三张" value="sichuan/xuezhan_exchange" />
        <el-option label="血流成河·弃三张" value="sichuan/xueliu" />
        <el-option label="血流成河·换三张" value="sichuan/xueliu_exchange" />
        <el-option label="血战双打·2V2" value="sichuan/doubles" />
        <el-option label="血流双打·2V2" value="sichuan/xueliu_doubles" />
        <el-option v-if="allowPaired" label="血战双打复式" value="sichuan/doubles_duplicate" />
        <el-option v-if="allowPaired" label="血流双打复式" value="sichuan/xueliu_doubles_duplicate" />
      </el-select>
    </el-form-item>
    <RoomTimerFields :form="form" />
    <SichuanHepaiLimitField :form="form" />
    <el-form-item v-if="isDuplicate" label="真实时间">
      <el-switch v-model="form.real_time" aria-label="真实时间" />
    </el-form-item>
    <el-form-item v-if="isDoublesDuplicate" label="不区分手摸切">
      <el-switch v-model="form.hide_moqie" aria-label="不区分手摸切" />
      <p class="room-option-hint">不区分手摸切：开启以后所有出牌都按照手切的方式来出牌，用以模拟线下复式比赛使用高台，无法区分手摸切的情形。</p>
    </el-form-item>
    <el-form-item v-if="isDuplicate && form.real_time" label="第二等待时间（秒）">
      <el-select v-model="form.tactical_grace_seconds" aria-label="第二等待时间（秒）">
        <el-option v-for="seconds in [3, 5, 8, 10, 15, 20]" :key="seconds" :label="String(seconds)" :value="seconds" />
      </el-select>
    </el-form-item>
    <el-form-item label="战术鸣牌">
      <el-switch v-model="form.tactical_call" aria-label="战术鸣牌" />
    </el-form-item>
    <el-form-item v-if="!isSichuanDuplicate(form.sub_rule)" label="每盘副数">
      <el-select v-model="form.game_round" aria-label="每盘副数">
        <el-option v-for="n in 4" :key="n" :label="`${n * 4} 副`" :value="n" />
      </el-select>
    </el-form-item>
    <el-alert v-if="form.sub_rule === 'sichuan/xueliu_doubles'" type="info" :closable="false"
      title="四川麻将（血流成河·双打）四位玩家分为两人一队，队友之间分别作为对家入座。按先后顺序和队友换三张，后换的玩家能知道先换的玩家给出的花色；定缺后可控猪，胡牌仍须清缺。和牌的时候只收对面的分数，暗杠共收4分；胡后对手点炮必胡、队友可过。牌墙摸完查叫，花猪每名对手至少32分；队分相同加副。" />
    <el-alert v-if="form.sub_rule === 'sichuan/doubles'" type="info" :closable="false"
      title="四川麻将（血战到底·双打）四位玩家分为两人一队，队友之间分别作为对家入座。不定缺、无顺和，和牌时缺一门；同队两人均和牌则结束本副，这种情况下不查叫和花猪。对局结束后按两队总分比对副分，计算IMP（盘分），同分则各计0.5盘分" />
  </div>
</template>
<script setup>
import SichuanHepaiLimitField from '@/components/SichuanHepaiLimitField.vue'
import { computed, watch } from 'vue'
import RoomTimerFields from '@/components/RoomTimerFields.vue'
import { isSichuanDuplicate } from '@/utils/sichuanDuplicate'
const props = defineProps({ form: { type: Object, required: true }, allowPaired: Boolean })
const isDuplicate = computed(() => isSichuanDuplicate(props.form.sub_rule))
const isDoublesDuplicate = computed(() => props.form.sub_rule === 'sichuan/doubles_duplicate')
let previousSubRule = props.form.sub_rule
watch(() => props.form.sub_rule, value => {
  if (!['sichuan/standard', 'sichuan/xuezhan_exchange', 'sichuan/xueliu', 'sichuan/xueliu_exchange', 'sichuan/doubles', 'sichuan/xueliu_doubles'].includes(value) && !(props.allowPaired && isSichuanDuplicate(value))) props.form.sub_rule = 'sichuan/standard'
  if (value !== previousSubRule && isSichuanDuplicate(value)) {
    props.form.round_timer = 120
    props.form.step_timer = 10
    props.form.pointer_tips = false
    props.form.real_time = false
    props.form.hide_moqie = false
    props.form.tactical_grace_seconds = 5
  } else if (value !== previousSubRule && (value === 'sichuan/doubles' || value === 'sichuan/xueliu_doubles')) {
    props.form.round_timer = 30
    props.form.step_timer = 10
    props.form.hide_moqie = false
  } else if (value !== previousSubRule) {
    props.form.hide_moqie = false
  }
  previousSubRule = value
}, { immediate: true })
</script>
