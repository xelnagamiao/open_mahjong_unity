<template>
  <div class="tuidao-settings">
    <el-form-item label="子规则" class="room-sub-rule-field">
      <el-select v-model="form.sub_rule"><el-option v-for="profile in guangdongProfiles" :key="profile.value" :label="profile.label" :value="profile.value" /></el-select>
    </el-form-item>
    <p v-if="selectedProfile.description" class="source">{{ selectedProfile.description }}</p>
    <div class="common-fields">
      <el-form-item label="局数">
        <el-select v-model="form.game_round"><el-option v-for="value in (form.sub_rule === GUANGDONG_DOUBLES ? [2, 4] : [1, 2, 3, 4])" :key="value" :label="`${value * 4}局`" :value="value" /></el-select>
      </el-form-item>
      <el-form-item label="局时（秒）"><el-input-number v-model="form.round_timer" :min="0" :max="1000" :precision="0" /></el-form-item>
      <el-form-item label="步时（秒）"><el-input-number v-model="form.step_timer" :min="0" :max="100" :precision="0" /></el-form-item>
      <el-form-item label="听牌提示"><el-switch v-model="form.tips" /></el-form-item>
      <el-form-item label="限制游客"><el-switch v-model="form.tourist_limit" /></el-form-item>
      <el-form-item label="允许观战"><el-switch v-model="form.allow_spectator" /></el-form-item>
      <el-form-item v-if="form.sub_rule !== GUANGDONG_STANDARD" label="战术鸣牌"><el-switch v-model="form.tactical_call" /><span class="score-note">抢断5秒，有机器人时自动关闭</span></el-form-item>
      <template v-else>
        <el-form-item label="买马张数">
          <el-select v-model="form.horse_count"><el-option v-for="count in [0, 1, 2]" :key="count" :label="count + ' 张'" :value="count" /></el-select>
        </el-form-item>
        <el-form-item label="点炮倍率">
          <el-select v-model="form.discard_multiplier"><el-option v-for="rate in [1, 2]" :key="rate" :label="'×' + rate" :value="rate" /></el-select>
        </el-form-item>
        <el-form-item label="鸡和可点炮"><el-switch v-model="form.allow_chicken_discard" :disabled="form.disable_discard_win" /></el-form-item>
        <el-form-item label="允许吃牌"><el-switch v-model="form.allow_chow" /></el-form-item>
      </template>
      <el-form-item v-if="form.sub_rule === TUIDAO_SUB_RULE" label="平鸡自摸禁吃"><el-switch v-model="form.pingji_zimo_no_chow" /><span class="score-note">不能吃，鸡胡（零番）只能自摸</span></el-form-item>
      <el-form-item v-if="form.sub_rule === TUIDAO_SUB_RULE || form.sub_rule === GUANGDONG_STANDARD" label="禁止点炮和牌"><el-switch v-model="form.disable_discard_win" /><span class="score-note">可自摸或抢杠和</span></el-form-item>
      <el-form-item v-if="form.sub_rule === TUIDAO_SUB_RULE" label="禁止报听"><el-switch v-model="form.disable_ready" /><span class="score-note">含天听，仍可正常听牌</span></el-form-item>
      <el-form-item v-if="form.sub_rule === GUANGDONG_MIL_SUB_RULE" label="至少4分起和"><el-switch v-model="form.require_minimum_score" /><span class="score-note">关闭后仍须至少2番</span></el-form-item>
    </div>
    <el-form-item v-if="showPassword" label="房间密码（可选）"><el-input v-model="form.password" type="password" show-password /></el-form-item>
    <a :href="`/rulebooks/mil/${encodeURIComponent(selectedProfile.book)}`" target="_blank" rel="noopener">阅读规则书</a>
  </div>
</template>

<script setup>
import { computed, watch } from 'vue'
import { GUANGDONG_DOUBLES, GUANGDONG_MIL_SUB_RULE, GUANGDONG_STANDARD, TUIDAO_SUB_RULE, guangdongProfiles } from '@/utils/guangdongRoomConfig.js'
const props = defineProps({ form: { type: Object, required: true }, showPassword: Boolean })
const selectedProfile = computed(() => guangdongProfiles.find(item => item.value === props.form.sub_rule) || guangdongProfiles[0])
watch(() => props.form.sub_rule === GUANGDONG_STANDARD && props.form.disable_discard_win, disabled => {
  if (disabled) props.form.allow_chicken_discard = false
}, { immediate: true })
watch(() => props.form.sub_rule, value => {
  if (value === GUANGDONG_DOUBLES && ![2, 4].includes(props.form.game_round)) props.form.game_round = 2
  if (!guangdongProfiles.some(item => item.value === value)) props.form.sub_rule = guangdongProfiles[0].value
  if (typeof props.form.require_minimum_score !== 'boolean') props.form.require_minimum_score = true
  if (typeof props.form.pingji_zimo_no_chow !== 'boolean') props.form.pingji_zimo_no_chow = false
  props.form.disable_discard_win ??= false
  props.form.disable_ready ??= false
  if (typeof props.form.tactical_call !== 'boolean') props.form.tactical_call = true
  if (value === GUANGDONG_STANDARD) {
    props.form.horse_count ??= 0
    props.form.discard_multiplier ??= 1
    props.form.allow_chicken_discard ??= false
    props.form.allow_chow ??= true
  }
}, { immediate: true })
</script>

<style scoped>
.common-fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 0 16px; }
.source { margin: 0 0 16px; color: #606266; line-height: 1.7; }
.score-note { color: #606266; margin-left: 8px; font-size: 12px; }
.tuidao-settings a { color: #337ecc; }
</style>
