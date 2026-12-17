import { computed } from 'vue'
import { locale } from './index.js'

export const english = computed(() => locale.value === 'en')
export const t = (zh, en) => english.value ? en : zh

const errors = {
  '登录失败，请稍后重试。': 'Sign-in failed. Please try again.',
  '账户或密码错误': 'Incorrect username or password.',
  '用户名或密码错误': 'Incorrect username or password.',
  '游客账号不能登录网站': 'Guest accounts cannot sign in here.',
  '请输入用户名或邮箱和密码': 'Enter your username or email and password.',
  '请输入正确的 QQ 号。': 'Enter a valid QQ number.',
  'QQ 绑定已变化，请刷新后重试。': 'Your QQ number has changed. Refresh and try again.',
  '新 QQ 号与当前绑定的 QQ 号相同。': 'Enter a different QQ number.',
  'QQ 号已被封禁，无法换绑，请联系管理员。': 'A banned QQ number cannot be changed. Contact an admin.',
  '该 QQ 号已绑定其他账号，请更换 QQ 号。': 'This QQ number is linked to another account. Use a different number.',
  '请等待 60 秒再发送验证码。': 'Wait 60 seconds before requesting another code.',
  '验证码发送失败，请稍后重试。': 'Could not send the code. Please try again later.',
  '请填写 QQ 号和六位验证码。': 'Enter your QQ number and the six-digit code.',
  '验证码错误或已失效，请重试。': 'The code is incorrect or expired. Please try again.',
  '请核对正版角色后再试。': 'Check your Minecraft profile and try again.',
  '登录请求已过期，请在游戏中重新登录。': 'Request expired. Sign in again in Minecraft.',
  '已绑定角色发生变化，请重新登录。': 'Your linked profile changed. Sign in again.',
  'QQ 号尚未登记官服资格。': 'Your QQ number is not registered for this server.',
  '官服资格已被封禁。': 'You have been banned from this server.',
  '账号暂时无法进服。': 'This account cannot join at the moment.',
  '请先完成 QQ 绑定。': 'Link your QQ account first.',
  '本月已更换 3 次，请下月再试。': 'You have used all three changes this month. Try again next month.',
  '该身份已绑定，请先核对账号。': 'This account is already linked. Check your account details.',
}
export function message(source) {
  if (!english.value || !source) return source
  return Object.hasOwn(errors, source) ? errors[source] : 'Request failed. Please try again later.'
}
