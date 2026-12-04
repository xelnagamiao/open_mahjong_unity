<template>
  <AppShell
    class="responsive-lab"
    :nav-items="navItems"
    :rail-items="railItems"
    :active="active"
    brand="OMU"
    brand-short="O"
    @navigate="onNavigate"
  >
    <template #actions>
      <el-button size="small" type="primary" plain @click="dialogOpen = true">弹窗</el-button>
    </template>

    <PageShell>
      <header class="lab-head">
        <div class="lab-head__copy">
          <p class="lab-kicker">Batch 0 · 骨架验证</p>
          <h1>响应式页面骨架</h1>
          <p class="lab-desc">
            不接业务逻辑，只验证 768/992/1200 档位：768–991 的 64px 图标栏、≥992 的 App 栏展开、≥1200 的内容侧栏，以及卡片、表格、表单、弹窗的骨架行为。
          </p>
        </div>
        <div class="lab-head__actions">
          <span class="lab-mode">{{ modeLabel }}</span>
          <el-button @click="dialogOpen = true">打开弹窗</el-button>
          <el-button type="primary">主操作</el-button>
        </div>
      </header>

      <CardGrid min="170px">
        <article v-for="stat in stats" :key="stat.label" class="lab-card lab-stat">
          <span class="lab-stat__label">{{ stat.label }}</span>
          <strong class="lab-stat__value">{{ stat.value }}</strong>
          <span class="lab-stat__hint">{{ stat.hint }}</span>
        </article>
      </CardGrid>

      <SplitLayout class="lab-split">
        <section class="lab-card">
          <div class="lab-card__head">
            <div>
              <h2>牌谱列表</h2>
              <p class="lab-muted">窄屏横向滚动；768–991 平板图标栏；≥1200 右侧筛选常驻。</p>
            </div>
            <el-button size="small">导出</el-button>
          </div>

          <div class="lab-table-scroll">
            <el-table :data="rows" style="min-width: 760px" stripe>
              <el-table-column prop="id" label="编号" width="90" />
              <el-table-column prop="player" label="玩家" min-width="140" />
              <el-table-column prop="rule" label="规则" min-width="120" />
              <el-table-column prop="score" label="点数" width="90" />
              <el-table-column label="状态" width="100">
                <template #default="{ row }">
                  <el-tag :type="row.status === '已结算' ? 'success' : 'warning'" size="small">
                    {{ row.status }}
                  </el-tag>
                </template>
              </el-table-column>
              <el-table-column prop="note" label="备注" min-width="220" show-overflow-tooltip />
            </el-table>
          </div>
        </section>

        <template #rail>
          <aside class="lab-card lab-filter">
            <h2>筛选</h2>
            <el-form label-position="top">
              <el-form-item label="规则">
                <el-select placeholder="全部规则">
                  <el-option label="国标麻将" value="guobiao" />
                  <el-option label="立直麻将" value="riichi" />
                  <el-option label="四川麻将" value="sichuan" />
                </el-select>
              </el-form-item>
              <el-form-item label="玩家">
                <el-input placeholder="玩家 ID 或昵称" />
              </el-form-item>
              <el-form-item label="时间">
                <el-date-picker type="date" placeholder="选择日期" />
              </el-form-item>
              <el-button type="primary" class="lab-filter__apply">应用筛选</el-button>
            </el-form>
          </aside>
        </template>
      </SplitLayout>

      <section class="lab-card lab-form-card">
        <div class="lab-card__head">
          <div>
            <h2>表单骨架</h2>
            <p class="lab-muted">auto-fit：每列最小 260px；320 单列、约 583 两列、约 860 三列。</p>
          </div>
        </div>

        <el-form label-position="top">
          <div class="lab-form-grid">
            <el-form-item label="玩家 ID">
              <el-input placeholder="例如 10000001" />
            </el-form-item>
            <el-form-item label="规则">
              <el-select placeholder="选择规则">
                <el-option label="国标麻将" value="guobiao" />
                <el-option label="立直麻将" value="riichi" />
              </el-select>
            </el-form-item>
            <el-form-item label="备注">
              <el-input placeholder="长文本 / i18n 压力测试" />
            </el-form-item>
          </div>
        </el-form>
      </section>
    </PageShell>

    <el-dialog
      v-model="dialogOpen"
      :fullscreen="isPhone"
      width="min(560px, calc(100vw - 32px))"
      title="弹窗验证"
    >
      <p class="lab-muted">
        phone 档全屏；tablet / desktop 保持 560px 上限，并留出至少 32px 边距。
      </p>
      <el-form label-position="top">
        <el-form-item label="名称">
          <el-input placeholder="输入内容" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogOpen = false">取消</el-button>
        <el-button type="primary" @click="dialogOpen = false">确定</el-button>
      </template>
    </el-dialog>
  </AppShell>
</template>

<script setup>
import { computed, ref } from 'vue'
import { Document, HomeFilled, Setting, TrendCharts } from '@element-plus/icons-vue'
import AppShell from '@/components/layout/AppShell.vue'
import CardGrid from '@/components/layout/CardGrid.vue'
import PageShell from '@/components/layout/PageShell.vue'
import SplitLayout from '@/components/layout/SplitLayout.vue'
import { useBreakpoint } from '@/composables/useBreakpoint'

const { isPhone, isTablet, isDesktop, isLarge } = useBreakpoint()

const active = ref('overview')
const dialogOpen = ref(false)

const modeLabel = computed(() => {
  if (isPhone.value) return 'phone < 768'
  if (isTablet.value) return 'tablet 768–991'
  if (isDesktop.value) return 'desktop 992–1199'
  if (isLarge.value) return 'large ≥ 1200'
  return 'desktop'
})

const navItems = [
  { key: 'home', label: '首页' },
  { key: 'data', label: '数据' },
  { key: 'events', label: '赛事' },
  { key: 'settings', label: '设置' },
]

const railItems = [
  { key: 'overview', label: '概览', short: '概', icon: HomeFilled },
  { key: 'records', label: '牌谱', short: '谱', icon: Document },
  { key: 'stats', label: '统计', short: '统', icon: TrendCharts },
  { key: 'settings', label: '设置', short: '设', icon: Setting },
]

const stats = [
  { label: '对局数', value: '1,284', hint: '近 30 天' },
  { label: '和牌率', value: '23.6%', hint: '较上周 +1.2%' },
  { label: '平均打点', value: '7,820', hint: '国标 / 立直' },
  { label: '平均顺位', value: '2.41', hint: '样本 1,102' },
]

const rows = [
  { id: 'M-1024', player: '东一局', rule: '国标麻将', score: '+32', status: '已结算', note: '复式牌墙第三副，西家自摸' },
  { id: 'M-1023', player: '南二局', rule: '立直麻将', score: '-12', status: '已结算', note: '立直后荣和，含一发与里宝牌' },
  { id: 'M-1022', player: '西三局', rule: '四川麻将', score: '+8', status: '待复核', note: '血战到底，查大叫后结算' },
  { id: 'M-1021', player: '北四局', rule: '国标麻将', score: '+16', status: '已结算', note: '长文本压力测试：一家自摸三家付，包含花牌与杠上开花' },
]

function onNavigate(item) {
  if (item && item.key) active.value = item.key
}
</script>

<style lang="scss" scoped>
@use '../../styles/breakpoints' as bp;

.responsive-lab {
  min-height: 100dvh;
}

.lab-head {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: var(--space-4);
  margin-bottom: var(--space-5);
}

.lab-kicker {
  margin: 0 0 var(--space-1);
  color: var(--app-accent);
  font-size: var(--text-xs);
  letter-spacing: 0.12em;
  text-transform: uppercase;
}

.lab-head h1 {
  margin: 0;
  font-size: clamp(24px, 4vw, 36px);
  line-height: 1.15;
}

.lab-desc {
  max-width: 62ch;
  margin: var(--space-2) 0 0;
  color: var(--app-text-soft);
  font-size: var(--text-sm);
}

.lab-head__actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
}

.lab-mode {
  display: inline-flex;
  align-items: center;
  min-height: 32px;
  padding: 0 10px;
  border: 1px solid var(--app-border-strong);
  border-radius: 999px;
  background: var(--app-surface);
  color: var(--app-text-soft);
  font-size: var(--text-xs);
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.lab-card {
  min-width: 0;
  padding: var(--space-4);
  border: 1px solid var(--app-border);
  border-radius: var(--radius-md);
  background: var(--app-surface);
  box-shadow: var(--shadow-sm);
}

.lab-card h2 {
  margin: 0 0 var(--space-2);
  font-size: var(--text-base);
}

.lab-stat {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.lab-stat__label {
  color: var(--app-text-muted);
  font-size: var(--text-xs);
}

.lab-stat__value {
  font-size: clamp(24px, 3vw, 32px);
  line-height: 1.1;
  font-variant-numeric: tabular-nums;
}

.lab-stat__hint {
  color: var(--app-text-soft);
  font-size: var(--text-xs);
}

.lab-split {
  margin-top: var(--space-4);
}

.lab-card__head {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
  gap: var(--space-2);
  margin-bottom: var(--space-3);
}

.lab-card__head h2 {
  margin: 0;
}

.lab-muted {
  margin: var(--space-1) 0 0;
  color: var(--app-text-soft);
  font-size: var(--text-sm);
}

.lab-table-scroll {
  width: 100%;
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
}

.lab-filter {
  position: static;
}

@include bp.up(large) {
  .lab-filter {
    position: sticky;
    top: calc(var(--app-nav-height) + var(--space-4));
  }
}

.lab-filter__apply {
  width: 100%;
}

.lab-filter :deep(.el-select),
.lab-filter :deep(.el-date-editor) {
  width: 100%;
}

.lab-form-card {
  margin-top: var(--space-4);
}

.lab-form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
  gap: 0 var(--space-3);
}

.lab-form-grid :deep(.el-select) {
  width: 100%;
}
</style>
