const { createHmac, randomInt, randomBytes, timingSafeEqual } = require('node:crypto');
const { Router } = require('express');
const { createWindowLimiter } = require('../middleware/rateLimit');
const config = require('../config/config');
const { sendMail } = require('../utils/mailer');

const uuidPattern = /^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/;
const qqPattern = /^[1-9]\d{4,11}$/;
const validKey = key => typeof key === 'string' && /^[A-Za-z0-9_-]{32,128}$/.test(key);
const digest = value => createHmac('sha256', config.playerAuth.jwtSecret).update('mc:' + value).digest('hex');
const month = "to_char(now() AT TIME ZONE 'Asia/Shanghai','YYYY-MM')";
// Join, the account panel and heartbeat must make the same decision.
const denial = `CASE
  WHEN a.banned_at IS NOT NULL THEN 'banned'
  WHEN u.is_tourist IS TRUE OR (u.ban_type IN ('login','full')
    AND (u.ban_expires_at IS NULL OR u.ban_expires_at > LOCALTIMESTAMP)) THEN 'platform_restricted'
  WHEN u.qq_number IS NULL THEN 'qq_required'
  WHEN a.qq IS NULL THEN 'not_registered'
  ELSE NULL END`;
const eligible = `(${denial}) IS NULL`;
const accounts = `FROM minecraft_accounts m JOIN users u ON u.user_id=m.user_id
  LEFT JOIN minecraft_allowed_qq a ON a.qq=u.qq_number`;

async function ensureAccess(db) {
  await db.query(`
    ALTER TABLE users ADD COLUMN IF NOT EXISTS qq_number VARCHAR(12);
    CREATE UNIQUE INDEX IF NOT EXISTS users_unique_qq_number ON users(qq_number) WHERE qq_number IS NOT NULL;
    ALTER TABLE minecraft_allowed_qq ADD COLUMN IF NOT EXISTS banned_at TIMESTAMPTZ;
    CREATE TABLE IF NOT EXISTS minecraft_accounts (
      user_id BIGINT PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
      java_uuid UUID NOT NULL UNIQUE, game_name VARCHAR(16) NOT NULL,
      change_month TEXT NOT NULL, changes SMALLINT NOT NULL DEFAULT 0,
      bound_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
    );
    CREATE TABLE IF NOT EXISTS minecraft_qq_codes (
      user_id BIGINT PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
      qq VARCHAR(12) NOT NULL, digest TEXT NOT NULL, sent_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
      attempts SMALLINT NOT NULL DEFAULT 0
    );
    CREATE INDEX IF NOT EXISTS minecraft_qq_code_target ON minecraft_qq_codes(qq,sent_at);
    CREATE TABLE IF NOT EXISTS minecraft_java_codes (
      java_uuid UUID PRIMARY KEY, game_name VARCHAR(16) NOT NULL, digest TEXT NOT NULL UNIQUE,
      expires_at TIMESTAMPTZ NOT NULL
    );
    CREATE TABLE IF NOT EXISTS minecraft_role_history (
      user_id BIGINT NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
      java_uuid UUID NOT NULL, game_name VARCHAR(16) NOT NULL,
      first_seen TIMESTAMPTZ NOT NULL, last_seen TIMESTAMPTZ NOT NULL,
      PRIMARY KEY (user_id,java_uuid,game_name)
    );
    CREATE INDEX IF NOT EXISTS minecraft_roles_uuid ON minecraft_role_history(java_uuid);
    INSERT INTO minecraft_role_history(user_id,java_uuid,game_name,first_seen,last_seen)
      SELECT user_id,java_uuid,game_name,bound_at,bound_at FROM minecraft_accounts
      ON CONFLICT DO NOTHING;
    CREATE TABLE IF NOT EXISTS minecraft_heartbeat (
      singleton BOOLEAN PRIMARY KEY DEFAULT TRUE CHECK (singleton),
      seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(), online INTEGER NOT NULL
    );
  `);
}

async function transaction(db, fn) {
  const client = await db.connect();
  try {
    await client.query('BEGIN');
    const result = await fn(client);
    await client.query('COMMIT');
    return result;
  } catch (error) {
    await client.query('ROLLBACK');
    throw error;
  } finally { client.release(); }
}

// Keep historical names under the same UUID. A normal reconnect does not write a new row.
async function recordRole(client, id, uuid, name, firstSeen = null) {
  await client.query(`INSERT INTO minecraft_role_history(user_id,java_uuid,game_name,first_seen,last_seen)
    VALUES($1,$2,$3,COALESCE($4::timestamptz,NOW()),COALESCE($4::timestamptz,NOW()))
    ON CONFLICT(user_id,java_uuid,game_name) DO UPDATE SET
      last_seen=GREATEST(minecraft_role_history.last_seen,EXCLUDED.last_seen)`,[id,uuid,name,firstSeen]);
}

function registerAccess({ db, player, handle, key = process.env.SALASASA_MC_KEY, mail = sendMail }) {
  const gate = Router();
  const fail = (res, status, message) => res.status(status).json({ success: false, message });
  const list = async (req, res) => {
    const { rows: [data] } = await db.query(`
      SELECT u.qq_number AS qq, m.game_name, m.java_uuid, registrar.username AS registered_by_name,
        CASE WHEN a.banned_at IS NOT NULL THEN 'banned' WHEN a.qq IS NOT NULL THEN 'allowed' ELSE 'missing' END AS permission,
        CASE WHEN m.change_month=${month} THEN 3-m.changes ELSE 3 END AS changes_left,
        (m.java_uuid IS NOT NULL AND ${eligible}) AS can_join
      FROM users u LEFT JOIN minecraft_accounts m ON m.user_id=u.user_id
      LEFT JOIN minecraft_allowed_qq a ON a.qq=u.qq_number
      LEFT JOIN users registrar ON registrar.user_id=a.added_by AND a.banned_at IS NULL
      WHERE u.user_id=$1`, [req.player.userId]);
    res.json({ success: true, data });
  };
  player.get('/', handle(list));
  // A replacement must verify the new mailbox, even if it matches the login email.
  // Bind the challenge to the original QQ so stale tabs cannot overwrite a newer link.
  const qqDigest = (id, previous, qq, code) => previous
    ? digest([id,previous,qq,code].join(':'))
    : digest([id,qq,code].join(':'));
  const qqUser = async (client,id,previous,qq) => {
    await client.query('SELECT pg_advisory_xact_lock($1::bigint)', [qq]);
    const { rows: [user] } = await client.query(
      'SELECT qq_number,email,email_verified_at FROM users WHERE user_id=$1 FOR UPDATE',[id]);
    if (!user || user.qq_number !== previous) return {error:'QQ 绑定已变化，请刷新后重试。'};
    if (previous === qq) return {error:'新 QQ 号与当前绑定的 QQ 号相同。'};
    if (previous) {
      const blocked = await client.query(`SELECT 1 FROM minecraft_allowed_qq
        WHERE qq=ANY($1::text[]) AND banned_at IS NOT NULL FOR SHARE`,[[previous,qq]]);
      if (blocked.rowCount) return {error:'QQ 号已被封禁，无法换绑，请联系管理员。'};
    }
    return {user};
  };
  const validQQ = (qq, previous) => typeof qq === 'string' && qqPattern.test(qq)
    && (previous === null || (typeof previous === 'string' && qqPattern.test(previous)));
  player.post('/qq/send', createWindowLimiter({ windowMs: 3600000, max: 8 }), handle(async (req, res) => {
    const {qq, previous_qq: previous = null} = req.body || {};
    if (!validQQ(qq,previous)) return fail(res, 400, '请输入正确的 QQ 号。');
    const id = req.player.userId;
    const code = String(randomInt(100000, 1000000));
    const hash = qqDigest(id,previous,qq,code);
    const result = await transaction(db, async client => {
      const {user,error} = await qqUser(client,id,previous,qq);
      if (error) return {error};
      if (!previous && user.email_verified_at && user.email?.toLowerCase() === qq + '@qq.com') {
        await client.query('UPDATE users SET qq_number=$2 WHERE user_id=$1', [id, qq]);
        await client.query('DELETE FROM minecraft_qq_codes WHERE user_id=$1',[id]);
        return {direct:true};
      }
      const recent = await client.query(`SELECT 1 FROM minecraft_qq_codes
        WHERE (qq=$1 OR user_id=$2) AND sent_at>NOW()-INTERVAL '60 seconds'`, [qq,id]);
      if (recent.rowCount) return {wait:true};
      await client.query(`INSERT INTO minecraft_qq_codes(user_id,qq,digest) VALUES($1,$2,$3)
        ON CONFLICT(user_id) DO UPDATE SET qq=$2,digest=$3,sent_at=NOW(),attempts=0`, [id,qq,hash]);
      return {send:true};
    });
    if (result.error) return fail(res,409,result.error);
    if (result.wait) return fail(res,429,'请等待 60 秒再发送验证码。');
    if (result.direct) return list(req,res);
    const purpose = previous ? '换绑' : '绑定';
    try {
      await mail({ to: qq + '@qq.com', subject: '【Salasasa】' + purpose + ' QQ 号',
        text: purpose + ' QQ 号的验证码为 ' + code + '，10 分钟内有效。请勿转发。如非本人操作，请忽略。' });
    } catch {
      await db.query('DELETE FROM minecraft_qq_codes WHERE user_id=$1 AND digest=$2',[id,hash]);
      return fail(res,503,'验证码发送失败，请稍后重试。');
    }
    res.json({ success: true, sent: true });
  }));
  player.post('/qq/verify', handle(async (req,res) => {
    const { qq, code, previous_qq: previous = null } = req.body || {};
    if (!validQQ(qq,previous) || typeof code !== 'string' || !/^\d{6}$/.test(code))
      return fail(res,400,'请填写 QQ 号和六位验证码。');
    const id = req.player.userId;
    const result = await transaction(db, async client => {
      const {error} = await qqUser(client,id,previous,qq);
      if (error) return {error};
      const check = await client.query(`UPDATE minecraft_qq_codes SET attempts=attempts+1
        WHERE user_id=$1 AND qq=$2 AND attempts<5 AND sent_at>NOW()-INTERVAL '10 minutes' RETURNING digest`, [id,qq]);
      if (check.rows[0]?.digest !== qqDigest(id,previous,qq,code)) return {invalid:true};
      await client.query('DELETE FROM minecraft_qq_codes WHERE user_id=$1',[id]);
      if ((await client.query('SELECT 1 FROM users WHERE qq_number=$1',[qq])).rowCount)
        return {error:'该 QQ 号已绑定其他账号，请更换 QQ 号。'};
      await client.query('UPDATE users SET qq_number=$2 WHERE user_id=$1',[id,qq]);
      return {ok:true};
    });
    if (result.error) return fail(res,409,result.error);
    if (result.invalid) return fail(res,400,'验证码错误或已失效，请重试。');
    await list(req,res);
  }));
  // Only the explicit in-game confirmation submits this request. Older automatic
  // /confirm and web-only /change endpoints must not silently bind a character.
  player.post('/java/link', handle(async (req,res) => {
    const {expected_uuid: expected, previous_uuid: previous, code} = req.body || {};
    if (typeof expected !== 'string' || !uuidPattern.test(expected) ||
        (previous !== null && (typeof previous !== 'string' || !uuidPattern.test(previous) || previous === expected)))
      return fail(res,400,'请核对正版角色后再试。');
    if (typeof code !== 'string' || !/^[A-F0-9]{12}$/.test(code))
      return fail(res,400,'请使用正版客户端重新连接官服。');
    const result = await transaction(db, async client => {
      const id = req.player.userId;
      const {rows:[user]} = await client.query(`SELECT ${denial} AS reason
        FROM users u LEFT JOIN minecraft_allowed_qq a ON a.qq=u.qq_number
        WHERE u.user_id=$1 FOR UPDATE OF u`, [id]);
      if (!user || user.reason) return ({qq_required:'请先完成 QQ 绑定。',not_registered:'QQ 号尚未登记官服资格。',
        banned:'官服资格已被封禁。'})[user?.reason] || '账号暂时无法进服。';
      const {rows:[account]} = await client.query(`SELECT java_uuid,game_name,bound_at,
        CASE WHEN change_month=${month} THEN changes ELSE 0 END AS changes
        FROM minecraft_accounts WHERE user_id=$1 FOR UPDATE`, [id]);
      if ((account?.java_uuid ?? null) !== previous) return '已绑定角色发生变化，请重新登录。';
      if (account?.changes >= 3) return '本月已更换 3 次，请下月再试。';
      const {rows:[mc]} = await client.query(`DELETE FROM minecraft_java_codes
        WHERE java_uuid=$1 AND expires_at>NOW() AND digest=$2 RETURNING java_uuid,game_name`,
      [expected,digest(code)]);
      if (!mc) return '登录请求已过期，请在游戏中重新登录。';
      if (account) await recordRole(client,id,account.java_uuid,account.game_name,account.bound_at);
      await recordRole(client,id,mc.java_uuid,mc.game_name);
      await client.query(`INSERT INTO minecraft_accounts(user_id, java_uuid, game_name, change_month)
        VALUES($1,$2,$3,${month}) ON CONFLICT(user_id) DO UPDATE SET java_uuid=$2,game_name=$3,bound_at=NOW(),
        changes=CASE WHEN minecraft_accounts.change_month=${month} THEN minecraft_accounts.changes+1 ELSE 1 END,
        change_month=${month}`,[id,mc.java_uuid,mc.game_name]);
    });
    if (result) return fail(res,409,result);
    await list(req,res);
  }));

  gate.use((req,res,next) => {
    const value = req.get('authorization') || '';
    if (!validKey(key)) return res.sendStatus(503);
    const expected = Buffer.from('Bearer ' + key);
    if (Buffer.byteLength(value) !== expected.length || !timingSafeEqual(expected,Buffer.from(value))) return res.sendStatus(401);
    next();
  });
  gate.post('/join', handle(async (req,res) => {
    const { uuid, name } = req.body || {};
    if (typeof uuid !== 'string' || !uuidPattern.test(uuid) || typeof name !== 'string' || !/^[A-Za-z0-9_]{3,16}$/.test(name))
      return res.sendStatus(400);
    const { rows: [bound] } = await db.query(`SELECT ${denial} AS reason, m.game_name
      ${accounts} WHERE m.java_uuid=$1`,[uuid]);
    if (bound) {
      if (bound.game_name !== name) {
        await transaction(db, async client => {
          const {rows:[current]} = await client.query(
            'SELECT user_id,game_name,bound_at FROM minecraft_accounts WHERE java_uuid=$1 FOR UPDATE',[uuid]);
          if (!current || current.game_name === name) return;
          await recordRole(client,current.user_id,uuid,current.game_name,current.bound_at);
          await client.query('UPDATE minecraft_accounts SET game_name=$2 WHERE java_uuid=$1',[uuid,name]);
          await recordRole(client,current.user_id,uuid,name);
        });
      }
      return res.json(bound.reason ? { allow: false, reason: bound.reason } : { allow: true });
    }
    const code = randomBytes(6).toString('hex').toUpperCase();
    await db.query(`INSERT INTO minecraft_java_codes(java_uuid,game_name,digest,expires_at)
      VALUES($1,$2,$3,NOW()+INTERVAL '10 minutes') ON CONFLICT(java_uuid)
      DO UPDATE SET game_name=$2,digest=$3,expires_at=EXCLUDED.expires_at`,[uuid,name,digest(code)]);
    res.json({ allow: false, code });
  }));
  gate.post('/heartbeat', handle(async (req,res) => {
    const players = req.body?.players;
    if (!Array.isArray(players) || players.length>2000 || !players.every(id=>typeof id==='string' && uuidPattern.test(id))) return res.sendStatus(400);
    const { rows } = await db.query(`SELECT m.java_uuid, ${denial} AS reason ${accounts}
      WHERE m.java_uuid=ANY($1::uuid[])`, [players]);
    const decisions = new Map(rows.map(row => [row.java_uuid, row.reason]));
    const revoke = players.filter(id => decisions.get(id) !== null);
    const reasons = Object.fromEntries(revoke.map(id => [id, decisions.get(id) || 'revoked']));
    // A preflight must never update the live count or mask a stopped server.
    if (req.body.probe === true) return res.json({ revoke, reasons });
    await db.query(`INSERT INTO minecraft_heartbeat(online) VALUES ($1)
      ON CONFLICT(singleton) DO UPDATE SET seen_at=NOW(),online=$1`,[players.length]);
    await db.query('DELETE FROM minecraft_java_codes WHERE expires_at<=NOW()');
    await db.query("DELETE FROM minecraft_qq_codes WHERE sent_at<NOW()-INTERVAL '10 minutes'");
    res.json({ revoke, reasons });
  }));
  return gate;
}
module.exports = { ensureAccess, registerAccess, validKey, qqPattern, transaction };
