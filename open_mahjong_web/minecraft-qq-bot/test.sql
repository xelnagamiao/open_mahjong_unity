\set ON_ERROR_STOP on
-- Regression tests run on disposable tables, even on a host with an active site.
BEGIN;
CREATE SCHEMA mc_qq;
CREATE TABLE public.minecraft_allowed_qq(qq varchar(12) PRIMARY KEY,added_by bigint NOT NULL,
  note text NOT NULL DEFAULT '',banned_at timestamptz);
CREATE TABLE public.admin_audit_log(admin_user_id bigint, action text,target_type text,target_id text,payload jsonb);
CREATE TABLE mc_qq.receipts(event_id text PRIMARY KEY, received timestamptz NOT NULL DEFAULT now());
\ir permission.sql
GRANT USAGE ON SCHEMA mc_qq TO mcqqwriter,mcqqapi;
GRANT ALL ON mc_qq.receipts TO mcqqwriter;
GRANT INSERT(qq,added_by,banned_at),UPDATE(banned_at),DELETE,SELECT(qq,banned_at) ON public.minecraft_allowed_qq TO mcqqwriter;
GRANT INSERT(admin_user_id,action,target_type,target_id,payload) ON public.admin_audit_log TO mcqqwriter;
ALTER FUNCTION mc_qq.apply_command(jsonb) OWNER TO mcqqwriter;
REVOKE ALL ON FUNCTION mc_qq.apply_command(jsonb) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mc_qq.apply_command(jsonb) TO mcqqapi;
SET LOCAL ROLE mcqqapi;
DO $$
DECLARE
  c jsonb := jsonb_build_object('operator','example_admin','group','test_group','role','admin','qq','7654321',
    'time',floor(extract(epoch from now())*1000),'action','add','event',repeat('a',64));
BEGIN
  ASSERT mc_qq.apply_command(c)='added';
  ASSERT mc_qq.apply_command(c)='duplicate';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('event',repeat('b',64)))='exists';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','remove','event',repeat('c',64)))='removed';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','remove','event',repeat('d',64)))='missing';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','ban','event',repeat('e',64)))='banned';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('event',repeat('f',64)))='blocked';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','remove','event',repeat('1',64)))='blocked';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','ban','event',repeat('2',64)))='blocked';
END $$;
RESET ROLE;
DO $$
DECLARE
  c jsonb := jsonb_build_object('operator','example_admin','group','test_group','role','admin','qq','7654321',
    'time',floor(extract(epoch from now())*1000),'action','add','event',repeat('a',64));
BEGIN
  ASSERT (SELECT count(*) FROM public.admin_audit_log)=8;
  ASSERT (SELECT count(*) FROM public.admin_audit_log WHERE payload->>'group_number'='1104577185' AND admin_user_id=-1104577185)=8;
  ASSERT (SELECT count(*) FROM public.minecraft_allowed_qq WHERE banned_at IS NOT NULL)=1;
  ASSERT (SELECT count(*) FROM public.admin_audit_log WHERE payload->>'member_openid'='example_admin')=8;
  UPDATE public.minecraft_allowed_qq SET banned_at=NULL,note='old';
  ASSERT mc_qq.apply_command(c||jsonb_build_object('action','ban','event',repeat('3',64)))='banned';
  ASSERT (SELECT note FROM public.minecraft_allowed_qq)='old';
  BEGIN
    PERFORM mc_qq.apply_command(c||'{"role":"member"}'::jsonb);
    RAISE EXCEPTION 'member accepted';
  EXCEPTION WHEN raise_exception THEN
    IF SQLERRM <> 'Invalid MC group command' THEN RAISE; END IF;
  END;
END $$;
ROLLBACK;

