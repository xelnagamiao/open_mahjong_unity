const { readFile } = require('node:fs/promises');

// Only the bot's sanitized heartbeat is readable by the web service.
async function checkBot(read = readFile, now = Date.now()) {
  let report;
  try {
    report = JSON.parse(await read('/run/mcqq-health/status.json','utf8'));
  } catch {
    return {ok:false,detail:'未收到机器人心跳'};
  }
  const at = report?.at;
  if (!Number.isSafeInteger(at) || at > now + 5000 || at <= 0)
    return {ok:false,detail:'机器人心跳无效'};
  const seen_at = new Date(at).toISOString();
  if (now - at > 65000) return {ok:false,detail:'机器人心跳超时',seen_at};
  const failures = [];
  if (report.gateway !== true) failures.push('QQ 网关未连接或心跳超时');
  if (report.backend !== true) failures.push('官服资格接口异常');
  return {ok:!failures.length,detail:failures.join('，') || 'QQ 网关及官服资格接口正常',seen_at};
}
module.exports = {checkBot};

