<template>
  <PageShell>
    <div class="community-page">
      <header class="community-header">
        <h1>社群</h1>
        <el-button class="community-refresh" @click="refresh">刷新</el-button>
      </header>
      <p v-if="error" class="community-message">{{ error }}</p>
      <CommunityCards v-if="content" :items="content.communities" :appearance="content.appearance" />
      <p v-else-if="!error" class="community-message">正在加载…</p>
    </div>
  </PageShell>
</template>
<script setup>
import PageShell from '@/components/layout/PageShell.vue'
import CommunityCards from '@/components/CommunityCards.vue'
import { usePlatformContent } from '@/composables/usePlatformContent'
const { content, error, refresh } = usePlatformContent()
</script>
<style scoped>
.community-page {
  min-width: 0;
  color: #333;
}

.community-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: var(--space-3);
  margin-bottom: var(--space-4);
  min-width: 0;
}

.community-header h1 {
  margin: 0;
  font-size: clamp(22px, 4vw, 28px);
  line-height: 1.3;
  overflow-wrap: anywhere;
}

.community-refresh {
  flex: 0 0 auto;
  margin-left: auto;
}

.community-message {
  margin: 0;
  padding: var(--space-3) 0;
  color: #666;
  overflow-wrap: anywhere;
}

/*
 * CommunityCards 与后台内容预览共用，这里只在本页覆盖卡片网格：
 * 列数交给 auto-fit（手机 1 列），间距流式，不改共享组件本身，
 * 也就不会影响后台预览。
 */
.community-page :deep(.community-grid) {
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
  padding: clamp(var(--space-3), 2.5vw, var(--space-5));
}

.community-page :deep(.community-card) {
  min-width: 0;
}

.community-page :deep(.community-card h3),
.community-page :deep(.community-card .description) {
  overflow-wrap: anywhere;
}

/* 长语言下“群号 + 按钮”允许换行，按钮不撑破卡片。 */
.community-page :deep(.card-bottom) {
  flex-wrap: wrap;
}

.community-page :deep(.card-bottom button) {
  max-width: 100%;
  overflow-wrap: anywhere;
}
</style>
