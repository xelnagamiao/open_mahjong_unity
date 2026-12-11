<template>
  <div class="event-events">
    <h2 class="page-title">我的赛事</h2>
    <el-card class="events-card">
      <!-- loading 挂在滚动容器上，窄屏时遮罩和转圈始终位于可见区域 -->
      <div class="table-scroll" v-loading="loading">
        <el-table
          :data="items"
          size="small"
          empty-text="暂无管理的赛事"
          class="events-table"
        >
          <el-table-column prop="name" label="名称" min-width="160" />
          <el-table-column label="类型" width="80">
            <template #default="{ row }">
              <el-tag :type="row.kind === 'base' ? 'warning' : 'primary'" size="small" effect="plain">
                {{ row.kind === 'base' ? '基地' : '赛事' }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column prop="event_id" label="赛事 ID" min-width="140" />
          <el-table-column label="状态" width="120">
            <template #default="{ row }">
              <span class="status-tags">
                <el-tag :type="eventStatusTagType(row.status)" size="small">
                  {{ eventStatusLabel(row.status) }}
                </el-tag>
                <el-tag v-if="row.reopen_requested" type="warning" size="small">待再开</el-tag>
              </span>
            </template>
          </el-table-column>
          <el-table-column label="我的角色" width="130">
            <template #default="{ row }">
              {{ eventRoleLabel(row.role, row.kind) }}
            </template>
          </el-table-column>
          <el-table-column prop="admin_count" label="子管理员" width="90" />
          <el-table-column prop="record_count" label="牌谱数" width="80" />
          <el-table-column label="创建时间" min-width="160">
            <template #default="{ row }">{{ formatDate(row.created_at) }}</template>
          </el-table-column>
          <el-table-column label="操作" width="100" fixed="right">
            <template #default="{ row }">
              <el-button
                link
                type="primary"
                @click="$router.push(`/event-admin/events/${row.event_id}`)"
              >管理</el-button>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </el-card>
  </div>
</template>

<script setup>
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import eventAdminApi from '@/api/eventAdminClient'
import { eventRoleLabel, eventStatusLabel, eventStatusTagType } from '@/utils/eventMeta'

const items = ref([])
const loading = ref(false)

function formatDate(v) {
  return v ? new Date(v).toLocaleString('zh-CN') : '-'
}

async function load() {
  loading.value = true
  try {
    const res = await eventAdminApi.get('/events')
    items.value = res.data.data?.items || []
  } catch (e) {
    ElMessage.error(e.response?.data?.message || '加载失败')
  } finally {
    loading.value = false
  }
}

onMounted(load)
</script>

<style scoped>
.event-events {
  min-width: 0;
  max-width: 100%;
}

.page-title {
  margin: 0 0 clamp(12px, 2vw, 20px);
  font-size: clamp(20px, 1.2vw + 15px, 26px);
  line-height: 1.35;
  color: #303133;
  overflow-wrap: anywhere;
}

.events-card {
  min-width: 0;
  max-width: 100%;
}

.events-card :deep(.el-card__body) {
  padding: clamp(10px, 2.5vw, 20px);
}

/* 宽表只在自己的容器里横向滚动，页面本身不横向滚动；同时作为空状态的查询容器 */
.table-scroll {
  width: 100%;
  max-width: 100%;
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
  container-type: inline-size;
}

/* 列宽合计约 1060px：容器更窄时由 .table-scroll 滚动，表格内部不再二次压缩 */
.events-table {
  min-width: 1060px;
}

.events-table :deep(.cell) {
  white-space: normal;
  overflow-wrap: anywhere;
  text-overflow: clip;
}

/* 空状态跟随滚动容器的可见宽度，避免提示被居中到 1060px 表格的中间而移出屏幕 */
.table-scroll :deep(.el-table__empty-block) {
  width: 100cqw;
}

.table-scroll :deep(.el-table__empty-text) {
  width: auto;
  max-width: 100%;
  padding-inline: var(--space-3);
  line-height: 1.6;
  white-space: normal;
  overflow-wrap: anywhere;
}

.status-tags {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-1);
}

.events-table :deep(.el-button.is-link) {
  min-height: var(--tap-min);
  padding-inline: var(--space-2);
}
</style>
