<template>
  <AppShell
    :nav-items="navItems"
    :rail-items="railItems"
    :active-nav="activeNav"
    :active-rail="activeRail"
    brand="Salasasa"
    brand-short="S"
    brand-to="/"
    @navigate="onNavigate"
  >
    <template #actions>
      <LanguageSelect class="site-shell__lang" />
      <SiteAccountMenu />
    </template>

    <slot />

    <template #footer>
      <AppFooter />
    </template>

    <template #drawer-extra>
      <div class="site-shell__drawer-lang">
        <LanguageSelect variant="lobby" />
      </div>
    </template>
  </AppShell>
</template>

<script setup>
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  ChatDotRound,
  CircleCheck,
  Collection,
  DataAnalysis,
  Document,
  Guide,
  Iphone,
  Link,
  Notebook,
  Reading,
  Shop,
} from '@element-plus/icons-vue'
import AppFooter from '@/components/AppFooter.vue'
import LanguageSelect from '@/components/LanguageSelect.vue'
import SiteAccountMenu from '@/components/SiteAccountMenu.vue'
import AppShell from '@/components/layout/AppShell.vue'

const route = useRoute()
const router = useRouter()

const navItems = [
  { key: 'home', label: '首页', to: '/', match: (path) => path === '/' },
  { key: 'events', label: '比赛', to: '/events', match: (path) => path.startsWith('/events') },
  { key: 'game', label: '进入平台', to: '/game-unity', match: (path) => path.startsWith('/game-unity') },
  { key: '2d', label: '2D版', to: '/2d', match: (path) => path === '/2d' || path.startsWith('/2d/') },
  { key: 'data', label: '数据', to: '/player-data', match: (path) => path.startsWith('/player-data') },
]

const railItems = [
  { key: 'calc', label: '计算器', short: '算', icon: DataAnalysis, to: '/calc/chinese', match: (path) => path.startsWith('/calc/') },
  { key: 'paili', label: '牌理', short: '理', icon: Reading, to: '/paili', match: (path) => path.startsWith('/paili') },
  { key: 'rulebook', label: '规则书', short: '规', icon: Notebook, to: '/rulebook', match: (path) => path.startsWith('/rulebook') },
  { key: 'seed', label: '种子验证', short: '种', icon: CircleCheck, to: '/seed-verify', match: (path) => path.startsWith('/seed-verify') },
  { key: 'mobile', label: '手机版', short: '机', icon: Iphone, to: '/mobile-download', match: (path) => path.startsWith('/mobile-download') },
  { key: 'guide', label: '使用说明', short: '说', icon: Guide, to: '/guide', match: (path) => path.startsWith('/guide') },
  { key: 'community', label: '社群', short: '群', icon: ChatDotRound, to: '/community', match: (path) => path.startsWith('/community') },
  { key: 'docs', label: '开发手册', short: '开', icon: Document, to: '/docs', match: (path) => path.startsWith('/docs') },
  { key: 'library', label: '图书馆', short: '书', icon: Collection, to: '/library', match: (path) => path.startsWith('/library') },
  { key: 'steam', label: 'Steam商店', short: 'S', icon: Shop, href: 'https://store.steampowered.com/app/4565740/Salasasa/' },
  { key: 'github', label: 'GitHub', short: 'G', icon: Link, href: 'https://github.com/xelnagamiao/open_mahjong_unity' },
]

const activeNav = computed(() => navItems.find((item) => item.match?.(route.path))?.key || '')
const activeRail = computed(() => railItems.find((item) => item.match?.(route.path))?.key || '')

function onNavigate(item) {
  if (!item) return
  if (item.to && item.to !== route.path) {
    router.push(item.to)
    return
  }
  if (item.href) window.open(item.href, '_blank', 'noopener,noreferrer')
}
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

/* phone 档把语言选择放进抽屉；tablet 起放回顶栏 */
.site-shell__lang {
  display: none;
}

@include bp.up(tablet) {
  .site-shell__lang {
    display: inline-flex;
  }
}

.site-shell__lang :deep(.language-select__label) {
  display: none;
}

.site-shell__drawer-lang {
  display: flex;
  padding: var(--space-2) var(--space-3);
}
</style>
