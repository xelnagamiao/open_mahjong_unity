<template>
  <PageShell>
    <div class="events-page">
      <div class="sec-h">■ 比赛 / 基地</div>
      <el-radio-group v-model="kindFilter" size="small" class="kind-tabs">
        <el-radio-button label="event">比赛</el-radio-button>
        <el-radio-button label="base">基地</el-radio-button>
      </el-radio-group>
      <div v-if="loading" class="tip">加载中…</div>
      <div v-else-if="!items.length" class="tip">{{ kindFilter === 'base' ? '暂无基地' : '暂无赛事' }}</div>
      <div v-else class="list">
        <router-link
          v-for="ev in items"
          :key="ev.event_id"
          class="item"
          :to="`/events/${ev.event_id}`"
        >
          <div class="name">{{ ev.name }}</div>
          <div class="meta">
            <span :class="['st', ev.status]">{{ eventStatusLabel(ev.status) }}</span>
            <span>{{ venueKindLabel(ev.kind) }}</span>
            <span>{{ formatDate(ev.created_at) }}</span>
          </div>
        </router-link>
      </div>
    </div>
  </PageShell>
</template>

<script setup>
import { onMounted, ref, watch } from 'vue'
import axios from 'axios'
import { eventStatusLabel, venueKindLabel } from '@/utils/eventMeta'
import PageShell from '@/components/layout/PageShell.vue'

const items = ref([])
const loading = ref(true)
const kindFilter = ref('event')

function formatDate(v) {
  if (!v) return ''
  const d = new Date(v)
  if (Number.isNaN(d.getTime())) return String(v)
  return d.toLocaleString('zh-CN', { hour12: false })
}

async function load() {
  loading.value = true
  try {
    const res = await axios.get('/api/player/events', { params: { kind: kindFilter.value } })
    items.value = res.data?.data?.items || []
  } catch {
    items.value = []
  } finally {
    loading.value = false
  }
}

watch(kindFilter, load)
onMounted(load)
</script>

<style scoped>
.events-page {
  min-width: 0;
}
.sec-h {
  background: rgba(0, 0, 0, 0.75);
  color: #fff;
  padding: 6px 12px;
  font-size: 13px;
  margin-bottom: 12px;
  overflow-wrap: anywhere;
}
.kind-tabs {
  display: flex;
  flex-wrap: wrap;
  max-width: 100%;
  row-gap: 8px;
  margin-bottom: 12px;
}
/* 允许长语言标签换行，不截断 */
.kind-tabs :deep(.el-radio-button) {
  max-width: 100%;
}
.kind-tabs :deep(.el-radio-button__inner) {
  max-width: 100%;
  line-height: 1.4;
  white-space: normal;
  overflow-wrap: anywhere;
}
.tip {
  color: #999;
  font-size: 13px;
  overflow-wrap: anywhere;
}
/* 流式卡片网格：列数由容器宽度决定，手机 1 列、桌面多列 */
.list {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
  gap: var(--space-3);
  min-width: 0;
}
.item {
  display: flex;
  flex-direction: column;
  min-width: 0;
  background: #fff;
  border: 1px solid #e0e0e0;
  padding: 14px 16px;
  text-decoration: none;
  color: inherit;
}
.item:hover {
  border-color: #409eff;
}
.item:focus-visible {
  outline: 2px solid #409eff;
  outline-offset: 2px;
}
.name {
  font-weight: 700;
  margin-bottom: 6px;
  line-height: 1.45;
  overflow-wrap: anywhere;
  white-space: normal;
}
.meta {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 12px;
  margin-top: auto;
  font-size: 12px;
  color: #888;
}
.meta > span {
  min-width: 0;
  overflow-wrap: anywhere;
}
.st.active { color: #067a3a; font-weight: 600; }
.st.registered { color: #606266; }
.st.closed { color: #c45656; }
</style>
