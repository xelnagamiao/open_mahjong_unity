\set ON_ERROR_STOP on
BEGIN;
DO $$
BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname='mcqqapi') THEN
    CREATE ROLE mcqqapi LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION CONNECTION LIMIT 3;
  END IF;
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname='mcqqwriter') THEN
    CREATE ROLE mcqqwriter NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION;
  END IF;
END $$;
GRANT CONNECT ON DATABASE open_mahjong TO mcqqapi;
CREATE SCHEMA IF NOT EXISTS mc_qq AUTHORIZATION mcqqwriter;
REVOKE ALL ON SCHEMA mc_qq FROM PUBLIC;
GRANT USAGE ON SCHEMA mc_qq TO mcqqapi;
GRANT USAGE ON SCHEMA public TO mcqqwriter;
GRANT INSERT (qq,added_by,banned_at), UPDATE (banned_at), DELETE, SELECT (qq,banned_at)
  ON public.minecraft_allowed_qq TO mcqqwriter;
GRANT INSERT (admin_user_id,action,target_type,target_id,payload) ON public.admin_audit_log TO mcqqwriter;
GRANT USAGE ON SEQUENCE public.admin_audit_log_id_seq TO mcqqwriter;
SET LOCAL ROLE mcqqwriter;
CREATE TABLE IF NOT EXISTS mc_qq.receipts (event_id text PRIMARY KEY, received timestamptz NOT NULL DEFAULT now());
\ir permission.sql
REVOKE ALL ON FUNCTION mc_qq.apply_command(jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mc_qq.apply_command(jsonb) TO mcqqapi;
COMMIT;
