import {createHash, createHmac, timingSafeEqual} from 'node:crypto';

export const groupNumber = '1104577185';
const isOpenId = s => typeof s === 'string' && /^[a-zA-Z0-9_-]{8,128}$/.test(s);
const privileged = role => ['admin','owner'].includes(role);
const commands = new Map([['绑定','add'], ['解绑','remove'], ['封禁','ban']]);
const responses = {
  added: '已登记官服资格。请在官网验证 QQ，再用正版 Java 版进服。',
  exists: '已有官服资格，无需重复登记。',
  removed: '已撤销官服资格，账号关联保留。',
  missing: '尚未登记官服资格。',
  banned: '已封禁该 QQ 的官服资格。',
  blocked: '该 QQ 已封禁。只能在网站后台解封。',
};
export const digest = text => createHash('sha256').update(text).digest('hex');
export const sign = (key, text) => createHmac('sha256', key).update(text).digest('hex');
export function authenticated(key, text, mac) {
  return typeof mac === 'string' && /^[0-9a-f]{64}$/.test(mac) &&
    timingSafeEqual(Buffer.from(sign(key,text)), Buffer.from(mac));
}
export function validCommand(c, group, now = Date.now()) {
  return !!c && isOpenId(group) && c.group === group && isOpenId(c.operator) &&
    privileged(c.role) && typeof c.event === 'string' && /^[a-f0-9]{64}$/.test(c.event) &&
    Number.isSafeInteger(c.time) && c.time <= now + 5000 && c.time >= now - 60000 &&
    typeof c.qq === 'string' && /^[1-9]\d{4,11}$/.test(c.qq) &&
    ['add','remove','ban'].includes(c.action);
}
export function makeHandler({group, challenge, probe, getMember, apply, clock = Date.now}) {
  const seen = new Map();
  let checked = [];
  return async function handle({rawEventType,raw:m}) {
    const now = clock();
    if (rawEventType !== 'GROUP_AT_MESSAGE_CREATE' || !m || m.author?.bot ||
        !isOpenId(m.group_openid) || !isOpenId(m.author?.member_openid) ||
        typeof m.id !== 'string' || !m.id || m.id.length > 512 ||
        typeof m.content !== 'string' || m.content.length > 100 || m.attachments?.length ||
        (m.message_type != null && m.message_type !== 0)) return;
    const text = m.content.trim().replace(/^\/[ \t]*/, '');
    const time = Date.parse(m.timestamp);
    if (!Number.isFinite(time) || time > now + 5000 || time < now - 60000) return;
    const {group_openid:g,author} = m;
    const operator = author.member_openid;
    const checking = !group && challenge && text === '验群 ' + challenge;
    if (!checking && (!group || group !== g)) return;
    if (!checking && !/^(绑定|封禁|解绑|验权|帮助)/.test(text)) return;
    const event = digest(g + '\n' + m.id);
    for (const [id,expiry] of seen) if (expiry < now) seen.delete(id);
    if (seen.has(event)) return;
    checked = checked.filter(t => now-t < 60000);
    if (checked.length >= 30) return;
    if (author.member_role && !privileged(author.member_role) && !checking) return;
    seen.set(event, now+70000);
    checked.push(now);
    let role = author.member_role;
    if (!role) {
      try {
        const member = await getMember(g,operator);
        if (member?.member_openid === operator) role = member.member_role;
      } catch { /* Missing permission is a denial, never reuse an earlier role. */ }
    }
    if (checking) {
      await probe(g,privileged(role) ? role : 'unverified');
      return privileged(role) ? '群管理身份验证成功。当前仅验群，未修改官服资格。' :
        '未能确认群管理员身份，未开放管理命令。';
    }
    if (!privileged(role)) return;
    if (text === '验权') return '已确认群管理身份，官服资格管理可用。';
    const match = /^(绑定|封禁|解绑)[ \t\u3000]+([1-9]\d{4,11})$/.exec(text);
    if (!match) return '请 @我 并输入「绑定 QQ号」「封禁 QQ号」或「解绑 QQ号」，每次一个号码。';
    const [,verb,qq] = match;
    const command = {group:g,operator,role,time,event,qq,action:commands.get(verb)};
    if (!validCommand(command,group,clock())) return;
    const result = await apply(command);
    if (result === 'duplicate') return;
    if (!Object.hasOwn(responses,result)) throw Error('unknown result');
    return 'QQ 尾号 ' + qq.slice(-4) + '，' + responses[result];
  };
}
