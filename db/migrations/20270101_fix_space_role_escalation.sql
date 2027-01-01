-- Migration: Stop people a space is shared with from raising their own access
-- Date: 2027-01-01
-- Description:
--   1. members_others_select was created FOR ALL, so any member (also a viewer) could
--      change, add and delete membership rows, including their own role. It now only
--      allows reading. Owners and admins still manage members through
--      members_owner_admin_full and add_space_member().
--   2. spaces_editors_update lets editors update every column of a space, including
--      owner_id, so an editor could make themselves owner. A trigger now only lets the
--      current owner change it. Sessions without a signed-in user (SQL editor, service
--      role) are not affected.
-- Safe to run more than once. No data is changed.

BEGIN;

DROP POLICY IF EXISTS "members_others_select" ON public.space_members;

CREATE POLICY "members_others_select"
ON public.space_members
FOR SELECT TO authenticated
USING (public.is_space_viewer(space_id));

CREATE OR REPLACE FUNCTION public.prevent_space_owner_change()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = ''
AS $$
BEGIN
  IF NEW.owner_id IS DISTINCT FROM OLD.owner_id
     AND auth.uid() IS NOT NULL
     AND auth.uid() IS DISTINCT FROM OLD.owner_id THEN
    RAISE EXCEPTION 'Only the owner can transfer a space'
      USING ERRCODE = '42501';
  END IF;
  RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_prevent_space_owner_change ON public.spaces;

CREATE TRIGGER trg_prevent_space_owner_change
BEFORE UPDATE ON public.spaces
FOR EACH ROW
EXECUTE FUNCTION public.prevent_space_owner_change();

COMMIT;
