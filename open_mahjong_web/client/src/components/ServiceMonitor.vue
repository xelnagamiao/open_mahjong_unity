<template>
  <el-card shadow="never" class="monitor">
    <template #header>
      <div class="header">
        <h3>服务监测</h3>
        <span v-if="data.scheduled != null">{{ data.scheduled ? '每分钟自动检测' : '手动检测' }}</span>
        <span>{{ data.checked_at ? '上次检测 ' + time(data.checked_at) : '等待首次检测' }}</span>
        <el-button :loading="busy" @click="refresh(true)">立即检测</el-button>
      </div>
    </template>
    <div class="services">
      <section v-for="item in services" :key="item.key">
        <div class="heading"><span class="name">{{ item.name }}</span>
          <span :class="item.status">{{ item.label }}</span>
        </div>
        <p>{{ item.detail }}</p>
        <p v-if="item.seen_at">最近心跳 {{ time(item.seen_at) }}</p>
        <p v-if="item.sentAt">已发送告警 {{ time(item.sentAt) }}</p>
        <p v-else-if="item.retryAt" class="down">告警待补发</p>
      </section>
    </div>
    <form @submit.prevent="save">
      <label for="notice-email">告警通知邮箱</label>
      <el-input id="notice-email" v-model.trim="email" type="email" maxlength="254" required />
      <el-button native-type="submit" type="primary" :disabled="busy || !email || email === data.recipient">保存</el-button>
    </form>
    <p v-if="data.enabled === false">自动邮件告警未开启。</p>
    <p v-else-if="data.backup === false">未配置备用 SMTP。主邮件服务中断时，告警将在服务恢复后补发。</p>
    <p v-if="error" class="down" role="alert">{{ error }}</p>
  </el-card>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import adminApi from '@/api/adminClient'

const base = '/dashboard/services'
const data = ref({})
const email = ref('')
const error = ref('')
const busy = ref(false)
const time = value => new Date(value).toLocaleString()
const clock = ref(Date.now())
const services = computed(() => Object.entries({ mc:'Minecraft 官服', qqbot:'QQ 机器人 · Salasasa Robot', smtp:'邮件服务' }).map(([key,name]) => {
  const item = data.value.state?.[key] || {}
  const stale = data.value.checked_at && clock.value - Date.parse(data.value.checked_at) > 180000
  const ok = stale ? null : item.ok
  return { ...item, key, name, detail: stale ? '检测结果已过期' : item.detail,
    status: ok == null ? 'unknown' : ok ? 'up' : 'down', label: ok == null ? '待检测' : ok ? '正常' : '异常' }
}))
async function refresh(check = false) {
  clock.value = Date.now()
  if (busy.value) return
  busy.value = true
  try {
    const res = check ? await adminApi.post(base + '/check', {}, { timeout: 90000 }) : await adminApi.get(base)
    if (!data.value.recipient || email.value === data.value.recipient) email.value = res.data.data.recipient
    data.value = res.data.data
    error.value = ''
  } catch { error.value = '无法获取服务状态，请稍后重试。' }
  finally { busy.value = false }
}
async function save() {
  if (busy.value) return
  busy.value = true
  try {
    data.value = (await adminApi.put(base + '/recipient', { recipient: email.value })).data.data
    error.value = ''
    ElMessage.success('告警通知邮箱已保存')
  } catch (e) { error.value = e.response?.data?.message || '保存失败' }
  finally { busy.value = false }
}
let timer
onMounted(() => {
  refresh()
  timer = setInterval(() => refresh(), 30000)
})
onBeforeUnmount(() => clearInterval(timer))
</script>

<style scoped>
.monitor { margin-bottom: 16px; }
.header, .heading, form { display: flex; gap: 12px; flex-wrap: wrap; align-items: center; }
h3, :deep(.el-button) { font-weight: 400; }
.header h3 { margin-right: auto; }
.header span, p { color: #687383; font-size: 13px; }
.services { display: grid; grid-template-columns: repeat(auto-fit,minmax(min(255px,100%),1fr)); gap: 16px; }
section { background: #f6f8fb; padding: 16px; }
.heading { justify-content: space-between; gap: 6px; }
.name { font-size: 15px; }
.heading span:not(.name)::before { content: ''; display: inline-block; width: 8px; height: 8px; border-radius: 50%; background: currentColor; margin-right: 6px; }
.up { color: #147842; }
.down { color: #b02436; }
.unknown { color: #687383; }
p { margin-top: 8px; line-height: 1.5; }
form { margin-top: 18px; font-size: 14px; }
.el-input { width: min(285px,100%); }
</style>
