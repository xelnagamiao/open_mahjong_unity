const { Router } = require('express');
const { requireActiveAdminAccount } = require('../middleware/requireActiveAdminAccount');
const { ensureAccess, registerAccess, qqPattern } = require('../services/minecraftAccess');
const { requirePlayer } = require('../middleware/requirePlayer');
const { requireAdmin } = require('../middleware/requireAdmin');
const { createWindowLimiter } = require('../middleware/rateLimit');
const pool = require('../config/database');
const { writeAudit } = require('../utils/audit');


const uidPattern = /^[1-9][0-9]{0,17}$/;

async function ensureBindings(db) {
  await db.query(`
    CREATE TABLE IF NOT EXISTS minecraft_managers (
      user_id BIGINT PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
      granted_by BIGINT NOT NULL,
      created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
    );
    CREATE TABLE IF NOT EXISTS minecraft_allowed_qq (
      qq VARCHAR(12) PRIMARY KEY CHECK (qq ~ '^[1-9][0-9]{4,11}$'),
      added_by BIGINT NOT NULL,
      created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
    );
  `);
  await db.query("ALTER TABLE minecraft_allowed_qq ADD COLUMN IF NOT EXISTS note VARCHAR(300) NOT NULL DEFAULT ''");
  await ensureAccess(db);
}

function createBindings(db = pool, options = {}) {
  const player = Router();
  const admin = Router();
  const management = Router();
  let ready;
  const handle = fn => async (req, res, next) => {
    res.set('Cache-Control', 'no-store');
    try {
      ready ??= ensureBindings(db).catch(error => { ready = null; throw error; });
      await ready;
      await fn(req, res, next);
    } catch (error) {
      if (error.code === '23505') {
        return res.status(409).json({ message: '该身份已绑定，请先核对账号。' });
      }
      next(error);
    }
  };
  player.use(requirePlayer, createWindowLimiter({
    windowMs: 60000, max: 20, keyFn: req => String(req.player.userId),
  }));
  admin.use(requireAdmin, requireActiveAdminAccount, createWindowLimiter({
    windowMs: 60000, max: 60, keyFn: req => String(req.admin.userId),
  }));
  const gate = registerAccess({ ...options, db, handle, player });
  // Only the main site's admin session can delegate access. Recheck grants on every player request.
  player.use('/manage', handle(async (req, res, next) => {
    const { rowCount } = await db.query('SELECT 1 FROM minecraft_managers WHERE user_id=$1', [req.player.userId]);
    if (!rowCount) return res.status(403).json({ message: '当前账号没有 Minecraft 管理权限。' });
    next();
  }), management);
  management.get('/access', (_req, res) => res.json({ success: true }));
  admin.get('/managers', handle(async (_req, res) => {
    const { rows } = await db.query(`
      SELECT m.user_id, u.username, m.granted_by, m.created_at
      FROM minecraft_managers m JOIN users u ON u.user_id=m.user_id
      ORDER BY m.created_at DESC`);
    res.json({ success: true, data: rows });
  }));
  // Commit a change and its audit entry together, including removals.
  const change = (action, sql) => handle(async (req, res) => {
    const grant = action.startsWith('manager');
    const value = req.params.value || (grant ? req.body?.user_id : req.body?.qq);
    if (typeof value !== 'string' || !(grant ? uidPattern : qqPattern).test(value)) {
      return res.status(400).json({ message: grant ? '请输入有效的玩家 UID。' : '请输入有效的 QQ 号。' });
    }
    const withNote = action === 'qq_add' || action === 'qq_note';
    const note = action === 'qq_add' && req.body?.note === undefined ? '' : req.body?.note;
    if (withNote && (typeof note !== 'string' || note.includes('\0') || note.length > 300)) {
      return res.status(400).json({ message: '备注须为 300 字以内的文本。' });
    }
    const operator = (req.admin || req.player).userId;
    const client = await db.connect();
    try {
      await client.query('BEGIN');
      const params = [value];
      if (req.method !== 'DELETE' && action !== 'qq_note' && action !== 'qq_unban') params.push(operator);
      if (withNote) params.push(note.trim());
      const { rowCount } = await client.query(sql, params);
      if (!rowCount) {
        await client.query('ROLLBACK');
        const message = action === 'qq_note' ? '该记录已移除，请刷新。'
          : req.method === 'DELETE' ? '记录已移除，请刷新。'
          : grant ? '玩家不存在、为游客或已有管理权限。' : '名单状态已变化或 QQ 号已登记，请刷新。';
        return res.status(409).json({ message });
      }
      await writeAudit({ adminUserId: operator, action: 'minecraft_' + action,
        targetType: grant ? 'user' : 'minecraft_qq', targetId: value }, client);
      await client.query('COMMIT');
      res.json({ success: true });
    } catch (error) {
      await client.query('ROLLBACK');
      throw error;
    } finally {
      client.release();
    }
  });
  admin.post('/managers', change('manager_add', `
    INSERT INTO minecraft_managers (user_id, granted_by)
    SELECT user_id, $2 FROM users WHERE user_id=$1 AND is_tourist IS NOT TRUE
    ON CONFLICT DO NOTHING`));
  admin.delete('/managers/:value', change('manager_remove', 'DELETE FROM minecraft_managers WHERE user_id=$1'));
  admin.use(management);
  const orderBy = new Map([
    ['newest', 'created_at DESC NULLS LAST, qq'],
    ['oldest', 'created_at, qq'],
    ['qq', 'qq::bigint'],
    ['name', 'lower(game_name) NULLS LAST, qq'],
  ]);
  management.get('/qq', handle(async (req, res) => {
    const { group = 'regular', sort = 'newest', field = 'qq', q: search = req.query.qq ?? '' } = req.query;
    const page = Number(req.query.page ?? 1);
    const formats = new Map([
      ['qq', /^\d{1,12}$/], ['uid', /^[1-9]\d{0,18}$/], ['name', /^[a-z0-9_]{1,16}$/i],
      ['uuid', /^(?:[a-f0-9]{32}|[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})$/i],
    ]);
    if (typeof search !== 'string' || !formats.has(field) || (search && !formats.get(field).test(search)) ||
        !Number.isInteger(page) || page < 1 || page > 1000000 ||
        !['regular', 'banned', 'managers', 'all'].includes(group) || !orderBy.has(sort)) {
      return res.status(400).json({ message: '查询参数无效。' });
    }
    const term = field === 'uuid' ? search.toLowerCase().replaceAll('-','') : search;
    const { rows } = await db.query(`
      WITH players AS (
        SELECT a.qq, true AS registered, a.added_by, a.created_at, a.banned_at, a.note, u.user_id, u.username, m.game_name, m.java_uuid,
          g.user_id IS NOT NULL AS is_manager,
          COALESCE(u.ban_type IN ('login','full') AND
            (u.ban_expires_at IS NULL OR u.ban_expires_at > LOCALTIMESTAMP), false) AS platform_banned
        FROM minecraft_allowed_qq a
        LEFT JOIN users u ON u.qq_number=a.qq
        LEFT JOIN minecraft_accounts m ON m.user_id=u.user_id
        LEFT JOIN minecraft_managers g ON g.user_id=u.user_id
        UNION ALL
        SELECT u.qq_number, false, NULL, NULL, NULL, NULL, u.user_id, u.username, m.game_name, m.java_uuid,
          g.user_id IS NOT NULL, COALESCE(u.ban_type IN ('login','full') AND
            (u.ban_expires_at IS NULL OR u.ban_expires_at > LOCALTIMESTAMP), false)
        FROM users u
        LEFT JOIN minecraft_managers g ON g.user_id=u.user_id
        LEFT JOIN minecraft_accounts m ON m.user_id=u.user_id
        WHERE (g.user_id IS NOT NULL OR m.user_id IS NOT NULL)
          AND NOT EXISTS (SELECT 1 FROM minecraft_allowed_qq a WHERE a.qq=u.qq_number)
      ), matches AS (
        SELECT * FROM players p
        WHERE ($3 = 'all'
          OR ($3 = 'regular' AND registered AND banned_at IS NULL AND NOT platform_banned AND NOT is_manager)
          OR ($3 = 'banned' AND (banned_at IS NOT NULL OR platform_banned))
          OR ($3 = 'managers' AND is_manager))
        AND ($1 = '' OR ($4 = 'qq' AND p.qq LIKE $1 || '%')
          OR ($4 = 'uid' AND p.user_id::text = $1)
          OR ($4 = 'uuid' AND replace(p.java_uuid::text,'-','') = $1)
          OR ($4 = 'name' AND strpos(lower(p.game_name),lower($1)) > 0)
          OR ($4 IN ('name','uuid') AND EXISTS (
            SELECT 1 FROM minecraft_role_history h WHERE h.user_id=p.user_id AND (
              ($4 = 'uuid' AND replace(h.java_uuid::text,'-','') = $1) OR
              ($4 = 'name' AND strpos(lower(h.game_name),lower($1)) > 0)))))
      )
      SELECT p.*, COALESCE((
        SELECT json_agg(json_build_object('java_uuid',h.java_uuid,'game_name',h.game_name,
          'first_seen',h.first_seen,'last_seen',h.last_seen,
          'current',h.java_uuid=p.java_uuid AND h.game_name=p.game_name)
          ORDER BY (h.java_uuid=p.java_uuid AND h.game_name=p.game_name) DESC,h.last_seen DESC,h.game_name)
        FROM minecraft_role_history h WHERE h.user_id=p.user_id
      ), '[]'::json) AS roles FROM matches p
      ORDER BY ${orderBy.get(sort)}, user_id LIMIT 21 OFFSET $2`,
    [term, (page - 1) * 20, group, field]);
    res.json({ success: true, data: rows.slice(0, 20), hasMore: rows.length > 20 });
  }));
  management.post('/qq', change('qq_add',
    'INSERT INTO minecraft_allowed_qq (qq, added_by, note) VALUES ($1,$2,$3) ON CONFLICT DO NOTHING'));
  management.post('/qq/:value/note', change('qq_note', 'UPDATE minecraft_allowed_qq SET note=$2 WHERE qq=$1'));
  management.delete('/qq/:value', change('qq_remove', 'DELETE FROM minecraft_allowed_qq WHERE qq=$1 AND banned_at IS NULL'));
  management.post('/qq/:value/ban', change('qq_ban', `
    INSERT INTO minecraft_allowed_qq (qq, added_by, banned_at) VALUES ($1,$2,NOW())
    ON CONFLICT (qq) DO UPDATE SET banned_at=NOW() WHERE minecraft_allowed_qq.banned_at IS NULL`));
  management.post('/qq/:value/unban', change('qq_unban',
    'UPDATE minecraft_allowed_qq SET banned_at=NULL WHERE qq=$1 AND banned_at IS NOT NULL'));
  return { player, admin, gate };
}
module.exports = { createBindings };
