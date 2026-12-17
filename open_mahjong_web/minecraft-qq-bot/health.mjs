import {decodeGatewayMessageData,GatewayOp} from '@tencent-connect/qqbot-nodejs/protocol';
import {writeFileSync,renameSync,chmodSync} from 'node:fs';

// QQ SDK 1.0.4 consumes heartbeat ACKs without forwarding them to the public
// event handlers. Observe only the current socket and discard all payloads.
export function gatewayHealth(bot, clock=Date.now) {
  let socket, last;
  const mark=()=>{last=clock();};
  const onFrame=data=>{
    try {
      if (JSON.parse(decodeGatewayMessageData(data)).op===GatewayOp.HEARTBEAT_ACK) mark();
    } catch { /* malformed frames cannot renew the heartbeat */ }
  };
  function connected(){
    const current=bot.gateway?.currentWs;
    if (current!==socket) {
      socket?.off('message',onFrame);
      socket=current;
      socket?.on('message',onFrame);
    }
    mark();
  }
  bot.on('ready',connected);
  bot.on('resumed',connected);
  return ()=>!!socket && socket===bot.gateway?.currentWs && socket.readyState===1 && clock()-last<110000;
}

export function startHeartbeat(bot,checkBackend) {
  const gateway=gatewayHealth(bot);
  const path='/run/mcqq-health/status.json';
  let checking=false;
  async function report(){
    if (checking) return;
    checking=true;
    try {
      let backend=false;
      try { backend=await checkBackend(); } catch { /* service unavailable */ }
      const state={at:Date.now(),gateway:gateway(),backend:backend===true};
      chmodSync('/run/mcqq-health',0o711);
      writeFileSync(path+'.tmp',JSON.stringify(state),{mode:0o600});
      chmodSync(path+'.tmp',0o644);
      renameSync(path+'.tmp',path);
    } catch { console.error('Cannot publish MC bot heartbeat'); }
    finally {checking=false;}
  }
  bot.on('ready',report);
  bot.on('resumed',report);
  setInterval(report,20000).unref();
  void report();
}
