# Backup and restore

This workflow runs from the host and adds no container or Compose service. It covers the PostgreSQL database and the `page_files` volume, and writes one encrypted archive for each. Both are streamed directly through `age`; plaintext contents are not written to the host. Install Docker Compose and [`age`](https://age-encryption.org/) on the host first. Backups are encrypted, but keep the private age identity separately protected: anyone with it and an archive can read the household's data.

1. Generate an age identity and keep its private key in a protected location:

   ```powershell
   age-keygen -o "$HOME/household-hub-backup-identity.txt"
   ```

2. Start the existing Compose stack and create a backup using the `# public key:` recipient printed by `age-keygen`:

   ```powershell
   python scripts/db_backup.py backup --recipient age1...
   ```

   The default output is a timestamped `.dump.age` file in `backups/`, with the page files beside it in a matching `.files.tar.age` file. Supply `--output PATH` to choose another location for both. Keep the two together: restore looks for the second one by name. The app can keep running: contents of files removed during a backup are deleted after it finishes. Copy both encrypted archives to separate, protected storage. This script does not do that or delete old backups. Use `offsite_backup.py` for a daily job that does both, as described in [Operations](../docs/security/operations.md#backups).

3. For restore, stop the application to prevent writes, leave the database running, then decrypt and restore using the protected identity. The explicit confirmation flag is required because restore replaces matching database contents and all page files:

   ```powershell
   docker compose -f compose.yaml stop app
   python scripts/db_backup.py restore backups/household-hub-YYYYMMDDTHHMMSSZ.dump.age --identity "$HOME/household-hub-backup-identity.txt" --confirm
   docker compose -f compose.yaml start app
   ```

   Page files are unpacked and checked before anything is replaced, so the volume needs enough free space for a second copy during a restore. If the files archive is missing, the restore stops. Add `--database-only` to restore just the database and leave the current page files unchanged. Restore an archive with the same app version that made it, then apply newer migrations.

A successful script exit confirms `age` and `pg_dump`/`pg_restore` exited successfully; it does not by itself verify application-level recovery. Periodically restore into a disposable environment and verify the restored application data. Compose file-backed database credentials remain host files under `secrets/`; this workflow does not back up or encrypt them. Docker volumes and backup storage are not encrypted by this script.

## Database roles and existing installations

`secrets/db_password.txt` is the PostgreSQL bootstrap/admin password. `secrets/db_app_password.txt` is the restricted application login password. Generate both with `Initialize-LocalSecrets.ps1` before bringing up the stack. Fresh PostgreSQL volumes create `householdhub_app` and install the authentication, household-account, task, recurrence, occurrence-event history, knowledge page, page file, audit log, calendar, and routine schemas during first initialization. For an existing volume, use `Initialize-AuthSchema.ps1` to apply migrations `001` through `005`, then `007` through `011`, in order after the database roles are ready; the app detects them without a restart. The script is repeatable and preserves existing users, sessions, and task data.

For an existing volume, keep its current `db_password.txt`, generate the new app password, start the database, and run `Initialize-DatabaseRoles.ps1`. The operation is repeatable and updates the runtime role's password and grants. It does not recreate, delete, or migrate the data volume. Restart the app after it completes. The app role has no database or role administration privileges and cannot create schema objects; future schema migrations must use a separately controlled administrative process. The DB container retains the bootstrap secret because the official PostgreSQL image requires it for initialization and administrative recovery; the app container never receives it.

## Recovery exercise

Run `python scripts/restore_drill.py ARCHIVE --identity KEY`. It restores into a temporary copy under its own project name, with no network access, checks the accounts, records, and page files as the app's own database role sees them, starts the app, and removes the copy. The real installation keeps running. Do not use `down -v` against a live household installation. CI exercises the backup/restore stream with a disposable database and verifies the restored marker, page files, and runtime-role access. It also runs the drill.

## Other scripts

- `security_check.py` checks a running deployment and its public address. See [Before going public](../docs/security/go-live.md).
- `Rotate-DatabasePasswords.ps1` replaces both database passwords and restarts the app.
- `build_record.py` runs in CI and records what the images were built from.
