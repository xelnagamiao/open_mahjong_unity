const { verifySmtp, sendAlert, hasAlertBackup } = require('../utils/mailer');
const { validKey, transaction } = require('./minecraftAccess');
const { writeAudit } = require('../utils/audit');
const config = require('../config/config');
const pool = require('../config/database');

const { checkBot } = require('./qqBotHealth');
const names = { mc: 'Minecraft 官服', qqbot: 'QQ 机器人', smtp: 'SMTP 邮件服务' };

function createMonitor({ db = pool, verify = verifySmtp, send = sendAlert,
  enabled = process.env.SERVICE_ALERTS_ENABLED == null ? config.isProduction : process.env.SERVICE_ALERTS_ENABLED === 'true',
  scheduled = process.env.SERVICE_MONITOR_ENABLED == null ? enabled : process.env.SERVICE_MONITOR_ENABLED === 'true',
  bot = checkBot, schedule = setInterval,
  configured = () => validKey(process.env.SALASASA_MC_KEY), now = Date.now } = {}) {
  let ready, running, timer;
  async function init() {
    await db.query(`
      CREATE TABLE IF NOT EXISTS minecraft_heartbeat (
        singleton BOOLEAN PRIMARY KEY DEFAULT TRUE CHECK (singleton),
        seen_at TIMESTAMPTZ NOT NULL DEFAULT NOW(), online INTEGER NOT NULL
      );
      CREATE TABLE IF NOT EXISTS platform_service_monitor (
        singleton BOOLEAN PRIMARY KEY DEFAULT TRUE CHECK (singleton),
        recipient VARCHAR(254) NOT NULL DEFAULT '1448826180@qq.com',
        state JSONB NOT NULL DEFAULT '{}', checked_at TIMESTAMPTZ
      );
      INSERT INTO platform_service_monitor DEFAULT VALUES ON CONFLICT DO NOTHING;
    `);
  }
  async function read() {
    ready ??= init().catch(err => { ready = null; throw err; });
    await ready;
    const { rows: [row] } = await db.query('SELECT recipient, state, checked_at FROM platform_service_monitor WHERE singleton');
    return { ...row, enabled, scheduled, backup: hasAlertBackup() };
  }
  async function save(recipient, userId) {
    if (typeof recipient !== 'string' || recipient.length>254 || !/^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[a-zA-Z]{2,}$/.test(recipient)) return false;
    await read();
    await transaction(db, async client => {
      await client.query('UPDATE platform_service_monitor SET recipient=$1 WHERE singleton',[recipient]);
      await writeAudit({ adminUserId:userId, action:'service_alert_recipient',targetType:'monitor' },client);
    });
    return true;
  }
  async function check() {
    const { state, recipient } = await read();
    const { rows: [beat] } = await db.query(`SELECT seen_at, online, seen_at>NOW()-INTERVAL '100 seconds' AS fresh
      FROM minecraft_heartbeat WHERE singleton`);
    const mc = !configured() ? {ok:null,detail:'尚未配置官服连接'} : {
      ok: !!beat?.fresh, detail: beat?.fresh ? '在线 ' + beat.online + ' 人' : '未收到有效心跳',
      seen_at: beat?.seen_at,
    };
    const qqbot = await bot().catch(() => ({ok:false,detail:'无法获取机器人状态'}));
    let smtp;
    try {
      await verify();
      smtp = { ok:true,detail:'SMTP 连接及认证正常' };
    } catch (err) {
      smtp = { ok:false,detail:err.message==='SMTP_DISABLED' ? '未配置 SMTP' : 'SMTP 连接或认证失败' };
    }
    const next = {mc,qqbot,smtp};
    const due = [];
    for (const [key, current] of Object.entries(next)) {
      const previous = state[key] || {};
      if (!enabled) continue;
      if (current.ok === false || (key==='mc' && current.ok===null && enabled)) {
        current.failedSince = previous.failedSince || now();
        current.sentAt = previous.sentAt;
        current.retryAt = previous.retryAt;
      } else if (previous.failedSince && !previous.sentAt) {
        current.failedSince = previous.failedSince;
        current.recovered = true;
        if (previous.recovered) current.retryAt = previous.retryAt;
      }
      if (enabled && current.failedSince && !current.sentAt && (!current.retryAt || now() >= current.retryAt)) due.push(key);
    }
    if (due.length) {
      const details = due.map(key => names[key] + ' ' + (next[key].recovered ? '曾中断，现已恢复' : next[key].detail)
        + '，首次检测于 ' + new Date(next[key].failedSince).toLocaleString('zh-CN',{timeZone:'Asia/Shanghai'}));
      try {
        await send({ to: recipient, subject: '【Salasasa 服务告警】' + due.map(key=>names[key]).join('、'), text: details.join('\n') });
        for (const key of due) {
          next[key].sentAt = now();
          delete next[key].retryAt;
        }
      } catch {
        for (const key of due) next[key].retryAt = now()+300000;
      }
    }
    await db.query('UPDATE platform_service_monitor SET state=$1::jsonb,checked_at=NOW() WHERE singleton',[JSON.stringify(next)]);
    return read();
  }
  function run() {
    running ??= check().finally(()=>{running=null;});
    return running;
  }
  function start() {
    const tick = () => run().catch(() => console.error('服务状态检测失败'));
    if (!scheduled || timer) return;
    timer = schedule(tick,60000);
    timer.unref();
    tick();
  }
  return {read,save,run,start};
}
module.exports = {createMonitor, monitor:createMonitor()};
