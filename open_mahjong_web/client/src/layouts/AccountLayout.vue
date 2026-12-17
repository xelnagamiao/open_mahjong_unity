<template>
  <div class="account-layout">
    <header class="account-topbar">
      <router-link to="/" class="account-brand">
        Salasasa <span>账户面板</span>
      </router-link>
      <div class="account-top-actions">
        <router-link to="/" class="account-home">返回主站</router-link>
        <template v-if="auth.isLoggedIn">
          <span class="account-user" data-no-translate>{{ auth.username }} ({{ auth.userId }})</span>
          <el-button link type="danger" @click="onLogout">退出</el-button>
        </template>
        <el-button
          v-else
          type="primary"
          link
          @click="$router.push({ path: '/login', query: { redirect: route.fullPath } })"
        >去登录</el-button>
      </div>
    </header>

    <div class="account-body">
      <aside class="account-aside">
        <nav class="account-nav" aria-label="账户面板">
          <router-link
            v-for="item in menuItems"
            :key="item.index"
            class="account-nav-item"
            :class="{ active: activeMenu === item.index }"
            replace
            :to="{ path: '/account', hash: `#${item.index}` }"
            :aria-current="activeMenu === item.index ? 'page' : undefined"
          >
            <span>{{ item.label }}</span>
            <span v-if="item.index === 'sec-mail' && assets.unread" class="mail-badge">
              {{ assets.unread > 99 ? '99+' : assets.unread }}
            </span>
          </router-link>
        </nav>
      </aside>

      <main class="account-main">
        <router-view />
      </main>
    </div>

    <nav class="account-bottom-nav" aria-label="账户导航">
      <router-link
        v-for="item in mobilePrimary"
        :key="item.index"
        class="account-bottom-item"
        :class="{ active: activeMenu === item.index }"
        replace
        :to="{ path: '/account', hash: `#${item.index}` }"
        :aria-current="activeMenu === item.index ? 'page' : undefined"
      >
        <el-icon><component :is="item.icon" /></el-icon>
        <span>{{ item.label }}</span>
        <span v-if="item.index === 'sec-mail' && assets.unread" class="bottom-badge">
          {{ assets.unread > 99 ? '99+' : assets.unread }}
        </span>
      </router-link>
      <button
        ref="moreTrigger"
        type="button"
        class="account-bottom-item"
        :class="{ active: moreActive }"
        aria-haspopup="dialog"
        :aria-expanded="moreOpen"
        @click="openMore"
      >
        <el-icon><Menu /></el-icon>
        <span>更多</span>
      </button>
    </nav>

    <div v-if="moreOpen" class="account-more-mask" @click.self="closeMore" @keydown="onMoreKeydown">
      <section ref="moreSheet" class="account-more-sheet" role="dialog" aria-modal="true" aria-label="更多账户功能" tabindex="-1">
        <header class="account-more-head">
          <strong>更多账户功能</strong>
          <button type="button" class="account-more-close" @click="closeMore">关闭</button>
        </header>
        <nav class="account-more-nav">
          <router-link
            v-for="item in mobileMore"
            :key="item.index"
            class="account-more-link"
            :class="{ active: activeMenu === item.index }"
            replace
            :to="{ path: '/account', hash: `#${item.index}` }"
            @click="closeMore"
          >
            <el-icon><component :is="item.icon" /></el-icon>
            <span>{{ item.label }}</span>
          </router-link>
        </nav>
      </section>
    </div>
  </div>
</template>

<script setup>
import { computed, nextTick, onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  Box,
  CopyDocument,
  Menu,
  Message,
  Setting,
  Ticket,
  Trophy,
  UploadFilled,
  User,
} from '@element-plus/icons-vue'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePlayerAssetsStore } from '@/stores/playerAssets'
import { useEventAdminAuthStore } from '@/stores/eventAdminAuth'

const route = useRoute()
const router = useRouter()
const auth = usePlayerAuthStore()
const assets = usePlayerAssetsStore()
const eventAuth = useEventAdminAuthStore()

const menuItems = [
  { index: 'sec-profile', label: '个人资料', icon: User },
  { index: 'sec-inventory', label: '物品栏', icon: Box },
  { index: 'sec-mail', label: '邮件', icon: Message },
  { index: 'sec-account', label: '账户设置', icon: Setting },
  { index: 'sec-redeem', label: '兑换码', icon: Ticket },
  { index: 'sec-uploads', label: '上传内容', icon: UploadFilled },
  { index: 'sec-duplicate-personal', label: '复式管理', icon: CopyDocument },
  { index: 'sec-manage-event', label: '赛事与基地', icon: Trophy },
]

const mobilePrimary = computed(() => menuItems.slice(0, 4))
const mobileMore = computed(() => menuItems.slice(4))
const moreActive = computed(() => mobileMore.value.some((item) => item.index === activeMenu.value))
const moreOpen = ref(false)
const moreTrigger = ref(null)
const moreSheet = ref(null)

async function openMore() {
  moreOpen.value = true
  await nextTick()
  moreSheet.value?.querySelector('a, button')?.focus()
}

function closeMore() {
  moreOpen.value = false
  nextTick(() => moreTrigger.value?.focus())
}

function onMoreKeydown(event) {
  if (event.key === 'Escape') {
    event.preventDefault()
    closeMore()
    return
  }
  if (event.key !== 'Tab') return
  const focusable = [...moreSheet.value.querySelectorAll('a[href], button:not([disabled])')]
  const first = focusable[0]
  const last = focusable[focusable.length - 1]
  if (event.shiftKey && document.activeElement === first) {
    event.preventDefault()
    last.focus()
  } else if (!event.shiftKey && document.activeElement === last) {
    event.preventDefault()
    first.focus()
  }
}

const LEGACY_HASH = {
  'sec-apply': 'sec-manage-event',
  'sec-apply-event': 'sec-manage-event',
  'sec-apply-base': 'sec-manage-event',
  'sec-manage-base': 'sec-manage-event',
  'sec-duplicate-event': 'sec-duplicate-personal',
  'sec-manage': 'sec-manage-event',
}

const activeMenu = computed(() => {
  const hash = (route.hash || '').replace(/^#/, '')
  const mapped = LEGACY_HASH[hash] || hash
  if (menuItems.some((item) => item.index === mapped)) return mapped
  return 'sec-profile'
})

function onLogout() {
  auth.logout()
  eventAuth.logout()
  router.replace('/')
}

function refreshMail() {
  if (auth.isLoggedIn && !document.hidden) assets.refreshSummary().catch(() => {})
}

watch(() => auth.userId, () => { assets.syncOwner(); refreshMail() }, { immediate: true })

let summaryTimer
onMounted(async () => {
  summaryTimer = setInterval(refreshMail, 30000)
  window.addEventListener('focus', refreshMail)
  document.addEventListener('visibilitychange', refreshMail)
  if (!auth.loaded) await auth.fetchMe()
  refreshMail()
})
onBeforeUnmount(() => {
  clearInterval(summaryTimer)
  window.removeEventListener('focus', refreshMail)
  document.removeEventListener('visibilitychange', refreshMail)
})
</script>

<style scoped>
.account-layout {
  min-height: 100dvh;
  background: #f5f7fa;
  color: #303133;
}

.account-topbar {
  position: sticky;
  top: 0;
  z-index: 20;
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px 16px;
  min-height: 56px;
  padding: 8px clamp(12px, 4vw, 24px);
  background: #fff;
  border-bottom: 1px solid #e4e7ed;
}

.account-brand {
  display: inline-flex;
  align-items: baseline;
  gap: 8px;
  color: #303133;
  font-size: 16px;
  font-weight: 700;
  text-decoration: none;
}

.account-brand span {
  color: #909399;
  font-size: 12px;
  font-weight: 400;
}

.account-top-actions {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  margin-left: auto;
}

.account-home {
  color: #606266;
  font-size: 13px;
  text-decoration: none;
}

.account-user {
  max-width: min(360px, 45vw);
  color: #606266;
  font-size: 13px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.account-body {
  display: grid;
  grid-template-columns: 196px minmax(0, 1fr);
  align-items: start;
  min-height: calc(100dvh - 56px);
}

.account-aside {
  align-self: start;
  min-height: calc(100dvh - 56px);
  padding: 12px 8px;
  background: #fff;
  border-right: 1px solid #e4e7ed;
}

.account-nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.account-nav-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 44px;
  padding: 8px 12px;
  border-radius: 6px;
  color: #303133;
  font-size: 14px;
  line-height: 1.3;
  text-decoration: none;
}

.account-nav-item:hover {
  color: #409eff;
  background: #f5f7fa;
}

.account-nav-item.active {
  color: #409eff;
  background: #ecf5ff;
}

.account-main {
  min-width: 0;
  padding: clamp(12px, 3vw, 24px);
}

.account-main :deep(.account-page) {
  margin-left: auto;
  margin-right: auto;
}

.mail-badge {
  padding: 0 6px;
  border-radius: 10px;
  background: #e7efe7;
  color: #4a7458;
  font-size: 11px;
  line-height: 19px;
}

.account-bottom-nav {
  display: none;
}

.account-more-mask {
  position: fixed;
  inset: 0;
  z-index: 60;
  display: flex;
  align-items: flex-end;
  background: rgba(0, 0, 0, 0.35);
}

.account-more-sheet {
  width: 100%;
  max-height: 80dvh;
  overflow-y: auto;
  padding: 12px 16px calc(16px + env(safe-area-inset-bottom));
  background: #fff;
  border-radius: 16px 16px 0 0;
}

.account-more-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 8px;
  border-bottom: 1px solid #ebeef5;
}

.account-more-head strong {
  font-size: 15px;
}

.account-more-close {
  padding: 8px;
  border: 0;
  background: none;
  color: #409eff;
  font: inherit;
  font-size: 14px;
  cursor: pointer;
}

.account-more-nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 8px 0 0;
}

.account-more-title {
  margin: 0 0 8px;
  color: #909399;
  font-size: 13px;
}

.account-more-link {
  display: flex;
  align-items: center;
  gap: 10px;
  min-height: 44px;
  padding: 8px 12px;
  border-radius: 6px;
  color: #303133;
  font-size: 14px;
  text-decoration: none;
}

.account-more-link.active {
  color: #409eff;
  background: #ecf5ff;
}

@media (min-width: 768px) {
  .account-topbar {
    height: 56px;
    min-height: 56px;
    flex-wrap: nowrap;
  }
}

@media (max-width: 767.98px) {
  .account-topbar {
    min-height: auto;
  }

  .account-user {
    max-width: 100%;
    white-space: normal;
    overflow-wrap: anywhere;
  }

  .account-body {
    display: block;
    min-height: 0;
  }

  .account-aside {
    display: none;
  }

  .account-main {
    padding: 12px;
    padding-bottom: calc(76px + env(safe-area-inset-bottom));
  }

  .account-bottom-nav {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 40;
    display: flex;
    padding: 6px 4px calc(6px + env(safe-area-inset-bottom));
    background: #fff;
    border-top: 1px solid #e4e7ed;
  }

  .account-bottom-item {
    position: relative;
    flex: 1 1 0;
    min-width: 0;
    min-height: 48px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 2px;
    padding: 2px;
    border: 0;
    background: transparent;
    color: #606266;
    font: inherit;
    font-size: 11px;
    line-height: 1.2;
    text-decoration: none;
    cursor: pointer;
  }

  .account-bottom-item .el-icon {
    font-size: 20px;
  }

  .account-bottom-item.active {
    color: #409eff;
  }

  .bottom-badge {
    position: absolute;
    top: 2px;
    left: calc(50% + 4px);
    min-width: 16px;
    padding: 0 4px;
    border-radius: 8px;
    background: #f56c6c;
    color: #fff;
    font-size: 10px;
    line-height: 16px;
    text-align: center;
  }
}
</style>
