#!/bin/sh
# Creates this installation's passwords and push key the first time, and keeps the existing ones afterwards.
# /secrets/database is mounted only by the database and the database update. /secrets/app is mounted only by the app.
set -eu
umask 077

APP_USER=1654 # The app account in the .NET runtime image.
database=/secrets/database
app=/secrets/app

# Writes standard input to a file that only the given user can read, without ever leaving a half-written file.
save() {
    cat >"$1.new"
    test -s "$1.new"
    chown "$2" "$1.new"
    chmod 0400 "$1.new"
    mv "$1.new" "$1"
}

chmod 0755 "$database" "$app"

for name in db_password db_app_password; do
    if [ ! -s "$database/$name" ]; then
        openssl rand -base64 48 | tr -d '\n' | save "$database/$name" postgres:postgres
        echo "Created $name."
    fi
done
save "$app/db_app_password" "$APP_USER:$APP_USER" <"$database/db_app_password"

if [ -n "${PUSH_CONTACT:-}" ]; then
    case "$PUSH_CONTACT" in
        *[[:space:]]*)
            echo "PUSH_CONTACT must not contain spaces." >&2; exit 1
            ;;
        mailto:?*@?* | https://?*) ;;
        *)
            echo "PUSH_CONTACT must look like mailto:you@example.com or start with https://." >&2; exit 1
            ;;
    esac
    if [ -s "$app/push_key" ]; then
        key=$(sed -n 2p "$app/push_key")
    else
        key=$(openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 | openssl pkcs8 -topk8 -nocrypt -outform DER | base64 -w0)
        echo "Created the push key."
    fi
    test -n "$key"
    printf '%s\n%s\n' "$PUSH_CONTACT" "$key" | save "$app/push_key" "$APP_USER:$APP_USER"
fi

echo "Passwords and keys are ready."
