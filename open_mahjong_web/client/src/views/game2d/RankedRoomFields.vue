<template>
  <div class="room-fields">
    <el-form-item :label="tr('局数')" v-if="!form.unlimited_rounds">
      <el-select v-model="form.game_round" :aria-label="tr('局数')" data-room-rounds>
        <el-option v-for="(label, i) in roundLabels" :key="i" :label="label" :value="mode === 'hongque' ? (i + 1) * 4 : i + 1" />
      </el-select>
    </el-form-item>
    <el-form-item v-if="mode === 'qingque'" :label="tr('无固定时限')">
      <el-switch v-model="form.unlimited_rounds" :aria-label="tr('无固定时限')" data-room-unlimited />
    </el-form-item>
    <el-form-item :label="tr('局时（秒）')">
      <el-input-number v-model="form.round_timer" :min="0" :max="1000" :precision="0" :aria-label="tr('局时（秒）')" />
    </el-form-item>
    <el-form-item :label="tr('步时（秒）')">
      <el-input-number v-model="form.step_timer" :min="0" :max="100" :precision="0" :aria-label="tr('步时（秒）')" />
    </el-form-item>
    <el-form-item :label="tr('房间密码')">
      <el-input v-model="form.password" type="password" show-password autocomplete="new-password" data-room-password />
    </el-form-item>
    <el-form-item v-if="['sichuan', 'sichuan_xueliu_exchange'].includes(mode)" :label="tr('起和番')">
      <el-input-number v-model="form.hepai_limit" :min="0" :max="64" :precision="0" />
    </el-form-item>
    <template v-if="riichi">
      <el-form-item :label="tr('起始点数')"><el-input-number v-model="form.starting_score" :min="1000" :max="1000000" :step="100" step-strictly /></el-form-item>
      <el-form-item :label="tr('起和番')"><el-input-number v-model="form.riichi_hepai_limit" :min="1" :max="64" :precision="0" /></el-form-item>
    </template>
    <el-form-item v-if="riichi || mode === 'hongque'" :label="tr('点和方式')">
      <el-select v-model="form.hepai_way" :aria-label="tr('点和方式')">
        <el-option value="multi_ron" :label="tr('一炮多响')" />
        <el-option value="head_bump" :label="tr('截和')" />
        <el-option v-if="riichi" value="three_ron_abort" :label="tr('三家荣和流局')" />
      </el-select>
    </el-form-item>
    <div class="room-toggles">
      <el-checkbox v-model="form.tips">{{ tr('和牌提示') }}</el-checkbox>
      <el-checkbox v-model="form.count_tips">{{ tr('剩余张数提示') }}</el-checkbox>
      <el-checkbox v-model="form.pointer_tips">{{ tr('指针提示') }}</el-checkbox>
      <el-checkbox v-model="form.tourist_limit">{{ tr('禁止游客') }}</el-checkbox>
      <el-checkbox v-model="form.allow_spectator">{{ tr('允许观战') }}</el-checkbox>
      <el-checkbox v-if="mode !== 'hongque'" v-model="form.claim_protection">{{ tr('鸣牌保护') }}</el-checkbox>
      <el-checkbox v-if="mode !== 'hongque' && !riichi" v-model="form.tactical_call">{{ tr('战术鸣牌') }}</el-checkbox>
      <template v-if="riichi">
        <el-checkbox v-model="form.red_dora">{{ tr('赤宝牌') }}</el-checkbox>
        <el-checkbox v-model="form.allow_kuikae">{{ tr('允许食替') }}</el-checkbox>
        <el-checkbox v-model="form.open_xiru">{{ tr('允许延长战') }}</el-checkbox>
        <el-checkbox v-model="form.open_tobi">{{ tr('击飞结束') }}</el-checkbox>
      </template>
    </div>
  </div>
</template>

<script setup>
import { computed } from 'vue'
import { tr } from '@/i18n'

const props = defineProps({ form: { type: Object, required: true }, mode: { type: String, required: true } })
const riichi = computed(() => ['riichi', 'riichi_sanma'].includes(props.mode))
const roundLabels = computed(() => props.mode === 'hongque'
  ? [4, 8, 12, 16].map(count => tr('{count} 局', { count }))
  : props.mode.startsWith('sichuan') ? [4, 8, 12, 16].map(count => tr('{count} 副', { count }))
  : ['东风', '半庄', '三圈', '全庄'].map(label => tr(label)))
</script>

<style scoped>
.room-fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 180px), 1fr)); gap: 0 16px; }
.room-toggles { grid-column: 1 / -1; display: flex; flex-wrap: wrap; gap: 0 16px; }
.room-toggles :deep(.el-checkbox) { margin: 0; font-weight: 400; }
</style>
