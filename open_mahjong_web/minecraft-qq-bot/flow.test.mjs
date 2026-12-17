import test from 'node:test';
import assert from 'node:assert/strict';
import {dispatchEvent} from '@tencent-connect/qqbot-nodejs/protocol';
import {makeHandler,sign} from './commands.mjs';
import {createApi} from './api.mjs';
import {once} from 'node:events';
import {randomBytes} from 'node:crypto';
import pg from 'pg';

test('QQ SDK dispatch preserves role, @ event and group', async()=>{
  const raw={group_openid:'example_group',author:{member_openid:'example_admin',member_role:'owner'},
    content:' /验群 testcode',timestamp:new Date().toISOString(),message_type:0,id:'qq-event-1'};
  const checks=[];
  const h=makeHandler({challenge:'testcode',probe:(...args)=>checks.push(args)});
  const event=type=>dispatchEvent(type,raw,'app').msg;
  await h(event('GROUP_MESSAGE_CREATE'));
  await h(event('GROUP_AT_MESSAGE_CREATE'));
  assert.deepEqual(checks,[['example_group','owner']]);
});

test('disposable PostgreSQL test over signed local API', {
  skip:!/^mcqqtest_[0-9]+$/.test(process.env.QQ_DISPOSABLE_DATABASE)
},async t=>{
  const client=new pg.Client({host:'/run/postgresql',database:process.env.QQ_DISPOSABLE_DATABASE,user:'mcqqapi'});
  await client.connect();t.after(()=>client.end());
  const key=randomBytes(32).toString('hex'),group='example_group';
  const api=createApi({key,group,execute:async c=>
    (await client.query('SELECT mc_qq.apply_command($1::jsonb) AS result',[c])).rows[0].result});
  api.listen(0,'127.0.0.1');await once(api,'listening');t.after(()=>api.close());
  const handle=()=>makeHandler({group,apply:async c=>{
    const body=JSON.stringify(c);
    const r=await fetch('http://127.0.0.1:'+api.address().port+'/v1/mc',{
      method:'POST',body,headers:{'X-Signature':sign(key,body)}});
    assert.equal(r.status,200);
    return r.text();
  }});
  const msg=(id,verb)=>dispatchEvent('GROUP_AT_MESSAGE_CREATE',{
    group_openid:group,author:{member_openid:'example_admin',member_role:'admin'},id:'m'+id,
    timestamp:new Date().toISOString(),message_type:0,content:verb+' 7654321'
  },'app').msg;
  assert.match(await handle()(msg(1,'绑定')),/已登记/);
  assert.match(await handle()(msg(2,'解绑')),/已撤销/);
  assert.equal(await handle()(msg(1,'绑定')),undefined);
  assert.match(await handle()(msg(3,'解绑')),/尚未登记/);
  assert.match(await handle()(msg(4,'封禁')),/已封禁/);
  assert.match(await handle()(msg(5,'绑定')),/只能在网站后台解封/);
  assert.match(await handle()(msg(6,'解绑')),/只能在网站后台解封/);
  await assert.rejects(client.query('SELECT * FROM public.minecraft_allowed_qq'),{code:'42501'});
});
