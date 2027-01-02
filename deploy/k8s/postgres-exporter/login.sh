#!/bin/bash
# Creates or updates the login "monitoring", which can read statistics but no data.
set -euo pipefail

until pg_isready -q; do sleep 2; done
MONITORING_PASSWORD=$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')
export MONITORING_PASSWORD

psql -qX -v ON_ERROR_STOP=1 <<'SQL'
\getenv password MONITORING_PASSWORD
select 'create role monitoring' where not exists (select 1 from pg_roles where rolname = 'monitoring') \gexec
alter role monitoring login nosuperuser nocreatedb nocreaterole nobypassrls connection limit 5 password :'password';
grant pg_monitor to monitoring;
-- Which queries take time. Without the values in them. In a schema of its own, as the app's tables are
-- closed to other logins, and with its functions opened, as new ones are closed too (0001_initial.sql).
create schema if not exists monitoring;
create extension if not exists pg_stat_statements schema monitoring;
grant usage on schema monitoring to monitoring;
grant execute on function monitoring.pg_stat_statements(boolean), monitoring.pg_stat_statements_info() to monitoring;
alter role monitoring set search_path = monitoring;
SQL
(umask 077 && printf %s "$MONITORING_PASSWORD" > /password/password)
