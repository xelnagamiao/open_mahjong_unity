<template>
  <PageShell>
    <div class="rulebook">
      <header class="page-banner">
        <h1>规则书</h1>
        <p>按建房顺序选择主规则和子规则，查阅对应规则书。</p>
      </header>

      <div class="panel">
        <h2 class="group-title">主规则</h2>
        <select class="room-picker" aria-label="主规则" :value="activeGroup.rule"
          @change="$router.push({ name: 'Rulebook', params: { rule: $event.target.value } })">
          <option v-for="group in rulebookGroups" :key="group.rule" :value="group.rule">
            {{ group.label }}
          </option>
        </select>
        <nav class="tab-bar main-bar" aria-label="主规则">
          <RouterLink
            v-for="group in rulebookGroups"
            :key="group.rule"
            :to="{ name: 'Rulebook', params: { rule: group.rule } }"
            class="tab-pill"
            :class="{ 'is-active': activeGroup === group }"
            :aria-current="activeGroup === group ? 'true' : undefined"
          >{{ group.label }}</RouterLink>
        </nav>

        <section class="rule-section">
          <h2 class="group-title">子规则</h2>
          <nav class="tab-bar subrule-bar" aria-label="子规则">
            <RouterLink
              v-for="sub in activeGroup.subRules"
              :key="sub.sub_rule"
              :to="{ name: 'Rulebook', params: { rule: activeGroup.rule }, query: { sub_rule: sub.sub_rule } }"
              class="tab-pill"
              :class="{ 'is-active': activeSubRule === sub }"
              :aria-current="activeSubRule === sub ? 'page' : undefined"
            >{{ sub.label }}</RouterLink>
          </nav>

          <h2 class="selection">{{ activeSubRule.label }}</h2>
          <p v-if="ruleContent.description" class="rule-description">{{ ruleContent.description }}</p>
          <div v-for="group in documentGroups" :key="group.label" class="book-group">
            <h3 v-if="group.label">{{ group.label }}</h3>
            <div v-if="group.files.length" class="docs-grid">
              <article v-for="doc in group.files" :key="doc.url" class="doc-card">
                <h4>{{ doc.title }}</h4>
                <p v-if="doc.desc" class="doc-desc">{{ doc.desc }}</p>
                <p v-if="doc.readHint" class="doc-hint">{{ doc.readHint }}</p>
                <div class="doc-actions">
                  <el-button v-if="isWord(doc)" type="primary" size="small" @click="preview = doc">
                    直接阅览
                  </el-button>
                  <el-button v-else tag="a" type="primary" size="small"
                    :href="doc.url" target="_blank" rel="noopener noreferrer">
                    {{ doc.readLabel || (isPdf(doc) ? '阅读 PDF' : '阅读原文') }}
                  </el-button>
                  <el-button v-if="doc.filename && isLocal(doc)" tag="a" size="small"
                    :href="doc.url" :download="doc.filename">
                    {{ isWord(doc) ? '下载 Word' : '下载 PDF' }}
                  </el-button>
                </div>
              </article>
            </div>
            <p v-for="note in group.notes" :key="note">{{ note }}</p>
          </div>
        </section>
        <RulebookWordReader v-if="preview" :key="preview.url" :doc="preview" @close="preview = null" />
      </div>
    </div>
  </PageShell>
</template>

<script setup>
import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import PageShell from '@/components/layout/PageShell.vue'
import RulebookWordReader from '@/components/RulebookWordReader.vue'
import { rulebookGroups } from '../constants/rulebookCatalog.js'
import { getRulebookContent } from '../constants/rulebookContent.js'
import { displayHongKongProfile } from '../utils/hongKongRoomConfig.js'

const route = useRoute()
const preview = ref(null)
watch(() => route.fullPath, () => { preview.value = null })
const activeGroup = computed(() => rulebookGroups.find(group => group.rule === route.params.rule) ?? rulebookGroups[0])
const activeSubRule = computed(() => {
  const requested = activeGroup.value.rule === 'hongkong'
    ? displayHongKongProfile({ sub_rule: route.query.sub_rule, hk_new13_version: route.query.new13_version })
    : route.query.sub_rule
  const profiles = activeGroup.value.subRules
  return profiles.find(sub => sub.sub_rule === requested) ?? profiles[0]
})
const isWord = doc => /\.docx?$/i.test(doc.filename || doc.url || '')
const isPdf = doc => /\.pdf$/i.test(doc.filename || doc.url || '')
const isLocal = doc => typeof doc.url === 'string' && doc.url.startsWith('/')
const ruleContent = computed(() =>
  getRulebookContent(activeGroup.value.rule, activeSubRule.value.sub_rule) ?? { description: '', docs: [], notes: [], supplements: [] },
)
const documentGroups = computed(() => {
  const { docs, notes, supplements } = ruleContent.value
  const groups = [{ label: '', files: docs }]
  if (notes.length || supplements.length) groups.push({ label: '补则', files: supplements, notes })
  return groups
})
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

.rulebook {
  --accent: #7652c5;
  --accent-deep: #603ba8;
  min-width: 0;
  color: #333;
}

.page-banner {
  background: var(--accent);
  color: #fff;
  /* 留白流式，不为了 padding 加断点 */
  padding: clamp(18px, 3.5vw, 22px) clamp(14px, 3.5vw, 20px);
}

.page-banner h1 {
  margin: 0 0 6px;
  font-size: 1.45rem;
  font-weight: 400;
  overflow-wrap: anywhere;
}

.page-banner p {
  margin: 0;
  font-size: 13px;
  line-height: 1.5;
  opacity: 0.95;
}

.panel {
  min-width: 0;
  background: #fff;
  border: 1px solid #e0e0e0;
  border-top: 0;
  padding: clamp(12px, 3vw, 16px);
}

.room-picker {
  display: none;
}

.tab-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  min-width: 0;
  margin-bottom: 16px;
  padding-bottom: 12px;
  border-bottom: 1px solid #eee;
}

.subrule-bar {
  margin-bottom: 0;
}

.group-title {
  margin: 0 0 10px;
  color: #655b74;
  font-size: 14px;
  font-weight: 400;
}

.rule-section .group-title {
  margin-bottom: -4px;
}

.tab-pill {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  box-sizing: border-box;
  /* 长规则名（含俄/德长文案）换行，不截断 */
  max-width: 100%;
  min-width: 0;
  padding: 6px 12px;
  border: 1px solid #e0e0e0;
  background: #fafafa;
  color: #555;
  font-family: inherit;
  font-size: 13px;
  font-weight: 400;
  line-height: 1.35;
  text-align: center;
  text-decoration: none;
  overflow-wrap: anywhere;
  cursor: pointer;
}

.tab-pill:hover {
  border-color: var(--accent);
  color: var(--accent-deep);
}

.tab-pill.is-active {
  background: var(--accent);
  border-color: var(--accent);
  color: #fff;
  font-weight: 400;
}

/* phone 是触控档：点击目标 ≥ 44px；tablet+ 保持原有紧凑外观 */
@include bp.down(tablet) {
  .main-bar {
    display: none;
  }

  .room-picker {
    display: block;
    width: 100%;
    min-height: var(--tap-min);
    margin-bottom: 16px;
    padding: 0 10px;
    background: #fff;
    border: 1px solid #cfc4ea;
    color: var(--accent-deep);
    font: inherit;
    font-weight: 400;
  }

  .tab-pill {
    min-height: var(--tap-min);
    padding: 10px 14px;
  }
}

.rule-section {
  display: flex;
  flex-direction: column;
  gap: 14px;
  min-width: 0;
}

.selection {
  margin: 0 0 6px;
  font-size: 1.15rem;
  font-weight: 400;
  color: #222;
  overflow-wrap: anywhere;
}

.rule-description {
  margin: 0;
  font-size: 13px;
  line-height: 1.65;
  color: #555;
  white-space: pre-line;
  overflow-wrap: break-word;
}

.book-group h3 {
  font-size: 1rem;
  font-weight: 400;
  margin: 4px 0 8px;
}

.book-group p {
  font-size: 14px;
  line-height: 1.8;
  margin: 6px 0;
  overflow-wrap: anywhere;
}

/* 保留空列，只有一本规则书时也占一格。 */
.docs-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 260px), 1fr));
  gap: 12px;
  min-width: 0;
}

.doc-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
  padding: 14px;
  background: #fafafa;
  border: 1px solid #eee;
}

.doc-card:hover {
  border-color: #d4c4ff;
  background: #f8f5ff;
}

.doc-card h4 {
  margin: 0;
  font-size: 0.95rem;
  font-weight: 400;
  color: #222;
  overflow-wrap: anywhere;
}

.doc-desc,
.doc-hint {
  margin: 0;
  color: #666;
  font-size: 13px;
  line-height: 1.55;
  overflow-wrap: break-word;
}

.doc-desc {
  flex: 1;
}

/* 按钮组换行；按钮文案本身也允许换行，不 nowrap */
.doc-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: auto;
  min-width: 0;
}

.doc-actions :deep(.el-button) {
  box-sizing: border-box;
  height: auto;
  min-height: 32px;
  max-width: 100%;
  margin-left: 0;
  text-decoration: none;
  padding-block: 5px;
  font-weight: 400;
  line-height: 1.4;
  white-space: normal;
  overflow-wrap: anywhere;
}

/* el-button + el-button 的 12px 左外边距会破坏换行后的对齐 */
.doc-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

@include bp.down(tablet) {
  .doc-actions :deep(.el-button) {
    min-height: var(--tap-min);
  }
}
</style>
