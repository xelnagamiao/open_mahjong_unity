<template>
  <footer class="app-footer">
    <div class="footer-content">
      <div class="footer-brand-block">
        <div class="footer-section footer-section--brand">
          <h3>OpenMahjong</h3>
          <p>一个简易的麻将服务网站</p>
        </div>

        <div class="footer-section footer-section--thanks">
          <h4>鸣谢</h4>
          <p><router-link class="footer-link" to="/guide#thanks">查看完整鸣谢名单</router-link></p>
        </div>
      </div>

      <div class="footer-section footer-section--contact">
        <h4>联系我们</h4>
        <p v-for="item in platformContent?.communities || []" :key="item.id">
          <router-link class="footer-link" to="/community" data-no-translate>{{ communityText(item, 'title', locale) }} · {{ item.kind === 'wechat' ? tr('微信') : item.kind === 'qq' ? 'QQ' : item.kind }}</router-link>
        </p>
      </div>
    </div>

    <div class="footer-bottom">
      <p class="footer-regulations">
        <button type="button" class="footer-link" @click="regulationsVisible = true">账户规约</button>
      </p>
      <p>© 2026 立直麻雀研习社 苏ICP备2026002546号</p>
    </div>
    <el-dialog v-model="regulationsVisible" title="Salasasa-萨拉飒飒麻将平台账户规约"
      width="min(760px, 94vw)" append-to-body :close-on-click-modal="false">
      <div class="regulations-body" tabindex="0" aria-label="账户规约全文"><span data-no-translate>{{ regulationsBody }}</span></div>
      <template #footer>
        <el-button @click="regulationsVisible = false">关闭</el-button>
      </template>
    </el-dialog>
  </footer>
</template>

<script setup>
import { computed, ref } from 'vue'
import { locale, tr } from '@/i18n'
import { communityText } from '@/utils/communityText'
import { accountRegulationsBody } from '@/content/accountRegulations'
import { usePlatformContent } from '@/composables/usePlatformContent'
const { content: platformContent } = usePlatformContent()

const regulationsVisible = ref(false)
const regulationsBody = computed(() => accountRegulationsBody(locale.value))
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

.app-footer {
  background-color: #2c3e50;
  color: #ecf0f1;
  padding: clamp(24px, 4vw, 32px) 0 20px;
  margin-top: auto;
}

.footer-content {
  max-width: 960px;
  margin: 0 auto;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: clamp(20px, 4vw, 40px);
  padding: 0 clamp(16px, 4vw, 32px);
  text-align: center;
}

/*
 * 非大屏：整体居中的两列。
 * 左列是“品牌 + 简介 + 鸣谢”，右列是“联系我们”。
 * 手机档放不下两列，仍用单列居中。
 */
.footer-brand-block {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: clamp(16px, 2vw, 24px);
  min-width: 0;
}

.footer-section--contact {
  order: 3;
}

@include bp.up(tablet) {
  .footer-content {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .footer-brand-block {
    grid-column: 1;
  }

  .footer-section--contact {
    grid-column: 2;
  }
}

@include bp.up(large) {
  .footer-content {
    max-width: 1200px;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    text-align: left;
  }

  .footer-brand-block {
    display: contents;
  }

  .footer-section--brand { order: 1; }
  .footer-section--contact { order: 2; }
  .footer-section--thanks { order: 3; }
}

.footer-section h3,
.footer-section h4 {
  margin: 0 0 10px;
  color: #3498db;
}

.footer-section h3 {
  font-size: 1.5rem;
}

.footer-section h4 {
  font-size: 1.15rem;
}

.footer-section p {
  margin: 0 0 6px;
  line-height: 1.6;
  font-size: 14px;
  color: #dfe6e9;
}

.footer-link,
a.footer-link {
  padding: 0;
  border: none;
  background: none;
  color: #5dade2;
  font: inherit;
  cursor: pointer;
  text-decoration: underline;
  text-underline-offset: 3px;
}

.footer-link:hover {
  color: #85c1e9;
}

.footer-bottom {
  text-align: center;
  margin-top: 24px;
  padding-top: 14px;
  border-top: 1px solid #34495e;
}

.footer-bottom p {
  margin: 0;
  color: #bdc3c7;
  font-size: 13px;
}

.footer-bottom .footer-regulations {
  margin-bottom: 10px;
}

.regulations-body {
  max-height: 58vh;
  overflow-y: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  font-size: 14px;
  line-height: 1.85;
  color: #303133;
  padding: 0 12px 0 2px;
}
</style>
