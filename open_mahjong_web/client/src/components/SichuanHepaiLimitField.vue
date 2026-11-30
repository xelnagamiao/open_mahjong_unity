<template>
  <el-form-item :label="tr('起和番')">
    <el-switch v-model="form.custom_hepai_limit" :aria-label="tr('自定义起和番')" />
    <el-input-number v-if="form.custom_hepai_limit" v-model="form.hepai_limit"
      :min="0" :max="64" :precision="0" :aria-label="tr('起和番')" />
  </el-form-item>
</template>

<script setup>
import { tr } from '@/i18n'

defineProps({ form: { type: Object, required: true } })
</script>
