<template>
  <nav class="app-rail" aria-label="侧栏导航">
    <div class="app-rail__brand">
      <span class="app-rail__brand-short" aria-hidden="true">{{ brandShort }}</span>
      <span class="app-rail__brand-full">{{ brand }}</span>
    </div>

    <ul class="app-rail__list">
      <li v-for="item in items" :key="item.key">
        <component
          :is="itemTag(item)"
          v-bind="itemAttrs(item)"
          class="app-rail__item"
          :class="{ 'is-active': item.key === active }"
          :title="item.label"
          :aria-label="item.label"
          :aria-current="item.key === active ? 'page' : undefined"
          @click="$emit('select', item.key)"
        >
          <el-icon v-if="item.icon" class="app-rail__icon">
            <component :is="item.icon" />
          </el-icon>
          <span v-else class="app-rail__icon app-rail__icon--text" aria-hidden="true">
            {{ item.short || item.label.slice(0, 1) }}
          </span>
          <span class="app-rail__label">{{ item.label }}</span>
        </component>
      </li>
    </ul>

    <div v-if="$slots.footer" class="app-rail__footer">
      <slot name="footer" />
    </div>
  </nav>
</template>

<script setup>
import { RouterLink } from 'vue-router'

defineProps({
  items: {
    type: Array,
    default: () => [],
  },
  active: {
    type: String,
    default: '',
  },
  brand: {
    type: String,
    default: 'OMU',
  },
  brandShort: {
    type: String,
    default: 'O',
  },
})

defineEmits(['select'])

function itemTag(item) {
  if (item.to) return RouterLink
  if (item.href) return 'a'
  return 'button'
}

function itemAttrs(item) {
  if (item.to) return { to: item.to }
  if (item.href) return { href: item.href, target: '_blank', rel: 'noopener noreferrer' }
  return { type: 'button' }
}
</script>

<style lang="scss" scoped>
@use '../../styles/breakpoints' as bp;

.app-rail {
  display: none;
  flex-direction: column;
  width: 100%;
  height: calc(100dvh - var(--app-nav-height));
  padding: var(--space-3) var(--space-2);
  box-sizing: border-box;
  background: #141414;
  color: #cfd3d6;
  border-right: 1px solid #2a2a2a;
  position: sticky;
  top: var(--app-nav-height);
  overflow-y: auto;
  overscroll-behavior: contain;
  container-type: inline-size;
}

@include bp.up(tablet) {
  .app-rail {
    display: flex;
  }
}

.app-rail__brand {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 44px;
  margin-bottom: var(--space-4);
  color: #fff;
  font-weight: 700;
  letter-spacing: 0.08em;
  white-space: nowrap;
  overflow: hidden;
}

.app-rail__brand-short {
  display: inline;
}

.app-rail__brand-full {
  display: none;
}

.app-rail__list {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  margin: 0;
  padding: 0;
  list-style: none;
}

.app-rail__item {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  width: 100%;
  min-height: var(--tap-min);
  padding: 0 10px;
  border: 0;
  border-left: 3px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  color: inherit;
  font: inherit;
  text-align: left;
  text-decoration: none;
  cursor: pointer;
}

.app-rail__item:hover {
  background: #222;
  color: #fff;
}

.app-rail__item:focus-visible {
  outline: 2px solid var(--app-accent);
  outline-offset: 2px;
}

.app-rail__item.is-active {
  background: rgba(64, 158, 255, 0.16);
  border-left-color: var(--app-accent);
  color: #fff;
}

.app-rail__icon {
  flex: 0 0 auto;
  font-size: 20px;
}

.app-rail__icon--text {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  font-size: 13px;
  font-weight: 600;
}

.app-rail__label {
  display: none;
  overflow: hidden;
  font-size: 14px;
  white-space: nowrap;
  text-overflow: ellipsis;
}

.app-rail__footer {
  margin-top: auto;
  padding-top: var(--space-3);
}

/* 文字显示由侧栏自身宽度决定，不再单独看视口 */
@container (min-width: 180px) {
  .app-rail__brand-short {
    display: none;
  }

  .app-rail__brand-full {
    display: inline;
  }

  .app-rail__item {
    justify-content: flex-start;
    padding-inline: 12px;
  }

  .app-rail__label {
    display: inline;
  }
}
</style>
