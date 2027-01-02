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
-- Which queries take time. Without the values in them.
create extension if not exists pg_stat_statements;
SQL
(umask 077 && printf %s "$MONITORING_PASSWORD" > /password/password)
