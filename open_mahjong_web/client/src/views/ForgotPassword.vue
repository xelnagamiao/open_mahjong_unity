<template>
  <PageShell>
    <div class="auth-page">
      <div class="auth-card">
        <h1>忘记密码</h1>
        <form v-if="!completed" @submit.prevent="resetPassword">
          <label for="recovery-email">邮箱</label>
          <input id="recovery-email" v-model="form.email" type="email" autocomplete="email" maxlength="255" required :disabled="busy" />
          <label for="recovery-code">邮箱验证码</label>
          <div class="code-row">
            <input id="recovery-code" v-model="form.code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" pattern="[0-9]{6}" required :disabled="busy" />
            <button type="button" class="send-button" :disabled="sending || busy || cooldown > 0" @click="sendCode">
              {{ sending ? '发送中…' : cooldown > 0 ? `${cooldown} 秒后重发` : '发送验证码' }}
            </button>
          </div>
          <label for="recovery-password">新密码</label>
          <input id="recovery-password" v-model="form.password" type="password" autocomplete="new-password" minlength="6" maxlength="32" required :disabled="busy" />
          <small>6–32 位英文、数字或英文特殊字符。</small>
          <label for="recovery-confirm">确认新密码</label>
          <input id="recovery-confirm" v-model="form.confirm" type="password" autocomplete="new-password" minlength="6" maxlength="32" required :disabled="busy" />
          <p v-if="error" class="error" role="alert">{{ error }}</p>
          <p v-if="message" class="message" role="status">{{ message }}</p>
          <button type="submit" class="submit-button" :disabled="busy || sending">{{ busy ? '重置中…' : '重置密码' }}</button>
        </form>
        <div v-else class="success" role="status">
          <strong>密码已重置</strong>
          <p>请使用新密码登录。游戏客户端用户可返回游戏继续登录。</p>
        </div>
        <p class="manual-recovery">
          账户没有绑定邮箱？联系测试群群主手动找回密码，
          <a href="https://qm.qq.com/q/MGGZV58hOO" target="_blank" rel="noopener noreferrer">q906497522</a>
        </p>
        <router-link class="back-link" to="/login">返回登录</router-link>
      </div>
    </div>
  </PageShell>
</template>

<script setup>
import { onBeforeUnmount, reactive, ref } from 'vue'
import PageShell from '@/components/layout/PageShell.vue'
import playerApi from '@/api/playerClient'
import { usePlayerAuthStore } from '@/stores/playerAuth'

const auth = usePlayerAuthStore()
const form = reactive({ email: auth.email || '', code: '', password: '', confirm: '' })
const sending = ref(false)
const busy = ref(false)
const cooldown = ref(0)
const completed = ref(false)
const error = ref('')
const message = ref('')
let timer
onBeforeUnmount(() => clearInterval(timer))

async function sendCode() {
  error.value = ''
  message.value = ''
  const email = form.email.trim()
  if (email.length > 255 || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
    error.value = '请填写正确的邮箱地址'
    return
  }
  sending.value = true
  try {
    const response = await playerApi.post('/auth/password-reset/send-code', { email })
    message.value = response.data.message
    cooldown.value = 60
    clearInterval(timer)
    timer = setInterval(() => {
      cooldown.value--
      if (cooldown.value <= 0) clearInterval(timer)
    }, 1000)
  } catch (e) {
    error.value = e.response?.data?.message || '验证码发送失败，请稍后重试'
  } finally {
    sending.value = false
  }
}

async function resetPassword() {
  error.value = ''
  message.value = ''
  if (form.password.length < 6 || form.password.length > 32 || /[^\x21-\x7e]/.test(form.password)) {
    error.value = '密码须为 6–32 位英文、数字或英文特殊字符'
    return
  }
  if (form.password !== form.confirm) {
    error.value = '两次输入的密码不一致'
    return
  }
  busy.value = true
  try {
    await playerApi.post('/auth/password-reset', {
      email: form.email.trim(), code: form.code.trim(),
      new_password: form.password, confirm_password: form.confirm,
    })
    auth.logout()
    form.password = ''
    form.confirm = ''
    form.code = ''
    completed.value = true
    clearInterval(timer)
  } catch (e) {
    error.value = e.response?.data?.message || '密码重置失败，请稍后重试'
  } finally {
    busy.value = false
  }
}
</script>

<style scoped>
/* 认证页：单列，卡片宽度流式收敛，不写断点 */
.auth-page {
  display: flex;
  justify-content: center;
  align-items: center;
  min-height: min(50dvh, 520px);
  min-width: 0;
}

.auth-card {
  box-sizing: border-box;
  width: min(100%, 460px);
  min-width: 0;
  padding: clamp(var(--space-4), 4vw, var(--space-5)) clamp(var(--space-3), 4vw, var(--space-5));
  background: #fff;
  border: 1px solid #e0e0e0;
  overflow-wrap: anywhere;
}

.auth-card h1 {
  margin: 0 0 var(--space-3);
  font-size: clamp(1.25rem, 1.05rem + 0.8vw, 1.5rem);
  line-height: 1.3;
  overflow-wrap: anywhere;
}

small {
  display: block;
  margin-top: var(--space-1);
  color: #777;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

label {
  display: block;
  margin: var(--space-4) 0 var(--space-1);
  font-size: var(--text-sm);
}

input {
  box-sizing: border-box;
  width: 100%;
  min-width: 0;
  min-height: var(--tap-min);
  padding: 8px 10px;
  border: 1px solid #ddd;
  border-radius: 3px;
  font: inherit;
}

.code-row {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
}

.code-row input {
  flex: 1 1 140px;
}

button {
  min-height: var(--tap-min);
  padding: 9px 14px;
  border-radius: 3px;
  font: inherit;
  line-height: 1.4;
  cursor: pointer;
}

button:disabled {
  opacity: .6;
  cursor: not-allowed;
}

.send-button {
  flex: 1 0 auto;
  color: #1677c8;
  border: 1px solid #b8d5ed;
  background: #f5faff;
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}

.submit-button {
  width: 100%;
  margin-top: var(--space-5);
  border: 0;
  color: #fff;
  background: #409eff;
}

.error {
  margin: var(--space-3) 0 0;
  color: #c33;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

.message {
  margin: var(--space-3) 0 0;
  color: #246a96;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

.manual-recovery {
  margin: var(--space-5) 0 0;
  padding-top: var(--space-4);
  border-top: 1px solid #eee;
  font-size: var(--text-sm);
  line-height: 1.8;
  overflow-wrap: anywhere;
}

a {
  color: #1677c8;
}

.success {
  padding: var(--space-4) 0;
  color: #287246;
  line-height: 1.7;
  overflow-wrap: anywhere;
}

.back-link {
  display: inline-flex;
  align-items: center;
  min-height: var(--tap-min);
  margin-top: var(--space-3);
}
</style>
