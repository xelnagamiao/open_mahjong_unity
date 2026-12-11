<template>
  <div class="app-shell" :class="{ 'app-shell--no-rail': !railItems.length }">
    <a class="app-shell__skip" href="#app-main">跳到主内容</a>

    <header class="app-shell__nav">
      <div class="app-shell__nav-inner">
        <button
          type="button"
          class="app-shell__menu"
          aria-label="打开导航菜单"
          :aria-expanded="drawerOpen"
          aria-controls="app-shell-drawer"
          @click="drawerOpen = true"
        >
          <el-icon><Menu /></el-icon>
        </button>

        <router-link v-if="brandTo" :to="brandTo" class="app-shell__brand">
          <span>{{ brand }}</span>
        </router-link>
        <div v-else class="app-shell__brand">
          <span>{{ brand }}</span>
        </div>

        <nav class="app-shell__links" aria-label="主导航">
          <component
            :is="itemTag(item)"
            v-for="item in navItems"
            :key="item.key"
            v-bind="itemAttrs(item)"
            class="app-shell__link"
            :class="{ 'is-active': item.key === currentNav }"
            :aria-current="item.key === currentNav ? 'page' : undefined"
            @click="onNavClick(item)"
          >
            <span class="app-shell__link-label">{{ item.label }}</span>
          </component>
        </nav>

        <div class="app-shell__actions">
          <slot name="actions" />
        </div>
      </div>
    </header>

    <div class="app-shell__body">
      <AppRail
        v-if="railItems.length"
        :items="railItems"
        :active="currentRail"
        @select="onRailSelect"
      />

      <main id="app-main" class="app-shell__main" :class="mainClass" tabindex="-1">
        <slot />
      </main>
    </div>

    <footer v-if="$slots.footer" class="app-shell__footer">
      <slot name="footer" />
    </footer>

    <el-drawer
      id="app-shell-drawer"
      v-model="drawerOpen"
      direction="ltr"
      size="280px"
      :with-header="false"
      :lock-scroll="false"
    >
      <div class="app-shell__drawer">
        <p class="app-shell__drawer-label">导航</p>
        <component
          :is="itemTag(item)"
          v-for="item in navItems"
          :key="`drawer-nav-${item.key}`"
          v-bind="itemAttrs(item)"
          class="app-shell__drawer-item"
          :class="{ 'is-active': item.key === currentNav }"
          :aria-current="item.key === currentNav ? 'page' : undefined"
          @click="onDrawerClick(item)"
        >
          {{ item.label }}
        </component>

        <template v-if="railItems.length">
          <p class="app-shell__drawer-label">工具</p>
          <template v-for="item in railItems" :key="`drawer-rail-${item.key}`">
            <template v-if="item.children">
              <el-dropdown
                class="app-shell__drawer-calc"
                trigger="click"
                placement="bottom-start"
                @command="onDrawerCalcCommand"
              >
                <button type="button" class="app-shell__drawer-item">
                  <el-icon v-if="item.icon">
                    <component :is="item.icon" />
                  </el-icon>
                  <span>{{ item.label }}</span>
                  <el-icon class="app-shell__drawer-caret"><ArrowDown /></el-icon>
                </button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item
                      v-for="child in item.children"
                      :key="child.to"
                      :command="child.to"
                    >
                      <span class="app-shell__drawer-calc-option">
                        <el-icon v-if="child.icon">
                          <component :is="child.icon" />
                        </el-icon>
                        <span>{{ child.label }}</span>
                      </span>
                    </el-dropdown-item>
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </template>
            <component
              v-else
              :is="itemTag(item)"
              v-bind="itemAttrs(item)"
              class="app-shell__drawer-item"
              :class="{ 'is-active': item.key === currentRail }"
              :aria-current="item.key === currentRail ? 'page' : undefined"
              @click="onDrawerClick(item)"
            >
              <el-icon v-if="item.icon">
                <component :is="item.icon" />
              </el-icon>
              <span>{{ item.label }}</span>
            </component>
          </template>
        </template>

        <slot name="drawer-extra" />
      </div>
    </el-drawer>
  </div>
</template>

<script setup>
import { computed, ref } from 'vue'
import { RouterLink, useRouter } from 'vue-router'
import { ArrowDown, Menu } from '@element-plus/icons-vue'
import AppRail from './AppRail.vue'

const router = useRouter()

const props = defineProps({
  navItems: {
    type: Array,
    default: () => [],
  },
  railItems: {
    type: Array,
    default: () => [],
  },
  active: {
    type: String,
    default: '',
  },
  activeNav: {
    type: String,
    default: undefined,
  },
  activeRail: {
    type: String,
    default: undefined,
  },
  mainClass: {
    type: String,
    default: '',
  },
  brand: {
    type: String,
    default: 'OMU',
  },
  brandTo: {
    type: String,
    default: '',
  },
})

const emit = defineEmits(['navigate'])
const drawerOpen = ref(false)
const currentNav = computed(() => props.activeNav ?? props.active)
const currentRail = computed(() => props.activeRail ?? props.active)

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

function onNavClick(item) {
  drawerOpen.value = false
  if (!item.to && !item.href) emit('navigate', item)
}

function onDrawerClick(item) {
  drawerOpen.value = false
  if (!item.to && !item.href) emit('navigate', item)
}

function onDrawerCalcCommand(to) {
  drawerOpen.value = false
  if (router.currentRoute.value.path !== to) router.push(to)
}

function onRailSelect(key) {
  drawerOpen.value = false
  const item = props.railItems.find((entry) => entry.key === key)
  if (item && !item.to && !item.href) emit('navigate', item)
}
</script>

<style lang="scss" scoped>
@use '../../styles/breakpoints' as bp;

.app-shell {
  min-height: 100dvh;
  background: var(--app-bg);
  color: var(--app-text);
}

.app-shell__skip {
  position: fixed;
  left: -9999px;
  top: 0;
  z-index: 3000;
  padding: var(--space-2) var(--space-3);
  background: var(--app-surface);
  color: var(--app-text);
  border: 1px solid var(--app-border-strong);
  border-radius: var(--radius-sm);
}

.app-shell__skip:focus {
  left: var(--space-3);
  top: var(--space-3);
}

.app-shell__nav {
  position: sticky;
  top: 0;
  z-index: 1000;
  height: var(--app-nav-height);
  background: #1a1a1a;
  color: #ddd;
}

.app-shell__nav-inner {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  width: 100%;
  min-width: 0;
  height: 100%;
  padding-inline: clamp(12px, 4vw, 24px);
  box-sizing: border-box;
}

.app-shell__menu {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: 0 0 auto;
  width: var(--tap-min);
  height: var(--tap-min);
  border: 1px solid #555;
  border-radius: var(--radius-sm);
  background: transparent;
  color: #ddd;
  font-size: 20px;
  cursor: pointer;
}

.app-shell__menu:hover {
  background: #2a2a2a;
  color: #fff;
}

.app-shell__menu:focus-visible {
  outline: 2px solid var(--app-accent);
  outline-offset: 2px;
}

.app-shell__brand {
  flex: 0 0 auto;
  display: inline-flex;
  align-items: center;
  color: #fff;
  font-size: 16px;
  font-weight: 700;
  letter-spacing: 0.04em;
  text-decoration: none;
  white-space: nowrap;
}

.app-shell__links {
  display: none;
  align-items: center;
  align-self: stretch;
  flex: 1 1 0;
  gap: 2px;
  min-width: 0;
  overflow: hidden;
}

.app-shell__link {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 0;
  height: 100%;
  padding: 0 12px;
  border: 0;
  background: transparent;
  color: #bbb;
  font: inherit;
  font-size: 15px;
  text-align: center;
  text-decoration: none;
  white-space: nowrap;
  overflow: hidden;
  cursor: pointer;
}

.app-shell__link-label {
  display: block;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.app-shell__link:hover,
.app-shell__link.is-active {
  background: #2a2a2a;
  color: #fff;
}

.app-shell__link:focus-visible {
  outline: 2px solid var(--app-accent);
  outline-offset: -2px;
}

.app-shell__actions {
  display: flex;
  align-items: center;
  flex: 0 0 auto;
  gap: var(--space-2);
  margin-left: auto;
  min-width: 0;
}

.app-shell__body {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  min-height: calc(100dvh - var(--app-nav-height));
}

.app-shell__main {
  min-width: 0;
}

.app-shell__footer {
  border-top: 1px solid var(--app-border);
  background: var(--app-surface);
}

.app-shell__drawer {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: var(--space-2);
}

.app-shell__drawer-label {
  margin: var(--space-3) 0 var(--space-1);
  padding-inline: var(--space-3);
  color: var(--app-text-muted);
  font-size: var(--text-xs);
  letter-spacing: 0.08em;
}

.app-shell__drawer-item {
  display: flex;
  align-items: center;
  gap: 10px;
  min-height: var(--tap-min);
  padding: 0 var(--space-3);
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--app-text);
  font: inherit;
  font-size: var(--text-base);
  text-align: left;
  text-decoration: none;
  cursor: pointer;
}

.app-shell__drawer-calc {
  display: block;
  width: 100%;
}

.app-shell__drawer-calc .app-shell__drawer-item {
  width: 100%;
}

.app-shell__drawer-caret {
  margin-left: auto;
  font-size: 12px;
}

.app-shell__drawer-calc-option {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--text-base);
}

.app-shell__drawer-item:hover,
.app-shell__drawer-item.is-active {
  background: var(--omu-accent-soft, #ecf5ff);
  color: var(--app-accent);
}

.app-shell__drawer-item:focus-visible {
  outline: 2px solid var(--app-accent);
  outline-offset: 2px;
}

@include bp.up(tablet) {
  .app-shell__body {
    grid-template-columns: var(--app-rail-width) minmax(0, 1fr);
  }
}

@include bp.up(large) {
  .app-shell__menu {
    display: none;
  }

  .app-shell__links {
    display: flex;
  }
}

.app-shell--no-rail .app-shell__body {
  grid-template-columns: minmax(0, 1fr);
}
</style>
