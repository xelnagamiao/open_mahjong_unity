# OMU Web 前端响应式改造与维护指南

> 文档性质：流程规范（Phase 0 草案，尚未改动业务代码）
> 适用代码：`OMU/open_mahjong_web/client`
> 基线提交：`706530a9`（`dev ver 0.5.94.4`，2026-12-02）
> 适用读者：前端开发、Code Review、后续接手维护者
> 更新日期：2026-12-05
> 配套 skill：[fluid-responsive-layout](skills/fluid-responsive-layout/SKILL.md)（先流式、后断点；实现或评审前先加载）

---

## 0. 一句话结论

**不要一次性重写全部页面。** 先补一套最小可用的布局系统（断点、间距、页面骨架、表格/表单/侧栏原语），用 3 个代表页跑通全流程，再按路由分组分批迁移；2D 游戏页因为涉及 Canvas 坐标系，单独排期。

响应式的目标不是「每个尺寸都加一条 `@media`」，而是：**默认布局就能流式收缩，断点只负责切换布局形态。**

**流程速查：**

```text
0 冻结基线 → 1 审计页面 → 2 定设计契约 → 3 建布局原语
→ 4 三个试点页 → 5 按路由分批迁移 → 6 表格/弹窗/图表/Canvas 专项
→ 7 自动化视口回归 → 8 规范与债务治理
```

每个阶段都有明确产出和退出条件（Gate），见第 3 节。

---

## 1. 先定义问题：现在为什么“不是真正的响应式”

### 1.1 审计基线（2026-12-05 实测）

| 现象 | 证据 | 造成的后果 |
| --- | --- | --- |
| 主容器是固定桌面稿 | `src/layouts/DefaultLayout.vue` 的 `.layout-main { max-width: 1100px }`，窄屏只改 padding | 1100px 以下只是“变窄”，没有信息层级变化 |
| 断点不是系统 | 全项目 128 处 `@media`，出现 **21 种不同的 `max-width` 值**（420/480/500/560/600/620/640/650/700/720/760/768/800/850/860/900/960/980/1000/1100/1200），另有 561/861/901 三种 `min-width` | 同一屏宽在不同页面命中不同规则，无法预测、无法维护 |
| 移动端靠 JS 单阈值 | `useMobile()` 只判断 `(max-width: 768px)`，被 6 个布局/组件使用 | 768 被当成唯一开关；768–991 平板档的布局无法用 CSS 流式处理 |
| 宽内容靠滚动和锁宽 | 43 个页面使用 `el-table`，56 处 `overflow: auto/x-auto`；`styles/admin-form.css` 给 `html/body/#app` 加 `overflow-x: hidden`；`usePanelViewportLock()` 在 3 个布局里锁视口 | 横向滚动被当成兜底；`overflow-x: hidden` 还会掩盖真正的溢出 bug |
| 写死尺寸多 | 325 处 3–4 位像素宽度（`width` / `min-width` / `max-width`），70 处内联样式写宽度，147 处 `white-space: nowrap`，45 处 `!important` | 内容一长（尤其中英德法俄西切换）就撑破或截断 |
| 高度单位混用 | 25 处 `100vh`，25 处 `100dvh` | 移动端浏览器地址栏/键盘弹出时跳动 |
| 后台侧栏只是“缩窄” | `AdminLayout.vue` / `AccountLayout.vue` 在 `isMobile` 时把 aside 从 196px 改成 132px；`EventAdminLayout.vue` 从 220px 改成 140px | 132/140px 放不下菜单文字，仍然不是移动端导航 |
| 2D 游戏是另一套体系 | `MahjongScene.ts` 用 `ResizeObserver` + `renderer.resize()` 自行缩放 Canvas；`Game.css` 有 220px 固定侧轨 | DOM 的响应式规则管不到 Canvas 内部坐标 |
| 多语言放大风险 | 支持 `zh-CN / zh-TW / zh-HK / en / ja / fr / de / ru / es` 9 个 locale | 现有 `nowrap` + 固定宽度在英/德/法/俄/西长文本下最先破 |
| 没有视口回归测试 | `client/tests` 只有 `node:test` 单元测试；没有 Playwright / Cypress / Vitest 浏览器测试 | 改完一个断点，无法知道另外 103 个路由有没有坏 |

### 1.2 四个典型“假响应式”坏味道

1. **只改列数，不改结构**
   ```css
   @media (max-width: 640px) {
     .stats-grid { grid-template-columns: repeat(2, 1fr); }
   }
   ```
   在 360px 下每列只剩 160px，数字仍然溢出。正确做法是让网格自己决定列数（`auto-fit` + `minmax`），而不是按屏宽猜。

2. **用 `display: none` 删除内容**
   移动端隐藏次要列、隐藏侧栏、隐藏筛选器，功能随之消失。响应式应改变**呈现形态**（表格→卡片、侧栏→抽屉、筛选→折叠面板），而不是删功能。

3. **用横向滚动兜底一切**
   宽表加 `overflow-x: auto` 在后台尚可接受；在玩家数据、赛事列表这类面向用户的页面上，横向滚动是体验问题，不是解决方案。

4. **用 JS 决定布局宽度**
   `isMobile ? '132px' : '196px'` 这类写法把布局耦合到 JS。JS 只应决定**交互形态**（抽屉还是常驻），尺寸交给 CSS。

### 1.3 结论

- 这是**缺少布局系统**，不是 208 个 SFC 都写错了。
- 一次性替换会同时引入视觉回归、业务回归、2D 坐标回归，且没有自动化测试兜底。
- 采用**绞杀者模式**：新原语逐步接管，旧样式随页面迁移逐步删除。
- **DOM 响应式**与 **Canvas 自适应**分成两条工作流，不要混在一个 PR 里。

---

## 2. “真正的响应式”验收定义

一个页面在 **320px–1920px 连续宽度**下满足以下条件，才算通过：

1. 除明确标注的数据表外，**没有意外横向滚动**。
2. 没有元素重叠、截断、溢出容器、被固定栏遮挡。
3. 空间变小时，**信息优先级发生变化**（次要信息下移/折叠/进详情），而不是整体等比缩小。
4. 交互形态适配输入方式：触摸有足够点击区，hover 只作为增强。
5. 正文可读（移动端不小于 14px），点击目标不小于 44×44px。
6. 200% 浏览器缩放、横竖屏切换、英/德/法/俄/西长文本下不破版。
7. 不依赖 JS 也能读到主要内容（项目有 `prerender-seo.mjs` 生成的静态壳）。
8. 可复用组件在**不同容器宽度**下都正常（容器查询），而不只对视口宽度有反应。

对应的六条原则：

| 原则 | 含义 | 反例 |
| --- | --- | --- |
| Fluid first | 默认用 `%`、`fr`、`minmax()`、`clamp()` 自适应 | 先写 1200px 再补 768px |
| Content-aware | 设备档位可以按用户设备定，但档内布局必须由内容决定 | tablet 硬塞 240px 侧栏；desktop 硬塞 300px 内容侧栏 |
| Mobile-first source order | DOM 顺序 = 阅读顺序，窄屏优先 | 桌面三栏 DOM，移动端用 `order` 硬排 |
| Progressive enhancement | 小屏换形态，不删功能 | `display: none` 隐藏筛选 |
| Single source of truth | 断点/间距/字号只有一个定义处 | 每个页面各写 768/720/640 |
| Testable | 每个 PR 有视口清单和截图/断言 | “我这边看着没问题” |

---

## 3. 全流程总览（9 个阶段）

| 阶段 | 目标 | 主要产出 | 退出条件（Gate） | 粗估 |
| --- | --- | --- | --- | --- |
| 0 准备 | 控制爆炸半径 | 分支、基线截图、构建基线 | 能构建、能回滚 | 0.5–1 天 |
| 1 审计 | 知道要改什么、先改什么 | 路由/页面清单、风险表 | 104 个路由条目全覆盖 | 2–3 天 |
| 2 契约 | 先定规则再动手 | 断点表、设备矩阵、组件形态表、验收标准 | 评审通过 | 2–3 天 |
| 3 基建 | 建最小布局系统 | tokens、布局原语、`useBreakpoint`、EP 覆盖 | 试点页能直接套用 | 3–5 天 |
| 4 试点 | 跑通完整闭环 | 3 个样板页 + 改造模板 | 评审 + 视口回归通过 | 3–5 天 |
| 5 批量迁移 | 按路由分组推进 | 每批 5–8 页 + 截图 | 每批 DoD 全绿 | 按批 |
| 6 特殊场景 | 表格/弹窗/图表/Canvas | 专项方案与组件 | 专项验收 | 5–10 天 |
| 7 验证回归 | 防住回退 | Playwright 冒烟、CI、报告 | 矩阵全绿 | 2–4 天 |
| 8 治理 | 让后来者不重新犯错 | 规范、PR 模板、债务表 | 新人能独立加页 | 持续 |

> 粗估按 1 名熟悉项目的前端计算；不含 2D 玩法改动和视觉重设计。

### 3.1 当前进度（截至 2026-12-05）

> 这里用第 3 节的 **Phase 0–8** 编号；第 8 节的 **Batch 0–5** 是交付批次，两者不是一套编号。**Batch 1 试点 ≈ Phase 4 试点**，不是 Phase 1。

| 阶段 | 状态 | 实际说明 |
| --- | --- | --- |
| 0 准备 | 完成 | 分支、构建基线、断点决策已完成 |
| 1 审计 | **初版完成** | 已生成 [page-inventory.md](responsive/page-inventory.md)：114 个唯一路由、99 个源码映射、38 个高风险页；逐页布局策略仍需人工复核 |
| 2 契约 | 完成 | 768/992/1200、tokens、组件形态、验收标准已落地 |
| 3 基建 | 完成 | `PageShell` / `SplitLayout` / `CardGrid` / `useBreakpoint` / `AppShell` / `AppRail` / `SiteShell` / 验证台 |
| 4 试点 | **我方范围完成（2/2）** | `Home`、计算器（国标 + 虹雀）完成；`admin/Users` 由后台作者负责，不在本次公开页改造范围 |
| 5–8 | 未开始 | 批量迁移、特殊场景、回归、治理 |

严格按 Gate 说：**Phase 2 / 3 已完成，Phase 4 公开页试点范围已完成；Phase 1 的自动清单已落盘，但高风险页策略还没逐页人工复核**。后台 `admin/Users` 由作者负责，不计入本次试点。

> 交付进度补充：Batch 2 工具页已完成：`/paili*`、`/tiles`、`/seed-verify`、`/tools/record-convert`、`/duplicate`、`/guess-fan` 已接入新壳；其中 `/guess-fan` 用真实玩家账号完成了登录后 320/768/992/1200 验收。
>
> Batch 4 公开内容页也已完成：`/events*`、`/rulebook*`、`/guide`、`/community`、`/library*`、`/rule-research*`、`/mobile-download`、`/ios-download` 已接入新壳；`/docs`、`/github` 仍是外链跳转。
>
> 账户面板 `/account` 已改为独立账户布局：不再渲染主站 `SiteShell`，使用自己的顶部栏 + 账户模块侧栏（手机底部导航 + “更多”底部面板），8 个模块保留；真实玩家账号完成 320/768/992/1200 验收。
>
> 补充完成：Menchin 5 条、登录/注册/找回密码 3 条已接入新壳；PlayerData 5 条改为独立数据站布局，完成 320/768/992/1200 无横向溢出回归；赛事主办方端代码已改，但列表/登录入口当前被路由重定向到账户面板，未计入完成项。剩余：2D/Unity（明确不改）、`/admin` 后台（作者负责）、McrLanding 预渲染静态文档（非 SPA）。

### Phase 0：准备与冻结

**输入**：可运行的本地环境、当前 `master`。

**动作**：
1. 从最新 `origin/master` 切 `feat/responsive-layout` 分支（命名跟随仓库现有 `fix/*` / `feat/*` 习惯）；每个批次单独 PR，不直接堆在长分支上。
2. 先跑一次 `cd client && npm run build`，确认 Vite + `prerender-seo.mjs` 基线正常。
3. 用浏览器在 320 / 768 / 992 / 1200 / 1440 五个宽度给核心页截图，存 `docs/responsive/baseline/`（目录可后续建）。
4. 明确本阶段**不做**：不改业务逻辑、不改视觉风格、不动 2D 规则、不升级依赖。

**Gate**：构建成功；基线截图可对比；任意一批可独立 revert。

### Phase 1：审计与页面清单

**动作**：
1. 从 `src/router/index.js` 导出全部路由（约 104 个 `path` 条目），去重、标注是否需要登录。
2. 每个页面记录：页面类型、主要布局、`el-table` 数量、`el-dialog` 数量、固定宽度、现有断点、已知坏点。
3. 按第 5 节分成 6 类：内容 / 工具 / 数据 / 认证 / 后台 / 游戏。
4. **先挑最难的 10 个页面做设计**（例如 `RecordAnalysis`、`PlayerData`、`admin/UserDetail`、`game2d/Game`），不要留到最后。
5. 产出 `docs/responsive/page-inventory.md`（模板见附录 A）。

**Gate**：每个路由都有归属分类和优先级；风险页有明确策略，而不是“到时候再说”。

### Phase 2：设计契约（先定规则，再写代码）

**动作**：
1. 确认设备矩阵（第 6.1 节），特别是：是否需要支持微信内置浏览器、是否要求手机横屏玩 2D。
2. 确认断点（第 4.1 节）和命名，之后**只允许引用，不允许新增魔法数字**。
3. 确认每类组件的移动端形态：

   | 组件 | 宽屏 | 窄屏 |
   | --- | --- | --- |
   | 顶部导航 | 横向链接 + 下拉 | 折叠菜单（现有 NavBar 已是此模式，保留） |
   | 后台侧栏 | 常驻 196–240px | 抽屉 + 遮罩，不缩窄 |
   | 数据表 | 完整表格 | 列优先级 / 卡片化 / 横向滚动（三选一，按页面定） |
   | 表单 | 左 label | label 置顶、控件 100% |
   | 弹窗 | 居中 560–720px | 全屏或底部抽屉 |
   | 筛选器 | 一行平铺 | 折叠面板 + “筛选”按钮 |
   | 批量操作 | 顶部按钮 | 底部 sticky 操作条 |
   | 图表 | 固定高度 | 降低高度、隐藏图例、`autoresize` |

4. 确认可接受的视觉变化：桌面端是否要求像素级不变？移动端是否允许卡片化？这决定迁移时的比对标准。

**Gate**：产品/设计/开发对“移动端允许什么”没有分歧；验收标准可执行。

### Phase 3：基建（最小布局系统）

只做“被 3 个以上页面需要”的东西，避免过度设计。

建议新增：

```text
src/styles/tokens.scss         # 设计变量（颜色已有 --omu-*，这里补尺寸）
src/styles/breakpoints.scss    # 断点 map + mixin（CSS 变量不能用于 @media）
src/styles/base-responsive.css # 全局兜底：min-width:0、换行、图片、safe-area
src/components/layout/PageShell.vue
src/components/layout/SplitLayout.vue
src/components/layout/CardGrid.vue
src/components/layout/ResponsiveTable.vue
src/components/layout/FilterBar.vue
src/components/layout/AppDrawer.vue
src/composables/useBreakpoint.js
```

关键点：

1. **断点集中在 Sass map**，因为 `@media` 里不能用 CSS 自定义属性。
2. **`min-width: 0` 默认化**：flex/grid 子项不加它，长内容就会撑破容器，这是当前大量溢出的根因之一。
3. **长文本兜底**：`.u-break { overflow-wrap: anywhere; }`，不要靠 `nowrap`。
4. **高度用 `dvh`**：新代码统一 `100dvh`，迁移时逐步替换 `100vh`。
5. **安全区**：`padding-bottom: max(var(--space-4), env(safe-area-inset-bottom))`。
6. **Element Plus 只覆盖变量**，尽量不写 `:deep(.el-table__inner-wrapper)` 这类内部选择器；必须覆盖时集中在一个文件并注明原因。
7. **不要立刻删除 `panel-viewport-lock`**：它是宽表的症状补丁，等表格策略落地、回归通过后再移除，否则会短期放大溢出问题。

**Gate**：用原语能写出一个 320px 可用的页面，且不写任何页面级断点。

### Phase 4：试点（3 个代表页）

建议选：

1. `views/Home.vue` —— 内容 + 统计网格，验证流式网格。
2. `views/ChineseMahjong.vue`（或 `HongqueCalc.vue`）—— 工具页，验证输入/结果双栏在窄屏的堆叠。
3. `views/admin/Users.vue` 或 `admin/UserDetail.vue` —— 后台 CRUD，验证表格/表单/弹窗。

每个页面走完整 8 步（第 5.1 节），并记录：

- 哪些模式被复用了 3 次以上 → 提升为原语；
- 哪些 Element Plus 组件需要全局适配；
- 哪些旧断点可以删除；
- 截图对比与人工回归结论。

**Gate**：3 页在 5 个宽度 + 9 个 locale（至少 en/de/fr/ru/es/ja）下通过；评审确认这套模板可复制。

### Phase 5：批量迁移

**批次原则**：
- 按路由分组，不按文件目录。
- 每批 5–8 页，一个 PR，不夹带新功能。
- 每批先删页面级旧断点，再用原语重建；删不掉的写进债务表。
- 桌面端尽量保持现有视觉，移动端允许形态变化；用基线截图做人工比对。
- 每批结束更新 `page-inventory.md` 状态。

**不要**为了“统一”把一个页面的所有 CSS 重写一遍；只改布局相关部分，业务样式保持。

### Phase 6：特殊场景

- **数据表**：三选一（见 5.2），不要所有表都用同一个方案。
- **弹窗**：窄屏全屏/底部抽屉；`max-height: 100dvh`；滚动锁定；关闭按钮始终可达。
- **图表（ECharts）**：容器用 `min-height` 而非固定 `height`；`resize` 监听容器而不是 window；窄屏隐藏图例/降低高度。
- **2D 游戏**：单独工作流（见 5.5）。
- **长文本/i18n**：用 de/fr/ru/es/ja 做压力测试；标题允许换行；按钮文字不设死宽度。
- **打印/导出**：如果页面有打印需求，单独加 `@media print`，不要和屏幕响应式混在一起。

### Phase 7：验证与回归

1. 手动矩阵（第 6.1 节）+ 真机（至少 iOS Safari、Android Chrome）。
2. 引入 Playwright 冒烟（第 6.3 节）：检测横向溢出、元素越界、点击目标过小、关键页截图。
3. CI：PR 跑 360/768/992/1200/1440 冒烟；夜间跑完整矩阵。
4. Lighthouse mobile：性能、可访问性不低于约定阈值（建议 Performance ≥ 80，Accessibility ≥ 90，按现状调整）。
5. 回归清单：登录、路由跳转、弹窗、表格分页、文件上传、WebSocket 对局。

### Phase 8：治理（维护文档的核心）

- 本文件作为唯一规范入口；断点/原语变更必须改这里。
- PR 模板加响应式 checklist（第 7.3 节）。
- 新页面必须走“三宽度设计 → 原语拼装 → 矩阵自测”。
- 每季度做一次“断点审计”：统计 `@media` 数量、魔法数字、`!important`、固定宽度，只减不增。
- 债务登记表（第 7.5 节）随批次更新，避免“以后再说”变成永久。

---

## 4. 响应式系统设计（建议契约）

### 4.1 断点：按设备分层 768 / 992 / 1200

> **决策（2026-12-05 重写）**：按用户指定的设备分层：
> **超小屏幕 手机 <768 / 小屏幕 平板 ≥768 / 中等屏幕 桌面显示器 ≥992 / 大屏幕 大桌面显示器 ≥1200**。
> 早期 480/768 与 600/900 草案均废弃；不再保留 480/600/900 作为全局档位。

| 档位 | 范围 | 典型设备 | 骨架形态 |
| --- | --- | --- | --- |
| `phone` | < 768px | 手机 | 抽屉导航、无 App 栏、单列、全屏弹窗 |
| `tablet` | 768–991px | 平板 | 顶部导航 + 64px App 图标栏、卡片 1–3 列、表格滚动 |
| `desktop` | 992–1199px | 桌面显示器 | 顶部导航 + 200px App 侧栏（显示文字）、卡片 auto-fit（约 2–3 列） |
| `large` | ≥ 1200px | 大桌面显示器 | 页面达到 1200px 上限、内容侧栏并排、卡片 auto-fit（约 3–4 列） |

#### 各档的具体行为

- **phone <768**：导航抽屉；无 App 栏；单列；卡片 auto-fit；弹窗全屏；表格横向滚动/卡片。
- **tablet 768–991**：顶部导航；App 栏 64px（只有图标）；卡片 auto-fit（约 3 列）；内容侧栏仍堆叠。
- **desktop 992–1199**：App 栏 200px（图标 + 文字）；卡片 auto-fit（约 2–3 列）；内容侧栏仍堆叠，避免主栏被 300px 侧栏挤窄。
- **large ≥1200**：PageShell 达到 1200px 上限；SplitLayout 内容侧栏并排；卡片 auto-fit（1440 时约 4 列）；1200–1399 的 6 列宽表仍可能横向滚动。
- **弹窗**：<768 全屏；≥768 保持 560px 上限，并留至少 32px 边距。
- **表格**：用容器查询/列优先级；不要把“平板”等同于“两列”。
- **2D 游戏**：保留局部阈值（560/900），不套全局档位。

#### 为什么这样映射

- **768 是平板起点**：平板用 64px 图标栏，768 时主栏 704px，仍有足够内容宽度。
- **992 是桌面起点**：桌面才展开 200px 文字侧栏，992 时 App 主栏 792px（PageShell 728px）。
- **1200 是大桌面起点**：页面达到 1200px 上限，内容侧栏才并排（主栏约 620px）；不到 1200 时侧栏堆叠，避免 992–1199 主栏被 300px 侧栏挤到 412px 左右。
- **卡片列数不绑定档位**：按内容区宽度 `repeat(auto-fit, minmax(260px, 1fr))`，约 583px 两列、约 860px 三列、约 1152px 四列，自然发生。
- **1200 同时是 large 边界和 `--page-max`**：这是有意的，页面在这里封顶，内容侧栏也在这里并排。

#### 实现

```scss
// src/styles/breakpoints.scss
$breakpoints: (
  tablet: 768px,
  desktop: 992px,
  large: 1200px,
);

@mixin up($name) {
  @media (min-width: map.get($breakpoints, $name)) { @content; }
}

@mixin down($name) {
  @media (max-width: map.get($breakpoints, $name) - 0.02px) { @content; }
}
```

```css
:root { --app-rail-width: 64px; }
@media (min-width: 992px) { :root { --app-rail-width: 200px; } }
```

- App 栏：<768 隐藏；768–991 显示 64px 图标；≥992 展开 200px 并显示文字。
- PageShell：`max-width: 1200px`，左右 `--app-gutter`。
- SplitLayout：`@include up(large)` 才并排内容侧栏。
- 弹窗：`isPhone` 时全屏，其余保持 560px 上限。
- CardGrid：不写断点，由 `auto-fit` 决定列数。

#### 迁移映射

- `< 768px` 的旧规则 → `phone`；480/560/640/720/760 这些页面级值能删就删，改用 auto-fit/容器查询。
- `768–991px` 的旧规则 → `tablet`；现有 768 规则成为平板默认。
- `992–1199px` 的旧规则 → `desktop`；现有 900/1024 规则逐页判断（900 落 tablet，1024 落 desktop）。
- `≥ 1200px` 的旧规则 → `large`；现有 1200 规则成为大桌面默认。
- 不再新增 480/600/900 作为全局断点；确实需要的单组件阈值，写进组件并注明原因。

### 4.2 Tokens：尺寸也必须有单一来源

```css
/* src/styles/tokens.scss（示意，颜色沿用现有 --omu-*） */
:root {
  --page-max: 1200px;
  --page-gutter: clamp(12px, 4vw, 32px);

  --space-1: 4px;
  --space-2: 8px;
  --space-3: 12px;
  --space-4: 16px;
  --space-5: 24px;
  --space-6: 32px;
  --space-7: 48px;
  --space-8: 64px;

  --text-xs: 12px;
  --text-sm: 14px;
  --text-base: 16px;
  --text-lg: clamp(18px, 1.2vw + 14px, 22px);
  --text-xl: clamp(22px, 2vw + 16px, 30px);
  --text-2xl: clamp(28px, 3vw + 18px, 40px);

  --radius-sm: 8px;
  --radius-md: 12px;
  --radius-lg: 16px;
  --tap-min: 44px;
  --prose-max: 72ch;
}
```

规则：

- 正文最小 14px，移动端不因视口缩小而缩小字号。
- 页面左右留白用 `--page-gutter`，不再每个页面写 `padding: 20px 16px`。
- 圆角/间距不新增“17px”“13px”这类一次性值；确实需要时先在 token 里加。

### 4.3 五个布局原语（覆盖 80% 页面）

**PageShell：页面骨架**

```css
.page-shell {
  width: min(calc(100% - 2 * var(--page-gutter)), var(--page-max));
  margin-inline: auto;
  padding-block: clamp(var(--space-4), 2.5vw, var(--space-5))
    clamp(var(--space-6), 5vw, var(--space-8));
}
```

替代 `max-width: 1100px` + 各处手写 padding。留白也用 `clamp()`，不要为 padding 单独加断点。需要更窄的阅读页时传 `--page-max: 920px`，而不是改页面。

**SplitLayout：主内容 + 侧栏**

```css
.split {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-4);
}

/* 内容侧栏 ≥1200（large）才并排；App 栏的 992 是另一回事 */
@include up(large) {
  .split {
    grid-template-columns: minmax(0, 1fr) minmax(var(--side-panel-min), var(--side-panel-max));
    align-items: start;
  }
}
```

关键：`minmax(0, 1fr)` 防止内容撑破；内容侧栏宽度用 `--side-panel-min/max`（240–300px）。App 导航图标栏用 `--app-rail-width`（64/200px），两者不要混。992px 时 App 栏已经占 200px，内容侧栏必须等到 1200px（large）再并排，否则主栏只剩 412px 左右。

**CardGrid：卡片/统计格**

```css
.card-grid {
  display: grid;
  gap: var(--space-3);
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr));
}
```

这是“真响应式”的核心：**不写任何断点**，列数由容器和卡片最小宽度自然决定。统计格用 `minmax(min(100%, 160px), 1fr)`。

**ResponsiveTable：表格容器**

```css
.table-scroll {
  width: 100%;
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
}
```

只给确实需要横向滚动的数据表用；滚动容器要有可见提示（阴影/“左右滑动”），并且首列可考虑 sticky。

**FilterBar：筛选栏**

```css
.filter-bar {
  display: flex;
  flex-wrap: wrap;
  gap: var(--space-2);
  align-items: center;
}
```

窄屏不隐藏筛选项，改为“筛选”按钮 + 折叠面板；按钮高度 ≥ 44px。

### 4.4 容器查询：组件对“自己有多宽”负责

视口断点适合页面骨架；卡片、面板、表格这类可复用组件应使用容器查询：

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

适用场景：同一张卡片在主页三列、详情页单列都能正常；后台侧栏里的紧凑面板不因视口宽而误判。

### 4.5 Element Plus 适配策略

| 组件 | 策略 |
| --- | --- |
| `el-table` | 外层 `.table-scroll`；窄屏按页面选择列隐藏/卡片化/滚动，不要全局改表格内部 |
| `el-dialog` | 窄屏 `fullscreen`（或用 CSS 覆盖为 `100dvh`）；标题/底部按钮固定，内容滚动 |
| `el-form` | 窄屏 `label-position="top"`；`el-input` 宽度 100%；按钮可全宽 |
| `el-menu` | 后台窄屏改为 `AppDrawer`，不要压缩 aside 宽度 |
| `el-date-picker` | 窄屏用单面板/底部弹层；已有 `compact-date-range.css`，迁移时统一 |
| `el-message-box` | 窄屏宽度 `min(92vw, 420px)`，按钮纵向排列 |
| `el-pagination` | 窄屏只保留上一页/下一页/页码，隐藏每页条数选择 |

覆盖方式优先级：
1. 组件 props（`fullscreen`、`label-position`、`size`）；
2. Element Plus CSS 变量（`--el-dialog-width` 等）；
3. 集中式覆盖文件（注明原因和影响范围）；
4. 最后才是页面内 `:deep()`。

### 4.6 JS 断点的使用边界

允许用 JS 的场景（交互形态，不是尺寸）：

- 侧栏用抽屉还是常驻；
- 弹窗是否 `fullscreen`；
- 图表配置（窄屏隐藏图例、减少标签）；
- 表格用表格还是卡片（若两种 DOM 差异大）；
- 是否启用虚拟滚动/懒加载。

不允许：

- 用 `window.innerWidth` 计算 `width` / `height` 写进 style；
- 用 JS 给根元素加 `font-size` 做整体缩放；
- 用 `transform: scale()` 模拟响应式；
- 用 `user-scalable=no` / `maximum-scale=1` 禁止缩放。

建议的 composable：

```js
// src/composables/useBreakpoint.js（示意）
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'

const QUERIES = {
  phone: '(max-width: 767.98px)',
  tablet: '(min-width: 768px) and (max-width: 991.98px)',
  desktop: '(min-width: 992px) and (max-width: 1199.98px)',
  large: '(min-width: 1200px)',
}

export function useBreakpoint() {
  const matches = ref({ phone: false, tablet: false, desktop: true, large: false })
  const mqls = []

  function sync() {
    const next = {}
    for (const [name, mql] of Object.entries(mqls)) {
      next[name] = mql.matches
    }
    matches.value = next
  }

  onMounted(() => {
    for (const [name, query] of Object.entries(QUERIES)) {
      const mql = window.matchMedia(query)
      mql.addEventListener('change', sync)
      mqls[name] = mql
    }
    sync()
  })

  onBeforeUnmount(() => {
    for (const mql of mqls) mql.removeEventListener('change', sync)
  })

  return {
    matches,
    isPhone: computed(() => matches.value.phone),
    isTablet: computed(() => matches.value.tablet),
    isDesktop: computed(() => matches.value.desktop),
    isLarge: computed(() => matches.value.large),
  }
}
```

> 首屏默认值取 `desktop`，保证静态壳和桌面端不闪；不要默认 `isPhone: false` 后又立刻在 mounted 改布局导致跳动。能用 CSS 的地方仍然优先 CSS。

---

## 5. 页面分类与改造 Playbook

### 5.1 通用 8 步（每个页面都按这个顺序）

1. **截图基线**：320 / 768 / 992 / 1200 / 1440，另加 en/de/fr/ru/es/ja 至少各一张关键页。
2. **拆支架**：临时删掉页面级 `@media`，在 320px 下看“自然坏点”在哪里；坏点就是内容断点。
3. **分区**：把页面拆成 shell / 主内容 / 侧栏 / 工具条 / 列表 / 表单 / 弹窗。
4. **重建骨架**：用 `PageShell` + `SplitLayout` + `CardGrid`，DOM 顺序按移动端阅读顺序写。
5. **替换固定尺寸**：`width: 600px` → `max-width: 600px` 或 `width: min(100%, 600px)`；`flex: 0 0 280px` → `minmax(240px, 300px)`。
6. **处理内容特例**：表格、图表、Canvas、代码块、长文本分别按 5.2–5.5 处理。
7. **自测矩阵**：横向溢出、点击区、i18n、200% 缩放、键盘。
8. **清理**：删除死断点、死 `!important`、无用内联样式；更新清单。

### 5.2 数据表格：三种策略，按页面选

| 策略 | 适用 | 优点 | 代价 |
| --- | --- | --- | --- |
| A. 表格 + 横向滚动 | 后台、列多、用户是管理员/重度用户 | 实现最小，信息完整 | 移动端操作成本高 |
| B. 列优先级 + 详情 | 面向用户的记录列表 | 保留表格心智，减少横向滚动 | 需要定义每列优先级 |
| C. 行卡片化 | 玩家数据、赛事列表、移动端为主 | 阅读/点击体验最好 | 需要另一套 DOM 或 CSS 重排，工作量大 |

判定标准：

- 列数 > 7 且需要对比多列 → A（后台），或 B。
- 每行是一个“对象”，移动端主要动作是“点进去看” → C。
- 一页同时有 A 和 C 需求 → 用同一个数据源，渲染两个视图，按断点切换；不要复制业务逻辑。

不建议的做法：给 `<table>` 加 `display: block` 再用 `::before` 显示列名。它看起来像卡片，但会破坏表格语义和屏幕阅读器体验；只在确实无法改 DOM 时使用。

### 5.3 工具页（计算器、牌理、记录分析）

典型结构：左侧输入/牌面，右侧结果/统计。

- 宽屏：`SplitLayout`，结果区 `position: sticky; top: 72px`（避开导航高度）。
- 窄屏：单列，输入在上、结果在下；结果区出现后可滚动定位，但不要自动跳走。
- 牌面托盘：横向滚动 + `scroll-snap`，牌张点击区 ≥ 44px；不要为了塞下而把牌缩到不可点。
- 键盘：桌面端保留 Enter 提交；移动端不要依赖 hover 提示。
- 长结果：结果区内部滚动要设 `max-height` 和 `overscroll-behavior: contain`，避免和页面滚动打架。

### 5.4 表单与弹窗

- label 置顶；输入框 `width: 100%`；表单用 `auto-fit`，每列最小 260px，不设全局“两列”阈值。
- 操作按钮：窄屏全宽或 sticky 底部；主按钮在右/下，符合拇指可达。
- 弹窗：窄屏全屏；内容区 `overflow-y: auto`；底部按钮固定；键盘弹出时输入框不被遮住。
- 日期范围：窄屏不要并排两个面板；用单面板或底部抽屉。
- 校验错误：错误文案允许换行，不要 `nowrap`。

### 5.5 2D 游戏页（单独工作流）

Canvas 的“响应式”不是 CSS 断点，而是：

1. **渲染尺寸**：`ResizeObserver` 监听容器，`renderer.resize(w, h)`；DPR 变化（拖到不同屏幕）也要重新计算。
2. **坐标系**：CSS 缩放后，指针/触摸坐标要经过 `getBoundingClientRect()` 换算；测试 DPR 1/2/3 和横竖屏。
3. **布局**：220px 侧轨在窄屏改为覆盖式抽屉/底部面板，保证牌桌可见面积；不要让侧轨挤压主牌桌到不可玩。
4. **方向**：如果玩法必须横屏，给出明确的“请横屏”提示和继续入口；不要静默裁切。
5. **触摸**：出牌/副露/跳过按钮 ≥ 44px；避免 hover-only；防止双击缩放干扰。
6. **安全区**：底部操作条加 `env(safe-area-inset-bottom)`。
7. **性能**：移动端降低纹理分辨率/粒子效果；不要在 resize 时重建整个场景。

这条线需要真机测试，且**不要和 DOM 页面迁移混在一个批次**。

### 5.6 内容页（首页、图书馆、规则、指南）

- 正文 `max-width: var(--prose-max)`，图片 `max-width: 100%; height: auto`。
- 标题用 `clamp()`，不要用 3 个断点分别写 32/28/24。
- 目录/侧栏在窄屏折叠为“本页目录”按钮。
- 代码块/表格允许自身横向滚动，但外层页面不能跟着滚。
- 长文分页/锚点：sticky 导航要留 `scroll-margin-top`。

### 5.7 认证页（登录/注册/找回密码）

- 单列，`max-width: 420px`，垂直居中但允许滚动。
- 高度用 `100dvh`；键盘弹出时不要固定居中导致按钮不可见。
- 按钮全宽；第三方登录图标排列可换行。
- 错误提示在表单上方，不遮挡输入。

### 5.8 后台（Admin / Account / EventAdmin）

- 导航：窄屏抽屉（240px），遮罩点击关闭，Esc 关闭；不要 132px 缩窄。
- 表格：优先 A（横向滚动），列多时配 B；操作列 sticky 右侧。
- 筛选：折叠面板；保留“已选条件”摘要。
- 批量操作：底部 sticky 条，显示已选数量。
- 表单：窄屏单列；保存/取消固定底部。
- 详情页：宽屏两栏（信息 + 侧栏操作），窄屏单列，操作放底部。

### 5.9 改造示例（Before / After）

**页面骨架**

```css
/* before：DefaultLayout.vue */
.layout-main {
  padding: 20px 16px 48px;
  max-width: 1100px;
  width: 100%;
  margin: 0 auto;
}
@media (max-width: 768px) {
  .layout-main { padding: 12px 12px 32px; }
}

/* after：PageShell 接管 */
.page-shell {
  width: min(calc(100% - 2 * var(--page-gutter)), var(--page-max));
  margin-inline: auto;
  padding-block: var(--space-5) var(--space-8);
  min-width: 0;
}
```

**双栏页面**

```css
/* before：固定侧栏 + 768 断点 */
.bd { display: grid; grid-template-columns: 1fr 200px; }
@media (max-width: 768px) {
  .bd { grid-template-columns: 1fr; }
}

/* after：large 档才分栏；tablet 768–991 用 64px 图标栏 */
.bd {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: var(--space-4);
}
@include up(large) {
  .bd { grid-template-columns: minmax(0, 1fr) minmax(var(--side-panel-min), var(--side-panel-max)); }
}
```

**统计网格**

```css
/* before：4 列 → 2 列 → 1 列，三处断点 */
.stats-grid { grid-template-columns: repeat(4, 1fr); }
@media (max-width: 768px) { .stats-grid { grid-template-columns: repeat(2, 1fr); } }
@media (max-width: 500px) { .stats-grid { grid-template-columns: 1fr; } }

/* after：不写断点 */
.stats-grid {
  display: grid;
  gap: var(--space-3);
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 150px), 1fr));
}
```

---

## 6. 测试与验收

### 6.1 视口矩阵

| 类别 | 宽度 | 重点 |
| --- | --- | --- |
| 小手机 | 320×568、360×640 | 最小可用宽度；按钮不挤成两行 |
| 主流手机 | 375×667、390×844、414×896、430×932 | 竖屏主场景；键盘弹出 |
| 手机横屏 | 667×375、844×390 | 导航/弹窗/游戏 |
| 平板 | 768×1024、820×1180、1024×768 | tablet 768–991；1024 已进 desktop |
| 桌面 | 1280×720、1366×768、1440×900、1920×1080 | desktop 992–1199 / large ≥1200；App 栏 200 |
| 档位边界 | 767/768、991/992、1199/1200 | 切换处不闪、不挤、侧栏不跳变 |
| 缩放 | 200% 浏览器缩放 | 等价于更窄视口，但不能丢内容 |
| 语言 | zh-CN / zh-TW / zh-HK / en / ja / fr / de / ru / es | 德/法/俄/西长文本优先压测，日文/中文也有长词 |
| 输入 | 触摸 / 鼠标 / 键盘 | hover 不能是唯一入口 |

补充：iOS Safari 的地址栏收放、微信内置浏览器的 `100vh` 行为、Android 分屏（很窄的宽度）。

### 6.2 每页验收清单

- [ ] 页面级 `document.documentElement.scrollWidth <= clientWidth + 1`（或溢出来自明确的 `.table-scroll`）。
- [ ] 没有元素 `getBoundingClientRect().right > innerWidth + 1`（排除 fixed 和显式滚动容器）。
- [ ] 没有文字被截断（`nowrap` + `overflow: hidden` 处重点看）。
- [ ] 点击目标 ≥ 44×44px，间距足够，不误触。
- [ ] 弹窗能打开、能关闭、内容可滚、底部按钮可达。
- [ ] 表格/图表/图片/Canvas 不溢出容器。
- [ ] 键盘 Tab 顺序合理，焦点可见；Esc 能关抽屉/弹窗。
- [ ] 200% 缩放不丢失功能。
- [ ] 9 个 locale 下按钮、标签、表头不破版（至少 en/de/fr/ru/es/ja）。
- [ ] 没有 console error；没有重复请求（resize 触发的请求要节流）。
- [ ] 横竖屏切换后布局正确（不是刷新后才正确）。
- [ ] 尊重 `prefers-reduced-motion`。

### 6.3 自动化（建议新增）

项目目前只有 `node:test` 单元测试，没有浏览器级回归。建议引入 `@playwright/test`，先做冒烟，不追求全量截图 diff。

```js
// client/tests/e2e/responsive.spec.js（示意，需新增依赖与配置）
import { test, expect } from '@playwright/test'

const ROUTES = ['/', '/calc/chinese', '/player-data', '/events']
const WIDTHS = [320, 768, 992, 1200, 1440]

for (const path of ROUTES) {
  for (const width of WIDTHS) {
    test(`${path} @ ${width}px 无横向溢出`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 })
      await page.goto(path)
      await page.waitForLoadState('networkidle')

      const overflow = await page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth
      )
      expect(overflow).toBeLessThanOrEqual(1)

      const offenders = await page.evaluate(() => {
        const vw = window.innerWidth
        return [...document.querySelectorAll('body *')]
          .filter((el) => {
            if (el.closest('[data-scroll], .table-scroll, .el-table__body-wrapper')) return false
            const r = el.getBoundingClientRect()
            if (r.width === 0 || r.height === 0) return false
            const style = getComputedStyle(el)
            if (style.position === 'fixed') return false
            return r.right > vw + 1 || r.left < -1
          })
          .slice(0, 10)
          .map((el) => `${el.tagName}.${el.className}`)
      })
      expect(offenders).toEqual([])
    })
  }
}
```

注意：

- `overflow-x: hidden` 会让 `scrollWidth` 看起来正常，所以**元素矩形检查不能省**；测试时也可临时把根元素 `overflow-x` 设为 `visible` 再测。
- 需要登录的路由用 Playwright `storageState`，不要在每个用例里重复登录。
- CI 上先跑 360/768/992/1200/1440；全矩阵放夜间。
- 截图 diff 初期只对 3 个试点页开启，阈值放宽，避免字体渲染差异造成噪声。

### 6.4 真机与浏览器

至少覆盖：

- iOS Safari（iPhone 13/15 尺寸各一）
- Android Chrome（窄屏、分屏）
- 桌面 Chrome / Edge / Firefox
- 微信内置浏览器（如果目标用户通过微信访问）

真机重点：软键盘、地址栏收放、安全区、触摸滚动惯性、横屏。

### 6.5 性能与可访问性

- Lighthouse mobile：Performance / Accessibility / Best Practices 记录基线，改造后不下降。
- 图片：`max-width: 100%` + 明确宽高比，避免 CLS。
- 字体：不因视口缩小正文；支持系统字号放大。
- 对比度：现有深色导航/彩色牌桌要检查 WCAG AA。
- 动效：`prefers-reduced-motion` 下关闭非必要动画。

---

## 7. 协作规范（防止回退）

### 7.1 新增页面流程

1. 先用文字/线框定义 320、768、992、1200、1440 五种宽度（四档 + 三条边界）的**行为**（不是五张静态图）。
2. 顶部导航使用 `SiteShell`，保留 `Salasasa` 字样；页面内容用 `PageShell` / `SplitLayout` / `CardGrid` 拼装，不先写页面级 `max-width`。
3. 需要新原语时，先确认已有原语为何不够；新原语必须能被 3 个页面复用。
4. 新增/修改可见文案时，同步补 9 个 locale 的 `messages`；短标签和长标题分别建 key，不要假设长 key 能覆盖短标签。
5. 自测 6.2 清单，附 320/768/992/1200/1440 截图。
6. PR 描述写清：改了哪些断点、删了哪些旧规则、遗留什么债务。

### 7.2 禁止清单

- 新增页面级 `@media` 魔法数字；全局档位只能用 `768/992/1200`，单组件阈值必须集中定义并注明用途。
- 在布局容器上写 `width: 1200px` / `min-width: 1100px`。
- 用 `transform: scale()` 或根字号缩放模拟响应式。
- 设置 `user-scalable=no` / `maximum-scale=1`。
- 用 JS 读 `window.innerWidth` 计算布局尺寸。
- 用 `display: none` 删除核心功能（允许折叠/抽屉/详情页）。
- 用 `overflow-x: hidden` 掩盖溢出。
- 用 `!important` 覆盖 Element Plus 内部结构（除非集中登记）。
- 在 `nowrap` 的按钮/标签里放可能变长的 i18n 文案。
- 新增可见文案只写中文、不补 `messages` key，或只补了部分 locale。

### 7.3 PR 模板（响应式部分）

```markdown
## 响应式
- [ ] 320 / 768 / 992 / 1200 / 1440 截图（或说明为何不适用）
- [ ] 顶部导航保留 `Salasasa` 字样，不能用图标替代
- [ ] 无意外横向滚动；表格滚动已标注
- [ ] en / de / fr / ru / es / ja 长文本检查
- [ ] 新增可见文案已补 9 语言，并切换 en/fr/de/ru/es 检查无中文残留/截断
- [ ] 200% 缩放检查
- [ ] 键盘/触摸可达；点击目标 ≥ 44px
- [ ] 删除了本页旧的 `@media` 魔法数字（列表：）
- [ ] 未新增固定宽度 / !important（如有，说明原因）
- [ ] 更新了 docs/responsive/page-inventory.md
```

### 7.4 Definition of Done

一个页面算“响应式完成”，必须同时满足：

- 5 档视口 + 9 个 locale + 200% 缩放通过；
- 新增/修改文案在 9 个 locale 都有翻译，无中文回退或截断；
- 功能与桌面端等价（或产品明确同意降级）；
- 旧断点已删除，或登记为债务；
- 截图归档；
- 评审通过。

### 7.5 债务登记表

| ID | 页面/组件 | 问题 | 严重度 | 计划批次 | 负责人 |
| --- | --- | --- | --- | --- | --- |
| R-001 | `admin/UserDetail` | 表格列固定宽度导致 375px 溢出 | 高 | Batch 3 | |
| R-002 | `Game.css` | 220px 侧轨在 560px 以下挤压牌桌 | 高 | Batch 5 | |
| R-003 | 全局 | `100vh` 与 `100dvh` 混用 | 中 | 随页面 | |

规则：不允许“无 ID 的以后再说”；每批结束更新状态。

### 7.6 Review 关注点

评审响应式 PR 时优先看：

1. DOM 顺序是否就是移动端阅读顺序（不是靠 `order` 硬排）。
2. flex/grid 子项是否有 `min-width: 0`。
3. 是否还有固定宽度、`nowrap`、`overflow-x: hidden`。
4. 表格用了哪种策略，是否符合页面类型。
5. 弹窗/抽屉的关闭路径、焦点管理、滚动锁定。
6. 是否删除了旧断点，而不是叠加新断点。
7. 是否附了截图和自测结果。

---

## 8. 分批计划（建议）

> **编号说明**：本节是交付批次 **Batch 0–5**，不是第 3 节的流程阶段 Phase 0–8。**Batch 1（试点）对应 Phase 4（试点）**，不要把 Batch 1 说成 Phase 1。

| 批次 | 范围 | 内容 | 粗估 | 依赖/风险 |
| --- | --- | --- | --- | --- |
| 0 | 基建 | tokens、breakpoints、PageShell/SplitLayout/CardGrid、`useBreakpoint`、全局兜底 | 3–5 天 | 需要先定断点 |
| 1 | 试点 | `Home`、`ChineseMahjong`（或 `HongqueCalc`）；`admin/Users` 由作者负责 | 3–5 天 | 依赖 Batch 0 |
| 2 | 工具页 | `Paili`、`RecordAnalysis`、`RecordConvert`、`Tiles`、`SeedVerify`、`GuessFan` | 6–10 天 | 牌面/图表组件较多 |
| 3 | 账户与后台 | `AccountLayout`、`AdminLayout`、`EventAdminLayout` + 约 37 个 admin 页 | 12–18 天 | 表格策略必须先定 |
| 4 | 内容与赛事 | `Library*`、`Events*`、`UsageGuide`、`RuleResearch` | 5–8 天 | 长文/SEO |
| 5 | 2D 游戏 | `game2d/Game`、`Lobby`、`Replay`、`Player` | 6–10 天 | 真机、Canvas 坐标、单独回归 |

排序理由：

- 先基建和试点，避免“边改边发明规范”。
- 工具页和后台是溢出/宽表重灾区，优先解决。
- 内容页风险低，可并行。
- 游戏页技术栈不同，单独排期，避免拖慢 DOM 改造。

**总工作量粗估：45–65 人日**（1 名熟悉项目的前端，不含视觉重设计和 2D 玩法改动）。如果只有业余时间，按批次交付，不要开长分支。

### 8.1 依赖关系

```text
Batch 0 基建
   └─> Batch 1 试点
          ├─> Batch 2 工具页
          ├─> Batch 3 后台（需先定表格策略）
          └─> Batch 4 内容页
Batch 5 游戏页（独立，可与 3/4 并行，但需要真机）
Batch 7 自动化（可在 Batch 1 后开始搭，随批次补路由）
```

---

## 9. 风险与反模式

| 风险 | 表现 | 对策 |
| --- | --- | --- |
| 一次性重写 | 几十个页面同时改，回归无法定位 | 分批 + 每批可 revert |
| 只加断点不改结构 | 360px 下仍然挤/截断 | 先拆支架看自然坏点，再决定结构 |
| JS 决定布局 | 首屏闪、静态壳与客户端不一致 | CSS 优先，JS 只做形态切换 |
| 隐藏代替重排 | 移动端功能缺失 | 折叠/抽屉/详情页 |
| 缩放兜底 | 字体小、点击难、可访问性差 | 禁止 `scale` / 禁缩放 |
| 宽表一刀切卡片化 | 后台对比效率下降 | 按页面选 A/B/C |
| Canvas 坐标错位 | 点击位置偏移、拖拽不准 | DPR/rect 换算 + 真机测试 |
| i18n 破版 | 英/德/法/俄/西按钮换行、表头截断 | en/de/fr/ru/es/ja 纳入每次验收 |
| SEO 壳不可读 | 静态 HTML 只有空 `#app` | 核心内容不依赖 JS；prerender 后检查 |
| 性能回退 | 图片/图表/动画在移动端卡顿 | Lighthouse + 真机 |
| 债务累积 | “先这样，以后再说” | 债务表 + 每批清理 |

---

## 10. 附录

### A. 页面清单模板

```markdown
| 路由 | 页面 | 类型 | 主要布局 | 表格 | 弹窗 | 固定宽度 | 现有断点 | 风险 | 批次 | 状态 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `/` | Home | 内容 | 单列 + 统计网格 | 0 | 0 | 有 | 640/768 | 中 | 1 | 待办 |
```

类型取值：内容 / 工具 / 数据 / 认证 / 后台 / 游戏 / 实验。

### B. 断点速查

| Token | 值 | 用途 |
| --- | --- | --- |
| `phone` | < 768px | 超小屏幕 手机 |
| `tablet` | 768–991px | 小屏幕 平板 |
| `desktop` | 992–1199px | 中等屏幕 桌面显示器 |
| `large` | ≥ 1200px | 大屏幕 大桌面显示器 |

关键宽度：

| 值 | 用途 |
| --- | --- |
| 768px | 平板起点：顶部导航 + 64px App 图标栏 |
| 992px | 桌面起点：App 栏 64→200，显示文字 |
| 1152px | 4 列卡片自然出现（auto-fit，无需断点） |
| 1200px | 大桌面起点：内容侧栏并排 + `--page-max` |

组件容器查询建议：`420px`（窄面板）、`640px`（卡片）、`820px`（双栏面板）。

### C. 常用 CSS 配方

```css
/* 防止 flex/grid 子项被长内容撑破 */
.min-0 { min-width: 0; }

/* 长单词/URL/中文混排换行 */
.break-anywhere { overflow-wrap: anywhere; }

/* 图片不溢出 */
img { max-width: 100%; height: auto; }

/* 触控安全区 */
.safe-bottom { padding-bottom: max(var(--space-4), env(safe-area-inset-bottom)); }

/* 只在支持 hover 的设备启用悬停效果 */
@media (hover: hover) and (pointer: fine) {
  .card:hover { transform: translateY(-2px); }
}

/* 减少动效 */
@media (prefers-reduced-motion: reduce) {
  *, *::before, *::after { animation-duration: 0.01ms !important; transition-duration: 0.01ms !important; }
}

/* 横向滚动容器（明确标注，不用于整页） */
.scroll-x {
  overflow-x: auto;
  overscroll-behavior-x: contain;
  -webkit-overflow-scrolling: touch;
}
```

### D. 术语

- **流式布局**：尺寸用相对单位/约束函数，随容器变化。
- **内在布局（intrinsic layout）**：用 `auto-fit`、`minmax()`、`min-content` 等让内容自己决定尺寸，不依赖断点。
- **容器查询**：组件根据自身容器宽度变化，而不是视口。
- **渐进增强**：基础功能在所有设备可用，增强体验按能力叠加。
- **绞杀者模式**：新系统逐步接管旧系统，而不是一次性替换。

### E. 相关文件

- 布局：`client/src/layouts/*.vue`
- 全局样式：`client/src/style.css`、`client/src/styles/admin-form.css`、`client/src/styles/compact-date-range.css`
- 移动端判断：`client/src/composables/useMobile.js`
- 视口锁：`client/src/composables/usePanelViewportLock.js`
- 2D 场景：`client/src/game2d/game/scene/MahjongScene.ts`、`client/src/views/game2d/Game.css`
- 构建与预渲染：`client/vite.config.js`、`client/scripts/prerender-seo.mjs`
- 路由：`client/src/router/index.js`

---

## 11. 待拍板的决策（Phase 2 前必须确认）

1. **范围**：2D 游戏页是否纳入本轮？还是只做 DOM 页面，游戏页单独排期？
2. **移动端目标**：功能完全对等，还是允许后台/复杂工具在手机上“只读/简化”？
3. **后台移动端**：管理员是否真的需要在手机上做完整 CRUD？如果不需要，可以明确“后台仅桌面”，节省大量工作。
4. **浏览器矩阵**：是否必须支持微信内置浏览器？这会影响 `100vh`、下载、文件上传的处理。
5. **视觉约束**：桌面端是否要求像素级不变？移动端是否允许表格卡片化、导航抽屉化？
6. **节奏**：一次投入 45–65 人日，还是按批次（每批 3–8 天）交付？

这些问题的答案会改变批次划分，但不改变第 3 节的流程本身。
