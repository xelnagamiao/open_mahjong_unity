const express = require('express'); // 引入express Node.js Web 应用框架
const cors = require('cors'); // 引入cors 解决跨域问题 允许前端（如 Vue）在不同端口或域名下访问本服务器 API
const http = require('http'); // 引入http 创建服务器
const socketIo = require('socket.io'); // 引入socket.io 实现WebSocket通信
require('dotenv').config(); // 引入dotenv 加载环境变量
require('dotenv').config({ path: require('path').resolve(__dirname, '../.env.anti-cheat.local') });

// 加载配置（从环境变量读取，支持 .env 文件）
const config = require('./config/config');

const app = express(); // 创建express应用
// 生产环境在 Nginx 反代后需信任代理，否则 req.ip 全是反代 IP，全站共用限流桶
if (config.isProduction) {
  app.set('trust proxy', 1);
}
const server = http.createServer(app); // 创建http服务器 将 Express 的 app 作为请求处理器传入

// Socket.IO 配置（从统一配置模块读取）
const io = socketIo(server, { // 创建socket.io实例 将http服务器作为参数传入
  path: '/api/socket.io',
  cors: config.socket
});

// 中间件配置
// CORS 配置（从统一配置模块读取）
app.use(cors(config.cors)); // 使用cors配置允许跨域
// 分享源牌谱有独立的请求大小限制，须先于默认 JSON 解析器挂载。
app.use('/api/record-convert-shares', require('./routes/recordConvertShares'));
app.use('/api/admin/platform-content', express.json({ limit: '256kb' }));
app.use(express.json()); // 使用express.json解析JSON请求体
app.use(express.urlencoded({ extended: true })); // 使用express.urlencoded解析URL编码的请求体

// 2D 客户端使用独立的公开 API 命名空间，内部继续复用现有 /api 路由。
// 这里只改写 Node 请求路径，不触碰 Python 游戏服务。
app.use((req, res, next) => {
  if (req.url === '/2d/api' || req.url.startsWith('/2d/api/')) {
    req.url = req.url.slice('/2d'.length);
  }
  next();
});

// 数据库连接
const pool = require('./config/database');

// 路由
const mahjongRoutes = require('./routes/mahjong'); // mahjongRoutes: 处理麻将游戏相关的 API（如创建房间、开始游戏等）
const playerRoutes = require('./routes/player'); // playerRoutes: 处理玩家数据查询相关的 API
const platformRoutes = require('./routes/platform');
const adminRoutes = require('./routes/admin');
const eventAdminRoutes = require('./routes/event-admin');
const botapiRoutes = require('./routes/botapi');
const { createWindowLimiter, getClientIp } = require('./middleware/rateLimit');
const { ensureAuditTable } = require('./utils/audit');
const { ensureEventsTables } = require('./utils/eventsTables');
const { ensureUserEmailTables } = require('./utils/userEmailTables');
const { ensureUserLadderPassColumns, ensureSponsorAmountColumn, ensureAdminNoteColumn } = require('./utils/userLadderPass');
const { ensureUserRenameCountColumn } = require('./utils/userRenameCount');
const { ensureLibraryTables } = require('./utils/libraryTables');
const { ensureGuessFanTables } = require('./utils/guessFanTables');
const { ensureRecordDownloadQuotaTable } = require('./utils/recordDownloadQuota');
const { ensureTileContentTables } = require('./utils/tileContentTables');
const { ensureDuplicateTables } = require('./utils/duplicateTables');
const { ensureTitleTables, grantSponsorTitlesForAllUsers } = require('./utils/titleTables');
const libraryRoutes = require('./routes/library');
const { registerGuessFanHandlers } = require('./guessfan/rooms');
const { ensureSeedFiles, assetsDir } = require('./services/activityStore');
const { ensureSeed: ensureClassicRecordSeed } = require('./services/classicRecordsStore');
const { refreshWeeklyScoreboard, startWeeklyScoreboardScheduler } = require('./services/weeklyScoreboard');

// 牌理 / 听牌 / 国标算分等转发 Python：每 IP 每分钟约 40 次
const mahjongCalcLimiter = createWindowLimiter({
  windowMs: 60_000,
  max: 40,
  keyFn: (req) => `${getClientIp(req)}:mahjong`,
});

app.use('/api/mahjong', mahjongCalcLimiter, mahjongRoutes);
const playerAuthRoutes = require('./routes/player/auth');
const playerEventApplicationsRoutes = require('./routes/player/eventApplications');
const playerMyEventsRoutes = require('./routes/player/myEvents');
const player2dRecordsRoutes = require('./routes/player/records2d');
const playerTileContentRoutes = require('./routes/player/tileContent');
app.use('/api/player/auth', playerAuthRoutes);
const minecraftBindings = require('./routes/minecraftBindings').createBindings();
app.use('/api/player/minecraft-bindings', minecraftBindings.player);
app.use('/api/admin/minecraft-bindings', minecraftBindings.admin);
app.use('/api/minecraft', minecraftBindings.gate);
app.use('/api/player', require('./routes/player/account'));
app.use('/api/player/redeem', require('./routes/player/redeem'));
app.use('/api/player/event-applications', playerEventApplicationsRoutes);
app.use('/api/player/tile-content', playerTileContentRoutes);
app.use('/api/player', playerMyEventsRoutes);
app.use('/api/player', player2dRecordsRoutes);
// 玩家查询限流按路由粒度挂载（见 routes/player.js），热点/排行榜等轻量接口不受重查询限流
app.use('/api/player', playerRoutes);
const platformStatsLimiter = createWindowLimiter({
  windowMs: 60_000,
  max: 30,
  keyFn: (req) => `${getClientIp(req)}:platform-stats`,
});
app.get('/api/venue-icons/:name', require('./services/venueIcons').serve);
app.use('/api/platform/content', require('./routes/platformContent'));
app.use('/api/platform', platformStatsLimiter, platformRoutes);
app.use('/api/admin', adminRoutes);
app.use('/api/event-admin', eventAdminRoutes);
app.use('/api/bot', botapiRoutes);
app.use('/api/library', libraryRoutes);
app.use('/api/duplicate-walls', require('./routes/duplicateWalls'));
app.use('/api/client-updates/android', require('./routes/androidContent'));
app.use('/api/client-updates/android', require('./routes/androidUpdate'));
app.use('/api/client-updates/ios', require('./routes/iosUpdate'));
app.use('/activity-assets', (req, res, next) => {
  if (String(req.path || '').includes('_catalog')) {
    return res.status(404).end();
  }
  next();
});
app.use(
  '/activity-assets',
  express.static(assetsDir(), {
    index: false,
    etag: true,
    setHeaders(res, filePath) {
      if (filePath.endsWith('.json')) {
        res.setHeader('Cache-Control', 'no-store');
      } else {
        res.setHeader('Cache-Control', 'public, max-age=86400');
      }
    },
  })
);

// WebSocket连接处理
io.on('connection', (socket) => {
  console.log('用户连接:', socket.id);
  
  socket.on('join-room', (roomId) => {
    socket.join(roomId);
    console.log(`用户 ${socket.id} 加入房间 ${roomId}`);
  });
  
  socket.on('leave-room', (roomId) => {
    socket.leave(roomId);
    console.log(`用户 ${socket.id} 离开房间 ${roomId}`);
  });

  registerGuessFanHandlers(socket, io);
  
  socket.on('disconnect', () => {
    console.log('用户断开连接:', socket.id);
  });
});

// 路径处理：
// 生产环境前端静态资源由 Nginx 直接提供，Node 仅负责 /api 路由
// 开发环境将非 API 请求重定向到 Vite dev server
if (!config.isProduction) {
  app.get('*', (req, res, next) => {
    if (req.path.startsWith('/api') || req.path.startsWith('/activity-assets')) {
      return next();
    }
    res.redirect('http://localhost:5173' + req.url);
  });
}

// 错误处理中间件
app.use((err, req, res, next) => {
  console.error('错误详情:', err.stack);
  
  // 生产环境不暴露详细错误信息
  res.status(err.status || 500).json({ 
    success: false, 
    message: config.isProduction ? '服务器内部错误' : err.message,
    ...(config.isProduction ? {} : { stack: err.stack })
  });
});

async function startServer() {
  // Fail startup if the privacy tables are unavailable: never run replay endpoints without their lock boundary.
  await ensureDuplicateTables();
  await ensureTitleTables();
  try {
    await ensureAuditTable();
    console.log('管理审计表已就绪');
  } catch (err) {
    console.error('管理审计表初始化失败:', err);
  }
  try {
    await ensureEventsTables();
    console.log('赛事表已就绪');
  } catch (err) {
    console.error('赛事表初始化失败:', err);
  }
  try {
    await ensureUserEmailTables();
    console.log('用户邮箱表已就绪');
  } catch (err) {
    console.error('用户邮箱表初始化失败:', err);
  }
  try {
    await ensureUserLadderPassColumns();
    console.log('用户特许入场字段已就绪');
  } catch (err) {
    console.error('用户特许入场字段初始化失败:', err);
  }
  try {
    await ensureSponsorAmountColumn();
    console.log('用户赞助金额字段已就绪');
    await grantSponsorTitlesForAllUsers();
    console.log('赞助金额头衔已同步');
  } catch (err) {
    console.error('用户赞助金额字段初始化失败:', err);
  }
  try {
    await ensureAdminNoteColumn();
    await pool.query("ALTER TABLE IF EXISTS ip_bans ADD COLUMN IF NOT EXISTS admin_note TEXT NOT NULL DEFAULT ''");
    console.log('用户与 IP 封禁备注字段已就绪');
  } catch (err) {
    console.error('管理员备注字段初始化失败:', err);
  }
  try {
    await ensureUserRenameCountColumn();
    console.log('历史改名余额迁移字段已就绪');
  } catch (err) {
    console.error('历史改名余额迁移字段初始化失败:', err);
  }
  try {
    await ensureLibraryTables();
    console.log('麻雀图书馆表已就绪');
  } catch (err) {
    console.error('麻雀图书馆表初始化失败:', err);
  }
  // Never serve the new Elo formula against unconverted legacy ratings.
  await ensureGuessFanTables();
  const { registerMenchinChallenges } = await import('./menchin/index.mjs');
  await registerMenchinChallenges(io, pool, config.playerAuth);
  console.log('猜番对抗排行表及 Elo 版本已就绪');
  try {
    await ensureRecordDownloadQuotaTable();
    console.log('牌谱下载配额表已就绪');
  } catch (err) {
    console.error('牌谱下载配额表初始化失败:', err);
  }
  try {
    await ensureTileContentTables();
    console.log('牌面上传表已就绪');
  } catch (err) {
    console.error('牌面上传表初始化失败:', err);
  }
  try {
    const dir = ensureSeedFiles();
    console.log(`活动静态目录已就绪: ${dir}`);
  } catch (err) {
    console.error('活动静态目录初始化失败:', err);
  }
  try {
    ensureClassicRecordSeed();
    console.log('趣味数据经典牌谱目录已就绪');
  } catch (err) {
    console.error('趣味数据经典牌谱初始化失败:', err);
  }
  refreshWeeklyScoreboard()
    .then((data) => {
      console.log(`趣味数据周榜已就绪: ${data.date_from} ~ ${data.date_to}`);
    })
    .catch((err) => {
      console.error('趣味数据周榜初始化失败:', err);
    });
  startWeeklyScoreboardScheduler();
  require('./services/serviceMonitor').monitor.start();
  server.listen(config.app.port, () => {
    console.log(`服务器运行在端口 ${config.app.port}`);
    config.printDebugConfig();
  });
}

startServer(); 
