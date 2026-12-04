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

        <div class="app-shell__brand">{{ brand }}</div>

        <nav class="app-shell__links" aria-label="主导航">
          <button
            v-for="item in navItems"
            :key="item.key"
            type="button"
            class="app-shell__link"
            :class="{ 'is-active': item.key === active }"
            :aria-current="item.key === active ? 'page' : undefined"
            @click="navigate(item)"
          >
            {{ item.label }}
          </button>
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
        :active="active"
        :brand="brand"
        :brand-short="brandShort"
        @select="onRailSelect"
      />

      <main id="app-main" class="app-shell__main" tabindex="-1">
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
    >
      <div class="app-shell__drawer">
        <div class="app-shell__drawer-brand">{{ brand }}</div>

        <p class="app-shell__drawer-label">导航</p>
        <button
          v-for="item in navItems"
          :key="item.key"
          type="button"
          class="app-shell__drawer-item"
          :class="{ 'is-active': item.key === active }"
          @click="navigate(item)"
        >
          {{ item.label }}
        </button>

        <template v-if="railItems.length">
          <p class="app-shell__drawer-label">工具</p>
          <button
            v-for="item in railItems"
            :key="item.key"
            type="button"
            class="app-shell__drawer-item"
            :class="{ 'is-active': item.key === active }"
            @click="onRailSelect(item.key)"
          >
            <el-icon v-if="item.icon">
              <component :is="item.icon" />
            </el-icon>
            <span>{{ item.label }}</span>
          </button>
        </template>
      </div>
    </el-drawer>
  </div>
</template>

<script setup>
import { ref } from 'vue'
import { Menu } from '@element-plus/icons-vue'
import AppRail from './AppRail.vue'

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
  brand: {
    type: String,
    default: 'OMU',
  },
  brandShort: {
    type: String,
    default: 'O',
  },
})

const emit = defineEmits(['navigate'])
const drawerOpen = ref(false)

function navigate(item) {
  drawerOpen.value = false
  emit('navigate', item)
}

function onRailSelect(key) {
  const item = props.railItems.find((entry) => entry.key === key)
  navigate(item || { key })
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
  color: #fff;
  font-size: 16px;
  font-weight: 700;
  letter-spacing: 0.04em;
  white-space: nowrap;
}

.app-shell__links {
  display: none;
  align-items: center;
  align-self: stretch;
  gap: 2px;
  min-width: 0;
  overflow: hidden;
}

.app-shell__link {
  height: 100%;
  padding: 0 12px;
  border: 0;
  background: transparent;
  color: #bbb;
  font: inherit;
  font-size: 15px;
  white-space: nowrap;
  cursor: pointer;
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

.app-shell__drawer-brand {
  padding: var(--space-2) var(--space-3) var(--space-4);
  color: var(--app-text);
  font-size: 18px;
  font-weight: 700;
  letter-spacing: 0.04em;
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
  text-align: left;
  cursor: pointer;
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

@include bp.up(desktop) {
  .app-shell__menu {
    display: none;
  }

  .app-shell__links {
    display: flex;
  }

  .app-shell__body {
    grid-template-columns: var(--app-rail-width) minmax(0, 1fr);
  }
}

.app-shell--no-rail .app-shell__body {
  grid-template-columns: minmax(0, 1fr);
}
</style>
