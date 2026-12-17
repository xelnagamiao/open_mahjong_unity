set -eu
export PATH=/www/server/pgsql/bin:$PATH
cat /run/mcqqbot/state; echo
test ! -f /run/mcqqbot/verified.json || echo verified
# Use a disposable database so tests cannot touch live registrations.
db="mcqqtest_$$"
runuser -u postgres -- createdb -T template0 "$db"
trap 'runuser -u postgres -- dropdb "$db"' EXIT
sed 's/^ROLLBACK;$/COMMIT;/' test.sql | runuser -u postgres -- psql -X -d "$db" -v ON_ERROR_STOP=1
runuser -u postgres -- psql -X -d "$db" -v ON_ERROR_STOP=1 -c 'TRUNCATE public.minecraft_allowed_qq,mc_qq.receipts,public.admin_audit_log'
runuser -u mcqqapi -- env QQ_DISPOSABLE_DATABASE="$db" /www/server/nodejs/v24.13.0/bin/node --test flow.test.mjs


