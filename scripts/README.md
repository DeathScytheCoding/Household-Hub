# PostgreSQL backup and restore

This workflow runs from the host and adds no container or Compose service. It streams a PostgreSQL custom-format dump directly through `age`; plaintext dump contents are not written to disk. Install Docker Compose and [`age`](https://age-encryption.org/) on the host first. Backups are encrypted, but keep the private age identity separately protected: anyone with it and an archive can read the database.

1. Generate an age identity and keep its private key in a protected location:

   ```powershell
   age-keygen -o "$HOME/household-hub-backup-identity.txt"
   ```

2. Start the existing Compose stack and create a backup using the `# public key:` recipient printed by `age-keygen`:

   ```powershell
   python scripts/db_backup.py backup --recipient age1...
   ```

   The default output is a timestamped `.dump.age` file in `backups/`. Supply `--output PATH` to choose another location. Copy the encrypted archive to separate, protected storage and apply an explicit retention policy; this script deliberately does not delete old backups or provide off-host storage.

3. For restore, stop the application to prevent writes, leave the database running, then decrypt and restore using the protected identity. The explicit confirmation flag is required because restore replaces matching database contents:

   ```powershell
   docker compose -f compose.yaml stop app
   python scripts/db_backup.py restore backups/household-hub-YYYYMMDDTHHMMSSZ.dump.age --identity "$HOME/household-hub-backup-identity.txt" --confirm
   docker compose -f compose.yaml start app
   ```

A successful script exit confirms `age` and `pg_dump`/`pg_restore` exited successfully; it does not by itself verify application-level recovery. Periodically restore into a disposable environment and verify the restored application data. Compose file-backed database credentials remain host files under `secrets/`; this workflow does not back up or encrypt them. Docker volumes and backup storage are not encrypted by this script.
