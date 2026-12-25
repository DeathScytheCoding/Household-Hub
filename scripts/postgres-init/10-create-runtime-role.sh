#!/bin/sh
# Creates the app's restricted database role when the database is first set up.
set -eu

DB_APP_PASSWORD="$(cat /run/secrets/db_app_password)"
export DB_APP_PASSWORD
psql --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" --set=ON_ERROR_STOP=1 \
    --file=/docker-entrypoint-initdb.d/10-create-runtime-role.sql.template
unset DB_APP_PASSWORD
