<template>
  <div class="event-login-page">
    <el-card class="login-card">
      <h1>比赛管理后台登录</h1>
      <p class="hint">使用赛事主管理员或赛事子管理员账号登录</p>
      <el-form class="login-form" label-position="top" @submit.prevent="onSubmit">
        <el-form-item label="用户名">
          <el-input v-model="form.username" autocomplete="username" />
        </el-form-item>
        <el-form-item label="密码">
          <el-input v-model="form.password" type="password" show-password autocomplete="current-password" />
        </el-form-item>
        <el-button class="login-submit" type="primary" native-type="submit" :loading="loading">
          登录
        </el-button>
      </el-form>
    </el-card>
  </div>
</template>

<script setup>
import { reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useEventAdminAuthStore } from '@/stores/eventAdminAuth'

const router = useRouter()
const route = useRoute()
const auth = useEventAdminAuthStore()
const loading = ref(false)
const form = reactive({ username: '', password: '' })

async function onSubmit() {
  loading.value = true
  try {
    await auth.login(form.username, form.password)
    ElMessage.success('登录成功')
    const redirect = route.query.redirect
    router.replace(
      typeof redirect === 'string' && redirect.startsWith('/event-admin')
        ? redirect
        : '/event-admin'
    )
  } catch (e) {
    ElMessage.error(e.response?.data?.message || '登录失败')
  } finally {
    loading.value = false
  }
}
</script>

<style scoped>
.event-login-page {
  box-sizing: border-box;
  display: flex;
  width: 100%;
  max-width: 100%;
  min-height: 100vh;
  min-height: 100dvh;
  padding: clamp(16px, 5vw, 48px);
  background: linear-gradient(135deg, #1d976c 0%, #93f9b9 100%);
  overflow-y: auto;
}

/*
 * margin: auto 在 flex 容器里居中；内容高于视口时自动退化为贴顶，不会裁掉按钮或顶部输入框。
 */
.login-card {
  box-sizing: border-box;
  width: min(100%, 400px);
  min-width: 0;
  margin: auto;
  padding: var(--space-2);
}

.login-card :deep(.el-card__body) {
  padding: clamp(16px, 4vw, 24px);
}

.login-card h1 {
  margin: 0 0 var(--space-2);
  font-size: clamp(20px, 1.5vw + 15px, 24px);
  line-height: 1.35;
  overflow-wrap: anywhere;
}

.hint {
  margin: 0 0 var(--space-5);
  color: #909399;
  font-size: var(--text-sm);
  line-height: 1.6;
  overflow-wrap: anywhere;
}

/* 触控目标：输入框和提交按钮都不低于 44px */
.login-form {
  min-width: 0;
}

.login-form :deep(.el-input) {
  --el-input-height: var(--tap-min);
}

.login-form :deep(.el-form-item) {
  margin-bottom: var(--space-4);
}

.login-form :deep(.el-form-item__label) {
  height: auto;
  line-height: 1.5;
  white-space: normal;
  overflow-wrap: anywhere;
}

.login-submit {
  width: 100%;
  min-height: var(--tap-min);
}
</style>
