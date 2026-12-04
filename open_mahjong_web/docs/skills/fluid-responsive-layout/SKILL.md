---
name: fluid-responsive-layout
description: "Fluid-first responsive layout (流式布局): flow, percentages, min-width, flex/grid, minmax/auto-fit/clamp first; 768/992/1200 breakpoints only for topology changes."
whenToUse: "Use when implementing or reviewing responsive pages, shells, cards, tables, sidebars, dialogs, or breakpoints in the OMU web client."
---

# Fluid Responsive Layout（流式优先的响应式布局）

## 0. 一句话

先用流式布局把页面做到“没有断点也能用”，再为“形态必须变”的地方加断点。**断点不是第一手段，是最后手段。**

## 1. 强制顺序：不要跳步

写任何响应式代码，按这个顺序做：

1. **正常文档流**：block、单列、内容自然换行。
2. **百分比 + `max-width`**：`width: 100%`、`max-width: 1200px`，不用固定宽度。
3. **`flex` 或 `grid`**：让子项自己分配空间；子项加 `min-width: 0`。
4. **`minmax()` / `auto-fit` / `clamp()` / `min()` / `max()`**：让列数、间距、字号随容器连续变化。
5. **容器查询**：组件按“自己有多宽”变化，而不是按视口。
6. **视口断点**：只有布局**拓扑**必须变化时才加，且只能用 `768 / 992 / 1200`。

### 判定树

```text
100% + max-width 能解决吗？           → 能，停止
flex/grid + minmax/auto-fit 能解决吗？ → 能，停止
容器查询能解决吗？                     → 能，停止
只有“抽屉↔导航 / 64↔200 侧栏 / 堆叠↔并排 / 表格↔卡片”才加断点
```

**规则：写第一条 `@media` 之前，先说明流式布局为什么不够。** 说不出来，就不要写。

## 2. 尺寸原语（先掌握这些）

| 目的 | 用法 | 不要用 |
| --- | --- | --- |
| 页面宽度 | `width: min(calc(100% - 2 * var(--gutter)), var(--page-max))` | `width: 1200px` |
| 弹性子项 | `flex: 1 1 auto; min-width: 0` | `flex: 0 0 300px` |
| 卡片网格 | `repeat(auto-fit, minmax(min(100%, 260px), 1fr))` | 每个断点改一次列数 |
| 侧栏 | `minmax(240px, 300px)` | 固定 `280px` |
| 留白/字号 | `clamp(12px, 4vw, 32px)` | 3 个断点分别写 12/24/32 |
| 高度 | `100dvh`、`min-height` | 移动端 `100vh` |
| 长文本 | `overflow-wrap: anywhere` | `white-space: nowrap` |
| 图片 | `max-width: 100%; height: auto` | 固定宽高 |
| 安全区 | `env(safe-area-inset-bottom)` | 假设没有刘海/手势条 |

> `min-width: 0` 加在 **flex/grid 子项**上，是防止内容撑破；
> `@media (min-width: 768px)` 是 **移动优先断点**。两者不是一回事，不要混。

## 3. OMU 的断点契约

全局只有三档设备分界线，四档布局：

| 档位 | 范围 | 布局行为 |
| --- | --- | --- |
| `phone` | < 768 | 抽屉导航、无 App 栏、单列、弹窗全屏 |
| `tablet` | 768–991 | 顶部导航 + 64px App 图标栏 |
| `desktop` | 992–1199 | 顶部导航 + 200px App 侧栏（图标 + 文字） |
| `large` | ≥ 1200 | 页面 1200px 上限、内容侧栏并排 |

补充规则：

- **卡片列数不绑定档位**：由 `auto-fit` 和内容区宽度决定；约 583px 两列、约 860px 三列、约 1152px 四列。
- **表格不按档位硬塞列**：用容器查询/列优先级；宽表放 `.table-scroll`，不要让整页横向滚动。
- **内容侧栏只在 `large` 并排**：`@media (min-width: 1200px)`；992–1199 桌面档仍堆叠，避免主栏被挤窄。
- **侧栏标签不要 ellipsis**：用 `white-space: normal` + `overflow-wrap: anywhere`，让俄语/法语等长文案换行；200px 侧栏下最长标签约 3–4 行，仍应完整显示。
- **顶部导航品牌**：始终保留 `/logo.svg` 图标 + `Salasasa` 文字；新页面用 `SiteShell`/`AppShell` 的 `brand-icon`，不要只写文字。
- **弹窗**：`phone` 全屏；`tablet` 及以上保持 560px 上限并留边距。
- **2D 游戏**是独立布局系统，可保留局部阈值（如 560/900），不要套全局档位。

断点只允许来自 `src/styles/breakpoints.scss`：

```scss
$breakpoints: (
  tablet: 768px,
  desktop: 992px,
  large: 1200px,
);
```

页面里不要写裸的 `@media (min-width: 768px)`；用 `@include bp.up(...)` / `bp.down(...)`。

## 4. 代码配方

### 4.1 页面骨架

```css
.page-shell {
  width: min(calc(100% - 2 * var(--app-gutter)), var(--app-page-max));
  margin-inline: auto;
  padding-block: var(--space-5) var(--space-8);
  min-width: 0;
}
```

### 4.2 卡片网格（无断点）

```css
.card-grid {
  display: grid;
  gap: var(--space-3);
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
}
```

### 4.3 主内容 + 侧栏（只在 large 并排）

```css
.split {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-4);
}

@include bp.up(large) {
  .split {
    grid-template-columns: minmax(0, 1fr) minmax(240px, 300px);
    align-items: start;
  }
}
```

### 4.4 表单两列（由内容决定，不写全局阈值）

```css
.form-grid {
  display: grid;
  gap: var(--space-3);
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
}
```

### 4.5 表格（只让表格自己滚动）

```css
.table-scroll {
  width: 100%;
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
}
```

外面页面永远不能横向滚动；宽表必须在自己的容器里滚。

### 4.6 组件容器查询

```css
.panel {
  container-type: inline-size;
}

@container (max-width: 420px) {
  .panel__header {
    flex-direction: column;
    align-items: flex-start;
  }
}
```

## 5. 新增功能必须同时补翻译

任何会显示给用户的文案，都是功能的一部分：导航、按钮、标签、选项、空状态、加载/错误提示、弹窗标题、tooltip、placeholder、`alt`、`aria-label`、`title`。

规则：

- 新增文案必须同时补 `src/i18n/messages.js`；不要只在模板里写中文。
- 9 个 locale 全覆盖：`zh-CN / zh-TW / zh-HK / en / ja / fr / de / ru / es`。
- 短标签和长标题是不同 key：`图书馆` 不会复用 `麻雀图书馆` 的翻译；新增短标签要单独加。
- DOM 自动翻译只在 `messages` 有对应 key 时生效；缺 key 会静默回退中文，不能当兜底。
- 带变量的句子用 `tr(key, params)`；不要把变量拼进中文 key。
- `<option>`、枚举、空状态、错误提示也要 `tr()`；不要只翻译按钮。
- 专有名词/品牌确实不翻译时，显式加 `data-no-translate` 并说明原因。
- 新增/改文案后，切到 `en / fr / de / ru / es` 检查：
  - 导航、按钮、下拉、空状态、弹窗、`aria-label` / `title` 是否还有中文残留；
  - 长文案是否换行而不是被 ellipsis 截断；
  - 侧栏/按钮/表头宽度是否按 1.5–2 倍中文长度预留。

## 6. 禁止清单

- 先写 `@media`，再补流式布局。
- 布局容器写 `width: 1200px` / `min-width: 1100px`。
- 用 JS 读 `window.innerWidth` 计算布局宽高。
- 用 `transform: scale()` 或根字号缩放模拟响应式。
- 用 `display: none` 删除核心功能（允许折叠/抽屉/详情页）。
- 用 `overflow-x: hidden` 掩盖溢出。
- 在按钮/标签上写 `white-space: nowrap` 放长 i18n 文案。
- 每个页面自己发明 560/640/720/760/900 断点。
- 为移动端和桌面端复制两套 DOM（除非业务确实需要）。
- 用 `100vw` 忽略滚动条，或在移动端用 `100vh` 当全屏高度。

## 7. 验证清单

每个页面至少验证：

- [ ] 320 / 768 / 992 / 1200 / 1440 五个宽度。
- [ ] 边界值：767/768、991/992、1199/1200。
- [ ] `document.documentElement.scrollWidth <= clientWidth + 1`（宽表滚动除外）。
- [ ] 没有元素越界（排除 `position: fixed` 和明确的滚动容器）。
- [ ] 点击目标 ≥ 44×44px；触摸和键盘都能操作。
- [ ] 200% 浏览器缩放不丢内容。
- [ ] en/de/fr/ru/es/ja 长文本不破版。
- [ ] 新增/修改文案在 9 个 locale 都有翻译；切 en/fr/de/ru/es 检查导航、按钮、下拉、空状态、弹窗、`aria-label` / `title`，无中文残留、无截断。
- [ ] 弹窗在 phone 全屏、tablet+ 有边距；关闭按钮可达。
- [ ] 表格只在自己的容器里横向滚动。
- [ ] 没有 console error。

## 8. PR 检查

- [ ] 新布局是否先用 `100% / max-width / flex / grid / minmax / clamp` 解决？
- [ ] 新增的 `@media` 是否只切拓扑？理由写在 PR 描述里。
- [ ] 断点是否只来自 `breakpoints.scss`？
- [ ] 是否有 `min-width: 0` 处理 flex/grid 子项？
- [ ] 是否有固定宽度、`nowrap`、`overflow-x: hidden` 残留？
- [ ] 新增可见文案是否补齐 `zh-CN/zh-TW/zh-HK/en/ja/fr/de/ru/es` 九语言？
- [ ] 是否实际切到长语言检查过换行/宽度，而不是只看中文？
- [ ] 是否附了 320/768/992/1200/1440 截图或验证结果？
