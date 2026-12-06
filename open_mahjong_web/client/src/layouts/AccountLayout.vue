<template>
  <div class="account-layout">
    <header class="account-topbar">
      <router-link to="/" class="account-brand">
        Salasasa <span>账户面板</span>
      </router-link>
      <div class="account-top-actions">
        <router-link to="/" class="account-home">返回主站</router-link>
        <template v-if="auth.isLoggedIn">
          <span class="account-user">{{ auth.username }}</span>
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
  </div>
</template>

<script setup>
import { computed, onMounted, onBeforeUnmount, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePlayerAssetsStore } from '@/stores/playerAssets'
import { useEventAdminAuthStore } from '@/stores/eventAdminAuth'

const route = useRoute()
const router = useRouter()
const auth = usePlayerAuthStore()
const assets = usePlayerAssetsStore()
const eventAuth = useEventAdminAuthStore()

const menuItems = [
  { index: 'sec-profile', label: '个人资料' },
  { index: 'sec-inventory', label: '物品栏' },
  { index: 'sec-mail', label: '邮件' },
  { index: 'sec-account', label: '账户设置' },
  { index: 'sec-redeem', label: '兑换码' },
  { index: 'sec-uploads', label: '上传内容' },
  { index: 'sec-duplicate-personal', label: '复式管理' },
  { index: 'sec-manage-event', label: '赛事与基地' },
]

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
  max-width: 160px;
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
  position: sticky;
  top: 56px;
  align-self: start;
  height: calc(100dvh - 56px);
  overflow-y: auto;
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

@media (max-width: 767.98px) {
  .account-topbar {
    min-height: auto;
  }

  .account-user {
    display: none;
  }

  .account-body {
    display: block;
    min-height: 0;
  }

  .account-aside {
    position: static;
    height: auto;
    padding: 8px 12px;
    border-right: 0;
    border-bottom: 1px solid #e4e7ed;
  }

  .account-nav {
    flex-direction: row;
    flex-wrap: wrap;
    gap: 6px;
  }

  .account-nav-item {
    flex: 0 0 auto;
    min-height: 40px;
    padding: 6px 10px;
    border: 1px solid #dcdfe6;
    background: #fff;
  }

  .account-nav-item.active {
    border-color: #409eff;
    background: #ecf5ff;
  }

  .account-main {
    padding: 12px;
  }
}
</style>
