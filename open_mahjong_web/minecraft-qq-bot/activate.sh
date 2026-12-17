set -eu
d=/etc/salasasa-mc-qq
umask 077
node --input-type=module <<'JS'
import fs from 'node:fs';
import {groupNumber} from './commands.mjs';
const dir='/etc/salasasa-mc-qq/';
const read=file=>JSON.parse(fs.readFileSync(file,'utf8'));
const proof=read('/run/mcqqbot/verified.json');
const scope=read(dir+'probe.json');
if (scope.until<Date.now()||!scope.challenge||proof.challenge!==scope.challenge ||
    !['owner','admin'].includes(proof.role) || !/^[A-Za-z0-9_-]{8,128}$/.test(proof.group) ||
    proof.appId!==read(dir+'qq.json').appId) throw Error('missing verification');
fs.writeFileSync(dir+'group.json',JSON.stringify({group:proof.group,appId:proof.appId,groupNumber}),{flag:'wx',mode:0o600});
JS
systemctl start mcqqapi
for i in 1 2 3 4 5; do if test -S /run/mcqqapi/commands.sock; then break; fi; sleep 1; done
test -S /run/mcqqapi/commands.sock
test "$(runuser -u mcqqbot -- curl --silent --unix-socket /run/mcqqapi/commands.sock -d '{}' --output /dev/null -w '%{http_code}' http://localhost/v1/mc)" = 403
install -d -m 755 /etc/systemd/system/mcqqbot.service.d
cat > /etc/systemd/system/mcqqbot.service.d/verified.conf <<'EOF'
[Unit]
After=mcqqapi.service
Wants=mcqqapi.service
[Service]
LoadCredential=
LoadCredential=qq:/etc/salasasa-mc-qq/qq.json
LoadCredential=scope:/etc/salasasa-mc-qq/group.json
LoadCredential=key:/etc/salasasa-mc-qq/admin.key
EOF
chmod 644 /etc/systemd/system/mcqqbot.service.d/verified.conf
install -m 644 health.conf /etc/systemd/system/mcqqbot.service.d/health.conf
systemctl daemon-reload
systemctl enable mcqqapi mcqqbot
systemctl restart mcqqbot
sleep 5
systemctl is-active mcqqapi mcqqbot
cat /run/mcqqbot/state;echo

