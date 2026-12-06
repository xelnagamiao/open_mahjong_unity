<template>
  <SiteShell>
    <PageShell>
      <div class="account-shell">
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
        <div class="account-main">
          <router-view />
        </div>
      </div>
    </PageShell>
  </SiteShell>
</template>

<script setup>
import { computed, onMounted, onBeforeUnmount, watch } from 'vue'
import { useRoute } from 'vue-router'
import SiteShell from '@/components/SiteShell.vue'
import PageShell from '@/components/layout/PageShell.vue'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePlayerAssetsStore } from '@/stores/playerAssets'

const route = useRoute()
const auth = usePlayerAuthStore()
const assets = usePlayerAssetsStore()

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
.account-shell {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 16px;
  min-width: 0;
}

.account-nav {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  min-width: 0;
}

.account-nav-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 40px;
  padding: 6px 12px;
  border: 1px solid #dcdfe6;
  border-radius: 6px;
  background: #fff;
  color: #303133;
  font-size: 14px;
  line-height: 1.3;
  text-decoration: none;
  transition: border-color 0.15s ease, color 0.15s ease, background 0.15s ease;
}

.account-nav-item:hover {
  color: #409eff;
  border-color: #c6e2ff;
}

.account-nav-item.active {
  color: #409eff;
  border-color: #409eff;
  background: #ecf5ff;
}

.mail-badge {
  margin-left: 2px;
  padding: 0 6px;
  border-radius: 10px;
  background: #e7efe7;
  color: #4a7458;
  font-size: 11px;
  line-height: 19px;
}

.account-main {
  min-width: 0;
}

@media (min-width: 768px) {
  .account-shell {
    grid-template-columns: 180px minmax(0, 1fr);
    align-items: start;
  }

  .account-nav {
    position: sticky;
    top: calc(var(--app-nav-height) + 16px);
    flex-direction: column;
    flex-wrap: nowrap;
  }

  .account-nav-item {
    width: 100%;
  }
}
</style>
