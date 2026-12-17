set -eu
id mcqqbot >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin mcqqbot
d=/etc/salasasa-mc-qq
test -s "$d/qq.json"
if [ -e "$d/group.json" ]; then echo "group already configured";exit 1;fi
umask 077
node -e "const crypto=require('crypto');const fs=require('fs');const challenge=crypto.randomBytes(6).toString('hex');fs.writeFileSync('$d/probe.json',JSON.stringify({challenge,until:Date.now()+1800000}));console.log('challenge',challenge)"
cat > /etc/systemd/system/mcqqbot.service <<'EOF'
[Unit]
Description=Salasasa Minecraft QQ official bot
After=network-online.target
[Service]
User=mcqqbot
Group=mcqqbot
RuntimeDirectory=mcqqbot
RuntimeDirectoryMode=0700
WorkingDirectory=/opt/salasasa-mc-qq/current
LoadCredential=qq:/etc/salasasa-mc-qq/qq.json
LoadCredential=scope:/etc/salasasa-mc-qq/probe.json
ExecStart=/www/server/nodejs/v24.13.0/bin/node worker.mjs
Restart=always
RestartSec=15
NoNewPrivileges=true
PrivateTmp=true
PrivateDevices=true
ProtectSystem=strict
ProtectHome=true
RestrictSUIDSGID=true
UMask=0077
MemoryMax=220M
[Install]
WantedBy=multi-user.target
EOF
chmod 644 /etc/systemd/system/mcqqbot.service
systemctl daemon-reload
systemctl restart mcqqbot
sleep 5
systemctl is-active mcqqbot; cat /run/mcqqbot/state || :;echo
journalctl -u mcqqbot -n 9 --no-pager -o cat |grep -E '^(Online:|QQ |Group verification:|Started |Failed |mcqqbot.service:)' || :


