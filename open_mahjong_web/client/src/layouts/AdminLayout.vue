<template>
  <el-container class="admin-layout">
    <el-aside :width="asideWidth" class="admin-aside">
      <div class="admin-brand">OMU管理后台</div>
      <el-menu :default-active="activeMenu" router class="admin-menu">
        <el-menu-item
          v-for="item in menuItems"
          :key="item.index"
          :index="item.index"
        >
          <span>{{ item.label }}</span>
          <el-badge v-if="item.badge && notifications.counts[item.badge] > 0"
            :value="notifications.counts[item.badge]" :max="99" type="danger" class="menu-badge"
            :aria-label="`${item.label}：${notifications.counts[item.badge]} 条待审核`" />
        </el-menu-item>
      </el-menu>
    </el-aside>
    <el-container class="admin-body">
      <el-header class="admin-header">
        <span class="admin-user">{{ auth.username }} ({{ auth.userId }})</span>
        <el-button type="danger" link @click="onLogout">退出</el-button>
      </el-header>
      <el-main class="admin-main">
        <div ref="content"><router-view :key="route.fullPath" /></div>
      </el-main>
    </el-container>
  </el-container>
</template>

<script setup>
import { computed, onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAdminAuthStore } from '@/stores/adminAuth'
import { useAdminNotificationsStore } from '@/stores/adminNotifications'
import { useMobile } from '@/composables/useMobile'
import { useAdminScroll } from '@/composables/useAdminScroll'
import { usePanelViewportLock } from '@/composables/usePanelViewportLock'

const route = useRoute()
const router = useRouter()
const auth = useAdminAuthStore()
const content = ref(null)
useAdminScroll(content)
const notifications = useAdminNotificationsStore()
let notificationTimer
function refreshNotifications() {
  if (!document.hidden) notifications.refresh()
}
onMounted(() => {
  refreshNotifications()
  notificationTimer = setInterval(refreshNotifications, 30000)
  document.addEventListener('visibilitychange', refreshNotifications)
  window.addEventListener('focus', refreshNotifications)
})
onBeforeUnmount(() => {
  clearInterval(notificationTimer)
  document.removeEventListener('visibilitychange', refreshNotifications)
  window.removeEventListener('focus', refreshNotifications)
  notifications.reset()
})
watch(() => auth.token, () => { notifications.reset(); refreshNotifications() })
watch(() => route.path, refreshNotifications)
const { isMobile } = useMobile()
usePanelViewportLock()

const asideWidth = computed(() => (isMobile.value ? '132px' : '196px'))

const menuItems = [
  { index: '/admin', label: '仪表盘' },
  { index: '/admin/users', label: '用户' },
  { index: '/admin/sponsors', label: '赞助玩家和特殊设定' },
  { index: '/admin/account-bans', label: '账号封禁名单' },
  { index: '/admin/minecraft', label: 'Minecraft 管理' },
  { index: '/admin/disconnect-scores', label: '掉线异常名单' },
  { index: '/admin/chat-history', label: '聊天记录' },
  { index: '/admin/titles', label: '头衔' },
  { index: '/admin/inventory', label: '物品' },
  { index: '/admin/shop', label: '商店' },
  { index: '/admin/redemption', label: '兑换码' },
  { index: '/admin/events', label: '赛事', badge: 'event' },
  { index: '/admin/bases', label: '基地', badge: 'base' },
  { index: '/admin/tile-content', label: '牌面审核' },
  { index: '/admin/rank', label: '段位' },
  { index: '/admin/games', label: '对局记录' },
  { index: '/admin/anti-cheat', label: '反作弊数据中心' },
  { index: '/admin/room-control', label: '房间管理' },
  { index: '/admin/game-control', label: '对局管理' },
  { index: '/admin/audit', label: '审计' },
  { index: '/admin/messages', label: '消息' },
  { index: '/admin/activities', label: '活动' },
  { index: '/admin/classic-records', label: '经典牌谱' },
  { index: '/admin/platform-content', label: '鸣谢与社群' },
  { index: '/admin/send-email', label: '发送邮件' },
  { index: '/admin/mailbox', label: '邮箱' },
  { index: '/admin/ip-bans', label: 'IP 封禁' },
  { index: '/admin/stats', label: '全站统计' },
]

const activeMenu = computed(() => {
  if (route.path.startsWith('/admin/minecraft')) return '/admin/minecraft'
  if (route.path.startsWith('/admin/users')) return '/admin/users'
  if (route.path.startsWith('/admin/sponsors')) return '/admin/sponsors'
  if (route.path.startsWith('/admin/bases')) return '/admin/bases'
  if (route.path.startsWith('/admin/events')) return '/admin/events'
  if (route.path.startsWith('/admin/ip-bans')) return '/admin/ip-bans'
  return route.path
})

function onLogout() {
  auth.logout()
  router.push('/admin/login')
}
</script>

<style scoped>
.menu-badge { margin-left: auto; line-height: 1; }
.admin-layout {
  min-height: 100vh;
  height: 100vh;
  height: 100dvh;
  width: 100%;
  max-width: 100%;
  overflow: hidden;
  background: #f5f7fa;
}
.admin-aside {
  background: #ffffff;
  color: #303133;
  border-right: 1px solid #e4e7ed;
  flex-shrink: 0;
  overflow-x: hidden;
  overflow-y: auto;
}
.admin-brand {
  padding: 20px 16px;
  font-weight: 600;
  font-size: 16px;
  color: #303133;
  border-bottom: 1px solid #e4e7ed;
}
.admin-aside :deep(.admin-menu.el-menu) {
  border-right: none;
  background: #ffffff;
}
.admin-aside :deep(.el-menu-item) {
  color: #303133;
}
.admin-aside :deep(.el-menu-item.is-active) {
  color: #409eff;
  background-color: #ecf5ff;
}
.admin-aside :deep(.el-menu-item:hover) {
  color: #409eff;
  background-color: #f5f7fa;
}
.admin-body {
  min-width: 0;
  flex: 1;
  overflow: hidden;
  max-width: 100%;
}
.admin-header {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 12px;
  background: #fff;
  box-shadow: 0 1px 4px rgba(0, 0, 0, 0.08);
  padding: 0 16px;
  height: 56px;
  flex-shrink: 0;
}
.admin-main {
  padding: 20px;
  min-width: 0;
  max-width: 100%;
  overflow-x: auto;
  overflow-y: auto;
  -webkit-overflow-scrolling: touch;
}
.admin-user {
  color: #606266;
  font-size: 14px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
@media (max-width: 768px) {
  .admin-brand {
    padding: 14px 10px;
    font-size: 14px;
  }
  .admin-aside :deep(.el-menu-item) {
    padding-left: 12px !important;
    height: 44px;
    line-height: 44px;
    font-size: 13px;
  }
  .admin-menu :deep(.el-menu-item > span) {
    white-space: normal;
    line-height: 1.4;
  }
  .admin-main {
    padding: 10px;
  }
  .admin-user {
    max-width: 120px;
  }
}
</style>
