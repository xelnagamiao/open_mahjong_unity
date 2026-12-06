<template>
  <section class="disconnect-scores">
    <h2 class="page-title">掉线异常名单</h2>
    <el-card shadow="never">
      <el-alert v-if="error" type="error" :title="error" :closable="false" />
      <el-button class="refresh" :loading="loading" @click="load(page)">刷新</el-button>
      <el-table row-key="user_id" v-loading="loading" :data="items"
        :empty-text="error ? '请重新刷新' : '当前没有低于 0 分的玩家'">
        <el-table-column prop="user_id" label="用户 ID" width="125" />
        <el-table-column prop="username" label="用户名" min-width="150" />
        <el-table-column prop="score" label="信用分" width="110" />
        <el-table-column prop="completed_games" label="完成对局" width="115" />
        <el-table-column prop="automatic_discards" label="累计超时或掉线代打" width="165" />
        <el-table-column label="最近更新" min-width="180">
          <template #default="{ row }">{{ formatDate(row.updated_at) }}</template>
        </el-table-column>
        <el-table-column label="操作" width="90" fixed="right">
          <template #default="{ row }">
            <router-link :to="{ name: 'AdminUserDetail', params: { userId: row.user_id }, query: { from: 'disconnect-scores' } }">
              详情
            </router-link>
          </template>
        </el-table-column>
      </el-table>
      <el-pagination
        v-if="total > 0"
        class="pages"
        layout="total, prev, pager, next"
        :pager-count="5"
        :total="total"
        :page-size="limit"
        :current-page="page"
        @current-change="load"
      />
    </el-card>
  </section>
</template>

<script setup>
import { onMounted, ref } from 'vue'
import { useAdminListState } from '@/composables/useAdminListState'
import adminApi from '@/api/adminClient'

const { saved, remember } = useAdminListState()
const items = ref([])
const total = ref(0)
const page = ref(saved.page ?? 1)
const limit = ref(50)
const loading = ref(false)
const error = ref('')
let latest = 0

function formatDate(value) {
  return value ? new Date(value).toLocaleString('zh-CN') : '—'
}

async function load(requestedPage = 1) {
  const currentRequest = ++latest
  page.value = requestedPage
  remember({ page: requestedPage })
  loading.value = true
  error.value = ''
  try {
    const { data } = await adminApi.get('/users/disconnect-scores', {
      params: { page: requestedPage, limit: limit.value },
    })
    if (currentRequest !== latest) return
    items.value = data.data.items
    total.value = data.data.total
    page.value = data.data.page
  } catch (requestError) {
    if (currentRequest !== latest) return
    items.value = []
    total.value = 0
    error.value = requestError.response?.data?.message || '读取掉线异常名单失败，请重试'
  } finally {
    if (currentRequest === latest) loading.value = false
  }
}

onMounted(() => load(page.value))
</script>

<style scoped>
.page-title { margin: 0 0 16px; font-weight: 400; }
.refresh { margin-bottom: 16px; }
.disconnect-scores :deep(th), .disconnect-scores :deep(.el-button) { font-weight: 400; }
.pages { margin-top: 16px; flex-wrap: wrap; }
</style>
