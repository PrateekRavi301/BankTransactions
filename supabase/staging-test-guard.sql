-- Run only on the dedicated staging project, after replacing the project-ref
-- placeholder below with that staging project's ref. Do not run in production.
create table if not exists public.staging_test_guard (
    guard_key text primary key check (guard_key = 'staging-ci'),
    project_ref text not null,
    enabled boolean not null default false
);

alter table public.staging_test_guard enable row level security;

revoke all on table public.staging_test_guard from anon, authenticated;
grant select on table public.staging_test_guard to anon, authenticated;

drop policy if exists "Allow reading staging test guard" on public.staging_test_guard;
create policy "Allow reading staging test guard"
    on public.staging_test_guard for select to anon, authenticated
    using (enabled);

insert into public.staging_test_guard (guard_key, project_ref, enabled)
values ('staging-ci', 'REPLACE_WITH_STAGING_PROJECT_REF', true)
on conflict (guard_key) do update
set project_ref = excluded.project_ref,
    enabled = excluded.enabled;
