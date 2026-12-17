const test = require('node:test');
const assert = require('node:assert/strict');
const { checkBot } = require('./qqBotHealth');

test('process heartbeat, QQ connection and backend are independently required', async()=>{
  const now=1700000000000;
  const read=patch=>checkBot(async()=>JSON.stringify({at:now,gateway:true,backend:true,...patch}),now);
  assert.equal((await read()).ok,true);
  for(const patch of [{at:now-66000},{at:now+6000},{gateway:false},{backend:false},{gateway:'true'},{at:null}])
    assert.equal((await read(patch)).ok,false);
  assert.equal((await checkBot(async()=>'{')).ok,false);
  assert.equal((await checkBot(async()=>{throw Error('ENOENT');})).ok,false);
  assert.ok(!(await read({secret:'test'})).secret);
});

test('scheduler runs once per minute with mail disabled and no duplicate timer',async()=>{
  const mock=(path,exports)=>{const id=require.resolve(path);require.cache[id]={id,loaded:true,exports};};
  mock('../config/database',{});
  mock('../config/config',{isProduction:false});
  mock('../utils/mailer',{hasAlertBackup:()=>false});
  mock('./minecraftAccess',{validKey:()=>true});
  const {createMonitor}=require('./serviceMonitor');
  let state={},checks=0,schedules=0,emails=0,tick;
  const db={query:async(sql,params)=>{
    if(sql.startsWith('UPDATE')) state=JSON.parse(params[0]);
    return {rows:[{state,recipient:'test@example.invalid',fresh:true,online:1}]};
  }};
  const options={db,enabled:false,scheduled:true,verify:async()=>{},send:async()=>{emails++;},
    bot:async()=>({ok:++checks>1,detail:'check'}),
    schedule:(fn,ms)=>{assert.equal(ms,60000);schedules++;tick=fn;return {unref(){}};}};
  const m=createMonitor(options);
  m.start();m.start();await m.run();
  assert.equal(schedules,1); assert.equal(checks,1);assert.equal(state.qqbot.ok,false);
  await tick();assert.equal(checks,2);assert.equal(state.qqbot.ok,true);assert.equal(emails,0);
  createMonitor({...options,scheduled:false}).start();assert.equal(schedules,1);
  const alerts=createMonitor({...options,enabled:true,bot:async()=>({ok:false,detail:'down'})});
  await alerts.run();await alerts.run();assert.equal(emails,1);
});
