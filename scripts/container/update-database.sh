#!/bin/sh
# Creates or updates the app's database role and tables. Safe to run on every start.
set -eu

PGPASSWORD="$(cat /secrets/database/db_password)"
DB_APP_PASSWORD="$(cat /secrets/database/db_app_password)"
export PGPASSWORD DB_APP_PASSWORD
export PGHOST=db PGUSER=householdhub PGDATABASE=householdhub PGOPTIONS='-c client_min_messages=warning'

run() {
    psql --no-psqlrc --quiet --set=ON_ERROR_STOP=1 --file="$1" > /dev/null
}

run /usr/local/share/household-hub/runtime-role.sql
for migration in /usr/local/share/household-hub/migrations/*.sql; do
    echo "Applying $(basename "$migration")"
    run "$migration"
done
echo "The database is up to date."
