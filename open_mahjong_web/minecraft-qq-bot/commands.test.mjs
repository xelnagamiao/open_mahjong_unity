import test from 'node:test';
import assert from 'node:assert/strict';
import {randomBytes} from 'node:crypto';
import {once} from 'node:events';
import {makeHandler,sign,digest,validCommand} from './commands.mjs';
import {createApi} from './api.mjs';

const group='group_1104577185';
const operator='admin_in_group';
const now=Date.now();
let seq=0;
function msg(content='绑定 1234567',role='admin',override={}) {
  return {rawEventType:'GROUP_AT_MESSAGE_CREATE',raw:{
    group_openid:group,author:{member_openid:operator,member_role:role},id:'event'+ ++seq,
    content,timestamp:new Date(now).toISOString(),...override}};
}
function fixture(options={}) {
  const seen=[];
  const handle=makeHandler({group,clock:()=>now,apply:async c=>{seen.push(c);return 'added';},...options});
  return {seen,handle};
}
for (const [verb,action] of [['绑定','add'],['封禁','ban'],['解绑','remove']]) {
  test(verb+' accepts a single target and replies with masked QQ',async()=>{
    const {handle,seen}=fixture();
    for (const role of ['admin','owner']) {
      const m=msg(' /'+verb+'　1234567 ',role);
      assert.match(await handle(m),/4567/);
      assert.equal(await handle(m),undefined);
      assert.equal(seen.at(-1).action,action);
      assert.equal(seen.at(-1).role,role);
    }
    assert.equal(seen.length,2);
  });
}
test('no malformed commands or untrusted events reach the backend',async()=>{
  const {handle,seen}=fixture();
  for (const text of ['绑定 00123','绑定 1234','解绑 1234567890123','封禁 12345 67890','绑定 12345\n解绑 12345','解绑 @名字','解封 12345','帮助','验权','绑定 12345abc']) await handle(msg(text));
  for (const override of [{group_openid:'other_group'},{attachments:[{}]},{message_type:1},{id:''},{timestamp:'invalid'},
    {timestamp:new Date(now-61000).toISOString()},{timestamp:new Date(now+6000).toISOString()},
    {author:{bot:true,member_openid:operator,member_role:'owner'}}]) await handle(msg(undefined,'owner',override));
  for (const type of ['C2C_MESSAGE_CREATE','GROUP_MESSAGE_CREATE','AT_MESSAGE_CREATE']) await handle({...msg(),rawEventType:type});
  for (const role of ['member','other',null]) await handle(msg(undefined,role));
  assert.deepEqual(seen,[]);
});
test('missing role requires a matching authoritative member response each time',async()=>{
  const {handle,seen}=fixture({getMember:async(g,u)=>({member_role:'admin',member_openid:u})});
  await handle(msg(undefined,null)); await handle(msg(undefined,'member'));
  assert.equal(seen.length,1);
  const mismatch=fixture({getMember:async()=>({member_role:'owner',member_openid:'different'})});
  await mismatch.handle(msg(undefined,null)); assert.equal(mismatch.seen.length,0);
});
test('pairing challenge never enables writes',async()=>{
  const events=[];
  const {handle,seen}=fixture({group:null,challenge:'abc',probe:(...args)=>events.push(args)});
  await handle(msg('验群 bad')); await handle(msg('验群 abc','member')); await handle(msg('验群 abc')); await handle(msg());
  assert.deepEqual(events,[[group,'unverified'],[group,'admin']]); assert.deepEqual(seen,[]);
});
test('signed backend accepts only current authorized actions',async t=>{
  const key=randomBytes(32).toString('hex');
  let writes=0;
  const api=createApi({key,group,execute:async()=>{writes++;return 'added';}});
  api.listen(0,'127.0.0.1');
  await once(api,'listening');t.after(()=>api.close());
  const base={qq:'123456',event:digest('one'),action:'add',operator,role:'admin',time:Date.now(),group};
  const post=async (cmd,keyToUse=key)=>{
    const body=JSON.stringify(cmd);
    return (await fetch('http://127.0.0.1:'+api.address().port+'/v1/mc',{method:'POST',body,headers:{'X-Signature':sign(keyToUse,body)}})).status;
  };
  assert.equal(await post(base,'other'),403);
  for(const patch of [{role:'member'},{operator:''},{qq:'1'},{time:0},{action:'unban'},{group:'other_group'},{event:'bad'}]){
    assert.ok(!validCommand({...base,...patch},group));
    assert.equal(await post({...base,...patch}),400);
  }
  assert.equal(await post(base),200);
  assert.equal(writes,1);
});
