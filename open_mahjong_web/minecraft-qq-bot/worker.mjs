import {QQBot} from '@tencent-connect/qqbot-nodejs';
import {readFileSync,writeFileSync} from 'node:fs';
import http from 'node:http';
import {startHeartbeat} from './health.mjs';
import {makeHandler,sign,groupNumber} from './commands.mjs';

const credential = name => readFileSync(process.env.CREDENTIALS_DIRECTORY+'/'+name,'utf8').trim();
const {appId,appSecret} = JSON.parse(credential('qq'));
const {group,challenge,until,appId:verifiedApp,groupNumber:verifiedNumber} = JSON.parse(credential('scope'));
if (group && (verifiedApp !== appId || verifiedNumber !== groupNumber)) throw Error('bot application mismatch');
if (!group && !challenge) throw Error('no group or verification challenge');
const key = group ? credential('key') : null;
function status(text) {
  writeFileSync('/run/mcqqbot/state',text+' '+new Date().toISOString());
}
const bot = new QQBot({appId,appSecret,intents:1<<25,logger:{
  info:s=>{ if (s.includes('WebSocket closed')) status('Disconnected'); }, debug:()=>{}, warn:()=>{},
  error:s=>status('Gateway error '+(s.match(/(?:code|status|error|HTTP)\D{0,5}\d{3,9}/i)?.[0] || 'unknown')),
}});
function apply(command,path='/v1/mc') {
  const body = JSON.stringify(command);
  return new Promise((resolve,reject) => {
    const req = http.request({
      socketPath:'/run/mcqqapi/commands.sock', path, method:'POST',
      headers:{'Content-Length':Buffer.byteLength(body),'X-Signature':sign(key,body)},
      signal:AbortSignal.timeout(6000),
    },res=>{
      let result='';
      res.setEncoding('utf8');
      res.on('data',s=>{result+=s;});
      res.on('error',reject);
      res.on('end',()=>res.statusCode===200 ? resolve(result) : reject(Error('backend')));
    });
    req.on('error',reject);
    req.end(body);
  });
}
if (group) startHeartbeat(bot,async()=>await apply({group,time:Date.now()},'/v1/health')==='ok');
let recorded = false;
const handle = makeHandler({group,challenge,apply,
  getMember:(g,u)=>bot.api.get('/v2/groups/'+g+'/members/'+u),
  probe:(g,role)=>{
    if (recorded) throw Error('duplicate verification');
    if (role !== 'unverified') {
      writeFileSync('/run/mcqqbot/verified.json',JSON.stringify({appId,group:g,role,challenge}),{mode:0o600,flag:'wx'});
      recorded=true;
    }
    status('Group verification '+role);
  },
});
bot.on('ready',()=>status(group?'Online: restricted to verified group':'Online: verification only'));
bot.on('message',async (_,message)=>{
  if (!group && (recorded || !(Date.now()<until))) return;
  const target = message.replyTarget;
  if (!target?.msgId || target.msgId!==message.raw.id || target.targetId!==message.raw.group_openid) return;
  let reply;
  try {reply=await handle(message);}
  catch {
    console.error('MC command could not be confirmed');
    reply='未能确认结果，请先到 MC 后台核对。';
  }
  if (reply) {
    try {await bot.sendText(target,reply);}
    catch {status('QQ passive reply failed');}
  }
});
process.on('SIGTERM',()=>bot.stop());
try {await bot.start();} catch {console.error('QQ connection stopped'); process.exitCode=1;}



