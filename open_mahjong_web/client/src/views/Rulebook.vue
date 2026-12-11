<template>
  <PageShell>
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
  </PageShell>
</template>

<script setup>
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import PageShell from '@/components/layout/PageShell.vue'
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

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

.rulebook {
  --accent: #a78bfa;
  --accent-deep: #7c5fd4;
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

/* 主规则 / 子规则：flex 换行即可，无需断点 */
.tab-bar {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  min-width: 0;
  margin-bottom: 16px;
  padding-bottom: 12px;
  border-bottom: 1px solid #eee;
}

.tab-bar:only-child,
.subrule-bar {
  margin-bottom: 0;
}

.tab-bar:only-child {
  padding-bottom: 0;
  border-bottom: 0;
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

.rule-section h2 {
  margin: 0 0 6px;
  font-size: 1.15rem;
  font-weight: 400;
  color: #222;
  overflow-wrap: anywhere;
}

.rule-description {
  margin: 0;
  font-size: 13px;
  line-height: 1.6;
  color: #666;
  overflow-wrap: break-word;
}

.inline-rule-text {
  min-width: 0;
  font-size: 16px;
  line-height: 1.9;
  overflow-wrap: break-word;
}

.inline-rule-text p {
  margin: 0 0 20px;
}

/*
 * 阅读器：宽度吃满容器，高度随视口流式变化；
 * dvh 让移动端地址栏收放时不跳，vh 作为旧浏览器回退。
 */
.rulebook-reader {
  display: block;
  box-sizing: border-box;
  width: 100%;
  max-width: 100%;
  height: clamp(320px, 70vh, 760px);
  height: clamp(320px, 70dvh, 760px);
  border: 0;
  border-radius: 12px;
  background: #fafbf8;
}

/* auto-fit：列数由内容宽度决定，手机自然 1 列 */
.docs-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
  gap: clamp(10px, 2vw, 12px);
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

.doc-card h3 {
  margin: 0;
  font-size: 0.95rem;
  font-weight: 400;
  color: #222;
  overflow-wrap: anywhere;
}

.doc-desc {
  flex: 1;
  margin: 0;
  color: #666;
  font-size: 13px;
  line-height: 1.55;
  overflow-wrap: break-word;
}

.doc-hint {
  margin: 0;
  color: #666;
  font-size: 13px;
  line-height: 1.55;
  overflow-wrap: break-word;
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
