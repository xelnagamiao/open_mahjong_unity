<template>
  <div class="pd-layout">
    <header class="pd-topbar">
      <div class="pd-topbar-inner">
        <div class="pd-brand">
          <span class="pd-brand-title">玩家/平台数据站</span>
          <span class="pd-brand-sub">Player Data</span>
        </div>
        <nav class="pd-section-nav">
          <router-link to="/player-data" class="pd-nav-link" exact-active-class="active">玩家数据</router-link>
          <router-link to="/player-data/platform" class="pd-nav-link" exact-active-class="active">平台数据</router-link>
          <router-link to="/player-data/analysis" class="pd-nav-link" active-class="active">牌谱分析</router-link>
          <router-link to="/player-data/fun" class="pd-nav-link" active-class="active">其他数据</router-link>
          <router-link to="/player-data/duplicate" class="pd-nav-link" active-class="active">复式密钥查询</router-link>
        </nav>
        <nav class="pd-topnav">
          <router-link to="/" class="pd-back">← 返回主站</router-link>
        </nav>
      </div>
    </header>
    <main class="pd-main">
      <router-view />
    </main>
  </div>
</template>

<script setup>
</script>

<style lang="scss" scoped>
@use '../styles/breakpoints' as bp;

.pd-layout {
  min-height: 100vh;
  min-height: 100dvh;
  background: #f4f5f7;
  color: #1f2329;
  font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "PingFang SC",
    "Microsoft YaHei", Helvetica, Arial, sans-serif;
}
.pd-topbar {
  background: #ffffff;
  border-bottom: 1px solid #dcdfe6;
  position: sticky;
  top: 0;
  z-index: 20;
}
/*
 * 桌面：品牌 | section nav | 返回主站 三栏，都由内容决定宽度。
 * 手机（<768）：品牌 + 返回主站在第一行，section nav 独占第二行并可横向滚动。
 * 这里只切「导航从同一行变到下一行」这一处拓扑，其余尺寸全部流式。
 */
.pd-topbar-inner {
  width: 100%;
  max-width: 1280px;
  margin-inline: auto;
  padding: 6px clamp(12px, 4vw, 24px);
  min-height: 48px;
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  grid-template-areas: 'brand nav back';
  align-items: center;
  column-gap: clamp(8px, 2vw, 16px);
}
.pd-brand {
  grid-area: brand;
  display: flex;
  align-items: baseline;
  flex-wrap: wrap;
  gap: 2px 10px;
  min-width: 0;
}
.pd-brand-title {
  font-size: 17px;
  font-weight: 600;
  letter-spacing: 0.5px;
  color: #1f2329;
  overflow-wrap: anywhere;
}
.pd-brand-sub {
  font-size: 12px;
  color: #8a8f99;
  letter-spacing: 1px;
}
.pd-section-nav {
  grid-area: nav;
  display: flex;
  flex-wrap: nowrap;
  align-items: center;
  gap: 2px;
  min-width: 0;
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
  scrollbar-width: none;
}
.pd-section-nav::-webkit-scrollbar {
  display: none;
}
.pd-nav-link {
  flex: 0 0 auto;
  display: inline-flex;
  align-items: center;
  min-height: 34px;
  font-size: 13px;
  line-height: 1.4;
  color: #606266;
  text-decoration: none;
  padding: 4px 10px;
  border-radius: 4px;
}
.pd-nav-link:hover { color: #1f2329; background: #f4f5f7; }
.pd-nav-link.active {
  color: #409eff;
  font-weight: 600;
  background: #ecf5ff;
}
.pd-topnav {
  grid-area: back;
  display: flex;
  align-items: center;
  justify-content: flex-end;
}
.pd-back {
  display: inline-flex;
  align-items: center;
  min-height: 34px;
  font-size: 13px;
  color: #54585f;
  text-decoration: none;
  padding: 4px 8px;
  border-radius: 4px;
  overflow-wrap: anywhere;
}
.pd-back:hover {
  color: #1f2329;
}
.pd-main {
  width: 100%;
  max-width: 1280px;
  margin-inline: auto;
  padding: clamp(12px, 3vw, 16px) clamp(12px, 4vw, 20px) clamp(32px, 5vw, 48px);
  min-width: 0;
}

/*
 * 唯一需要断点的拓扑变化：手机把 section nav 从「品牌右侧」换到「第二行」。
 * 导航自身在所有宽度都是单行横向滚动，不会把品牌/返回主站挤掉。
 */
@include bp.down(tablet) {
  .pd-topbar-inner {
    grid-template-columns: minmax(0, 1fr) auto;
    grid-template-areas:
      'brand back'
      'nav nav';
    row-gap: 2px;
    padding-block: 6px;
  }
  .pd-section-nav {
    width: 100%;
  }
  .pd-nav-link {
    min-height: 44px;
  }
  .pd-back {
    min-height: 44px;
  }
}
</style>
