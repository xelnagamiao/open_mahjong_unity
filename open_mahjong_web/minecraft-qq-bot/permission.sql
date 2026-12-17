-- Only this function is executable by the local service account.
CREATE OR REPLACE FUNCTION mc_qq.apply_command(cmd jsonb) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $body$
DECLARE
  target text := cmd->>'qq';
  operation text := cmd->>'action';
  event_key text := cmd->>'event';
  actor constant bigint := -1104577185;
  result text;
BEGIN
  IF (target ~ '^[1-9][0-9]{4,11}$' AND operation IN ('add','remove','ban')
      AND event_key ~ '^[a-f0-9]{64}$' AND cmd->>'role' IN ('admin','owner')
      AND cmd->>'operator' ~ '^[A-Za-z0-9_-]{8,128}$'
      AND cmd->>'group' ~ '^[A-Za-z0-9_-]{8,128}$'
      AND (cmd->>'time')::bigint BETWEEN EXTRACT(EPOCH FROM now()) * 1000 - 60000
          AND EXTRACT(EPOCH FROM now()) * 1000 + 5000) IS NOT TRUE THEN
    RAISE EXCEPTION 'Invalid MC group command';
  END IF;
  DELETE FROM mc_qq.receipts WHERE received < now() - interval '1 day';
  INSERT INTO mc_qq.receipts(event_id) VALUES(event_key) ON CONFLICT DO NOTHING;
  IF NOT FOUND THEN RETURN 'duplicate'; END IF;
  PERFORM pg_advisory_xact_lock(target::bigint);
  IF operation = 'add' THEN
    INSERT INTO public.minecraft_allowed_qq(qq, added_by) VALUES(target,actor) ON CONFLICT DO NOTHING;
    IF FOUND THEN result := 'added';
    ELSIF EXISTS (SELECT 1 FROM public.minecraft_allowed_qq WHERE qq=target AND banned_at IS NOT NULL)
      THEN result := 'blocked';
    ELSE result := 'exists'; END IF;
  ELSIF operation = 'ban' THEN
    INSERT INTO public.minecraft_allowed_qq(qq,added_by,banned_at) VALUES(target,actor,now())
      ON CONFLICT(qq) DO UPDATE SET banned_at=now() WHERE minecraft_allowed_qq.banned_at IS NULL;
    result := CASE WHEN FOUND THEN 'banned' ELSE 'blocked' END;
  ELSE
    DELETE FROM public.minecraft_allowed_qq WHERE qq=target AND banned_at IS NULL;
    IF FOUND THEN result := 'removed';
    ELSIF EXISTS (SELECT 1 FROM public.minecraft_allowed_qq WHERE qq=target AND banned_at IS NOT NULL)
      THEN result := 'blocked';
    ELSE result := 'missing'; END IF;
  END IF;
  INSERT INTO public.admin_audit_log(admin_user_id,action,target_type,target_id,payload)
    VALUES(actor,'minecraft_qq_'||operation,'minecraft_qq',target,
      jsonb_build_object('source','qqbot','group_number','1104577185','group_openid',cmd->>'group',
        'member_openid',cmd->>'operator','role',cmd->>'role','event',event_key,'result',result));
  RETURN result;
END
$body$;

