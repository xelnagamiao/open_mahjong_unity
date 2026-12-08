<template>
  <div class="minecraft-download">
    <header class="page-banner">
      <h1>Salasasa for Minecraft</h1>
      <p>安装Mod，在Minecraft中进行Salasasa对局</p>
    </header>

    <section class="panel release-panel">
      <h2>v{{ MOD_VERSION }}</h2>
      <p class="platform-hint">
        安装要求：Minecraft 1.21.1 和 Fabric Loader 0.19.5 以上版本（客户端与服务端通用）
      </p>
      <div class="action-row">
        <a
          class="download-btn"
          :href="DOWNLOAD_PATH"
          :download="JAR_FILENAME"
        >下载通用 JAR</a>
        <a
          class="mrpack-btn"
          :href="MRPACK_PATH"
          :download="MRPACK_FILENAME"
        >下载 .mrpack 整合包</a>
      </div>
    </section>

    <section class="panel guide-panel">
      <h2>说明</h2>
      <ul>
        <li><strong>安装</strong>：将 <code>{{ JAR_FILENAME }}</code> 拖入启动器或放入客户端/服务端 <code>mods/</code> 目录即安装完毕，这里也提供 <code>.mrpack</code> 格式的整合包下载，有需要也可以进行获取。</li>
        <li><strong>合成</strong>：salasasa 麻将桌 = 任意木板围绕 4 个任意木楼梯；satori 麻将桌 = salasasa 麻将桌 + 1 颗红石。</li>
        <li><strong>备用下载</strong>：无法下载时可<a :href="downloadLink" @click.prevent="copyDownloadLink">复制下载链接</a>。</li>
        <li><strong>Salasasa for Minecraft 玩家群</strong>：1136412504（玩家、腐竹、围观都欢迎）</li>
        <li><strong>GitHub</strong>：<a href="https://github.com/xelnagamiao/salasasa_for_minecraft" target="_blank" rel="noopener noreferrer">https://github.com/xelnagamiao/salasasa_for_minecraft</a></li>
      </ul>
      <p v-if="copyNotice" class="copy-notice" role="status">{{ copyNotice }}</p>
    </section>
  </div>
</template>

<script setup>
import { ref } from 'vue'

const MOD_VERSION = '0.1.12.0'
const JAR_FILENAME = `salasasa_for_minecraft_${MOD_VERSION}.jar`
const MRPACK_FILENAME = `salasasa_for_minecraft-${MOD_VERSION}.mrpack`
const DOWNLOAD_PATH = `/minecraft-mod/${JAR_FILENAME}`
const MRPACK_PATH = `/minecraft-mod/${MRPACK_FILENAME}`
const downloadLink = new URL(DOWNLOAD_PATH, window.location.origin).href
const copyNotice = ref('')

async function copyDownloadLink() {
  copyNotice.value = ''
  try {
    await navigator.clipboard.writeText(downloadLink)
    copyNotice.value = '下载链接已复制到剪贴板。'
  } catch {
    const field = document.createElement('textarea')
    const previousFocus = document.activeElement
    field.value = downloadLink
    field.readOnly = true
    field.style.cssText = 'position:fixed;left:-9999px;font-size:16px'
    document.body.appendChild(field)
    try {
      field.select()
      field.setSelectionRange(0, downloadLink.length)
      if (!document.execCommand('copy')) throw new Error('copy unavailable')
      copyNotice.value = '下载链接已复制到剪贴板。'
    } catch {
      copyNotice.value = '复制失败，请右键或长按“复制下载链接”手动复制。'
    } finally {
      field.remove()
      previousFocus?.focus({ preventScroll: true })
    }
  }
}
</script>

<style scoped>
.minecraft-download {
  --accent: #3c8527;
  --accent-deep: #2d661d;
  color: #333;
  font-weight: 400;
}

.page-banner {
  background: var(--accent);
  color: #fff;
  padding: 22px 20px;
}

.page-banner h1 {
  margin: 0 0 6px;
  font-size: 1.45rem;
  font-weight: 400;
}

.page-banner p {
  margin: 0;
  font-size: 13px;
  line-height: 1.5;
  opacity: 0.95;
}

.panel {
  background: #fff;
  border: 1px solid #e0e0e0;
  border-top: 0;
  padding: 28px 20px;
}

.panel h2 {
  margin: 0 0 12px;
  font-size: 1.2rem;
  font-weight: 400;
  color: #222;
}

.release-panel {
  text-align: center;
}

.platform-hint {
  margin: 0 auto 20px;
  max-width: 640px;
  color: #666;
  font-size: 13px;
  line-height: 1.6;
}

.action-row {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  align-items: center;
  gap: 12px;
}

.download-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 10px 22px;
  background: var(--accent);
  color: #fff;
  border-radius: 4px;
  text-decoration: none;
  font-size: 14px;
}

.download-btn:hover {
  background: var(--accent-deep);
}

.mrpack-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 10px 18px;
  border: 1px solid var(--accent);
  color: var(--accent-deep);
  background: #fff;
  border-radius: 4px;
  text-decoration: none;
  font-size: 14px;
}

.mrpack-btn:hover {
  background: #f2f9ef;
}

.github-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 10px 18px;
  border: 1px solid #6699cc;
  color: #3f72a6;
  background: #fff;
  border-radius: 4px;
  text-decoration: none;
  font-size: 14px;
}

.github-btn:hover {
  background: #f2f7fc;
}

.community-line {
  margin: 10px 0 0;
  color: #555;
  font-size: 13px;
}

.download-fallback {
  margin: 14px 0 0;
  color: #666;
  font-size: 13px;
  line-height: 1.6;
}

.download-fallback a {
  color: var(--accent-deep);
  text-decoration: underline;
}

.copy-notice {
  margin: 10px 0 0;
  color: var(--accent-deep);
  font-size: 13px;
}

.guide-panel {
  line-height: 1.8;
  font-size: 14px;
}

.guide-panel ul {
  padding-left: 20px;
  margin: 0;
}

.guide-panel li + li {
  margin-top: 6px;
}

.guide-panel code {
  background: #f3f4f6;
  padding: 1px 6px;
  border-radius: 3px;
  font-size: 13px;
}

.guide-panel a {
  color: var(--accent-deep);
  text-decoration: underline;
}
</style>
