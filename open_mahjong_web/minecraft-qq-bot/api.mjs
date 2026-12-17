import http from 'node:http';
import {readFileSync} from 'node:fs';
import {pathToFileURL} from 'node:url';
import pg from 'pg';
import {validCommand, authenticated, groupNumber} from './commands.mjs';

export function createApi({key,group,execute,health}) {
  if (!/^[a-f0-9]{64}$/.test(key) || !group) throw Error('missing scope');
  return http.createServer({requestTimeout:5000,headersTimeout:4000}, async(req,res)=>{
    const finish = (status,body='')=>{res.writeHead(status);res.end(body);};
    if (!['/v1/mc','/v1/health'].includes(req.url)||req.method!=='POST') return finish(404);
    if (!(Number(req.headers['content-length'])<=1500)) return finish(413);
    try {
      let body='';
      req.setEncoding('utf8');
      for await (const chunk of req) body+=chunk;
      if (!authenticated(key,body,req.headers['x-signature'])) return finish(403);
      let cmd;
      try {cmd=JSON.parse(body);} catch {return finish(400);}
      if (req.url==='/v1/health') {
        if (cmd?.group!==group || !Number.isSafeInteger(cmd.time) || Math.abs(Date.now()-cmd.time)>15000) return finish(400);
        return await health() ? finish(200,'ok') : finish(503);
      }
      if (!validCommand(cmd,group)) return finish(400);
      finish(200,await execute(cmd));
    } catch {
      console.error('MC qualification write failed');
      finish(503);
    }
  });
}
if (import.meta.url===pathToFileURL(process.argv[1]).href) {
  const read = name=>readFileSync(process.env.CREDENTIALS_DIRECTORY+'/'+name,'utf8').trim();
  const pool=new pg.Pool({host:'/run/postgresql',user:'mcqqapi',database:'open_mahjong',
    max:2,connectionTimeoutMillis:2000,statement_timeout:3000});
  pool.on('error',()=>console.error('PostgreSQL connection closed'));
  const scope=JSON.parse(read('scope'));
  if (scope.groupNumber!==groupNumber) throw Error('unexpected registration group');
  async function health(){
    const check=await pool.query("SELECT has_function_privilege('mc_qq.apply_command(jsonb)','EXECUTE') AS allowed");
    return check.rows[0].allowed;
  }
  if (!await health()) throw Error('missing permission');
  const server=createApi({key:read('key'),group:scope.group,health,
    async execute(cmd) {
      const {rows}=await pool.query('SELECT mc_qq.apply_command($1::jsonb) AS result',[cmd]);
      return rows[0].result;
    }});
  server.listen('/run/mcqqapi/commands.sock');
}
