import test from 'node:test';
import assert from 'node:assert/strict';
import {EventEmitter,once} from 'node:events';
import {QQBot} from '@tencent-connect/qqbot-nodejs';
import {gatewayHealth} from './health.mjs';
import {createApi} from './api.mjs';
import {sign} from './commands.mjs';
import {randomBytes} from 'node:crypto';

test('QQ SDK heartbeats expire, disconnect, resume and ignore old sockets',()=>{
  const bot=new EventEmitter();
  const socket=()=>Object.assign(new EventEmitter(),{readyState:1});
  let now=1;
  const ws=socket();
  bot.gateway={currentWs:ws};
  const online=gatewayHealth(bot,()=>now);
  assert.equal(online(),false);
  bot.emit('ready');
  assert.equal(online(),true);
  now+=111000;assert.equal(online(),false);
  ws.emit('message','{"op":0}');assert.equal(online(),false);
  ws.emit('message',Buffer.from('{"op":11}'));assert.equal(online(),true);
  ws.readyState=3;assert.equal(online(),false);
  bot.gateway.currentWs=socket();assert.equal(online(),false);
  bot.emit('resumed');assert.equal(online(),true);
  now+=111000;
  ws.emit('message','{"op":11}');assert.equal(online(),false);
  bot.gateway.currentWs.emit('message','{"op":11}');assert.equal(online(),true);
  assert.equal(typeof QQBot,'function');
});
test('backend health checks verify key, group, freshness and database without writes',async t=>{
  const key=randomBytes(32).toString('hex'),group='example_group';
  let writes=0,healthy=true;
  const api=createApi({key,group,execute:()=>{writes++;},health:async()=>healthy});
  api.listen(0,'127.0.0.1');await once(api,'listening');t.after(()=>api.close());
  const check=async(patch={},secret=key)=>{
    const body=JSON.stringify({time:Date.now(),group,...patch});
    return (await fetch('http://127.0.0.1:'+api.address().port+'/v1/health',{
      method:'POST',body,headers:{'X-Signature':sign(secret,body)}})).status;
  };
  assert.equal(await check({},'wrong'),403);
  assert.equal(await check({group:'wrong'}),400);
  assert.equal(await check({time:1}),400);
  assert.equal(await check(),200);
  healthy=false;assert.equal(await check(),503);
  assert.equal(writes,0);
});
