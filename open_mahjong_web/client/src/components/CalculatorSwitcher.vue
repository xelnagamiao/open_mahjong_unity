<template>
  <div class="calc-switcher" role="tablist" aria-label="计算器切换">
    <button
      v-for="calc in calculators"
      :key="calc.to"
      type="button"
      role="tab"
      class="calc-switch-btn"
      :class="{ on: isActive(calc.to) }"
      :aria-selected="isActive(calc.to)"
      @click="go(calc.to)"
    >{{ calc.label }}</button>
  </div>
</template>

<script setup>
import { useRoute, useRouter } from 'vue-router'

const route = useRoute()
const router = useRouter()

const calculators = [
  { to: '/calc/chinese', label: '国标计算器' },
  { to: '/calc/qingque', label: '青雀计算器' },
  { to: '/calc/riichi', label: '日麻计算器' },
  { to: '/calc/hongque', label: '虹雀² 计算器' },
]

const isActive = (to) => route.path === to

const go = (to) => {
  if (route.path === to) return
  router.replace(to)
}
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

.calc-switcher {
  display: inline-flex;
  flex-wrap: wrap;
  justify-content: center;
  max-width: 100%;
  box-sizing: border-box;
  gap: 4px;
  background: rgba(255, 255, 255, 0.94);
  border: 1px solid #d0d7de;
  border-radius: 8px;
  padding: 4px;
  margin: 0 0 18px;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.08);
}

.calc-switch-btn {
  border: none;
  background: transparent;
  color: #334155;
  font-size: 15px;
  font-weight: 700;
  padding: 7px 18px;
  border-radius: 6px;
  cursor: pointer;
  font-family: inherit;
  letter-spacing: 0.5px;
  transition: background 0.15s ease, color 0.15s ease;
}

.calc-switch-btn:hover {
  background: #f1f5f9;
}

.calc-switch-btn.on {
  background: #1e3a8a;
  color: #ffffff;
}

@include bp.down(tablet) {
  .calc-switcher {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    width: 100%;
  }

  .calc-switch-btn {
    padding: 7px 8px;
    font-size: 14px;
    line-height: 1.3;
    white-space: normal;
    overflow-wrap: anywhere;
  }
}
</style>
