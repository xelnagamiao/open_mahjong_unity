<template>
  <AppShell
    :nav-items="navItems"
    :rail-items="railItems"
    :active-nav="activeNav"
    :active-rail="activeRail"
    :main-class="mainTone"
    brand="Salasasa"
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
  Grid,
  Guide,
  Iphone,
  MagicStick,
  Notebook,
  Picture,
  Reading,
  Sunny,
} from '@element-plus/icons-vue'
import AppFooter from '@/components/AppFooter.vue'
import GitHubIcon from '@/components/icons/GitHubIcon.vue'
import SteamIcon from '@/components/icons/SteamIcon.vue'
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
  {
    key: 'calc',
    label: '计算器',
    short: '算',
    icon: DataAnalysis,
    match: (path) => path.startsWith('/calc/'),
    children: [
      { label: '国标计算器', to: '/calc/chinese', icon: DataAnalysis },
      { label: '青雀计算器', to: '/calc/qingque', icon: Grid },
      { label: '日麻计算器', to: '/calc/riichi', icon: Sunny },
      { label: '虹雀² 计算器', to: '/calc/hongque', icon: MagicStick },
    ],
  },
  { key: 'paili', label: '牌理', short: '理', icon: Reading, to: '/paili', match: (path) => path.startsWith('/paili') },
  { key: 'rulebook', label: '规则书', short: '规', icon: Notebook, to: '/rulebook', match: (path) => path.startsWith('/rulebook') },
  { key: 'seed', label: '种子验证', short: '种', icon: CircleCheck, to: '/seed-verify', match: (path) => path.startsWith('/seed-verify') },
  { key: 'mobile', label: '手机版', short: '机', icon: Iphone, to: '/mobile-download', match: (path) => path.startsWith('/mobile-download') },
  { key: 'guide', label: '使用说明', short: '说', icon: Guide, to: '/guide', match: (path) => path.startsWith('/guide') },
  { key: 'community', label: '社群', short: '群', icon: ChatDotRound, to: '/community', match: (path) => path.startsWith('/community') },
  { key: 'docs', label: '开发手册', short: '开', icon: Document, to: '/docs', match: (path) => path.startsWith('/docs') },
  { key: 'library', label: '图书馆', short: '书', icon: Collection, to: '/library', match: (path) => path.startsWith('/library') },
  { key: 'tiles', label: '牌面', short: '面', icon: Picture, to: '/tiles', match: (path) => path.startsWith('/tiles') },
  { key: 'steam', label: 'Steam商店', short: 'S', icon: SteamIcon, href: 'https://store.steampowered.com/app/4565740/Salasasa/' },
  { key: 'github', label: 'GitHub', short: 'G', icon: GitHubIcon, href: 'https://github.com/xelnagamiao/open_mahjong_unity' },
]

const activeNav = computed(() => navItems.find((item) => item.match?.(route.path))?.key || '')
const activeRail = computed(() => railItems.find((item) => item.match?.(route.path))?.key || '')
const mainTone = computed(() => {
  const path = route.path || ''
  if (path === '/calc/hongque' || path.startsWith('/calc/hongque/')) return 'app-shell__main--hongque'
  if (path.startsWith('/calc/')) return 'app-shell__main--chinese'
  if (path === '/paili' || path.startsWith('/paili/')) return 'app-shell__main--paili'
  return ''
})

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

:deep(.app-shell__main--chinese) {
  background: #45b7d1;
}

:deep(.app-shell__main--hongque) {
  background: linear-gradient(180deg, #1d4ed8 0%, #3b82f6 55%, #60a5fa 100%);
}

:deep(.app-shell__main--paili) {
  background: #9b59b6;
}
</style>
