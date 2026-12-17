<template>
  <section class="managers">
    <header>
      <h2>Minecraft 管理</h2>
      <el-button type="primary" @click="$router.push('/admin/minecraft-bindings')">进入 Minecraft 后台</el-button>
    </header>
    <h3>Minecraft 后台管理员</h3>
    <p>授权后，玩家可在 Minecraft 首页登录，管理官服 QQ 许可和封禁名单。管理权限跟随 Salasasa UID，不含主站后台权限。管理员进服也需登记 QQ 号并绑定正版账号。</p>
    <form @submit.prevent="grant">
      <el-input v-model.trim="uid" placeholder="玩家 UID" aria-label="玩家 UID" inputmode="numeric" maxlength="18" clearable />
      <el-button type="primary" native-type="submit" :disabled="busy || !valid">添加管理员</el-button>
      <el-button :disabled="busy" @click="load()">刷新</el-button>
    </form>
    <p v-if="error" role="alert">{{ error }}</p>
    <el-table :data="rows" v-loading="busy" empty-text="暂无 Minecraft 后台管理员">
      <el-table-column prop="username" label="玩家" min-width="128" />
      <el-table-column prop="user_id" label="UID" min-width="110" />
      <el-table-column prop="granted_by" label="授权人 UID" min-width="108" />
      <el-table-column label="授权时间" min-width="180">
        <template #default="{ row }">{{ new Date(row.created_at).toLocaleString() }}</template>
      </el-table-column>
      <el-table-column label="操作" width="100" fixed="right">
        <template #default="{ row }">
          <el-button link type="danger" :disabled="busy" @click="revoke(row)">撤销权限</el-button>
        </template>
      </el-table-column>
    </el-table>
  </section>
</template>

<script setup>
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import adminApi from '@/api/adminClient'

const path = '/minecraft-bindings/managers'
const uid = ref('')
const rows = ref([])
const busy = ref(false)
const error = ref('')
const valid = computed(() => /^[1-9]\d{0,17}$/.test(uid.value))

async function load(operation) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    if (operation) {
      await operation()
      ElMessage.success('管理员权限已更新')
      uid.value = ''
    }
    rows.value = (await adminApi.get(path)).data.data
  } catch (e) {
    error.value = e.response?.data?.message || '无法更新管理员列表，请刷新重试。'
  } finally {
    busy.value = false
  }
}
async function grant() {
  if (!valid.value || busy.value) return
  const user_id = uid.value
  if (await ElMessageBox.confirm('授予玩家 UID ' + user_id + ' Minecraft 管理权限？', '添加管理员').catch(() => false)) {
    await load(() => adminApi.post(path, { user_id }))
  }
}
async function revoke(row) {
  if (await ElMessageBox.confirm('撤销 ' + row.username + '（UID ' + row.user_id + '）的 Minecraft 管理权限？', '撤销权限').catch(() => false)) {
    await load(() => adminApi.delete(path + '/' + row.user_id))
  }
}
onMounted(() => load())
</script>

<style scoped>
.managers { background: white; padding: clamp(12px, 2vw, 28px); }
header, form { display: flex; gap: 12px; align-items: center; flex-wrap: wrap; }
header { justify-content: space-between; border-bottom: 1px solid #e6ebf2; padding-bottom: 20px; }
h2, h3, :deep(.el-button), :deep(th) { font-weight: 400; }
h3 { margin: 24px 0 10px; }
p { color: #606266; line-height: 1.75; font-size: 14px; }
form { margin: 18px 0; }
.el-input { width: min(240px, 100%); }
.el-button + .el-button { margin: 0; }
[role=alert] { color: #ae2828; }
</style>
