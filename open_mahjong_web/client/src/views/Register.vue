<template>
  <PageShell>
    <div class="auth-page">
      <div class="auth-card">
        <h1>玩家注册</h1>
        <p class="hint">网站账户与游戏内账户互通，注册后可直接登录网页、2D 模式和游戏客户端。</p>
        <form @submit.prevent="onSubmit">
          <label>
            <span>用户名</span>
            <input
              v-model="form.username"
              autocomplete="username"
              maxlength="20"
              autofocus
            />
            <small>用户名应当在2-20个字符之间，只能包含中文、数字及英文，中文计两个字符。</small>
          </label>
          <label>
            <span>密码</span>
            <input
              v-model="form.password"
              type="password"
              autocomplete="new-password"
              maxlength="32"
            />
            <small>6–32 位，仅限英文、数字和英文特殊字符。</small>
          </label>
          <label>
            <span>确认密码</span>
            <input
              v-model="form.confirmPassword"
              type="password"
              autocomplete="new-password"
              maxlength="32"
            />
          </label>
          <div class="agreement-row">
            <label class="agreement-checkbox">
              <input v-model="acceptedRegulations" type="checkbox" />
              <span>我已阅读并同意</span>
            </label>
            <button type="button" class="agreement-link" @click="regulationsVisible = true">《Salasasa 账户规约》</button>
          </div>
          <button type="submit" :disabled="loading || !acceptedRegulations">{{ loading ? '注册中…' : '注册并登录' }}</button>
        </form>
        <p v-if="error" class="err">{{ error }}</p>
        <p class="switch-page">
          已有账号？
          <router-link :to="loginTarget">返回登录</router-link>
        </p>
      </div>
    </div>
    <el-dialog v-model="regulationsVisible" title="Salasasa-萨拉飒飒麻将平台账户规约"
      width="min(760px, 94vw)" append-to-body :close-on-click-modal="false">
      <div class="regulations-body" tabindex="0" aria-label="账户规约全文" data-no-translate>{{ regulationsBody }}</div>
      <template #footer>
        <el-button @click="regulationsVisible = false">关闭</el-button>
        <el-button type="primary" @click="acceptRegulations">同意规约</el-button>
      </template>
    </el-dialog>
  </PageShell>
</template>

<script setup>
import { computed, onMounted, reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import PageShell from '@/components/layout/PageShell.vue'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { locale } from '@/i18n'
import { accountRegulationsBody } from '@/content/accountRegulations'

const router = useRouter()
const route = useRoute()
const auth = usePlayerAuthStore()
const loading = ref(false)
const error = ref('')
const acceptedRegulations = ref(false)
const regulationsVisible = ref(false)
const regulationsBody = computed(() => accountRegulationsBody(locale.value))
function acceptRegulations() {
  acceptedRegulations.value = true
  regulationsVisible.value = false
}
const form = reactive({ username: '', password: '', confirmPassword: '' })
const loginTarget = {
  path: '/login',
  query: typeof route.query.redirect === 'string' ? { redirect: route.query.redirect } : {},
}

function goAfterRegister() {
  const redirect = route.query.redirect
  if (
    typeof redirect === 'string'
    && redirect.startsWith('/')
    && redirect !== '/login'
    && redirect !== '/register'
  ) {
    router.replace(redirect)
  } else {
    router.replace('/')
  }
}

onMounted(async () => {
  if (!auth.loaded) await auth.fetchMe()
  if (auth.isLoggedIn) goAfterRegister()
})

async function onSubmit() {
  if (loading.value) return
  error.value = ''
  if (!acceptedRegulations.value) {
    error.value = '请先阅读并同意《Salasasa 账户规约》'
    return
  }
  if (form.password !== form.confirmPassword) {
    error.value = '两次输入的密码不一致'
    return
  }

  loading.value = true
  try {
    await auth.register(form.username, form.password)
    goAfterRegister()
  } catch (e) {
    error.value = e.response?.data?.message || '注册失败'
  } finally {
    loading.value = false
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
  margin: 0 0 var(--space-2);
  font-size: clamp(1.25rem, 1.05rem + 0.8vw, 1.5rem);
  line-height: 1.3;
  overflow-wrap: anywhere;
}

.hint {
  margin: 0 0 var(--space-4);
  color: #666;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

.auth-card form > label {
  display: block;
  margin: 0 0 var(--space-3);
  min-width: 0;
  color: #555;
  font-size: var(--text-sm);
}

.auth-card form > label > span {
  display: block;
  margin-bottom: var(--space-1);
}

.auth-card form > label > small {
  display: block;
  margin-top: var(--space-1);
  color: #888;
  font-size: var(--text-sm);
  line-height: 1.5;
  overflow-wrap: anywhere;
}

input:not([type='checkbox']) {
  box-sizing: border-box;
  width: 100%;
  min-width: 0;
  min-height: var(--tap-min);
  padding: 8px 10px;
  border: 1px solid #ddd;
  border-radius: 3px;
  font: inherit;
}

.auth-card form > button {
  width: 100%;
  min-height: var(--tap-min);
  margin-top: var(--space-2);
  padding: 10px;
  border: 0;
  border-radius: 3px;
  background: #409eff;
  color: #fff;
  font-weight: 700;
  font-size: var(--text-sm);
  line-height: 1.4;
  cursor: pointer;
}

.auth-card form > button:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.err {
  margin: var(--space-3) 0 0;
  color: #c00;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

.switch-page {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: center;
  gap: var(--space-1);
  margin: var(--space-4) 0 0;
  color: #777;
  font-size: var(--text-sm);
  line-height: 1.6;
  text-align: center;
  overflow-wrap: anywhere;
}

/* 跳转链接保留 44px 触控高度，长文案自然换行 */
.switch-page a {
  display: inline-flex;
  align-items: center;
  min-height: var(--tap-min);
  min-width: 0;
  color: #1677c8;
  font-weight: 700;
  text-decoration: none;
  overflow-wrap: anywhere;
}

.agreement-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  margin: var(--space-4) 0 var(--space-2);
  font-size: var(--text-sm);
  overflow-wrap: anywhere;
}

.agreement-checkbox {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  min-height: var(--tap-min);
  min-width: 0;
  margin: 0;
  cursor: pointer;
}

.agreement-checkbox input {
  width: 16px;
  height: 16px;
  margin: 0;
  padding: 0;
  flex-shrink: 0;
}

.agreement-checkbox span {
  display: inline;
  margin: 0;
  min-width: 0;
  overflow-wrap: anywhere;
}

.agreement-link {
  width: auto;
  min-height: var(--tap-min);
  margin: 0;
  padding: 4px 0;
  border: 0;
  background: transparent;
  color: #1677c8;
  font: inherit;
  font-size: var(--text-sm);
  line-height: 1.5;
  text-align: left;
  text-decoration: underline;
  text-underline-offset: 3px;
  overflow-wrap: anywhere;
  cursor: pointer;
}

.regulations-body {
  /* 高度上限跟着视口走，滚动只发生在正文里 */
  max-height: min(58dvh, 28rem);
  overflow-y: auto;
  overscroll-behavior: contain;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  font-size: var(--text-sm);
  line-height: 1.85;
  color: #303133;
  padding: 0 12px 0 2px;
}
</style>
