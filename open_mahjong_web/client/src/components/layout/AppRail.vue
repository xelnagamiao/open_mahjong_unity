<template>
  <nav class="app-rail" aria-label="侧栏导航">
    <ul class="app-rail__list">
      <li v-for="item in items" :key="item.key">
        <el-dropdown
          v-if="item.children"
          class="app-rail__dropdown"
          trigger="click"
          placement="right-start"
          @command="navigateChild"
        >
          <button
            type="button"
            class="app-rail__item"
            :class="{ 'is-active': item.key === active }"
            :title="item.label"
            :aria-label="item.label"
            aria-haspopup="menu"
          >
            <img
              v-if="item.img"
              class="app-rail__icon app-rail__icon--img"
              :src="item.img"
              alt=""
              aria-hidden="true"
            />
            <el-icon v-else-if="item.icon" class="app-rail__icon">
              <component :is="item.icon" />
            </el-icon>
            <span v-else class="app-rail__icon app-rail__icon--text" aria-hidden="true">
              {{ item.short || item.label.slice(0, 1) }}
            </span>
            <span class="app-rail__label">{{ item.label }}</span>
            <el-icon class="app-rail__caret"><ArrowDown /></el-icon>
          </button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item
                v-for="child in item.children"
                :key="child.to"
                :command="child.to"
                :class="{ 'is-active': child.to === route.path }"
              >
                <span class="app-rail__dropdown-option">
                  <el-icon v-if="child.icon">
                    <component :is="child.icon" />
                  </el-icon>
                  <span>{{ child.label }}</span>
                </span>
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
        <component
          :is="itemTag(item)"
          v-else
          v-bind="itemAttrs(item)"
          class="app-rail__item"
          :class="{ 'is-active': item.key === active }"
          :title="item.label"
          :aria-label="item.label"
          :aria-current="item.key === active ? 'page' : undefined"
          @click="$emit('select', item.key)"
        >
          <img
            v-if="item.img"
            class="app-rail__icon app-rail__icon--img"
            :src="item.img"
            alt=""
            aria-hidden="true"
          />
          <el-icon v-else-if="item.icon" class="app-rail__icon">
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
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { ArrowDown } from '@element-plus/icons-vue'

defineProps({
  items: {
    type: Array,
    default: () => [],
  },
  active: {
    type: String,
    default: '',
  },
})

defineEmits(['select'])

const route = useRoute()
const router = useRouter()

function navigateChild(to) {
  if (route.path !== to) router.push(to)
}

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
  padding: 8px 10px;
  border: 0;
  border-left: 3px solid transparent;
  border-radius: var(--radius-sm);
  background: transparent;
  color: #cfd3d6;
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

.app-rail__dropdown {
  display: block;
  width: 100%;
}

.app-rail__dropdown-option {
  display: flex;
  align-items: center;
  gap: 8px;
}

.app-rail__caret {
  display: none;
  flex: 0 0 auto;
  margin-left: auto;
  font-size: 12px;
  color: inherit;
  opacity: 0.65;
}

.app-rail__icon--img {
  display: block;
  width: 20px;
  height: 20px;
  object-fit: contain;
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
  min-width: 0;
  font-size: 14px;
  line-height: 1.35;
  white-space: normal;
  overflow-wrap: anywhere;
}

.app-rail__footer {
  margin-top: auto;
  padding-top: var(--space-3);
}

/* 文字显示由侧栏自身宽度决定，不再单独看视口 */
@container (min-width: 140px) {
  .app-rail__caret {
    display: inline-flex;
  }

  .app-rail__item {
    justify-content: flex-start;
    padding-inline: 20px;
  }

  .app-rail__label {
    display: inline;
  }
}
</style>
