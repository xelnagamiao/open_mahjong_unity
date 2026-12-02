<template>
  <div class="rulebook">
    <header class="page-banner">
      <h1>规则书</h1>
      <p>选择主规则，查阅对应玩法的规则书和牌例。</p>
    </header>

    <div class="panel">
      <nav class="tab-bar" aria-label="主规则">
        <RouterLink
          v-for="group in rulebookGroups"
          :key="group.rule"
          :to="{ name: 'Rulebook', params: { rule: group.rule } }"
          class="tab-pill"
          :class="{ 'is-active': activeGroup === group }"
          :aria-current="activeGroup === group ? 'true' : undefined"
        >{{ group.label }}</RouterLink>
      </nav>

      <section v-if="activeGroup" class="rule-section">
        <h2>{{ activeGroup.label }}</h2>
        <nav v-if="activeGroup.subRules.length > 1" class="tab-bar subrule-bar" aria-label="子规则">
          <RouterLink
            v-for="sub in activeGroup.subRules"
            :key="sub.sub_rule"
            :to="{ name: 'Rulebook', params: { rule: activeGroup.rule }, query: { sub_rule: sub.sub_rule } }"
            class="tab-pill"
            :class="{ 'is-active': activeSubRule === sub }"
            :aria-current="activeSubRule === sub ? 'page' : undefined"
          >{{ sub.label }}</RouterLink>
        </nav>

        <p v-if="content.description && activeGroup.rule !== 'shangrao'" class="rule-description">
          {{ content.description }}
        </p>
        <div v-if="content.inlineText" class="inline-rule-text">
          <p v-for="line in content.inlineText" :key="line">{{ line }}</p>
        </div>
        <iframe v-else-if="activeGroup.rule === 'shangrao'" class="rulebook-reader"
          :src="content.docs[0].url" title="上饶麻将规则书"></iframe>
        <div v-else-if="content.docs?.length" class="docs-grid">
          <article v-for="doc in content.docs" :key="doc.url" class="doc-card">
            <h3>{{ doc.title }}</h3>
            <p v-if="doc.desc && doc.desc !== content.description" class="doc-desc">{{ doc.desc }}</p>
            <p v-if="doc.readHint" class="doc-hint">{{ doc.readHint }}</p>
            <div class="doc-actions">
              <el-button tag="a" type="primary" size="small" :href="doc.url" target="_blank" rel="noopener noreferrer">
                {{ doc.readLabel || (doc.filename?.endsWith('.docx') ? '获取规则文档' : '在新标签页阅读') }}
              </el-button>
              <el-button v-if="doc.filename" tag="a" size="small" :href="doc.url"
                :download="doc.filename" target="_blank" rel="noopener noreferrer">
                {{ /\.docx?$/.test(doc.filename) ? '下载 Word' : doc.filename.endsWith('.html') ? '下载规则' : '下载 PDF' }}
              </el-button>
            </div>
          </article>
        </div>
      </section>
    </div>
  </div>
</template>

<script setup>
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { rulebookGroups } from '../constants/rulebookCatalog.js'
import { getRulebookContent } from '../constants/rulebookContent.js'
import { displayHongKongProfile } from '../utils/hongKongRoomConfig.js'

const route = useRoute()
const activeGroup = computed(() => rulebookGroups.find(group => group.rule === route.params.rule))
const activeSubRule = computed(() => {
  if (!activeGroup.value) return
  const requested = activeGroup.value.rule === 'hongkong'
    ? displayHongKongProfile({ sub_rule: route.query.sub_rule, hk_new13_version: route.query.new13_version })
    : route.query.sub_rule
  const profiles = activeGroup.value.subRules
  return profiles.find(sub => sub.sub_rule === requested) ?? profiles[0]
})
const content = computed(() => getRulebookContent(activeGroup.value.rule, activeSubRule.value.sub_rule))
</script>

<style scoped>
.rulebook-reader { width: 100%; height: 78vh; min-height: 480px; border: 0; border-radius: 12px; background: #fafbf8; }
.inline-rule-text { font-size: 16px; line-height: 1.9; }
.inline-rule-text p { margin: 0 0 20px; }
.rulebook {
  --accent: #a78bfa;
  --accent-deep: #7c5fd4;
  color: #333;
}

.page-banner {
  background: var(--accent);
  color: #fff;
  padding: 22px 20px;
  margin-bottom: 0;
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
  padding: 16px;
}

.tab-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-bottom: 16px;
  padding-bottom: 12px;
  border-bottom: 1px solid #eee;
}

.tab-bar:only-child, .subrule-bar {
  margin-bottom: 0;
}

.tab-bar:only-child {
  padding-bottom: 0;
  border-bottom: 0;
}

.tab-pill {
  display: inline-flex;
  align-items: center;
  padding: 6px 12px;
  border: 1px solid #e0e0e0;
  background: #fafafa;
  color: #555;
  font-size: 13px;
  cursor: pointer;
  font-family: inherit;
  font-weight: 400;
  text-decoration: none;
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

.rule-section {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.rule-section h2 {
  margin: 0 0 6px;
  font-size: 1.15rem;
  font-weight: 400;
  color: #222;
}

.rule-description {
  margin: 0;
  font-size: 13px;
  line-height: 1.6;
  color: #666;
}

.docs-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 260px), 1fr));
  gap: 12px;
}

.doc-card {
  background: #fafafa;
  border: 1px solid #eee;
  padding: 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.doc-card:hover {
  border-color: #d4c4ff;
  background: #f8f5ff;
}

.doc-card h3 {
  margin: 0;
  font-size: 0.95rem;
  font-weight: 400;
  color: #222;
}

.doc-desc {
  margin: 0;
  color: #666;
  font-size: 13px;
  line-height: 1.55;
  flex: 1;
}

.doc-actions {
  display: flex;
  gap: 8px;
  margin-top: auto;
  flex-wrap: wrap;
}

.doc-actions :deep(.el-button) { font-weight: 400; }
.doc-hint { margin: 0; color: #666; font-size: 13px; line-height: 1.55; }

</style>
