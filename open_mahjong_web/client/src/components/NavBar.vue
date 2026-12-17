<template>
  <nav class="topnav" aria-label="主导航" @keydown.esc="closeMenu">
    <div class="nav-bar-row">
      <button
        v-if="isMobile"
        type="button"
        class="nav-toggle"
        :aria-expanded="menuOpen"
        aria-label="打开导航菜单"
        @click="menuOpen = !menuOpen"
      >{{ menuOpen ? '关闭' : '菜单' }}</button>
      <div class="nav-links" :class="{ open: menuOpen || !isMobile }">
        <template v-for="item in items" :key="item.label + (item.to || item.href)">
          <a
            v-if="item.href"
            class="nav-link"
            :href="item.href"
            target="_blank"
            rel="noopener noreferrer"
            @click="closeMenu"
          >{{ item.label }}</a>
          <router-link
            v-else
            :to="item.to"
            class="nav-link"
            :class="{ on: isActive(item) }"
            @click="closeMenu"
          >{{ item.label }}</router-link>
        </template>
        <el-dropdown trigger="click" class="calc-nav" @command="onCalcCommand">
          <span class="nav-link calc-trigger" :class="{ on: isCalcActive }">
            计算器
            <el-icon class="calc-caret"><arrow-down /></el-icon>
          </span>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item
                v-for="calc in calculators"
                :key="calc.to"
                :command="calc.to"
                :class="{ 'is-active': route.path === calc.to }"
              >{{ calc.label }}</el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
      <div class="nav-spacer" />
      <div class="nav-controls">
        <language-select />
        <el-dropdown
          v-if="isLoggedIn"
          trigger="click"
          class="auth-dropdown"
          @command="onAuthCommand"
        >
          <button
            type="button"
            class="nav-link auth auth-trigger"
            :class="{ on: route.path === '/account' }"
            aria-label="账户菜单"
          >
            <span :data-no-translate="username ? '' : null">{{ displayName }}</span>
            <span v-if="assets.unread" class="nav-mail-count" :aria-label="`${assets.unread} 封未读邮件`">{{ assets.unread > 99 ? '99+' : assets.unread }}</span>
            <el-icon class="auth-caret"><arrow-down /></el-icon>
          </button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item command="account">个人资料</el-dropdown-item>
              <el-dropdown-item command="inventory">物品栏</el-dropdown-item>
              <el-dropdown-item command="mail">邮件<span v-if="assets.unread">（{{ assets.unread }} 未读）</span></el-dropdown-item>
              <el-dropdown-item command="logout" divided>退出登录</el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
        <router-link
          v-else
          :to="loginTarget"
          class="nav-link auth"
          :class="{ on: route.path === '/login' }"
          @click="closeMenu"
        >登录</router-link>
      </div>
    </div>
  </nav>
</template>

<script setup>
import { computed, onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { storeToRefs } from 'pinia'
import { useRoute } from 'vue-router'
import { useRouter } from 'vue-router'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePlayerAssetsStore } from '@/stores/playerAssets'
import { useMobile } from '@/composables/useMobile'
import LanguageSelect from '@/components/LanguageSelect.vue'
import { ArrowDown } from '@element-plus/icons-vue'

const route = useRoute()
const router = useRouter()
const auth = usePlayerAuthStore()
const assets = usePlayerAssetsStore()
const { username, userId, loaded } = storeToRefs(auth)
const isLoggedIn = computed(() => auth.isLoggedIn)
const displayName = computed(() => username.value || (userId.value != null ? `用户${userId.value}` : '账户'))
const loginTarget = computed(() => {
  const currentPath = route.fullPath || '/'
  const isAuthPage = ['/login', '/register', '/forgot-password'].includes(route.path)
  return {
    path: '/login',
    query: { redirect: isAuthPage ? '/' : currentPath },
  }
})
const { isMobile } = useMobile()
const menuOpen = ref(false)

const STEAM_STORE_URL = 'https://store.steampowered.com/app/4565740/Salasasa/'

const items = [
  { to: { name: 'Home' }, label: '首页', match: () => route.name === 'Home' },
  { to: '/events', label: '比赛', match: (p) => p.startsWith('/events') },
  { to: '/game-unity', label: '进入平台', match: (p) => p.startsWith('/game-unity') },
  { to: '/2d', label: '2D版', match: (p) => p === '/2d' || p.startsWith('/2d/') },
  { href: STEAM_STORE_URL, label: 'Steam商店' },
  { to: '/player-data', label: '历史记录', match: (p) => p === '/player-data' || p === '/player-data/' || p.startsWith('/player-data/analysis') },
  { to: '/player-data/platform', label: '数据统计', match: (p) => p.includes('/platform') || p.includes('/fun') },
  { to: '/paili', label: '牌理', match: (p) => p === '/paili' || p.startsWith('/paili/') },
  { to: '/rulebook', label: '规则书', match: (p) => p.startsWith('/rulebook') },
  { to: '/seed-verify', label: '种子验证' },
  { to: '/mobile-download', label: '手机版' },
  { to: '/guide', label: '使用说明', match: (p) => p.startsWith('/guide') },
  { to: '/community', label: '社群', match: (p) => p.startsWith('/community') },
  { to: '/docs', label: '开发手册' },
  { to: '/github', label: 'GitHub' },
]

const calculators = [
  { to: '/calc/chinese', label: '国标计算器' },
  { to: '/calc/qingque', label: '青雀计算器' },
  { to: '/calc/riichi', label: '日麻计算器' },
  { to: '/calc/hongque', label: '虹雀² 计算器' },
]

const isCalcActive = computed(() => calculators.some((calc) => route.path === calc.to))

function onCalcCommand(to) {
  if (route.path !== to) router.push(to)
  closeMenu()
}

function onAuthCommand(command) {
  closeMenu()
  if (command === 'mail' || command === 'inventory') {
    router.push(`/account#sec-${command}`)
    return
  }
  if (command === 'account') {
    if (route.path !== '/account') router.push('/account')
    return
  }
  auth.logout()
  if (route.path === '/account') router.replace('/')
}

const isActive = (item) => {
  if (item.href) return false
  const p = route.path || '/'
  if (item.match) return item.match(p)
  return p === item.to
}

function closeMenu() {
  menuOpen.value = false
}

watch(isMobile, (mobile) => {
  if (!mobile) menuOpen.value = false
})

watch(() => route.path, () => {
  menuOpen.value = false
})

function refreshMail() { if (auth.isLoggedIn && !document.hidden) assets.refreshSummary().catch(() => {}) }
watch(() => auth.userId, () => { assets.syncOwner(); refreshMail() }, { immediate: true })
let summaryTimer
onMounted(() => {
  summaryTimer = setInterval(refreshMail, 30000)
  window.addEventListener('focus', refreshMail)
  document.addEventListener('visibilitychange', refreshMail)
  if (!loaded.value) auth.fetchMe()
})
onBeforeUnmount(() => { clearInterval(summaryTimer); window.removeEventListener('focus', refreshMail); document.removeEventListener('visibilitychange', refreshMail) })
</script>

<style scoped>
.topnav {
  background: #1a1a1a;
  color: #ddd;
  padding: 0 20px;
  min-height: 54px;
  position: sticky;
  top: 0;
  z-index: 1000;
}

.nav-bar-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  min-height: 54px;
}

.nav-toggle {
  display: none;
  background: transparent;
  border: 1px solid #555;
  color: #ddd;
  padding: 8px 12px;
  font-size: 14px;
  font-family: inherit;
  cursor: pointer;
  margin: 8px 0;
}

.nav-toggle:hover {
  color: #fff;
  border-color: #888;
  background: #2a2a2a;
}

.nav-links {
  display: contents;
}

.nav-spacer {
  display: none;
}

.nav-controls {
  display: flex;
  align-items: center;
  align-self: stretch;
  margin-left: auto;
}

.nav-link {
  color: #bbb;
  padding: 14px 14px;
  font-size: 15px;
  text-decoration: none;
  white-space: nowrap;
  cursor: pointer;
}

.nav-link:hover,
.nav-link.on {
  color: #fff;
  background: #2a2a2a;
}

.nav-link.auth {
  font-weight: 600;
  color: #9cf;
}

.auth-dropdown {
  align-self: stretch;
  display: flex;
  align-items: center;
}

.auth-trigger {
  display: flex;
  align-items: center;
  gap: 4px;
  height: 100%;
  border: 0;
  background: transparent;
  color: inherit;
  cursor: pointer;
  font: inherit;
}

.auth-caret {
  font-size: 12px;
  transition: transform 0.15s ease;
}
.nav-mail-count { margin-left:6px; padding:1px 6px; border-radius:10px; font-size:11px; line-height:17px; color:#dff1e4; background:#365e45; font-weight:400; }

.auth-dropdown:hover .auth-caret,
.auth-dropdown:focus-within .auth-caret {
  transform: rotate(180deg);
}

.calc-nav {
  align-self: stretch;
  display: flex;
  align-items: center;
}

.calc-trigger {
  display: flex;
  align-items: center;
  gap: 4px;
  height: 100%;
  box-sizing: border-box;
  outline: none;
  user-select: none;
}

.calc-caret {
  font-size: 12px;
  transition: transform 0.15s ease;
}

.calc-nav:hover .calc-caret {
  transform: rotate(180deg);
}

@media (min-width: 769px) and (max-width: 1599px) {
  .nav-link { padding-inline: clamp(5px, calc(2.8vw - 30.5px), 14px); }
}

@media (min-width: 769px) and (max-width: 1279px) {
  .nav-link { font-size: 14px; }
  .nav-controls :deep(.language-select__label) { display: none; }
}

@media (max-width: 768px) {
  .nav-links.open {
    max-height: calc(100dvh - 62px);
    overflow-y: auto;
    overscroll-behavior: contain;
  }
  .nav-controls { min-width: 0; }
  .nav-controls :deep(.language-select__label) { display: none; }
  .auth-trigger > span:first-child {
    max-width: 19vw;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .topnav {
    padding: 0 12px;
  }

  .nav-toggle {
    display: inline-block;
  }

  .nav-links {
    display: none;
    width: 100%;
    order: 3;
    border-top: 1px solid #333;
    padding: 4px 0 8px;
    grid-template-columns: 1fr 1fr;
    gap: 0;
  }

  .nav-links.open {
    display: grid;
  }

  .nav-link {
    padding: 12px 10px;
    text-align: center;
    white-space: normal;
    line-height: 1.3;
  }

  .nav-spacer {
    display: none;
  }

  .nav-controls {
    align-self: center;
    margin-left: auto;
  }

  .nav-bar-row {
    justify-content: space-between;
  }

  .nav-link.auth {
    margin-left: auto;
  }

  .calc-nav {
    width: 100%;
    justify-content: center;
  }

  .calc-nav :deep(.el-tooltip__trigger) {
    display: flex;
    width: 100%;
    justify-content: center;
  }

  .calc-trigger {
    justify-content: center;
    width: 100%;
    height: auto;
  }
}
</style>

<style>
.calc-nav .el-dropdown-menu__item.is-active {
  color: #409eff;
  font-weight: 600;
  background: #ecf5ff;
}
</style>
