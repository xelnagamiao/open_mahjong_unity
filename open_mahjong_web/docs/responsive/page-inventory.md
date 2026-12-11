# 响应式页面清单（Phase 1 审计）

> 自动扫描：路由来自运行中的 `router.getRoutes()`，组件源码路径来自懒加载函数；表格/弹窗/固定宽度/断点来自源码正则。
> 覆盖 114 个唯一 path（含语言/SEO 别名）。`待映射/静态` 表示静态页或无法从组件函数取到源码。
> 后台 `admin/*` 的管理员态由作者负责，不在本次公开页改造范围；清单仍保留用于审计。
> 公开内容页、工具页、猜番、Menchin、认证页已接入新壳；账户面板、数据站、赛事主办方端使用各自独立布局。McrLanding 是预渲染静态文档，不按 SPA 迁移；2D/Unity 与 /admin 后台不在本轮范围。赛事主办方列表/登录入口已并入账户页，`/event-admin` 与 `/event-admin/login` 会重定向到账户面板；仅赛事详情管理路由在赛事管理员登录后保留。

## 汇总

| 批次 | 路由数 |
| --- | ---: |
| Batch 1 | 8 |
| Batch 2 | 15 |
| Batch 3 | 43 |
| Batch 4 | 40 |
| Batch 5 | 6 |
| Batch 0 | 2 |

## 清单

| 路由 | 页面/组件 | 类型 | 当前壳/布局 | 表格 | 弹窗 | 固定宽 | 断点 | 风险 | 批次 | 状态 |
| --- | --- | --- | --- | ---: | ---: | ---: | --- | --- | --- | --- |
| `/` | Home<br>`views/Home.vue` | 内容/首页 | SiteShell | 0 | 0 | 1 | — | 中 | 1 | ✅ 新壳 |
| `/2d` | Game2DLobby<br>`views/game2d/Lobby.vue` | 游戏 | 2D 独立布局 | 1 | 1 | 0 | — | 高 | 5 | ⬜ 待迁移 |
| `/2d/demo` | Game2DTableDemo<br>`views/game2d/TableDemo.vue` | 游戏 | 2D 独立布局 | 0 | 0 | 0 | — | 低 | 5 | ⬜ 待迁移 |
| `/2d/game` | Game2D<br>`views/game2d/LiveTable.vue` | 游戏 | 2D 独立布局 | 0 | 0 | 0 | — | 高 | 5 | ⬜ 待迁移 |
| `/2d/player/:id` | Game2DPlayer<br>`views/game2d/Player.vue` | 游戏 | 2D 独立布局 | 0 | 0 | 0 | — | 低 | 5 | ⬜ 待迁移 |
| `/2d/record/:gameId` | Game2DRecord<br>`views/game2d/Replay.vue` | 游戏 | 2D 独立布局 | 0 | 0 | 0 | — | 低 | 5 | ⬜ 待迁移 |
| `/account` | Account<br>`views/Account.vue` | 账户 | AccountLayout | 1 | 1 | 17 | 480/768/1200 | 高 | 3 | ✅ 独立布局 |
| `/admin` | AdminDashboard<br>`views/admin/Dashboard.vue` | 后台 | AdminLayout | 0 | 0 | 1 | 768 | 中 | 3 | ⬜ 待迁移 |
| `/admin/account-bans` | AdminAccountBans<br>`views/admin/AccountBans.vue` | 后台 | AdminLayout | 1 | 0 | 1 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/activities` | AdminActivities<br>`views/admin/Activities.vue` | 后台 | AdminLayout | 1 | 0 | 9 | 960 | 高 | 3 | ⬜ 待迁移 |
| `/admin/anti-cheat` | AdminAntiCheat<br>`views/admin/AntiCheat.vue` | 后台 | AdminLayout | 2 | 0 | 1 | 850 | 高 | 3 | ⬜ 待迁移 |
| `/admin/audit` | AdminAudit<br>`views/admin/Audit.vue` | 后台 | AdminLayout | 1 | 1 | 4 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/base-applications` | AdminBaseApplications<br>`待映射/静态` | 后台 | AdminLayout | 0 | 0 | 0 | — | 低 | 3 | ⬜ 待迁移 |
| `/admin/bases` | AdminBases<br>`views/admin/Events.vue` | 后台 | AdminLayout | 1 | 1 | 2 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/bases/:eventId` | AdminBaseDetail<br>`views/admin/EventDetail.vue` | 后台 | AdminLayout | 2 | 0 | 12 | 640 | 高 | 3 | ⬜ 待迁移 |
| `/admin/chat-history` | AdminChatHistory<br>`views/admin/ChatHistory.vue` | 后台 | AdminLayout | 1 | 0 | 2 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/classic-records` | AdminClassicRecords<br>`views/admin/ClassicRecords.vue` | 后台 | AdminLayout | 1 | 0 | 0 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/event-applications` | AdminEventApplications<br>`待映射/静态` | 后台 | AdminLayout | 0 | 0 | 0 | — | 低 | 3 | ⬜ 待迁移 |
| `/admin/events` | AdminEvents<br>`views/admin/Events.vue` | 后台 | AdminLayout | 1 | 1 | 2 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/events/:eventId` | AdminEventDetail<br>`views/admin/EventDetail.vue` | 后台 | AdminLayout | 2 | 0 | 12 | 640 | 高 | 3 | ⬜ 待迁移 |
| `/admin/game-control` | AdminGameControl<br>`views/admin/GameControl.vue` | 后台 | AdminLayout | 0 | 0 | 0 | — | 低 | 3 | ⬜ 待迁移 |
| `/admin/games` | AdminGames<br>`views/admin/Games.vue` | 后台 | AdminLayout | 2 | 1 | 8 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/inventory` | AdminInventory<br>`views/admin/Inventory.vue` | 后台 | AdminLayout | 1 | 1 | 2 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/ip-bans` | AdminIpBans<br>`views/admin/IpBans.vue` | 后台 | AdminLayout | 1 | 0 | 8 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/login` | AdminLogin<br>`views/admin/Login.vue` | 后台 | AdminLayout | 0 | 0 | 1 | — | 中 | 3 | ⬜ 待迁移 |
| `/admin/mailbox` | AdminMailbox<br>`views/admin/Mailbox.vue` | 后台 | AdminLayout | 1 | 1 | 6 | 650 | 高 | 3 | ⬜ 待迁移 |
| `/admin/messages` | AdminMessages<br>`views/admin/Messages.vue` | 后台 | AdminLayout | 0 | 0 | 0 | — | 低 | 3 | ⬜ 待迁移 |
| `/admin/platform-content` | AdminPlatformContent<br>`views/admin/PlatformContent.vue` | 后台 | AdminLayout | 0 | 0 | 2 | 1000 | 中 | 3 | ⬜ 待迁移 |
| `/admin/rank` | AdminRank<br>`views/admin/Rank.vue` | 后台 | AdminLayout | 2 | 0 | 0 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/redemption` | AdminRedemption<br>`views/admin/Redemption.vue` | 后台 | AdminLayout | 2 | 2 | 1 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/room-control` | AdminRoomControl<br>`views/admin/RoomControl.vue` | 后台 | AdminLayout | 0 | 0 | 4 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/send-email` | AdminSendEmail<br>`views/admin/SendEmail.vue` | 后台 | AdminLayout | 0 | 0 | 1 | — | 中 | 3 | ⬜ 待迁移 |
| `/admin/shop` | AdminShop<br>`views/admin/Shop.vue` | 后台 | AdminLayout | 2 | 2 | 6 | 768 | 高 | 3 | ⬜ 待迁移 |
| `/admin/sponsors` | AdminSponsors<br>`views/admin/Sponsors.vue` | 后台 | AdminLayout | 1 | 0 | 6 | 768/900 | 高 | 3 | ⬜ 待迁移 |
| `/admin/stats` | AdminStats<br>`views/admin/Stats.vue` | 后台 | AdminLayout | 2 | 0 | 4 | 560/960 | 高 | 3 | ⬜ 待迁移 |
| `/admin/tile-content` | AdminTileContent<br>`views/admin/TileContent.vue` | 后台 | AdminLayout | 1 | 3 | 0 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/titles` | AdminTitles<br>`views/admin/Titles.vue` | 后台 | AdminLayout | 1 | 1 | 2 | — | 高 | 3 | ⬜ 待迁移 |
| `/admin/users` | AdminUsers<br>`views/admin/Users.vue` | 后台 | AdminLayout | 1 | 0 | 2 | — | 高 | 1 | ⬜ 待迁移 |
| `/admin/users/:userId` | AdminUserDetail<br>`views/admin/UserDetail.vue` | 后台 | AdminLayout | 2 | 0 | 26 | — | 高 | 3 | ⬜ 待迁移 |
| `/calc` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 1 | ↪ 重定向 |
| `/calc/chinese` | CalculatorChinese<br>`views/CalculatorView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 1 | ✅ 新壳 |
| `/calc/hongque` | CalculatorHongque<br>`views/CalculatorView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 1 | ✅ 新壳 |
| `/calc/qingque` | CalculatorQingque<br>`views/CalculatorView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 1 | ✅ 新壳 |
| `/calc/riichi` | CalculatorRiichi<br>`views/CalculatorView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 1 | ✅ 新壳 |
| `/chinese` | (未命名)<br>`待映射/静态` | 其他 | DefaultLayout | 0 | 0 | 0 | — | 低 | 1 | ↪ 重定向 |
| `/community` | Community<br>`views/Community.vue` | 内容/赛事 | SiteShell | 0 | 0 | 0 | — | 低 | 4 | ✅ 新壳 |
| `/docs` | Docs<br>`待映射/静态` | 工具/内容 | DefaultLayout | 0 | 0 | 0 | — | 中 | 4 | ⬜ 待迁移 |
| `/duplicate` | DuplicateGuide<br>`views/DuplicateGuide.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/en/guide` | Content-guide-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 中 | 4 | ⬜ 待迁移 |
| `/en/mahjong-rules` | Content-rules-hub-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mahjong/changsha` | Content-rules-changsha-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mahjong/mcr` | Content-rules-mcr-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mahjong/riichi` | Content-rules-riichi-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mahjong/sichuan` | Content-rules-sichuan-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mahjong/taiwanese` | Content-rules-taiwanese-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/mcr` | Content-play-mcr-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/en/riichi` | Content-play-riichi-en<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/event-admin` | EventAdminEvents<br>`views/event-admin/Events.vue` | 后台 | EventAdminLayout | 1 | 0 | 0 | — | 高 | 3 | ↪ 重定向账户 |
| `/event-admin/events/:eventId` | EventAdminEventDetail<br>`views/event-admin/EventDetail.vue` | 后台 | EventAdminLayout | 0 | 0 | 0 | — | 中 | 3 | ✅ 独立布局 |
| `/event-admin/login` | EventAdminLogin<br>`views/event-admin/Login.vue` | 后台 | EventAdminLayout | 0 | 0 | 1 | — | 中 | 3 | ↪ 重定向账户 |
| `/events` | EventsList<br>`views/EventsList.vue` | 内容/赛事 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/events/:eventId` | EventDetail<br>`views/EventDetail.vue` | 内容/赛事 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/forgot-password` | ForgotPassword<br>`views/ForgotPassword.vue` | 认证 | SiteShell | 0 | 0 | 2 | 420 | 中 | 3 | ✅ 新壳 |
| `/fr/guide` | Content-guide-fr<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 中 | 4 | ⬜ 待迁移 |
| `/fr/mahjong-rules` | Content-rules-hub-fr<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/fr/mahjong/mcr` | Content-rules-mcr-fr<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/fr/mcr` | Content-play-mcr-fr<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/game-unity` | UnityGame<br>`views/UnityGame.vue` | 游戏 | DefaultLayout | 0 | 0 | 3 | — | 中 | 5 | ⬜ 待迁移 |
| `/github` | GitHub<br>`待映射/静态` | 其他 | DefaultLayout | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/guess-fan/:playMode(solo\|play)?` | GuessFan<br>`views/guess-fan/GuessFanApp.vue` | 工具/内容 | SiteShell | 0 | 2 | 4 | — | 高 | 2 | ✅ 新壳 |
| `/guide` | UsageGuide<br>`views/UsageGuide.vue` | 工具/内容 | SiteShell | 0 | 1 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/ios-download` | IosDownload<br>`views/IosDownload.vue` | 其他 | SiteShell | 0 | 0 | 0 | — | 低 | 4 | ✅ 新壳 |
| `/lab` | UnitySimLab<br>`views/lab/UnitySimLab.vue` | 其他 | AppShell（验证台） | 0 | 0 | 9 | 1100 | 高 | 0 | 🧪 验证台 |
| `/lab/responsive-shell` | ResponsiveShellLab<br>`views/lab/ResponsiveShellLab.vue` | 其他 | AppShell（验证台） | 1 | 1 | 2 | — | 高 | 0 | 🧪 验证台 |
| `/library` | Library<br>`views/Library.vue` | 内容/赛事 | SiteShell | 0 | 0 | 4 | — | 高 | 4 | ✅ 新壳 |
| `/library/:rule` | LibraryRule<br>`views/LibraryRule.vue` | 内容/赛事 | SiteShell | 0 | 0 | 1 | — | 中 | 4 | ✅ 新壳 |
| `/library/lineage` | LibraryLineage<br>`views/LibraryLineage.vue` | 内容/赛事 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/library/lineage/related` | LibraryRelatedness<br>`views/LibraryLineage.vue` | 内容/赛事 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/login` | Login<br>`views/Login.vue` | 认证 | SiteShell | 0 | 0 | 3 | — | 中 | 3 | ✅ 新壳 |
| `/menchin` | MenchinTraining<br>`views/MenchinTraining.vue` | 工具/内容 | SiteShell | 0 | 0 | 2 | 600/900 | 中 | 2 | ✅ 新壳 |
| `/menchin/challenge` | MenchinChallenge<br>`views/MenchinTraining.vue` | 工具/内容 | SiteShell | 0 | 0 | 2 | 600/900 | 中 | 2 | ✅ 新壳 |
| `/menchin/practice` | MenchinPractice<br>`views/MenchinTraining.vue` | 工具/内容 | SiteShell | 0 | 0 | 2 | 600/900 | 中 | 2 | ✅ 新壳 |
| `/menchin/pvp` | MenchinDuel<br>`views/menchin/MenchinDuel.vue` | 工具/内容 | SiteShell | 0 | 0 | 2 | 600/900 | 中 | 2 | ✅ 新壳 |
| `/menchin/rankings` | MenchinRankings<br>`views/MenchinTraining.vue` | 工具/内容 | SiteShell | 0 | 0 | 2 | 600/900 | 中 | 2 | ✅ 新壳 |
| `/mobile-download` | MobileDownload<br>`views/MobileDownload.vue` | 其他 | SiteShell | 0 | 0 | 1 | — | 中 | 4 | ✅ 新壳 |
| `/paili` | Paili<br>`views/PailiView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/paili/hongque` | PailiHongque<br>`views/PailiView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/paili/qingque` | PailiQingque<br>`views/PailiView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/paili/riichi` | PailiRiichi<br>`views/PailiView.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/player-data` | PlayerData<br>`views/PlayerData.vue` | 数据 | PlayerDataLayout | 1 | 0 | 13 | 640/720 | 高 | 3 | ✅ 独立布局 |
| `/player-data/analysis` | RecordAnalysis<br>`views/RecordAnalysis.vue` | 数据 | PlayerDataLayout | 1 | 0 | 18 | 720 | 高 | 3 | ✅ 独立布局 |
| `/player-data/duplicate` | DuplicateData<br>`views/DuplicateData.vue` | 数据 | PlayerDataLayout | 2 | 0 | 2 | 640 | 高 | 3 | ✅ 独立布局 |
| `/player-data/fun` | FunData<br>`views/FunData.vue` | 数据 | PlayerDataLayout | 0 | 0 | 4 | 720 | 高 | 3 | ✅ 独立布局 |
| `/player-data/platform` | PlatformData<br>`views/PlatformData.vue` | 数据 | PlayerDataLayout | 2 | 0 | 5 | 720 | 高 | 3 | ✅ 独立布局 |
| `/register` | Register<br>`views/Register.vue` | 认证 | SiteShell | 0 | 1 | 2 | — | 中 | 3 | ✅ 新壳 |
| `/rule-research` | RuleResearchIndex<br>`views/RuleResearch.vue` | 内容/赛事 | SiteShell | 0 | 0 | 1 | — | 中 | 4 | ✅ 新壳 |
| `/rule-research/:slug` | RuleResearch<br>`views/RuleResearch.vue` | 内容/赛事 | SiteShell | 0 | 0 | 1 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/:rule?` | Rulebook<br>`views/Rulebook.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/custom` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/guobiao-four-jokers` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/guobiao-huahun` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/guobiao-lanshi` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/guobiao-sixteen` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/guobiao-transparent` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/shiyangjin` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/rulebook/washizu` | (未命名)<br>`待映射/静态` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 中 | 4 | ✅ 新壳 |
| `/seed-verify` | SeedVerify<br>`views/SeedVerify.vue` | 工具/内容 | SiteShell | 0 | 0 | 9 | — | 高 | 2 | ✅ 新壳 |
| `/shanten` | (未命名)<br>`待映射/静态` | 其他 | DefaultLayout | 0 | 0 | 0 | — | 低 | 2 | ↪ 重定向 |
| `/tiles` | Tiles<br>`views/Tiles.vue` | 工具/内容 | SiteShell | 0 | 0 | 0 | — | 低 | 2 | ✅ 新壳 |
| `/tools/record-convert` | RecordConvert<br>`views/RecordConvert.vue` | 工具/内容 | SiteShell | 0 | 0 | 1 | — | 中 | 2 | ✅ 新壳 |
| `/zh/guide` | Content-guide-zh-CN<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 中 | 4 | ⬜ 待迁移 |
| `/zh/mahjong-rules` | Content-rules-hub-zh-CN<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/zh/mahjong/mcr` | Content-rules-mcr-zh-CN<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |
| `/zh/mcr` | Content-play-mcr-zh-CN<br>`views/McrLanding.vue` | SEO/静态 | SEO 静态 | 0 | 0 | 0 | — | 低 | 4 | ⬜ 待迁移 |

## 自动指标说明

- `表格` 统计 `<el-table>` 根组件数量，不含列数；`固定宽` 统计 CSS/内联 `width: Npx`。
- `断点` 只列源码中出现的 `@media` 宽度；迁移后统一来自 `breakpoints.scss`。
- `高` risk：后台/数据/2D，或含表格/大量固定宽度；`中`：有固定宽度或长内容。
- 已迁移状态按公开路由清单判断；后台管理员态仍由作者负责。
- 高风险页在后续批次开工前必须人工复核。
