-- Users, spaces, boxes, items, members and images, with access rules.
--
-- The API signs in to the database with a role that is a member of storage_manager_app. That
-- role owns nothing, so row level security always applies to it. The API sets app.user_id in
-- every transaction, and without it no rows are visible. The API checks access itself as well;
-- these rules are the second layer.

create schema app;

do $$
begin
  if not exists (select 1 from pg_roles where rolname = 'storage_manager_app') then
    create role storage_manager_app nologin;
  end if;
end $$;

revoke all on schema public from public;
grant usage on schema public, app to storage_manager_app;
-- Functions are callable by everyone unless this is taken away
alter default privileges revoke execute on functions from public;

create function app.user_id() returns uuid
language sql stable
as $$ select nullif(current_setting('app.user_id', true), '')::uuid $$;

-- ---------------------------------------------------------------- tables

create table users (
  id uuid primary key default gen_random_uuid(),
  -- Not unique: a Google and a Facebook account can have the same address without being linked
  email text,
  -- True when the provider vouches for the address
  email_verified boolean not null default false,
  full_name text,
  avatar_url text,
  created_at timestamptz not null default now(),
  last_sign_in_at timestamptz
);
create index users_email on users (lower(email));

create table identities (
  provider text not null check (provider in ('google', 'facebook')),
  provider_user_id text not null check (provider_user_id <> ''),
  user_id uuid not null references users (id) on delete cascade,
  created_at timestamptz not null default now(),
  last_sign_in_at timestamptz,
  primary key (provider, provider_user_id),
  unique (user_id, provider)
);

create table spaces (
  id uuid primary key default gen_random_uuid(),
  name text not null check (name <> ''),
  location text,
  owner_id uuid not null references users (id),
  created_at timestamptz not null default now(),
  modified_at timestamptz not null default now()
);
create index spaces_owner on spaces (owner_id);

create table space_members (
  id uuid primary key default gen_random_uuid(),
  space_id uuid not null references spaces (id) on delete cascade,
  user_id uuid not null references users (id) on delete cascade,
  -- The owner is spaces.owner_id, never a member row
  role text not null check (role in ('viewer', 'editor', 'admin')),
  created_at timestamptz not null default now(),
  modified_at timestamptz not null default now(),
  unique (space_id, user_id)
);
create index space_members_user on space_members (user_id);

create table boxes (
  id uuid primary key default gen_random_uuid(),
  name text not null check (name <> ''),
  space_id uuid not null references spaces (id) on delete cascade,
  location text,
  content text,
  created_at timestamptz not null default now(),
  modified_at timestamptz not null default now()
);
create index boxes_space on boxes (space_id);

create table items (
  id uuid primary key default gen_random_uuid(),
  name text not null check (name <> ''),
  box_id uuid not null references boxes (id) on delete cascade,
  description text,
  quantity integer not null default 1,
  created_at timestamptz not null default now(),
  modified_at timestamptz not null default now()
);
create index items_box on items (box_id);

-- An image belongs to a space or a box. Until then only the person who uploaded it can use it.
create table images (
  id uuid primary key default gen_random_uuid(),
  uploaded_by uuid references users (id) on delete set null,
  space_id uuid references spaces (id) on delete cascade,
  box_id uuid references boxes (id) on delete cascade,
  position integer not null default 0,
  created_at timestamptz not null default now(),
  check (space_id is null or box_id is null)
);
create index images_space on images (space_id);
create index images_box on images (box_id);

create function app.set_modified_at() returns trigger
language plpgsql
as $$
begin
  new.modified_at := now();
  return new;
end $$;

create trigger modified_at before update on spaces for each row execute function app.set_modified_at();
create trigger modified_at before update on space_members for each row execute function app.set_modified_at();
create trigger modified_at before update on boxes for each row execute function app.set_modified_at();
create trigger modified_at before update on items for each row execute function app.set_modified_at();

-- ---------------------------------------------------------------- access

-- The signed-in user's role in a space: owner, admin, editor, viewer or null.
-- These functions run as the owner of the tables, so that the rules below can use them
-- without triggering themselves.
create function app.space_role(p_space uuid) returns text
language sql stable security definer set search_path = pg_catalog, public
as $$
  select case
    when app.user_id() is null then null
    when exists (select 1 from spaces where id = p_space and owner_id = app.user_id()) then 'owner'
    else (select role from space_members where space_id = p_space and user_id = app.user_id())
  end
$$;

create function app.can_view(p_space uuid) returns boolean
language sql stable
as $$ select app.space_role(p_space) is not null $$;

create function app.can_edit(p_space uuid) returns boolean
language sql stable
as $$ select coalesce(app.space_role(p_space) in ('owner', 'admin', 'editor'), false) $$;

create function app.can_manage(p_space uuid) returns boolean
language sql stable
as $$ select coalesce(app.space_role(p_space) in ('owner', 'admin'), false) $$;

create function app.box_space(p_box uuid) returns uuid
language sql stable security definer set search_path = pg_catalog, public
as $$ select space_id from boxes where id = p_box $$;

alter table users enable row level security;
alter table identities enable row level security;
alter table spaces enable row level security;
alter table space_members enable row level security;
alter table boxes enable row level security;
alter table items enable row level security;
alter table images enable row level security;

-- You see your own account. Other people's names come from app.space_people().
create policy own on users for select using (id = app.user_id());
create policy own on identities for select using (user_id = app.user_id());

-- owner_id is checked directly, because a new space is not yet visible to app.space_role()
create policy see on spaces for select using (owner_id = app.user_id() or app.can_view(id));
create policy add on spaces for insert with check (owner_id = app.user_id());
create policy change on spaces for update using (app.can_edit(id));
create policy remove on spaces for delete using (app.can_manage(id));

-- Nobody can change their own role. New members only come through app.share_space().
create policy see on space_members for select using (app.can_view(space_id));
create policy change on space_members for update
  using (app.can_manage(space_id) and user_id <> app.user_id());
create policy remove on space_members for delete using (app.can_manage(space_id));

create policy see on boxes for select using (app.can_view(space_id));
create policy add on boxes for insert with check (app.can_edit(space_id));
create policy change on boxes for update using (app.can_edit(space_id));
create policy remove on boxes for delete using (app.can_edit(space_id));

create policy see on items for select using (app.can_view(app.box_space(box_id)));
create policy change on items for all
  using (app.can_edit(app.box_space(box_id))) with check (app.can_edit(app.box_space(box_id)));

create policy see on images for select using (
  case when space_id is null and box_id is null then uploaded_by = app.user_id()
  else app.can_view(coalesce(space_id, app.box_space(box_id))) end);
create policy add on images for insert
  with check (uploaded_by = app.user_id() and space_id is null and box_id is null);
-- Before: your own loose image, or one in a space you can edit. After: in a space you can edit.
create policy change on images for update
  using (case when space_id is null and box_id is null then uploaded_by = app.user_id()
    else app.can_edit(coalesce(space_id, app.box_space(box_id))) end)
  with check (app.can_edit(coalesce(space_id, app.box_space(box_id))));
create policy remove on images for delete using (
  case when space_id is null and box_id is null then uploaded_by = app.user_id()
  else app.can_edit(coalesce(space_id, app.box_space(box_id))) end);

-- Column by column for updates: the owner of a space, and the space a box is in, can't be
-- changed by an ordinary update.
grant select on users, identities, spaces, space_members, boxes, items, images to storage_manager_app;
grant insert (name, location, owner_id), update (name, location), delete on spaces to storage_manager_app;
grant update (role), delete on space_members to storage_manager_app;
grant insert (name, space_id, location, content), update (name, location, content), delete on boxes
  to storage_manager_app;
grant insert (name, box_id, description, quantity), update (name, description, quantity), delete on items
  to storage_manager_app;
grant insert (id, uploaded_by), update (space_id, box_id, position), delete on images to storage_manager_app;

-- ---------------------------------------------------------------- what the rules above don't allow directly

-- Finds or creates the user for a Google or Facebook account. Only ever matches on the
-- provider's own id: an equal email address proves nothing about who is signing in.
create function app.sign_in(
  p_provider text, p_provider_user_id text, p_email text, p_email_verified boolean,
  p_full_name text, p_avatar_url text) returns uuid
language plpgsql security definer set search_path = pg_catalog, public
as $$
declare
  v_user uuid;
begin
  -- Two first sign-ins at the same moment must not create two users
  perform pg_advisory_xact_lock(hashtextextended(p_provider || ':' || p_provider_user_id, 0));

  select user_id into v_user from identities
  where provider = p_provider and provider_user_id = p_provider_user_id;

  if v_user is null then
    insert into users (email, email_verified, full_name, avatar_url)
    values (p_email, p_email is not null and p_email_verified, p_full_name, p_avatar_url)
    returning id into v_user;
    insert into identities (provider, provider_user_id, user_id) values (p_provider, p_provider_user_id, v_user);
  else
    -- Keep a verified address when the other provider has an unverified one
    update users set
      email = case when p_email is not null and (p_email_verified or not email_verified) then p_email else email end,
      email_verified = email_verified or (p_email is not null and p_email_verified),
      full_name = coalesce(p_full_name, full_name),
      avatar_url = coalesce(p_avatar_url, avatar_url)
    where id = v_user;
  end if;

  update users set last_sign_in_at = now() where id = v_user;
  update identities set last_sign_in_at = now()
  where provider = p_provider and provider_user_id = p_provider_user_id;
  return v_user;
end $$;

-- Adds a provider to the signed-in user: linked, already_linked, or taken by another user
create function app.link_identity(p_provider text, p_provider_user_id text) returns text
language plpgsql security definer set search_path = pg_catalog, public
as $$
declare
  v_owner uuid;
begin
  if app.user_id() is null then raise exception 'no user' using errcode = '42501'; end if;
  perform pg_advisory_xact_lock(hashtextextended(p_provider || ':' || p_provider_user_id, 0));
  select user_id into v_owner from identities
  where provider = p_provider and provider_user_id = p_provider_user_id;
  if v_owner = app.user_id() then return 'already_linked'; end if;
  if v_owner is not null then return 'taken'; end if;
  insert into identities (provider, provider_user_id, user_id)
  values (p_provider, p_provider_user_id, app.user_id())
  on conflict (user_id, provider) do nothing;
  -- The user already has another account from the same provider
  return case when found then 'linked' else 'other_account' end;
end $$;

-- Deletes the signed-in user and everything only they own. Refused while they own a space that
-- others can see: it has to be handed over or deleted first.
create function app.delete_account() returns boolean
language plpgsql security definer set search_path = pg_catalog, public
as $$
begin
  if app.user_id() is null then raise exception 'no user' using errcode = '42501'; end if;
  perform 1 from spaces where owner_id = app.user_id() for update;
  if exists (select 1 from spaces s join space_members m on m.space_id = s.id where s.owner_id = app.user_id()) then
    return false;
  end if;
  delete from images where uploaded_by = app.user_id() and space_id is null and box_id is null;
  delete from spaces where owner_id = app.user_id();
  delete from users where id = app.user_id();
  return true;
end $$;

-- The owner and members of a space, for anyone who can see the space
create function app.space_people(p_space uuid)
returns table (user_id uuid, display_name text, avatar_url text, role text)
language sql stable security definer set search_path = pg_catalog, public
as $$
  select u.id, coalesce(u.full_name, split_part(u.email, '@', 1)), u.avatar_url, p.role
  from (
    select s.owner_id as user_id, 'owner' as role, 0 as sort from spaces s where s.id = p_space
    union all
    select m.user_id, m.role, 1 from space_members m where m.space_id = p_space
  ) p
  join users u on u.id = p.user_id
  where app.can_view(p_space)
  order by p.sort, 2
$$;

-- Shares a space by email. Only for the owner.
create function app.share_space(p_space uuid, p_email text, p_role text) returns text
language plpgsql security definer set search_path = pg_catalog, public
as $$
declare
  v_user uuid;
begin
  if app.space_role(p_space) is distinct from 'owner' then
    raise exception 'only the owner can share a space' using errcode = '42501';
  end if;
  -- An address the provider vouches for goes first, so that nobody can receive someone
  -- else's invitation by putting their address on an account
  select id into v_user from users where lower(email) = lower(trim(p_email))
  order by email_verified desc, created_at limit 1;
  if v_user is null then return 'not_found'; end if;
  if v_user = app.user_id() then return 'yourself'; end if;
  insert into space_members (space_id, user_id, role) values (p_space, v_user, p_role)
  on conflict (space_id, user_id) do update set role = excluded.role;
  return 'shared';
end $$;

-- Hands over a space to one of its members. The old owner stays as admin.
create function app.transfer_space(p_space uuid, p_user uuid) returns boolean
language plpgsql security definer set search_path = pg_catalog, public
as $$
begin
  perform 1 from spaces where id = p_space for update;
  if app.space_role(p_space) is distinct from 'owner' then
    raise exception 'only the owner can hand over a space' using errcode = '42501';
  end if;
  delete from space_members where space_id = p_space and user_id = p_user;
  if not found then return false; end if;
  update spaces set owner_id = p_user where id = p_space;
  insert into space_members (space_id, user_id, role) values (p_space, app.user_id(), 'admin');
  return true;
end $$;

-- For the cleanup job, which runs without a user
create function app.delete_loose_images(p_older_than interval) returns setof uuid
language sql security definer set search_path = pg_catalog, public
as $$
  delete from images
  where space_id is null and box_id is null and created_at < now() - greatest(p_older_than, interval '1 hour')
  returning id
$$;

create function app.existing_images(p_ids uuid[]) returns setof uuid
language sql stable security definer set search_path = pg_catalog, public
as $$ select id from images where id = any (p_ids) $$;

grant execute on all functions in schema app to storage_manager_app;
revoke execute on function app.set_modified_at() from storage_manager_app;
