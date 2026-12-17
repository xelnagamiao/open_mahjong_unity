<template>
  <section>
    <h2>MC 账号绑定审核 <el-button :loading="busy" @click="load">刷新</el-button></h2>
    <p>按申请时间展示最早的 100 条。请核实消息来自所填 QQ，或在开启正版认证的 Java 服务器内核对玩家名和 UUID，确认后输入对方提供的核验码。</p>
    <el-table :data="rows" v-loading="busy" empty-text="暂无待核验申请">
      <el-table-column prop="username" label="Salasasa 账号" />
      <el-table-column prop="user_id" label="UID" />
      <el-table-column label="类型"><template #default="{row}">{{ row.kind === 'qq' ? 'QQ' : 'Java 版' }}</template></el-table-column>
      <el-table-column prop="identity" label="申请绑定" />
      <el-table-column label="申请时间" min-width="160">
        <template #default="{row}">{{ new Date(row.requested_at).toLocaleString() }}</template>
      </el-table-column>
      <el-table-column label="操作"><template #default="{row}">
        <el-button @click="review(row)">核验</el-button>
      </template></el-table-column>
    </el-table>
    <el-dialog v-model="open" title="核验绑定申请" width="min(440px, 92vw)">
      <template v-if="target">
        <p>{{ target.username }}（UID {{ target.user_id }}）申请绑定 {{ target.identity }}</p>
        <el-input v-model.trim="code" placeholder="对方提供的 12 位核验码" maxlength="12" />
        <el-input v-if="target.kind === 'java'" v-model.trim="uuid" placeholder="正版服务器确认的 Java UUID" maxlength="36" />
        <p v-if="error" role="alert">{{ error }}</p>
      </template>
      <template #footer>
        <el-button :disabled="busy" @click="resolve('rejected')">驳回申请</el-button>
        <el-button type="primary" :disabled="busy || code.length !== 12 || (target?.kind === 'java' && !uuid)" @click="resolve('verified')">确认已核实并绑定</el-button>
      </template>
    </el-dialog>
  </section>
</template>

<script setup>
import { onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
const props = defineProps({ api: { type: Function, required: true }, path: { type: String, required: true } })
const emit = defineEmits(['denied'])

const rows = ref([])
const target = ref(null)
const code = ref('')
const uuid = ref('')
const busy = ref(false)
const open = ref(false)
const error = ref('')
async function load() {
  busy.value = true
  try {
    rows.value = (await props.api.get(props.path)).data.data
  } catch (e) {
    if ([401, 403].includes(e.response?.status)) return emit('denied')
    ElMessage.error('绑定申请加载失败')
  } finally {
    busy.value = false
  }
}
function review(row) {
  target.value = row
  code.value = uuid.value = error.value = ''
  open.value = true
}
async function resolve(decision) {
  busy.value = true
  try {
    await props.api.post(props.path + '/' + target.value.id, { decision, code: code.value, uuid: uuid.value })
    open.value = false
    await load()
  } catch (e) {
    if ([401, 403].includes(e.response?.status)) return emit('denied')
    error.value = e.response?.data?.message || '处理失败，请刷新后重试'
  } finally {
    busy.value = false
  }
}
onMounted(load)
</script>

<style scoped>
h2, :deep(.el-button) { font-weight: 400; }
h2 { display: flex; align-items: center; justify-content: space-between; font-size: 20px; margin-bottom: 12px; }
p, .el-input { margin-bottom: 14px; }
p { line-height: 1.8; font-size: 14px; }
[role=alert] { color: #a22; }
</style>
