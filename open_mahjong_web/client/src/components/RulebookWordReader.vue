<template>
  <el-dialog v-model="visible" append-to-body width="min(980px, 96vw)" top="3vh"
    :title="doc.title" @opened="load" @closed="$emit('close')">
    <div class="reader-tools">
      <el-button-group v-if="state === 'ready'">
        <el-button :disabled="zoom <= 0.3" aria-label="缩小" @click="zoom -= 0.1">−</el-button>
        <el-button @click="fitWidth">适应宽度</el-button>
        <el-button :disabled="zoom >= 2" aria-label="放大" @click="zoom += 0.1">＋</el-button>
      </el-button-group>
      <a :href="doc.url" :download="doc.filename">下载 Word</a>
    </div>
    <div ref="viewport" class="reader-viewport" tabindex="0" :aria-label="doc.title">
      <p v-if="state === 'loading'" role="status">正在加载规则书…</p>
      <p v-if="state === 'error'" role="alert">
        无法显示文档，请下载 Word 原件或
        <el-button link type="primary" @click="load">重试</el-button>
      </p>
      <div ref="paper" class="paper" :style="{ zoom }"></div>
    </div>
  </el-dialog>
</template>

<script setup>
import { onBeforeUnmount, ref } from 'vue'

const props = defineProps({ doc: { type: Object, required: true } })
defineEmits(['close'])
const visible = ref(true)
const state = ref('loading')
const viewport = ref(null)
const paper = ref(null)
const zoom = ref(1)
const controller = new AbortController()
const observer = new ResizeObserver(fitWidth)

function fitWidth() {
  if (!paper.value || !viewport.value) return
  const width = paper.value.offsetWidth
  if (width) zoom.value = Math.min(1, (viewport.value.clientWidth - 16) / width)
}

async function load() {
  state.value = 'loading'
  const { signal } = controller
  try {
    const [{ renderAsync }, response] = await Promise.all([
      import('docx-preview'),
      fetch(props.doc.url, { signal }),
    ])
    if (!response.ok) throw new Error(String(response.status))
    const content = document.createElement('div')
    await renderAsync(await response.arrayBuffer(), content, null, {
      inWrapper: false,
      renderAltChunks: false,
      useBase64URL: true,
    })
    if (signal.aborted) return
    paper.value.replaceChildren(content)
    state.value = 'ready'
    observer.observe(viewport.value)
    fitWidth()
  } catch {
    if (!signal.aborted) state.value = 'error'
  }
}

onBeforeUnmount(() => {
  controller.abort()
  observer.disconnect()
})
</script>

<style scoped>
.reader-tools {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
  gap: 8px;
  flex-wrap: wrap;
}

.reader-tools a {
  color: #603ba8;
  margin-left: auto;
}

.reader-tools :deep(button) {
  font-weight: 400;
  padding-inline: 12px;
}

.reader-viewport {
  height: 72vh;
  height: 72dvh;
  overflow: auto;
  overscroll-behavior: contain;
  background: #edeef2;
}

.reader-viewport > p {
  text-align: center;
  padding: 24px;
}

.paper {
  width: max-content;
  margin: auto;
  padding-block: 10px;
  color: #111;
  text-align: left;
}

.paper :deep(section.docx) {
  margin-inline: auto;
  background: white;
  box-shadow: 0 1px 5px #0002;
}

.paper :deep(section.docx + section.docx) {
  margin-top: 14px;
}
</style>
