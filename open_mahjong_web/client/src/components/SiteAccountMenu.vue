<template>
  <el-dropdown
    v-if="isLoggedIn"
    trigger="click"
    class="site-account"
    @command="onCommand"
  >
    <button type="button" class="site-account__trigger" aria-label="账户菜单">
      <span class="site-account__name" :data-no-translate="username ? '' : null">{{ displayName }}</span>
      <span
        v-if="assets.unread"
        class="site-account__badge"
        :aria-label="`${assets.unread} 封未读邮件`"
      >{{ assets.unread > 99 ? '99+' : assets.unread }}</span>
      <el-icon class="site-account__caret"><ArrowDown /></el-icon>
    </button>
    <template #dropdown>
      <el-dropdown-menu>
        <el-dropdown-item command="account">个人资料</el-dropdown-item>
        <el-dropdown-item command="inventory">物品栏</el-dropdown-item>
        <el-dropdown-item command="mail">
          邮件<span v-if="assets.unread">（{{ assets.unread }} 未读）</span>
        </el-dropdown-item>
        <el-dropdown-item command="logout" divided>退出登录</el-dropdown-item>
      </el-dropdown-menu>
    </template>
  </el-dropdown>

  <router-link v-else :to="loginTarget" class="site-account__login">登录</router-link>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, watch } from 'vue'
import { storeToRefs } from 'pinia'
import { useRoute, useRouter } from 'vue-router'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePlayerAssetsStore } from '@/stores/playerAssets'
import { ArrowDown } from '@element-plus/icons-vue'

const route = useRoute()
const router = useRouter()
const auth = usePlayerAuthStore()
const assets = usePlayerAssetsStore()
const { username, userId } = storeToRefs(auth)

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

function onCommand(command) {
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

function refreshMail() {
  if (auth.isLoggedIn && !document.hidden) assets.refreshSummary().catch(() => {})
}

watch(() => auth.userId, () => {
  assets.syncOwner()
  refreshMail()
}, { immediate: true })

let summaryTimer
onMounted(() => {
  summaryTimer = setInterval(refreshMail, 30000)
  window.addEventListener('focus', refreshMail)
  document.addEventListener('visibilitychange', refreshMail)
  if (!auth.loaded) auth.fetchMe()
})

onBeforeUnmount(() => {
  clearInterval(summaryTimer)
  window.removeEventListener('focus', refreshMail)
  document.removeEventListener('visibilitychange', refreshMail)
})
</script>

<style scoped>
.site-account {
  display: inline-flex;
  align-items: center;
  height: 100%;
}

.site-account__trigger {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  min-height: var(--tap-min);
  padding: 0 10px;
  border: 0;
  background: transparent;
  color: #9cf;
  font: inherit;
  font-weight: 600;
  cursor: pointer;
}

.site-account__trigger:hover,
.site-account__trigger:focus-visible {
  color: #fff;
}

.site-account__trigger:focus-visible {
  outline: 2px solid var(--app-accent);
  outline-offset: -2px;
}

.site-account__name {
  max-width: min(120px, 24vw);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.site-account__badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 16px;
  height: 16px;
  padding: 0 4px;
  border-radius: 999px;
  background: #f56c6c;
  color: #fff;
  font-size: 10px;
  line-height: 1;
}

.site-account__caret {
  font-size: 12px;
}

.site-account__login {
  display: inline-flex;
  align-items: center;
  min-height: var(--tap-min);
  padding: 0 10px;
  color: #9cf;
  font-weight: 600;
  text-decoration: none;
}

.site-account__login:hover {
  color: #fff;
}
</style>
