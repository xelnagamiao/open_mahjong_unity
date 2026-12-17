<template>
  <div class="mc" data-no-translate :lang="english ? 'en' : 'zh-CN'">
    <header>
      <nav>
        <a class="brand" :href="platform">{{ t('回到主站', 'Main site') }}</a>
        <a href="#downloads">{{ t('模组下载', 'Downloads') }}</a>
        <a href="#account">{{ auth.isLoggedIn ? t('我的账号', 'My account') : t('登录', 'Sign in') }}</a>
        <router-link class="manage" to="/minecraft-admin">{{ t('管理后台', 'Admin') }}</router-link>
        <select class="language" :aria-label="t('语言', 'Language')" :value="languageMode" @change="chooseLanguage($event.target.value)">
          <option value="auto">{{ t('跟随系统', 'Auto') }}</option>
          <option value="zh-CN" lang="zh-CN">中文</option>
          <option value="en" lang="en">English</option>
        </select>
      </nav>
    </header>
    <main>
      <section class="hero">
        <div class="intro">
          <h1>Salasasa <span>for Minecraft</span></h1>
          <button class="address" :aria-label="t('复制官服地址 mc.salasasa.cn', 'Copy server address mc.salasasa.cn')" @click="copy('mc.salasasa.cn')">
            <span>{{ t('复制服务器地址', 'Copy address') }}</span><span>mc.salasasa.cn</span>
          </button>
        </div>
        <section class="gallery" :aria-label="t('模组实机截图', 'Gameplay screenshots')" @mouseenter="hover = true" @mouseleave="hover = false"
          @keydown.left.prevent="step(-1)" @keydown.right.prevent="step(1)">
          <button class="picture" :aria-label="t('放大截图', 'Enlarge screenshot')" @click="preview.showModal()"
            @touchstart.passive="touchX = $event.touches[0].clientX" @touchend="swipe">
            <img v-for="(shot,i) in shots" :key="shot[0]" :class="{visible: i === index}"
              :src="asset(shot)" :alt="shot[1]" :aria-hidden="i !== index" :fetchpriority="i ? 'low' : 'high'">
          </button>
          <button class="arrow prev" :aria-label="t('上一张', 'Previous')" @click="step(-1)"><ArrowLeftBold /></button>
          <button class="arrow next" :aria-label="t('下一张', 'Next')" @click="step(1)"><ArrowRightBold /></button>
          <button class="playback" :aria-label="paused ? t('自动播放', 'Play') : t('暂停播放', 'Pause')" @click="paused = !paused">
            <VideoPlay v-if="paused" /><VideoPause v-else />
          </button>
          <div class="pagination" role="group" :aria-label="t('选择实机截图', 'Choose a screenshot')">
            <button v-for="([id, title], i) in shots" :key="id"
              :aria-label="english ? `Slide ${i+1} of ${shots.length}, ${title}` : `第 ${i + 1} 张，共 ${shots.length} 张，${title}`"
              :aria-current="index === i ? 'true' : undefined" :title="title" @click="select(i)" />
          </div>
        </section>
      </section>
      <div class="columns">
        <section class="panel downloads" id="downloads">
          <div class="heading">
            <h2>{{ t('模组下载', 'Downloads') }}</h2>
            <button class="help panel-tool" @click="guide.showModal()">{{ t('安装指南', 'Installation guide') }}</button>
          </div>
          <article v-for="mod in mods" :key="mod.id">
            <img :src="'/mc-home/' + mod.id + '.png'" alt="">
            <h3>{{ mod.name }} <small>v{{ mod.version }}</small></h3>
            <p>{{ mod.description }}</p>
            <div class="actions">
              <select v-model="choices[mod.id].loader" :aria-label="mod.name + t(' 加载器', ' loader')">
                <option v-for="loader in loaders" :key="loader" :value="loader">{{ loader }}</option>
              </select>
              <select v-model="choices[mod.id].game" :aria-label="mod.name + t(' 游戏版本', ' Minecraft version')">
                <option v-for="game in gameVersions" :key="game" :value="game">{{ game }}</option>
              </select>
              <a class="action" :href="jar(mod)" :aria-label="t('下载 ', 'Download ') + mod.name + ' ' + target(mod) + ' JAR'" download>{{ t('下载 JAR', 'Download JAR') }}</a>
              <a class="github" :href="repository(mod)" target="_blank" rel="noopener noreferrer" :aria-label="mod.name + t(' GitHub 仓库', ' on GitHub')">GitHub</a>
            </div>
          </article>
          <a class="action bundle" href="/minecraft-mod/salasasa-mc-1.21.1-0.1.16.0-0.0.3.0.mrpack" download>{{ t('下载整合包', 'Download modpack') }} · Fabric 1.21.1</a>
        </section>
        <aside class="panel sidebar">
          <section id="account" class="sign-in">
            <p v-if="!auth.loaded" role="status">{{ t('正在加载账号…', 'Loading account…') }}</p>
            <template v-else-if="auth.isLoggedIn">
              <MinecraftBindings :key="auth.userId" />
            </template>
            <template v-else>
              <h2>{{ t('登录 Salasasa 账号', 'Sign in to Salasasa') }}</h2>
              <p v-if="route.query.manage" class="login-hint">{{ t('请使用有 Minecraft 管理权限的账号登录。', 'Sign in with a Minecraft administrator account.') }}</p>
              <form @submit.prevent="submitLogin">
                <label>{{ t('用户名 / 邮箱', 'Username or email') }}<input v-model.trim="username" name="username" autocomplete="username" required /></label>
                <label>{{ t('密码', 'Password') }}<input v-model="password" name="password" type="password" autocomplete="current-password" required /></label>
                <div class="heading">
                  <label><input type="checkbox" v-model="keepLoggedIn" /> {{ t('保持登录状态 30 天', 'Stay signed in for 30 days') }}</label>
                  <router-link to="/forgot-password">{{ t('忘记密码', 'Forgot password?') }}</router-link>
                </div>
                <p v-if="loginError" role="alert">{{ message(loginError) }}</p>
                <button type="submit" class="action" :disabled="submitting">{{ submitting ? t('登录中…', 'Signing in…') : t('登录', 'Sign in') }}</button>
                <router-link class="register" :to="{ path: '/register', query: { redirect: home } }">{{ t('注册账号', 'Create account') }}</router-link>
              </form>
            </template>
          </section>
          <section class="community">
            <h2>{{ t('游玩官服流程', 'How to join the server') }}</h2>
            <ol>
              <li>{{ t('添加模组交流群', 'Join our QQ group') }} <button :aria-label="t('复制群号 1136412504', 'Copy group number 1136412504')" :title="t('复制群号', 'Copy group number')" @click="copy('1136412504')">1136412504</button></li>
              <li>{{ t('在群文件中下载并安装整合包', 'Download and install the server modpack from the QQ group files.') }}</li>
              <li>{{ t('在群内申请官服资格，由管理员登记 QQ 号', 'Ask a group admin to register your QQ number for server access.') }}</li>
              <li>{{ t('登录 Salasasa 账号，验证并绑定 QQ 号', 'Sign in to Salasasa and verify your QQ number.') }}</li>
              <li>{{ t('用正版 Java 版连接官服，在游戏内登录 Salasasa 账号', 'Connect with your Minecraft Java Edition account and sign in to Salasasa in the game.') }}</li>
              <li>{{ t('游戏内登陆正版角色后，服务器自动完成绑定，即可游玩', 'After you sign in with your Minecraft profile in game, the server automatically links it and you can play.') }}</li>
            </ol>
          </section>
        </aside>
      </div>
    </main>
    <dialog class="preview" ref="preview" @click.self="preview.close()" @keydown.left.prevent="step(-1)" @keydown.right.prevent="step(1)">
      <img :src="asset(shots[index])" :alt="shots[index][1]">
      <button class="arrow prev" :aria-label="t('上一张', 'Previous')" @click="step(-1)"><ArrowLeftBold /></button>
      <button class="arrow next" :aria-label="t('下一张', 'Next')" @click="step(1)"><ArrowRightBold /></button>
      <button class="close-preview" :aria-label="t('关闭', 'Close')" @click="preview.close()"><Close /></button>
      <span class="caption">{{ shots[index][1] }} · {{ index + 1 }}/{{ shots.length }}</span>
    </dialog>
    <dialog ref="guide" class="panel guide">
      <div class="heading"><h2>{{ t('安装指南', 'Installation guide') }}</h2><button :aria-label="t('关闭', 'Close')" @click="guide.close()"><Close /></button></div>
      <p>{{ t('请选择与游戏实例相同的加载器和 Minecraft 版本。Fabric 还需安装对应版本的 Fabric API。1.21.x 使用 Java 21，26.x 使用 Java 25。', 'Match the loader and Minecraft version to your instance. Fabric also requires the matching Fabric API. Use Java 21 for 1.21.x or Java 25 for 26.x.') }}</p>
      <p>{{ t('单独安装时，将 JAR 文件放入游戏实例的', 'For manual installation, put the JAR files in your instance’s') }} <code>mods/</code> {{ t('目录并重启游戏。升级时需移出同一模组的旧版 JAR。多人联机时，客户端与服务端均需安装。', 'folder and restart the game. Remove older versions before upgrading. For multiplayer, install the mods on both client and server.') }}</p>
      <p>{{ t('整合包固定为 Fabric 1.21.1，包含麻将、棋类和转播三个模组，可通过支持 Modrinth 格式的启动器导入。官服地址为', 'The Fabric 1.21.1 modpack includes Mahjong, Boardgames and Broadcast. Import it with a Modrinth-compatible launcher. Server address') }} <code>mc.salasasa.cn</code>{{ t('。', '.') }}</p>
      <button class="action" v-for="mod in mods" :key="mod.id" @click="copy(origin + jar(mod))">{{ t('复制链接', 'Copy link') }} · {{ mod.name }} · {{ target(mod) }}</button>
      <p role="status">{{ notice }}</p>
    </dialog>
    <div v-if="notice && !guide?.open" class="toast" role="status">{{ notice }}</div>
  </div>
</template>

<script setup>
import { english, t, message } from '@/i18n/minecraft'
import { computed, nextTick, onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { usePlayerAuthStore } from '@/stores/playerAuth'
import { setLocale, restorePersistentLocale } from '@/i18n'
import { detectBrowserLocale } from '@/i18n/locale-utils'
import MinecraftBindings from '@/components/MinecraftBindings.vue'

// Scope explicit choices to the two-language Minecraft page.
const languageKey = 'salasasa.minecraft.language'
const languageMode = ref('auto')
try {
  const saved = localStorage.getItem(languageKey)
  if (saved === 'zh-CN' || saved === 'en') languageMode.value = saved
} catch { /* Private browsing may block storage. */ }

function applyLanguage() {
  const selected = languageMode.value === 'auto' ? detectBrowserLocale() : languageMode.value
  setLocale(selected === 'en' ? 'en' : 'zh-CN', { persist: false })
}

function chooseLanguage(mode) {
  languageMode.value = mode
  applyLanguage()
  try {
    if (mode === 'auto') localStorage.removeItem(languageKey)
    else localStorage.setItem(languageKey, mode)
  } catch { /* Keep the selection for this visit. */ }
}
applyLanguage()

const auth = usePlayerAuthStore()
const route = useRoute()
const router = useRouter()
watch(() => route.query.manage, async pending => {
  if (!pending) return
  await nextTick()
  document.querySelector('#account input[name=username]')?.focus()
}, { immediate: true })
const origin = window.location.origin
const home = window.location.hostname === 'mc.salasasa.cn' ? '/' : '/minecraft-download'
const platform = import.meta.env.DEV && home !== '/' ? '/' : 'https://salasasa.cn/'
const username = ref('')
const password = ref('')
const keepLoggedIn = ref(true)
const submitting = ref(false)
const loginError = ref('')

async function submitLogin() {
  if (submitting.value) return
  submitting.value = true
  loginError.value = ''
  try {
    await auth.login(username.value, password.value, keepLoggedIn.value)
    password.value = ''
    username.value = ''
    if (route.query.manage) await router.replace('/minecraft-admin')
  } catch (error) {
    loginError.value = error.response?.data?.message || '登录失败，请稍后重试。'
  } finally {
    submitting.value = false
  }
}
const repository = mod => 'https://github.com/xelnagamiao/' + mod.name
const mods = computed(() => [
  {
    id: 'salasasa', version: '0.1.16.0',
    description: t('Salasasa for Minecraft 是一款在Minecraft上支持多种麻将规则的麻将桌模组，支持本地或连接远程服务器进行对局。该mod配置了国标、立直、川麻等多种麻将规则和数十种配置，预设了salasasa示例服务器的连接接口，玩家也可以自己搭建符合SFM服务器接口的任意游戏服务器，或拉取fork二次开发，与朋友在Minecraft上游玩自己设计或喜爱的任意规则。', 'Play Chinese Official, Riichi, Sichuan and other mahjong rules locally or online. Use the built-in Salasasa connection, host a compatible server or adapt the open-source mod to play your own rules with friends.')
  },
  {
    id: 'boardgames', version: '0.0.3.0',
    description: t('Boardgames for Minecraft 是一款支持 Fabric 和 NeoForge 的 Minecraft 棋类模组，支持围棋、五子棋、中国象棋、国际象棋和日本将棋。模组提供实体棋盘、双人对局、旁观、棋谱查看和演示挂盘功能。', 'Play Go, Gomoku, Xiangqi, chess and shogi in Minecraft with Fabric or NeoForge. Play across a physical board, spectate, review games or teach on a demonstration board.')
  },
  {
    id: 'broadcast', version: '0.0.3.0',
    description: t('Broadcast for Minecraft 是一款支持 Fabric 和 NeoForge 的 Minecraft 实时转播模组，提供可拼接的转播屏幕、壁挂式摄像机和立式摄像机。屏幕可显示摄像机采集的场景，也可直接转播麻将桌、棋盘和演示挂盘的对局画面。', 'Build a video wall from connected screens and use freestanding or wall-mounted cameras. Broadcast mahjong, board games, camera views and demonstration boards.')
  }
].map(mod => ({ ...mod, name: mod.id + '_for_minecraft' })))
const loaders = ['Fabric', 'NeoForge']
const gameVersions = ['1.21.1', '1.21.11', '26.1.2', '26.2', '26.3', '26.4']
const choices = ref(Object.fromEntries(mods.value.map(({id}) =>
  [id, { loader: loaders[0], game: gameVersions[0] }])))
const target = mod => choices.value[mod.id].loader + ' ' + choices.value[mod.id].game
function jar(mod) {
  const {loader, game} = choices.value[mod.id]
  return `/minecraft-mod/${mod.name}-${mod.version}+mc${game}-${loader.toLowerCase()}.jar`
}
const shots = computed(() => [
  ['03b-casual-open-hands', t('休闲对局 · 旁观视角', 'Spectating a casual game')],
  ['01-local-3d-gameplay', t('本地 3D 对局', 'Local 3D game')],
  ['06-table-dye-appearance', t('麻将桌染色', 'Table colors')],
  ['02-online-rooms', t('跨平台联机大厅', 'Cross-platform lobby')],
  ['03a-waiting-room-bots', t('机器人与本地房间', 'Bots and local rooms')],
  ['04a-ranked-match', t('段位匹配', 'Ranked matchmaking')],
  ['04b-game-settings', t('牌谱回放', 'Game replay')],
  ['04c-riichi-room-config', t('创建房间', 'Create a room')],
  ['05-satori-table', t('Satori 麻将桌', 'Satori table')]
])
const asset = shot => '/mc-home/' + shot[0] + '.jpg'
const guide = ref(null)
const preview = ref(null)
const index = ref(0)
const hover = ref(false)
const paused = ref(window.matchMedia('(prefers-reduced-motion: reduce)').matches)
const notice = ref('')
let timer, messageTimer, touchX
function select(i) {
  index.value = i
  clearInterval(timer)
  timer = setInterval(() => {
    if (!paused.value && !hover.value && !document.hidden && !document.querySelector('dialog[open]')) step(1)
  }, 5500)
}
function step(delta) {
  select((index.value + delta + shots.value.length) % shots.value.length)
}
function swipe(event) {
  const distance = touchX - event.changedTouches[0].clientX
  if (Math.abs(distance) > 50) step(Math.sign(distance))
}
async function copy(value) {
  try {
    await navigator.clipboard.writeText(value)
    notice.value = value.includes('://') ? t('下载链接已复制', 'Download link copied') : t('已复制 ', 'Copied ') + value
  } catch {
    window.prompt(t('请手动复制', 'Copy manually'), value)
  }
  clearTimeout(messageTimer)
  messageTimer = setTimeout(() => { notice.value = '' }, 2200)
}
onMounted(() => {
  window.addEventListener('languagechange', applyLanguage)
  select(0)
  if (!auth.loaded) auth.fetchMe()
})
onBeforeUnmount(() => {
  window.removeEventListener('languagechange', applyLanguage)
  restorePersistentLocale()
  clearInterval(timer)
  clearTimeout(messageTimer)
})
</script>
<style scoped>

.mc {
  --ink: #1d2432;
  --muted: #606978;
  --divider: #e5e8ed;
  --accent: #b7460b;
  --orange: #ff8a36;
  font-family: "Segoe UI", "PingFang SC", "Microsoft YaHei", sans-serif;
  color: #fff;
  min-height: 100vh;
  isolation: isolate;
  overflow-x: clip;
  padding-bottom: 44px;
  background: #19222f;
}
.mc::before {
  content: '';
  position: fixed;
  inset: 0;
  z-index: -1;
  background: linear-gradient(90deg, #091321c7, #0d19273b 72%),
    linear-gradient(0deg, #0b14268a, transparent 60%), url('/mc-home/lakeside.webp') center / cover;
}
.mc :deep(h2), .mc h3 { font-weight: 400; }
.mc :deep(button), a {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  font: inherit;
  color: inherit;
  background: none;
  border: none;
  text-decoration: none;
  cursor: pointer;
  transition: color .18s, background-color .18s, filter .18s;
}
.mc :deep(svg) { width: 1.18em; height: 1.18em; flex-shrink: 0; }
.mc :deep(button:hover), a:hover { filter: brightness(1.12); }
.mc :deep(button:active), a:active { transform: translateY(1px); }
header { background: #0e172584; backdrop-filter: blur(18px); border-bottom: 1px solid #ffffff24; }
main, nav { width: min(1260px, 92%); margin: auto; }
nav { height: 66px; display: flex; align-items: center; gap: 28px; font-size: 14px; }
nav .brand {
  margin-right: auto;
  color: var(--orange);
  font-size: 15px;
}
nav a:hover { color: var(--orange); }
nav .manage { border: 1px solid #ffffff70; padding: 6px 10px; }
.login-hint { margin-top: 10px; color: var(--muted); font-size: 14px; }
.hero, .columns { display: grid; align-items: center; gap: 24px; }
.hero { grid-template-columns: minmax(0, 38fr) minmax(0, 62fr); padding: 32px 0 28px; }
.intro { justify-self: center; }
h1 {
  color: var(--orange);
  font: 400 clamp(56px, 6.6vw, 92px)/1.03 "Segoe UI", sans-serif;
  letter-spacing: -.04em;
}
h1 span {
  display: block;
  font: 400 .69em/1.16 "Segoe UI", sans-serif;
  color: #fff;
  letter-spacing: -.04em;
}
.mc .address {
  margin-top: 28px;
  background: #101b2b70;
  border: 1px solid #ffffff59;
  backdrop-filter: blur(14px);
  padding: 12px 17px;
  font-size: 17px;
  gap: 12px;
}
.mc .address:hover { background: #152235b3; }
.address span:first-child { font-size: 14px; padding-right: 12px; border-right: 1px solid #ffffff50; }
.gallery, .panel, .preview {
  border: 0;
  box-shadow: 0 12px 40px #09122124;
  min-width: 0;
}
.gallery, .preview { overflow: hidden; background: #101827e0; backdrop-filter: blur(18px); }
.mc .picture { width: 100%; aspect-ratio: 16/9; display: block; position: relative; cursor: zoom-in; touch-action: pan-y; }
.mc .picture:hover { filter: none; }
.picture img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; opacity: 0; transition: opacity .55s; }
.picture img.visible { opacity: 1; }
.gallery { position: relative; }
.gallery::after {
  content: '';
  position: absolute;
  inset: auto 0 0;
  height: 22%;
  background: linear-gradient(transparent, #060d1a99);
  pointer-events: none;
}
.pagination {
  position: absolute;
  bottom: 5px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  z-index: 1;
}
.pagination button { width: 24px; height: 36px; }
.pagination button::before {
  content: '';
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: #ffffff80;
  box-shadow: 0 1px 4px #0006;
}
.pagination button:hover::before, .pagination button[aria-current]::before { background: white; }
.pagination button[aria-current]::before { transform: scale(1.4); }
.mc .arrow, .mc .playback, .mc .close-preview, .caption {
  position: absolute;
  background: #0c1426ad;
  color: #fff;
  backdrop-filter: blur(6px);
}
.mc .arrow {
  top: 50%;
  translate: 0 -50%;
  width: 44px;
  height: 68px;
  font-size: 20px;
}
.prev { left: 0; }
.next { right: 0; }
.mc .playback, .mc .close-preview {
  width: 36px;
  height: 36px;
  top: 12px;
  right: 12px;
}
.mc .arrow:hover, .mc .playback:hover, .mc .close-preview:hover {
  color: var(--orange);
  background: #0c1426e6;
}
.caption {
  bottom: 12px;
  left: 12px;
  padding: 6px 10px;
  font-size: 13px;
  pointer-events: none;
}
.columns { grid-template-columns: 1.8fr 1fr; align-items: start; }
.panel {
  background: #fffffff7;
  backdrop-filter: blur(22px);
  color: var(--ink);
  padding: 25px 30px;
}
.heading { display: flex; align-items: center; justify-content: space-between; }
.mc :deep(h2) { display: flex; align-items: center; gap: 10px; font-size: 22px; line-height: 1.35; }
.downloads { container-type: inline-size; }
.downloads .heading { margin-bottom: 17px; }
.mc :deep(button.panel-tool) {
  min-height: 32px;
  padding: 5px 12px;
  background: #ffeadb;
  color: var(--accent);
  font-size: 14px;
  line-height: 1.5;
}
.mc :deep(button.panel-tool:enabled:hover) { background: #ffdbc2; filter: none; }
article p, .guide p { color: var(--muted); font-size: 14px; line-height: 1.55; }
article {
  display: grid;
  grid-template-columns: auto 1fr auto;
  align-items: center;
  gap: 8px 14px;
  border-top: 1px solid var(--divider);
  padding: 18px 0;
}
article img { width: 44px; height: 44px; object-fit: contain; padding: 6px; background: #eff1f5; border: 1px solid #000; }
article:nth-of-type(3) img { background: #29303d; padding: 9px; }
article p { grid-column: 2/-1; line-height: 1.8; }
.actions {
  grid-column: 3; grid-row: 1; display: grid; gap: 7px;
  grid-template-columns: 108px 92px auto auto;
  font-size: 14px;
}
.actions select {
  min-width: 0; width: 100%; min-height: 38px; padding: 0 7px;
  border: 1px solid #c4ccd6; background: white; color: var(--ink); font: inherit; cursor: pointer;
}
.actions select:hover { border-color: var(--muted); }
.actions :focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
.actions a { min-height: 38px; white-space: nowrap; }
.mc .actions a { padding: 8px 12px; }
.actions .github { color: #242e40; background: #e1e6ed; }
.actions .github:hover { background: #d0d7e2; filter: none; }
h3 { display: flex; flex-direction: column; align-items: flex-start; gap: 3px; font-size: 19px; line-height: 1.3; overflow-wrap: anywhere; }
small { font-size: 12px; color: var(--muted); background: #eef0f4; padding: 2px 6px; }
.mc .action, .mc :deep(.primary) {
  font-size: 14px;
  color: #fff;
  background: #242e40;
  padding: 10px 16px;
}
.mc .action:hover, .mc :deep(.primary:hover) { background: #ac4209; }
.sidebar { display: grid; grid-template-columns: minmax(0,1fr); gap: 22px; }
.mc .action.bundle { display: flex; width: fit-content; margin-left: auto; min-height: 40px; padding: 10px 16px; background: #b7460b; }
.community { padding-top: 20px; border-top: 1px solid var(--divider); }
.community ol { margin: 12px 0 0; padding-left: 1.5em; list-style: decimal; font-size: 15px; line-height: 1.7; }
.community li + li { margin-top: 6px; }
.mc .community button { color: var(--accent); text-decoration: underline; text-underline-offset: 3px; }
dialog { margin: auto; max-width: 92vw; }
dialog::backdrop { background: #0b1426bb; }
.preview { color: white; }
.preview img { display: block; max-width: 88vw; max-height: 78vh; }
.guide { width: 510px; }
.sign-in form { margin-top: 15px; font-size: 14px; }
.sign-in form > label { display: block; margin-bottom: 12px; }
.sign-in input:not([type=checkbox]) {
  display: block;
  width: 100%;
  margin-top: 7px;
  border: 1px solid #bdc5d0;
  padding: 11px;
  font-size: 16px;
}
.sign-in input:focus { outline: 2px solid var(--orange); outline-offset: 1px; }
.sign-in input[type=checkbox] { accent-color: var(--accent); vertical-align: middle; }
.sign-in a { color: var(--accent); }
.sign-in .action, .sign-in .register { width: 100%; margin-top: 18px; }
.sign-in [role=alert] { color: #a42918; margin-top: 12px; }
.mc button:disabled { cursor: wait; opacity: .65; }
.guide p { margin-top: 14px; }
.guide .action { margin: 14px 6px 0 0; padding: 9px; }
.toast { position: fixed; bottom: 30px; left: 50%; transform: translateX(-50%); background: #192233; padding: 12px 22px; white-space: nowrap; }
@media(max-width: 1020px) {
  .panel { padding: 20px; }
  .columns { grid-template-columns: 1.4fr 1fr; }
  .hero, .columns { gap: 16px; }
  article { gap: 9px; }
  article img { width: 42px; height: 42px; }
  .mc .action { padding: 9px; }
}
@media(max-width: 880px) {
  .hero, .columns { grid-template-columns: minmax(0, 1fr); gap: 24px; }
  nav { gap: 14px; height: 56px; }
  .hero { padding: 30px 0 24px; }
  .intro { text-align: center; }
  .mc::before { background: linear-gradient(#09132196, #0b142665), url('/mc-home/lakeside.webp') center / cover no-repeat; }
  h1 { font-size: clamp(52px,14vw,75px); }
  .mc .address { margin-top: 18px; padding: 9px 14px; font-size: 16px; }
  .columns { gap: 19px; }
  .mc :deep(h2) { font-size: 20px; }
}
@media(max-width: 530px) {
  nav .brand { font-size: 14px; }
  nav { gap: 9px; font-size: 13px; }
  .panel { padding: 17px 14px; }
  .gallery { margin-inline: -4vw; }
  .mc .arrow { width: 34px; height: 50px; font-size: 16px; }
  .mc .playback, .mc .close-preview { top: 6px; right: 6px; width: 32px; height: 32px; }
  .caption { bottom: 6px; left: 6px; font-size: 12px; padding: 4px 7px; }
  .pagination { bottom: 0; }
  .mc .address { gap: 8px; font-size: 15px; padding: 10px; }
  .address span:first-child { padding-right: 8px; }
}
@container (max-width: 715px) {
  article { grid-template-columns: auto 1fr; gap: 10px; padding: 16px 0; }
  article p { grid-column: 1/-1; }
  .actions { grid-column: 1/-1; grid-row: 2; grid-template-columns: 1.1fr 1fr 1.15fr 0.9fr; }
  article img { width: 36px; height: 36px; padding: 4px; }
  h3 { font-size: clamp(16px, 5.1cqi, 20px); }
  .mc article .action { padding: 9px 14px; }
}
@container (max-width: 490px) {
  .actions { grid-template-columns: repeat(2, minmax(0, 1fr)); }
}
@media(max-width: 360px) {
  nav .manage { padding: 6px; }
}
@media(prefers-reduced-motion: reduce) { .picture img { transition: none; } }
.language { font: inherit; color: inherit; background: #172337; border: 1px solid #ffffff70; padding: 6px; cursor: pointer; }
@media (max-width: 620px) {
  nav { height: auto; padding: 10px 0; display: grid; grid-template-columns: 1fr 1fr auto; gap: 8px; }
  nav .brand { grid-column: 1 / 3; }
  .language { grid-column: 3; grid-row: 1; }
  nav .manage { text-align: center; }
  .mc:lang(en) .address { flex-wrap: wrap; justify-content: center; }
  .mc:lang(en) .address span:first-child { border: 0; padding: 0; }
}
.mc:lang(en) .sign-in .heading { flex-wrap: wrap; gap: 6px; }
</style>
