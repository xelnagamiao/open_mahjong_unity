<template>
  <el-container class="event-admin-layout">
    <el-aside class="event-aside">
      <div class="event-brand">赛事管理</div>
      <el-menu :default-active="activeMenu" router class="event-menu">
        <el-menu-item index="/account">返回账户面板</el-menu-item>
      </el-menu>
    </el-aside>
    <el-container class="event-body">
      <el-header class="event-header">
        <span class="event-user">{{ auth.username }} ({{ auth.userId }})</span>
        <el-button type="danger" link @click="onLogout">退出</el-button>
      </el-header>
      <el-main class="event-main">
        <router-view />
      </el-main>
    </el-container>
  </el-container>
</template>

<script setup>
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { useEventAdminAuthStore } from '@/stores/eventAdminAuth'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { usePanelViewportLock } from '@/composables/usePanelViewportLock'

const router = useRouter()
const auth = useEventAdminAuthStore()
const playerAuth = usePlayerAuthStore()
usePanelViewportLock()

const activeMenu = computed(() => '/account')

function onLogout() {
  auth.logout()
  playerAuth.logout()
  router.replace('/')
}
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

/*
 * 赛事主办方控制台独立布局（不使用主站 SiteShell）。
 *
 * 手机：顶部横向模块栏（品牌 + 菜单），下面是顶栏和可滚动主内容，单列；
 * ≥768：恢复左侧常驻侧栏（宽度用 clamp 连续变化）+ 顶栏。
 * 唯一断点 768 只切换导航拓扑，其余尺寸全部流式。
 */
.event-admin-layout {
  display: flex;
  flex-direction: column;
  box-sizing: border-box;
  width: 100%;
  max-width: 100%;
  height: 100vh;
  height: 100dvh;
  min-height: 0;
  overflow: hidden;
  background: #f5f7fa;
}

.event-aside {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1) var(--space-2);
  flex: 0 0 auto;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  padding: var(--space-1) clamp(8px, 2.5vw, 16px);
  background: #ffffff;
  color: #303133;
  border-right: 0;
  border-bottom: 1px solid #e4e7ed;
}

.event-brand {
  padding: 10px var(--space-1);
  min-width: 0;
  font-weight: 600;
  font-size: clamp(14px, 0.4vw + 13px, 16px);
  line-height: 1.4;
  color: #303133;
  white-space: normal;
  overflow-wrap: anywhere;
}

/* 手机：菜单变成横向模块栏，放不下就换行，不压缩文字 */
.event-aside :deep(.event-menu.el-menu) {
  display: flex;
  flex: 1 1 auto;
  flex-wrap: wrap;
  justify-content: flex-end;
  min-width: 0;
  border-right: 0;
  background: transparent;
}

/*
 * 覆盖 Element Plus 纵向菜单的 padding-left + nowrap（其选择器为 .el-menu--vertical .el-menu-item，
 * 这里用同等以上的特异性覆盖，不靠 !important），让长文案可以换行。
 */
.event-aside :deep(.event-menu.el-menu--vertical .el-menu-item) {
  height: auto;
  min-height: var(--tap-min);
  padding: 10px var(--space-3);
  line-height: 1.4;
  white-space: normal;
  overflow-wrap: anywhere;
  border-radius: var(--radius-sm);
  color: #303133;
}

.event-aside :deep(.el-menu-item.is-active) {
  color: #409eff;
  background-color: #ecf5ff;
}

.event-aside :deep(.el-menu-item:hover) {
  color: #409eff;
  background-color: #f5f7fa;
}

.event-body {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  max-width: 100%;
  overflow: hidden;
}

.event-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: var(--space-1) var(--space-3);
  flex-shrink: 0;
  height: auto;
  min-height: 52px;
  padding: var(--space-1) clamp(8px, 2.5vw, 16px);
  background: #fff;
  border-bottom: 1px solid #e4e7ed;
}

.event-user {
  flex: 0 1 auto;
  min-width: 0;
  max-width: 100%;
  color: #606266;
  font-size: var(--text-sm);
  line-height: 1.5;
  text-align: right;
  white-space: normal;
  overflow-wrap: anywhere;
}

.event-header :deep(.el-button) {
  min-height: var(--tap-min);
  padding-inline: var(--space-2);
}

.event-main {
  flex: 1 1 auto;
  box-sizing: border-box;
  min-width: 0;
  min-height: 0;
  max-width: 100%;
  padding: clamp(10px, 2.5vw, 20px);
  overflow-x: auto;
  overflow-y: auto;
  -webkit-overflow-scrolling: touch;
}

/* 平板及以上：导航回到左侧常驻侧栏，主内容并排 */
@include bp.up(tablet) {
  .event-admin-layout {
    flex-direction: row;
  }

  .event-aside {
    display: block;
    flex: 0 0 clamp(180px, 18vw, 220px);
    align-self: stretch;
    width: auto;
    padding: 0;
    border-right: 1px solid #e4e7ed;
    border-bottom: 0;
  }

  .event-brand {
    padding: var(--space-4) clamp(12px, 1.5vw, 16px);
    font-size: 16px;
    border-bottom: 1px solid #e4e7ed;
  }

  .event-aside :deep(.event-menu.el-menu) {
    display: block;
    flex: 0 1 auto;
  }

  .event-aside :deep(.event-menu.el-menu--vertical .el-menu-item) {
    min-height: 56px;
    padding: 0 clamp(12px, 1.5vw, 20px);
  }

  .event-header {
    min-height: var(--app-nav-height);
    padding-inline: var(--space-4);
  }
}
</style>
