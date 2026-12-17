<template>
  <section class="bindings" :aria-label="t('我的账号', 'My account')">
    <div class="account-heading">
      <h2>{{ t('我的账号', 'My account') }}</h2>
      <button class="refresh panel-tool" :disabled="busy" @click="load">
        {{ refreshing ? t('刷新中…', 'Refreshing…') : failure ? t('重新查询', 'Retry') : t('刷新全部状态', 'Refresh status') }}
      </button>
    </div>
    <div class="profile">
      <div class="identity">
        <router-link to="/account">{{ auth.username }}</router-link>
        <span>UID {{ auth.userId }}</span>
      </div>
      <button class="logout" @click="auth.logout()">{{ t('退出登录', 'Sign out') }}</button>
    </div>
    <p v-if="failure" role="alert">{{ message(failure) }}</p>
    <ol class="steps" :aria-label="t('官服绑定进度', 'Server access progress')" aria-live="polite" :aria-busy="refreshing">
      <li v-for="step in steps" :key="step.title" :class="step.tone">
        <span class="dot" aria-hidden="true"></span>
        <div class="step-heading">
          <span>{{ step.title }}</span>
          <button v-if="step.mode === 'qq' && account.qq" type="button" class="status change-qq"
            aria-haspopup="dialog" :title="t('换绑 QQ 号', 'Change QQ number')" :disabled="busy" @click="show('change')">
            {{ step.status }}
          </button>
          <span v-else class="status">{{ step.status }}</span>
        </div>
        <div v-if="step.detail" class="detail">
          <span :data-no-translate="step.tone === 'done' ? '' : null">{{ step.detail }}</span>
          <button v-if="step.action" :disabled="busy" @click="show(step.mode)">{{ step.action }}</button>
        </div>

      </li>
    </ol>
    <p v-if="!failure && account.permission === 'allowed' && account.game_name && !account.can_join" role="alert">
      {{ t('当前账号暂时无法进服，请联系管理员。', 'You cannot join the server right now. Contact an admin.') }}
    </p>
    <dialog ref="dialog" @close="reset" @cancel="busy && $event.preventDefault()">
      <form @submit.prevent="submit">
        <div class="dialog-title">
          <h2>{{ replacing ? t('换绑 QQ 号', 'Change QQ number') : t('绑定 QQ 账号', 'Link QQ account') }}</h2>
          <button type="button" :aria-label="t('关闭', 'Close')" :disabled="busy" @click="dialog.close()">{{ t('关闭', 'Close') }}</button>
        </div>
        <template v-if="replacing">
          <p>{{ t(`当前绑定的 QQ 号为 ${account.qq}。`, `Current QQ number: ${account.qq}.`) }}<br>
            {{ t('换绑后保留正版角色，官服资格以新 QQ 号的登记状态为准。', 'Your Minecraft profile stays linked. Server access depends on the registration of your new QQ number.') }}</p>
        </template>
        <p v-else>{{ t('已验证的同名 QQ 邮箱可直接绑定，其他账号需验证 QQ 邮箱。', 'If you already verified the matching QQ email, link directly. Otherwise verify your QQ email first.') }}</p>
        <label>{{ replacing ? t('新 QQ 号', 'New QQ number') : t('QQ 号', 'QQ number') }}<input v-model.trim="qq" :readonly="sent || busy" required inputmode="numeric" pattern="[1-9][0-9]{4,11}" maxlength="12" :placeholder="t('请输入本人 QQ 号', 'Your QQ number')"></label>
        <template v-if="sent">
          <p>{{ t(`验证码已发送至 ${qq}@qq.com，10 分钟内有效。`, `We sent a code to ${qq}@qq.com. It expires in 10 minutes.`) }}</p>
          <label>{{ t('邮箱验证码', 'Email verification code') }}<input v-model.trim="code" required autocomplete="one-time-code" inputmode="numeric" maxlength="6" pattern="[0-9]{6}" :placeholder="t('6 位验证码', '6-digit code')"></label>
        </template>
        <p v-if="error" role="alert">{{ message(error) }}</p>
        <button class="primary" :disabled="busy">{{ action }}</button>
        <button v-if="sent" type="button" :disabled="busy" @click="sent=false; code=''; error=''">{{ t('重新填写', 'Edit QQ number') }}</button>
      </form>
    </dialog>
  </section>
</template>

<script setup>
import { t, message } from '@/i18n/minecraft'
import { computed, onMounted, ref } from 'vue'
import playerApi from '@/api/playerClient'
import { usePlayerAuthStore } from '@/stores/playerAuth'
const auth = usePlayerAuthStore()
const account = ref({})
const mode = ref('')
const replacing = computed(() => mode.value === 'change')
const dialog = ref(null)
const qq = ref('')
const code = ref('')
const sent = ref(false)
const busy = ref(false)
const error = ref('')
const failure = ref('')
const base = '/minecraft-bindings'
const refreshing = computed(() => busy.value && !mode.value)
const steps = computed(() => {
  const { qq: number, permission, game_name: name, changes_left: left } = account.value
  const titles = [t('绑定 QQ 账号', 'Link QQ account'), t('在模组群登记 QQ 号', 'Register in the QQ group'), t('绑定正版 Minecraft 账号', 'Link Minecraft account')]
  if (failure.value || !permission) {
    return titles.map(title => ({ title, status: failure.value ? t('查询失败', 'Unavailable') : t('查询中…', 'Checking…') }))
  }
  const allowed = permission === 'allowed'
  const banned = permission === 'banned'
  return [
    {
      title: titles[0], status: number ? t('已绑定', 'Linked') : t('未绑定', 'Not linked'),
      tone: number ? 'done' : 'current',
      detail: t('QQ 号　', 'QQ number: ') + (number || t('无', 'None')),
      mode: 'qq', action: !number && t('绑定 QQ', 'Link QQ'),
    },
    {
      title: titles[1], status: banned ? t('已封禁', 'Banned') : allowed ? t('已登记', 'Registered') : t('待登记', 'Pending'),
      tone: banned ? 'blocked' : allowed ? 'done' : number ? 'current' : 'pending',
      detail: number && !allowed && !banned ? t('请在模组群申请登记当前 QQ 号。', 'Ask a group admin to register this QQ number.')
        : t('登记人　', 'Registered by: ') + (account.value.registered_by_name || t('无', 'None')),
    },
    {
      title: titles[2], status: name ? t('已绑定', 'Linked') : t('未绑定', 'Not linked'),
      tone: name ? 'done' : allowed ? 'current' : 'pending',
      detail: name ? t('正版角色　', 'Minecraft profile　') + name + t(`（本月可换绑 ${left}/3）`, ` (changes left: ${left}/3)`)
        : t('游戏内登陆角色后，服务器会自动完成绑定。', 'The server automatically links your Minecraft profile when you sign in to the game.'),
    },
  ]
})
const action = computed(() => {
  if (replacing.value) return sent.value ? t('验证并换绑', 'Verify and change') : t('发送验证码', 'Send code')
  if (sent.value) return t('验证并绑定', 'Verify and link')
  return auth.emailVerified && auth.email?.toLowerCase() === qq.value + '@qq.com' ? t('直接绑定', 'Link now') : t('发送验证码', 'Send code')
})
function reset() {
  qq.value = code.value = error.value = mode.value = ''
  sent.value = false
}
function show(type) {
  reset()
  mode.value = type
  dialog.value.showModal()
}
async function request(operation) {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    const {data} = await operation()
    if (data.sent) {
      sent.value = true
      return
    }
    if (!data.data?.permission || typeof data.data.can_join !== 'boolean') {
      throw new Error('Invalid Minecraft binding response')
    }
    account.value = data.data
    failure.value = ''
    dialog.value?.close()
  } catch (e) {
    error.value = e.response?.data?.message || '暂时无法处理，请稍后重试'
    if (!dialog.value?.open) failure.value = error.value
  } finally { busy.value = false }
}
function submit() {
  const previous = replacing.value ? account.value.qq : null
  if (previous === qq.value) {
    error.value = '新 QQ 号与当前绑定的 QQ 号相同。'
    return
  }
  return request(() => playerApi.post(base + (sent.value ? '/qq/verify' : '/qq/send'),
    {qq:qq.value,code:code.value,previous_qq:previous}))
}
function load() {
  return request(() => playerApi.get(base))
}
onMounted(load)
</script>

<style scoped>
.bindings { container-type: inline-size; min-width: 0; font-size: 14px; line-height: 1.5; }
.account-heading, .profile, .step-heading, .detail, .dialog-title {
  display: flex; align-items: center; justify-content: space-between; gap: 6px 10px;
}
.profile { padding: 13px 0 15px; border-bottom: 1px solid var(--divider); }
.identity { min-width: 0; display: flex; align-items: baseline; gap: 2px 10px; flex-wrap: wrap; }
.identity a { min-width: 0; overflow-wrap: anywhere; font-size: 17px; color: var(--ink); }
.identity span { font-size: 13px; color: var(--muted); }
.bindings button:not(.primary) { color: var(--accent); flex-shrink: 0; min-height: 30px; }
.bindings button.logout { color: var(--muted); }
.bindings button:disabled { color: var(--muted); cursor: wait; }
.bindings button:not(.primary):enabled:hover, .identity a:hover { text-decoration: underline; text-underline-offset: 3px; }
.steps { display: grid; grid-template-rows: repeat(2, minmax(69px, 1fr)) auto; margin: 0; padding: 0; list-style: none; }
.steps li {
  --tone: #667386;
  --marker: #b8c3cf;
  position: relative;
  display: grid;
  grid-template-columns: 22px minmax(0, 1fr); align-content: start;
  column-gap: 12px;
  padding-top: 20px;
}
.steps .done { --tone: #12643f; --marker: #22865b; }
.steps .current { --tone: var(--accent); --marker: var(--accent); }
.steps .blocked { --tone: #a12b25; --marker: #b93630; }
.steps li:not(:last-child)::before {
  content: '';
  position: absolute;
  left: 10px;
  top: 32px;
  bottom: -32px;
  width: 2px;
  background: #dce2e9;
}
.steps .done:not(:last-child)::before { background: var(--marker); }
.dot {
  position: relative;
  place-self: start center;
  margin-top: 1px;
  width: 22px;
  height: 22px;
  border-radius: 50%;
  background: var(--marker);
  box-shadow: inset 0 0 0 2px var(--marker), inset 0 0 0 5px white;
}
.done .dot, .blocked .dot { box-shadow: none; }
.done .dot::after {
  content: '';
  position: absolute;
  left: 8px;
  top: 5px;
  width: 6px;
  height: 10px;
  border: solid white;
  border-width: 0 2px 2px 0;
  box-sizing: border-box; transform: rotate(45deg);
}
.step-heading { font-size: 16px; flex-wrap: wrap; }
@container (max-width: 285px) {
  .steps li { column-gap: 7px; }
  .step-heading { font-size: 14px; line-height: 24px; column-gap: 4px; }
}
.step-heading .status { color: var(--tone); font-size: 14px; font-weight: 400; line-height: 1.5; white-space: nowrap; }
.bindings .steps button.change-qq {
  color: var(--tone);
  margin-block: -3px;
  text-decoration: underline;
  text-underline-offset: 3px;
}
.detail { grid-column: 2; color: var(--muted); overflow-wrap: anywhere; }
.detail { margin-top: 4px; flex-wrap: wrap; }
.detail > span { min-width: 0; }
.detail button { margin-block: -4px; }

.bindings p { color: var(--muted); line-height: 1.75; overflow-wrap: anywhere; }
dialog { width: min(420px,92vw); border: 0; padding: 24px; color: var(--ink); background: white; margin: auto; }
dialog::backdrop { background: #0b1426bb; }
dialog p, dialog label { display: block; margin: 14px 0; }
dialog input { display: block; width: 100%; margin-top: 7px; padding: 10px; border: 1px solid #bbc3ce; font-size: 16px; }
.primary { margin-right: 16px; }
.bindings [role=alert] { color: #94291d; }
</style>
