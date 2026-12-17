const test = require('node:test');
const assert = require('node:assert/strict');
const { once } = require('node:events');
const { randomBytes } = require('node:crypto');
const { Client } = require('pg');
const express = require('express');
const { signToken } = require('../utils/jwt');

// Opt in with MC_TEST_POSTGRES=1. All tables live in this connection's temporary schema.
test('Minecraft delegation, self-service binding, monthly limits and login decisions', {
  skip: process.env.MC_TEST_POSTGRES !== '1',
}, async t => {
  require('dotenv').config();
  const env = process.env;
  const host = env.DB_HOST || 'localhost';
  assert.ok(['localhost', '127.0.0.1', '::1'].includes(host));
  const client = new Client({ host, database: env.DB_NAME, user: env.DB_USER, port: env.DB_PORT, password: env.DB_PASSWORD });
  await client.connect();
  t.after(() => client.end());
  await client.query(`
    SET search_path TO pg_temp;
    CREATE TEMP TABLE users (user_id BIGINT PRIMARY KEY, username TEXT, is_tourist BOOLEAN,
      email TEXT, email_verified_at TIMESTAMP, ban_type TEXT, ban_reason TEXT, ban_expires_at TIMESTAMP);
    INSERT INTO users VALUES (1,'Site',false),(2,'Manager',false),(3,'Player',false),(4,'Guest',true);
    CREATE TEMP TABLE admin_audit_log (admin_user_id BIGINT, action TEXT, target_type TEXT, target_id TEXT, payload JSONB, reason TEXT);
  `);
  const db = {
    query: (sql, values) => client.query(sql, values),
    connect: async () => ({ query: db.query, release() {} }),
  };
  const config = {
    admin: { jwtSecret: randomBytes(32), userIds: new Set([1]) },
    playerAuth: { jwtSecret: randomBytes(32), audience: 'player' },
  };
  for (const [name, value] of [['database', db], ['config', config]]) {
    const id = require.resolve('../config/' + name);
    require.cache[id] = { id, loaded: true, exports: value };
    t.after(() => { delete require.cache[id]; });
  }
  const key = randomBytes(32).toString('hex');
  let sent;
  const { player, admin, gate } = require('./minecraftBindings').createBindings(db, {
    key, mail: async message => { sent = message; },
  });
  const app = express();
  app.use(express.json());
  app.use('/player', player);
  app.use('/admin', admin);
  app.use('/gate', gate);
  const server = app.listen(0, '127.0.0.1');
  await once(server, 'listening');
  t.after(() => server.close());
  const site = signToken({ user_id: 1, aud: 'admin' }, config.admin.jwtSecret, 60);
  const manager = signToken({ user_id: 2, aud: 'player' }, config.playerAuth.jwtSecret, 60);
  const user = signToken({ user_id: 3, aud: 'player' }, config.playerAuth.jwtSecret, 60);
  const request = async (token, path, expected, body) => {
    const response = await fetch('http://127.0.0.1:' + server.address().port + path, {
      method: body === null ? 'DELETE' : body ? 'POST' : 'GET',
      headers: { Authorization: token ? 'Bearer ' + token : '', 'Content-Type': 'application/json' },
      body: body ? JSON.stringify(body) : undefined,
    });
    const text = await response.text();
    assert.equal(response.status, expected, path + ' ' + text);
    return response.status === 200 ? JSON.parse(text).data : undefined;
  };
  const managers = '/admin/managers';
  const list = '/player/manage/qq';
  const qq = '123456789';
  await request(null, list, 401);
  await request(user, list, 403);
  await request(manager, '/player/manage/access', 403);
  await request(site, managers, 409, { user_id: '4' });
  await request(site, managers, 200, { user_id: '2' });
  await request(site, managers, 409, { user_id: '2' });
  assert.equal((await request(site, managers, 200))[0].username, 'Manager');
  await request(manager, managers, 401, { user_id: '3' });
  await request(manager, '/player/manage/access', 200);
  const unbound = (await request(site, '/admin/qq?group=managers', 200))[0];
  assert.equal(unbound.user_id, '2');
  assert.equal(unbound.qq, null);
  assert.equal(unbound.registered, false);
  await request(user,'/player/qq/send',200,{qq});
  assert.equal(sent.to, qq+'@qq.com');
  const code = sent.text.match(/\d{6}/)[0];
  await request(user,'/player/qq/verify',400,{qq,code:code==='000000'?'111111':'000000'});
  assert.equal((await request(user,'/player/qq/verify',200,{qq,code})).permission,'missing');
  await request(user,'/player/qq/verify',409,{qq,code});
  await client.query("UPDATE users SET email='888888@qq.com',email_verified_at=NOW() WHERE user_id=2");
  assert.equal((await request(manager,'/player/qq/send',200,{qq:'888888'})).qq,'888888');
  await request(manager, list, 400, { qq: 'abc' });
  await request(manager, list, 200, { qq, note: '  入群登记  ' });
  const pending = (await request(site, '/admin/qq?group=all&qq=888888', 200))[0];
  assert.equal(pending.is_manager, true);
  assert.equal(pending.registered, false);
  assert.equal((await request(manager, '/player/', 200)).permission, 'missing');
  await request(site, '/admin/qq', 200, { qq: '888888' });
  const registered = await request(site, '/admin/qq?group=managers', 200);
  assert.equal(registered.length, 1);
  assert.equal(registered[0].registered, true);
  await client.query("UPDATE users SET qq_number='888888' WHERE user_id=2");
  const original = (await request(site, '/admin/qq', 200))[0];
  assert.equal(original.note, '入群登记');
  assert.equal(original.qq, qq);
  assert.equal((await request(site, '/admin/qq?group=managers', 200))[0].is_manager, true);
  await request(user, list+'/'+qq+'/note', 403, {note:'no'});
  await request(site, '/admin/qq/'+qq+'/note', 400, {note: 'x'.repeat(301)});
  await request(site, '/admin/qq/'+qq+'/note', 400, {});
  await request(manager, list+'/'+qq+'/note', 200, {note: '测试备注'});
  await request(site, '/admin/qq?sort=bad', 400);
  await request(site, '/admin/qq?group=bad', 400);
  await client.query("INSERT INTO minecraft_allowed_qq(qq,added_by,created_at) SELECT (70000+i)::text,1,NOW()+i*INTERVAL '1 second' FROM generate_series(1,22) i");
  assert.equal((await request(site, '/admin/qq', 200))[0].qq, '70022');
  assert.equal((await request(site, '/admin/qq?page=2', 200))[0].qq, '70002');
  assert.equal((await request(site, '/admin/qq?sort=oldest', 200))[0].qq, qq);
  assert.equal((await request(site, '/admin/qq?sort=qq', 200))[0].qq, '70001');
  assert.equal((await request(site, '/admin/qq?group=all&sort=qq&page=2', 200)).length, 4);
  await client.query("DELETE FROM minecraft_allowed_qq WHERE qq LIKE '7%'");
  await client.query("UPDATE users SET ban_type='full' WHERE user_id=3");
  assert.deepEqual(await request(site, '/admin/qq', 200), []);
  assert.equal((await request(site, '/admin/qq?group=banned', 200))[0].platform_banned, true);
  await client.query("UPDATE users SET ban_expires_at=NOW()-INTERVAL '1 day' WHERE user_id=3");
  await request(site, '/admin/qq', 409, { qq });
  const join = { uuid: require('node:crypto').randomUUID(), name:'Test' };
  await request(user,'/gate/join',401,join);
  const gateRequest = async (path,body) => {
    const result = await fetch('http://127.0.0.1:'+server.address().port+'/gate/'+path,{
      method:'POST',headers:{ Authorization:'Bearer '+key,'Content-Type':'application/json' },body:JSON.stringify(body)
    });
    assert.equal(result.status,200);
    return result.json();
  };
  const stale = await gateRequest('join',join);
  const first = await gateRequest('join',join);
  assert.match(first.code,/^[A-F0-9]{12}$/);
  assert.notEqual(stale.code,first.code);
  await request(user,'/player/java',404,{code:stale.code});
  assert.equal(first.allow,false);
  const confirmation = {code:first.code,expected_uuid:join.uuid,previous_uuid:null};
  await request(user,'/player/java/link',400,{code:first.code});
  await request(user,'/player/java/link',409,{...confirmation,expected_uuid:require('node:crypto').randomUUID()});
  await request(user,'/player/java/link',409,{...confirmation,previous_uuid:require('node:crypto').randomUUID()});
  await request(user,'/player/java/confirm',404,confirmation);
  await request(user,'/player/java/link',400,{...confirmation,previous_uuid:join.uuid});
  await request(user,'/player/java/link',409,{...confirmation,code:stale.code});
  const bind = await request(user,'/player/java/link',200,confirmation);
  assert.equal(bind.can_join,true);
  assert.equal(bind.registered_by_name, 'Manager');
  assert.equal(bind.game_name, 'Test');
  assert.equal(Object.hasOwn(bind, 'added_by'), false);
  assert.equal(Object.hasOwn(bind, 'note'), false);
  assert.equal((await request(site, '/admin/qq?group=all&sort=name', 200))[0].game_name,'Test');
  assert.equal(bind.changes_left,3);
  await request(user,'/player/java/link',409,confirmation);
  assert.equal((await gateRequest('join',join)).allow,true);
  const changed = {...join, name:'TestRenamed'};
  assert.equal((await gateRequest('join',changed)).allow,true);
  const renamed = await request(user,'/player',200);
  assert.equal(renamed.game_name,changed.name);
  assert.equal(renamed.changes_left,3);
  const searchRole = (field,q) => request(site,'/admin/qq?group=all&field='+field+'&q='+encodeURIComponent(q),200);
  assert.equal((await request(manager,list+'?group=all&field=uid&q=3',200))[0].java_uuid,join.uuid);
  await request(user,list+'?field=uid&q=3',403);
  for (const field of ['uid','qq','name','uuid','unknown']) await request(site,'/admin/qq?field='+field+'&q=%25',400);
  assert.equal((await searchRole('name','_')).length,0);
  assert.equal((await searchRole('name','ReNaM'))[0].user_id,'3');
  assert.deepEqual((await searchRole('uid','3'))[0].roles.map(r=>r.game_name),['TestRenamed','Test']);
  assert.equal((await searchRole('qq',qq))[0].roles.length,2);
  assert.equal((await searchRole('uuid',join.uuid.toUpperCase().replaceAll('-','')))[0].roles[0].current,true);
  await client.query('DELETE FROM minecraft_role_history');
  await require('../services/minecraftAccess').ensureAccess(db);
  await require('../services/minecraftAccess').ensureAccess(db);
  assert.equal((await searchRole('uid','3'))[0].roles.length,1);
  await gateRequest('join',join);
  await client.query("UPDATE users SET ban_type='login',ban_expires_at=NULL WHERE user_id=3");
  assert.equal((await gateRequest('join',join)).reason,'platform_restricted');
  await client.query("UPDATE users SET ban_type=NULL WHERE user_id=3");
  assert.equal((await request(manager, list + '?qq=123', 200))[0].username, 'Player');
  await request(manager,list+'/'+qq+'/ban',200,{});
  assert.equal((await request(user, '/player', 200)).registered_by_name, null);
  assert.deepEqual(await request(site, '/admin/qq', 200), []);
  assert.equal((await request(site, '/admin/qq?group=banned', 200))[0].note, '测试备注');
  await request(manager,list+'/'+qq,409,null);
  assert.equal((await gateRequest('join',join)).allow,false);
  assert.equal((await gateRequest('join',join)).reason,'banned');
  const denied = await gateRequest('heartbeat',{players:[join.uuid],probe:true});
  assert.equal(denied.reasons[join.uuid],'banned');
  assert.equal((await db.query('SELECT * FROM minecraft_heartbeat')).rowCount,0);
  assert.deepEqual((await gateRequest('heartbeat',{players:[join.uuid]})).revoke,[join.uuid]);
  await request(manager,list+'/'+qq+'/unban',200,{});
  assert.deepEqual((await gateRequest('heartbeat',{players:[join.uuid]})).revoke,[]);
  const restored = (await request(site, '/admin/qq', 200))[0];
  assert.equal(restored.created_at, original.created_at);
  assert.equal(restored.note, '测试备注');
  await request(site, '/admin/qq/'+qq+'/note', 200, {note:''});
  assert.equal((await request(site, '/admin/qq', 200))[0].note, '');
  await request(site, managers + '/2', 200, null);
  assert.equal((await request(site, '/admin/qq?qq=888888', 200))[0].is_manager, false);
  await request(manager, list, 403, { qq: '987654' });
  await request(site, '/admin/qq/' + qq, 200, null);
  assert.equal((await gateRequest('join',join)).allow,false);
  assert.equal((await gateRequest('join',join)).reason,'not_registered');
  assert.equal((await request(user,'/player',200)).qq,qq);
  let previous = join.uuid;
  const attempt = async () => {
    const id = require('node:crypto').randomUUID();
    const {code} = await gateRequest('join',{uuid:id,name:'NewName'});
    return {code,expected_uuid:id,previous_uuid:previous};
  };
  assert.equal((await searchRole('uid','3'))[0].registered,false);
  await request(user,'/player/java/link',409,await attempt());
  await client.query('INSERT INTO minecraft_allowed_qq(qq,added_by) VALUES($1,1)',[qq]);
  const expired = await attempt();
  await client.query('UPDATE minecraft_java_codes SET expires_at=NOW()');
  await request(user,'/player/java/link',409,expired);
  const reset = await attempt();
  await gateRequest('join',{uuid:reset.expected_uuid,name:'NewName'});
  await request(user,'/player/java/link',409,reset);
  for (let i=1;i<=4;i++) {
    const next = await attempt();
    if(i===1) await request(user,'/player/java/link',409,{...next,previous_uuid:null});
    const data = await request(user,'/player/java/link',i===4?409:200,next);
    if(i===4) break;
    assert.equal(data.java_uuid,next.expected_uuid);
    assert.equal(data.changes_left,3-i);
    await request(user,'/player/java/link',409,next);
    previous=next.expected_uuid;
  }
  const history=(await searchRole('uuid',join.uuid))[0];
  assert.equal(history.java_uuid,previous);
  assert.equal(history.roles.length,5);
  assert.equal(history.roles[0].current,true);
  assert.equal(history.roles.filter(r=>r.current).length,1);
  assert.equal((await searchRole('name','tesTrenamed'))[0].java_uuid,previous);
  assert.equal((await searchRole('uuid',reset.expected_uuid)).length,0);
  assert.equal((await searchRole('uuid',expired.expected_uuid)).length,0);
  const removed = await gateRequest('heartbeat',{players:[join.uuid]});
  assert.equal(removed.reasons[join.uuid],'revoked');
  assert.equal((await db.query('SELECT * FROM admin_audit_log')).rowCount, 9);
  // QQ changes are independent of the Minecraft profile and its monthly allowance.
  const beforeQQ = await request(user,'/player',200);
  const replacement = {previous_qq:qq,qq:'567891234'};
  const sendQQ = (params,status=200) => request(user,'/player/qq/send',status,params);
  const verifyQQ = (params,status=200) => request(user,'/player/qq/verify',status,params);
  const lastCode = () => sent.text.match(/\d{6}/)[0];
  await sendQQ({qq:replacement.qq},409);
  await sendQQ({previous_qq:qq,qq},409);
  await sendQQ({...replacement,previous_qq:42},400);
  await db.query("UPDATE users SET email='567891234@qq.com',email_verified_at=NOW() WHERE user_id=3");
  await sendQQ(replacement);
  assert.equal(sent.to,'567891234@qq.com');
  assert.match(sent.subject,/换绑/);
  await sendQQ(replacement,429);
  assert.equal((await request(user,'/player',200)).qq,qq);
  const proof = {...replacement,code:lastCode()};
  await verifyQQ({...proof,code:proof.code==='000000'?'111111':'000000'},400);
  await verifyQQ({...proof,previous_qq:'99999999'},409);
  await db.query('UPDATE minecraft_allowed_qq SET banned_at=NOW() WHERE qq=$1',[qq]);
  await verifyQQ(proof,409);
  await sendQQ(replacement,409);
  await db.query('UPDATE minecraft_allowed_qq SET banned_at=NULL WHERE qq=$1',[qq]);
  await db.query("UPDATE minecraft_qq_codes SET sent_at=NOW()-INTERVAL '11 minutes'");
  await verifyQQ(proof,400);
  await sendQQ({...replacement,qq:'888888'});
  await verifyQQ({...replacement,qq:'888888',code:lastCode()},409);
  assert.deepEqual(await request(user,'/player',200),beforeQQ);
  await sendQQ(replacement);
  const good = {...replacement,code:lastCode()};
  const afterQQ = await verifyQQ(good);
  assert.equal(afterQQ.qq,replacement.qq);
  assert.equal(afterQQ.permission,'missing');
  assert.equal(afterQQ.can_join,false);
  assert.equal(afterQQ.java_uuid,beforeQQ.java_uuid);
  assert.equal(afterQQ.changes_left,beforeQQ.changes_left);
  assert.equal((await searchRole('qq',replacement.qq))[0].roles.length,history.roles.length);
  assert.equal((await searchRole('qq',qq))[0].user_id,null);
  await verifyQQ(good,409);
  assert.equal((await gateRequest('heartbeat',{players:[afterQQ.java_uuid],probe:true})).reasons[afterQQ.java_uuid],'not_registered');
  const back = {previous_qq:replacement.qq,qq};
  await sendQQ(back);
  assert.deepEqual(await verifyQQ({...back,code:lastCode()}),beforeQQ);
  assert.equal((await gateRequest('heartbeat',{players:[afterQQ.java_uuid],probe:true})).revoke.length,0);
  const {createMonitor} = require('../services/serviceMonitor');
  let time = Date.now();
  let offline = false;
  const alerts = [];
  const monitor = createMonitor({
    db, enabled:true, configured:()=>true, now:()=>time,
    bot: async()=>({ok:true,detail:'OK'}),
    verify: async()=>{ if (offline) throw new Error('SMTP failure'); },
    send: async msg=>{ if (offline) throw new Error('No backup'); alerts.push(msg); },
  });
  assert.equal((await monitor.read()).recipient,'1448826180@qq.com');
  assert.equal(await monitor.save('broken',1),false);
  assert.equal(await monitor.save('test@example.org',1),true);
  const green = await monitor.run();
  assert.equal(green.state.mc.ok,true);
  assert.equal(green.state.smtp.ok,true);
  await db.query("UPDATE minecraft_heartbeat SET seen_at=NOW()-interval '5 minutes'");
  assert.equal((await monitor.run()).state.mc.ok,false);
  await monitor.run();
  assert.equal(alerts.length,1);
  assert.equal(alerts[0].to,'test@example.org');
  offline=true;
  assert.ok((await monitor.run()).state.smtp.retryAt);
  offline=false;
  time+=310000;
  await monitor.run();
  await monitor.run();
  assert.equal(alerts.length,2);
  await gateRequest('heartbeat',{players:[]});
  assert.equal((await monitor.run()).state.mc.ok,true);
});
