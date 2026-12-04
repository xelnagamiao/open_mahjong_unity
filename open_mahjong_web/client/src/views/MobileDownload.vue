<template>
  <PageShell>
    <div class="mobile-download">
      <header class="page-banner">
        <h1>{{ page.title }}</h1>
        <p>{{ page.description }}</p>
      </header>

      <section class="panel">
        <h2>{{ download.label }}</h2>
        <p class="platform-hint">{{ download.hint }}</p>
        <div class="action-row">
          <el-button type="success" size="large" class="download-btn" :loading="downloading" @click="handleDownload">
            下载 {{ download.label }}
          </el-button>
          <a
            class="qq-btn"
            href="https://qm.qq.com/q/MGGZV58hOO"
            target="_blank"
            rel="noopener noreferrer"
          >加入QQ群</a>
        </div>
        <p class="download-fallback">如果点击下载无反应，可以点此<a :href="downloadLink" @click.prevent="copyDownloadLink">复制下载链接</a>到其他页面下载</p>
        <p v-if="downloadError" class="download-error" role="alert">{{ downloadError }}</p>
      </section>
    </div>
  </PageShell>
</template>

<script setup>
import PageShell from '@/components/layout/PageShell.vue'
import { ref } from 'vue'
import {
  MOBILE_DOWNLOAD,
  MOBILE_DOWNLOAD_PAGE,
  openMobileDownload,
} from '@/utils/mobileDownload'

const page = MOBILE_DOWNLOAD_PAGE
const download = MOBILE_DOWNLOAD
const downloading = ref(false)
const downloadError = ref('')
const downloadLink = new URL('/android-game/open_mahjong_unity.apk', window.location.origin).href

async function copyDownloadLink() {
  try {
    await navigator.clipboard.writeText(downloadLink)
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
    } catch {
      downloadError.value = '复制失败，请长按“复制下载链接”进行复制。'
    } finally {
      field.remove()
      previousFocus?.focus({ preventScroll: true })
    }
  }
}

async function handleDownload() {
  if (downloading.value) return
  downloading.value = true
  downloadError.value = ''
  try {
    await openMobileDownload()
  } catch (error) {
    downloadError.value = error?.message || '下载失败，请检查网络后重试。'
  } finally {
    downloading.value = false
  }
}
</script>

<style scoped>
.mobile-download {
  --accent: #67c23a;
  --accent-deep: #529b2e;
  color: #333;
  min-width: 0;
}

.page-banner {
  background: var(--accent);
  color: #fff;
  padding: clamp(var(--space-4), 3vw, 22px) clamp(var(--space-4), 4vw, 20px);
}

.page-banner h1 {
  margin: 0 0 6px;
  font-size: 1.45rem;
  font-weight: 400;
  line-height: 1.35;
  overflow-wrap: anywhere;
}

.page-banner p {
  margin: 0;
  font-size: 13px;
  line-height: 1.5;
  opacity: 0.95;
  overflow-wrap: anywhere;
}

.panel {
  background: #fff;
  border: 1px solid #e0e0e0;
  border-top: 0;
  padding: clamp(var(--space-4), 4vw, 28px) clamp(var(--space-3), 4vw, 20px);
  text-align: center;
  min-width: 0;
  overflow-wrap: anywhere;
}

.panel h2 {
  margin: 0 0 10px;
  font-size: 1.2rem;
  font-weight: 400;
  color: #222;
}

.platform-hint {
  margin: 0 0 20px;
  color: #666;
  font-size: 13px;
  line-height: 1.6;
}

.platform-hint,
.download-fallback,
.download-error {
  overflow-wrap: anywhere;
}

.action-row {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  align-items: center;
  gap: var(--space-3);
  min-width: 0;
}

.action-row > * {
  min-width: 0;
}

.download-btn {
  width: 100%;
  max-width: 240px;
}

.download-error {
  margin: 14px 0 0;
  color: #b42318;
  font-size: 13px;
  font-weight: 400;
}

.download-fallback {
  margin: 14px 0 0;
  color: #666;
  font-size: 13px;
  font-weight: 400;
  line-height: 1.6;
}

.download-fallback a {
  color: var(--accent-deep);
  text-decoration: underline;
}

.qq-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: min(120px, 100%);
  max-width: 100%;
  height: 40px;
  padding: 0 20px;
  border-radius: 4px;
  background: #12b7f5;
  color: #fff;
  font-size: 14px;
  font-weight: 400;
  text-align: center;
  text-decoration: none;
  line-height: 1.2;
  overflow-wrap: anywhere;
  box-sizing: border-box;
}

.qq-btn:hover {
  background: #0ea5e0;
  color: #fff;
}

/* 二维码/手机截图等图片一律不超出容器。 */
.mobile-download img {
  max-width: 100%;
  height: auto;
}
</style>
