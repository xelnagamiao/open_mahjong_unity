<template>
  <div class="management" :class="{ standalone: !siteAdmin }">
    <header v-if="!siteAdmin">
      <nav>
        <router-link class="brand" :to="{ name: 'MinecraftDownload' }">Salasasa <span>for Minecraft</span></router-link>
        <span class="username">{{ auth.username }}</span>
        <button @click="logout">退出登录</button>
      </nav>
    </header>
    <main>
      <div class="title">
        <h1>Minecraft 管理后台</h1>
        <router-link v-if="siteAdmin" to="/admin/minecraft">管理员设置</router-link>
        <router-link v-else :to="{ name: 'MinecraftDownload' }">返回首页</router-link>
      </div>
      <div ref="panel" class="panel">
        <h2>玩家许可</h2>
        <form class="tools add" @submit.prevent="add">
          <el-input v-model.trim="qq" aria-label="新增许可 QQ 号" placeholder="输入已登记的 QQ 号" inputmode="numeric" maxlength="12" clearable />
          <el-input v-model="initialNote" aria-label="添加备注" placeholder="备注（选填，仅管理后台可见）" maxlength="300" clearable />
          <el-button type="primary" native-type="submit" :disabled="busy || !valid">添加许可</el-button>
        </form>
        <div class="filters">
          <div class="groups" role="group" aria-label="玩家分组">
            <button v-for="item in groups" :key="item.id" type="button" :disabled="busy"
              :aria-pressed="group === item.id" @click="load(1, search, item.id)">{{ item.label }}</button>
          </div>
          <form class="tools search" @submit.prevent="load(1, search, search ? 'all' : group)">
            <select aria-label="玩家排序" :value="sort" :disabled="busy" @change="load(1, search, group, $event.target.value)">
              <option value="newest">最新添加优先</option>
              <option value="oldest">最早添加优先</option>
              <option value="qq">QQ 号从小到大</option>
              <option value="name">游戏名 A–Z</option>
            </select>
            <select v-model="field" :disabled="busy" aria-label="查询方式" @change="search = ''; load(1, '')">
              <option value="qq">QQ 号</option>
              <option value="uid">Salasasa UID</option>
              <option value="name">正版角色名</option>
              <option value="uuid">正版 UUID</option>
            </select>
            <el-input v-model.trim="search" aria-label="查询玩家登记" :placeholder="fields[field].hint"
              :inputmode="fields[field].numeric ? 'numeric' : 'text'" :maxlength="fields[field].max"
              :disabled="busy" clearable @clear="load(1, '')" />
            <el-button native-type="submit" :disabled="busy">查询</el-button>
            <el-button :disabled="busy" @click="field = 'qq'; search = ''; load(1, '', 'regular', 'newest')">重置</el-button>
          </form>
        </div>
        <p v-if="error" role="alert">{{ error }}</p>
        <el-table :data="rows" v-loading="busy" :row-key="row => row.user_id ? 'uid-' + row.user_id : 'qq-' + row.qq" :empty-text="filter ? '当前分组没有匹配的登记' : '当前分组暂无玩家'">
          <el-table-column label="QQ 号" min-width="144">
            <template #default="{ row }">
              <div class="qq">{{ row.qq || "未绑定 QQ" }}</div>
              <div class="tags">
                <span v-if="row.banned_at" class="banned">已封禁</span>
                <span v-if="row.platform_banned" class="banned">平台封禁</span>
                <span v-if="!row.registered">未登记</span>
                <span v-if="row.registered && !row.banned_at && !row.platform_banned" class="allowed">已许可</span>
              </div>
              <div v-if="isMobile" class="details">
                <div>{{ account(row) }}</div>
                <RoleHistory :row="row" :field="appliedField" :query="filter" />
                <div v-if="row.registered">登记人 UID {{ row.added_by }}</div>
                <time v-if="row.registered">{{ date(row) }}</time>
                <button v-if="row.registered" class="note" @click="editNote(row)">{{ row.note || '添加备注' }}</button>
              </div>
            </template>
          </el-table-column>
          <el-table-column v-if="!isMobile" label="Salasasa / Minecraft" min-width="170">
            <template #default="{ row }">
              <div>{{ account(row) }}</div>
              <RoleHistory :row="row" :field="appliedField" :query="filter" />
            </template>
          </el-table-column>
          <el-table-column v-if="!isMobile" label="是否管理员" width="112" align="center">
            <template #default="{ row }">
              <el-switch v-if="siteAdmin && row.user_id" :model-value="row.is_manager" :disabled="busy"
                :aria-label="'是否管理员 UID ' + row.user_id" @change="toggleManager(row)" />
              <span v-else>{{ row.user_id ? (row.is_manager ? '是' : '否') : '—' }}</span>
            </template>
          </el-table-column>
          <el-table-column v-if="!isMobile" label="管理备注" min-width="165">
            <template #default="{ row }">
              <button v-if="row.registered" class="note" :aria-label="'编辑 QQ ' + row.qq + ' 的备注'" @click="editNote(row)">{{ row.note || '添加备注' }}</button>
            </template>
          </el-table-column>
          <el-table-column v-if="!isMobile" label="登记信息" min-width="158">
            <template #default="{ row }">
              <time v-if="row.registered">{{ date(row) }}</time>
              <div v-if="row.registered" class="details">登记人 UID {{ row.added_by }}</div>
            </template>
          </el-table-column>
          <el-table-column label="操作" fixed="right" :width="isMobile ? 92 : 150">
            <template #default="{ row }">
              <div class="actions">
                <template v-if="isMobile && row.user_id">
                  <el-switch v-if="siteAdmin" :model-value="row.is_manager" :disabled="busy" active-text="管理员" class="mobile-role"
                    :aria-label="'是否管理员 UID ' + row.user_id" @change="toggleManager(row)" />
                  <span v-else>{{ row.is_manager ? '管理员' : '普通玩家' }}</span>
                </template>
                <el-button v-if="!row.registered && row.qq" link type="primary" :disabled="busy" @click="register(row)">登记 QQ</el-button>
                <el-button v-if="row.registered" link :type="row.banned_at ? 'primary' : 'danger'" :disabled="busy" @click="toggleBan(row)">{{ row.banned_at ? '解除官服封禁' : '封禁' }}</el-button>
                <el-button v-if="row.registered && !row.banned_at" link type="danger" :disabled="busy" @click="remove(row.qq)">移除许可</el-button>
              </div>
            </template>
          </el-table-column>
        </el-table>
        <div v-if="page > 1 || hasMore" class="pages">
          <el-button :disabled="busy || page === 1" @click="load(page - 1)">上一页</el-button>
          第 {{ page }} 页
          <el-button :disabled="busy || !hasMore" @click="load(page + 1)">下一页</el-button>
        </div>

      </div>
      <el-dialog v-model="editing" title="管理备注" width="min(440px, 92vw)" :close-on-click-modal="false">
        <p class="note-caption">QQ {{ editingQQ }} · 仅管理后台可见，清空后保存可删除备注</p>
        <el-input v-model="draft" type="textarea" aria-label="管理备注" :rows="4" maxlength="300" show-word-limit />
        <p v-if="error" role="alert">{{ error }}</p>
        <template #footer>
          <el-button :disabled="busy" @click="editing = false">取消</el-button>
          <el-button type="primary" :loading="busy" @click="saveNote">保存备注</el-button>
        </template>
      </el-dialog>
    </main>
  </div>
</template>

<script setup>
import { computed, onMounted, onBeforeUnmount, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox } from 'element-plus'
import RoleHistory from '@/components/MinecraftRoleHistory.vue'
import adminApi from '@/api/adminClient'
import playerApi from '@/api/playerClient'
import { usePlayerAuthStore } from '@/stores/playerAuth'

const props = defineProps({ siteAdmin: Boolean })
const router = useRouter()
const auth = usePlayerAuthStore()
const panel = ref(null)
const isMobile = ref(false)
const panelObserver = new ResizeObserver(([entry]) => {
  isMobile.value = entry.contentRect.width < 920
})
onMounted(() => panelObserver.observe(panel.value))
onBeforeUnmount(() => panelObserver.disconnect())
const api = props.siteAdmin ? adminApi : playerApi
const base = props.siteAdmin ? '/minecraft-bindings' : '/minecraft-bindings/manage'
const path = base + '/qq'
const qq = ref('')
const initialNote = ref('')
const editing = ref(false)
const editingQQ = ref('')
const draft = ref('')
const group = ref('regular')
const groups = [
  { id: 'regular', label: '普通玩家' }, { id: 'banned', label: '已封禁' },
  { id: 'managers', label: '管理员' }, { id: 'all', label: '全部' },
]
const sort = ref('newest')
const account = row => row.user_id ? row.username + '（UID ' + row.user_id + '）' : '未绑定'
const date = row => new Date(row.created_at).toLocaleString('zh-CN', { dateStyle: 'short', timeStyle: 'short', hour12: false })
const valid = computed(() => /^[1-9]\d{4,11}$/.test(qq.value))
const fields = {
  qq: {hint: 'QQ 号或前缀', max: 12, numeric: true},
  uid: {hint: '完整 UID', max: 19, numeric: true},
  name: {hint: '角色名（含曾用名）', max: 16},
  uuid: {hint: '32 或 36 位 UUID', max: 36},
}
const field = ref('qq')
const appliedField = ref('qq')
const search = ref('')
const filter = ref('')
const rows = ref([])
const page = ref(1)
const hasMore = ref(false)
const busy = ref(false)
const error = ref('')

function logout() {
  auth.logout()
  router.replace({ name: 'MinecraftDownload' })
}
function denied() {
  rows.value = []
  ElMessage.error('当前账号没有管理权限或登录已失效。')
  router.replace(props.siteAdmin ? '/admin/login' : { name: 'MinecraftDownload' })
}
async function run(operation) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    await operation()
  } catch (e) {
    if ([401, 403].includes(e.response?.status)) return denied()
    error.value = e.response?.data?.message || '请求失败，请稍后重试。'
  } finally {
    busy.value = false
  }
}
async function refresh(number, prefix, nextGroup = group.value, nextSort = sort.value) {
  const { data } = await api.get(path, { params: { page: number, field: field.value, q: prefix, group: nextGroup, sort: nextSort } })
  if (!data.data.length && number > 1) return refresh(1, prefix, nextGroup, nextSort)
  group.value = nextGroup
  sort.value = nextSort
  rows.value = data.data
  page.value = number
  appliedField.value = field.value
  filter.value = prefix
  hasMore.value = data.hasMore
}
function load(number, prefix = filter.value, nextGroup = group.value, nextSort = sort.value) {
  return run(() => refresh(number, prefix, nextGroup, nextSort))
}
function editNote(row) {
  if (busy.value) return
  editingQQ.value = row.qq
  draft.value = row.note || ''
  error.value = ''
  editing.value = true
}
function saveNote() {
  return run(async () => {
    const value = editingQQ.value
    const note = draft.value.trim()
    await api.post(path + '/' + value + '/note', { note })
    const row = rows.value.find(r => r.qq === value)
    if (row) row.note = note
    editing.value = false
    ElMessage.success(note ? '备注已保存' : '备注已清除')
  })
}
function add() {
  if (!valid.value) return
  return run(async () => {
    await api.post(path, { qq: qq.value, note: initialNote.value })
    initialNote.value = ''
    qq.value = search.value = ''
    ElMessage.success('已添加许可')
    await refresh(1, '', group.value === 'banned' ? 'regular' : group.value)
  })
}
async function toggleManager(row) {
  if (!props.siteAdmin || !row.user_id || busy.value) return
  const uid = String(row.user_id)
  const revoke = row.is_manager
  const action = revoke ? '撤销' : '授予'
  if (!await ElMessageBox.confirm('确认' + action + ' ' + account(row) + ' 的 Minecraft 管理权限？QQ 登记和进服许可保持不变。', action + '管理权限').catch(() => false)) return
  await run(async () => {
    if (revoke) await adminApi.delete(base + '/managers/' + uid)
    else await adminApi.post(base + '/managers', { user_id: uid })
    ElMessage.success('已' + action + '管理权限')
    await refresh(page.value, filter.value)
  })
}
async function register(row) {
  if (!await ElMessageBox.confirm('为 QQ ' + row.qq + ' 添加官服许可？', '登记 QQ').catch(() => false)) return
  await run(async () => {
    await api.post(path, { qq: row.qq })
    ElMessage.success('已登记 QQ')
    await refresh(page.value, filter.value)
  })
}
async function remove(value) {
  if (!await ElMessageBox.confirm('移除 QQ ' + value + ' 的官服许可？已有的账号绑定记录将保留，许可备注将一并删除。', '移除许可').catch(() => false)) return
  await run(async () => {
    await api.delete(path + '/' + value)
    ElMessage.success('已移除许可')
    await refresh(rows.value.length === 1 && page.value > 1 ? page.value - 1 : page.value, filter.value)
  })
}
onMounted(() => load(1))
async function toggleBan(row) {
  const action = row.banned_at ? '解除官服封禁' : '封禁'
  if (!await ElMessageBox.confirm('确认' + action + ' QQ ' + row.qq + '？', action).catch(() => false)) return
  await run(async () => {
    await api.post(path + '/' + row.qq + (row.banned_at ? '/unban' : '/ban'))
    ElMessage.success('资格已更新')
    await refresh(rows.value.length === 1 && page.value > 1 ? page.value - 1 : page.value, filter.value)
  })
}
</script>

<style scoped>
.management { color: #202b3c; --el-border-radius-base: 0; }
.standalone {
  min-height: 100vh;
  background: #eef1f5;
  --el-color-primary: #b7460b;
  --el-color-primary-light-3: #cb5c20;
  --el-color-primary-light-5: #c08c6f;
  --el-color-primary-light-7: #e8b99e;
  --el-color-primary-light-9: #fff3e9;
  --el-color-primary-dark-2: #8e3608;
}
header { background: #151f2f; color: white; }
nav, .title, .tools, .pages { display: flex; align-items: center; gap: 12px; }
nav, .standalone main { width: min(1080px, 94%); margin: auto; }
nav { height: 66px; font-size: 14px; }
nav button { color: white; background: none; border: 0; cursor: pointer; }
.username { overflow: hidden; white-space: nowrap; text-overflow: ellipsis; min-width: 0; }
nav button, .brand { flex-shrink: 0; }
.brand { font-size: 22px; color: #ff8a36; margin-right: auto; text-decoration: none; }
.brand span { color: #fff; }
.title { justify-content: space-between; margin-bottom: 20px; flex-wrap: wrap; }
.standalone .title { padding-top: 32px; }
.title a { color: var(--el-color-primary); font-size: 14px; text-decoration: none; }
h1, h2, :deep(.el-button), :deep(th) { font-weight: 400; }
h2 { font-size: 19px; margin: 6px 0 16px; }
.allowed { color: #147842; }
.banned { color: #a3291b; }
.actions { display: flex; gap: 10px; flex-wrap: wrap; }
.actions .el-button { margin: 0; }
h1 { font-size: clamp(20px, 3vw, 28px); }
.panel { padding: 16px clamp(12px, 2vw, 28px) 28px; background: #fff; }
.tools { gap: 8px; }
.tools .el-button { margin: 0; }
.add { display: grid; grid-template-columns: minmax(162px, 220px) 1fr auto; padding-bottom: 20px; border-bottom: 1px solid #e5e8ed; }
.filters { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 16px; margin: 18px 0; }
.groups { display: flex; gap: 4px; }
.groups button, .note { cursor: pointer; font: inherit; background: transparent; color: #49576a; border: 0; }
.groups button { padding: 8px 13px; font-size: 14px; border-bottom: 2px solid transparent; }
.groups button[aria-pressed=true] { color: var(--el-color-primary); border-color: currentColor; background: var(--el-color-primary-light-9); }
.search select { padding: 0 7px; height: 32px; font: inherit; font-size: 14px; background: white; color: #384456; border: 1px solid #dcdfe6; }
.search .el-input { width: 200px; }
.search { flex-wrap: wrap; }
.qq, time { font-variant-numeric: tabular-nums; }
.tags { display: flex; gap: 4px; flex-wrap: wrap; font-size: 12px; }
.tags span { padding: 0 6px; background: #eaf7ef; }
.tags .banned { background: #fff0ed; }
.actions .mobile-role { flex-direction: column-reverse; height: auto; gap: 4px; }
.actions :deep(.el-switch__label) { margin-left: 0; white-space: nowrap; }
.actions :deep(.el-switch__label span) { font-size: 12px; }
.note { display: block; max-width: 100%; padding: 4px 0; text-align: left; white-space: pre-wrap; overflow-wrap: anywhere; color: var(--el-color-primary); }
.details .note { min-height: 34px; }
.note:hover { text-decoration: underline; }
.note-caption { margin: 0 0 12px; }
.details { font-size: 13px; color: #606978; }
.pages { margin-top: 18px; justify-content: flex-end; font-size: 14px; }
[role=alert] { color: #a3291b; margin-bottom: 12px; }
@media (max-width: 620px) {
  .brand span { display: none; }
  .add { grid-template-columns: 1fr auto; }
  .add .el-input:nth-child(2) { grid-row: 2; grid-column: 1/-1; }
  .groups { width: 100%; justify-content: space-between; }
  .groups button { padding-inline: 5px; white-space: nowrap; }
  .search { display: grid; width: 100%; grid-template-columns: minmax(0, 1fr) auto auto; }
  .search select { min-width: 0; width: 100%; }
  .search select:nth-child(2) { grid-column: 2/-1; }
  .search .el-input { grid-column: 1; }
  .search .el-input { width: 100%; }
  .title { gap: 6px; }
  .panel { padding-inline: 10px; }
}
</style>
