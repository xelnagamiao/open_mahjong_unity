set -eu
export PATH=/www/server/pgsql/bin:$PATH
id mcqqapi >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin mcqqapi
d=/etc/salasasa-mc-qq
umask 077
if [ ! -e "$d/admin.key" ]; then openssl rand -hex 32 > "$d/admin.key"; fi
test "$(wc -c < "$d/admin.key")" -eq 65
runuser -u postgres -- psql -X -d open_mahjong -f install.sql
runuser -u mcqqapi -- psql -X -d open_mahjong -v ON_ERROR_STOP=1 -At <<'SQL'
SELECT current_user,has_table_privilege('public.users','SELECT'),
  has_table_privilege('public.minecraft_allowed_qq','DELETE'),
  has_function_privilege('mc_qq.apply_command(jsonb)','EXECUTE');
DO $$
BEGIN
  BEGIN
    PERFORM mc_qq.apply_command('{}'::jsonb);
    RAISE EXCEPTION 'invalid input allowed';
  EXCEPTION WHEN raise_exception THEN
    IF SQLERRM <> 'Invalid MC group command' THEN RAISE; END IF;
  END;
END $$;
SQL
cat > /etc/systemd/system/mcqqapi.service <<'EOF'
[Unit]
Description=Salasasa MC registration endpoint for QQ, Unix socket only
After=postgresql.service
[Service]
User=mcqqapi
Group=mcqqbot
RuntimeDirectory=mcqqapi
RuntimeDirectoryMode=0750
WorkingDirectory=/opt/salasasa-mc-qq/current
LoadCredential=key:/etc/salasasa-mc-qq/admin.key
LoadCredential=scope:/etc/salasasa-mc-qq/group.json
ExecStart=/www/server/nodejs/v24.13.0/bin/node api.mjs
Restart=on-failure
RestartSec=10
NoNewPrivileges=true
ProtectSystem=strict
PrivateTmp=true
PrivateNetwork=true
PrivateDevices=true
ProtectHome=true
RestrictAddressFamilies=AF_UNIX
UMask=0007
MemoryMax=150M
[Install]
WantedBy=multi-user.target
EOF
chmod 644 /etc/systemd/system/mcqqapi.service
systemctl daemon-reload
cat /run/mcqqbot/state; echo
if [ -f /run/mcqqbot/verified.json ];then echo verified;fi

