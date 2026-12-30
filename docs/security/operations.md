# Operating Household Hub safely

## Backups

The daily job makes an encrypted backup, copies it to another place, checks the copy, and removes old ones. By default it keeps the newest backup from each of the last 14 days, 8 weeks, and 12 months that have one. The newest backup is never removed.

1. Create a key once, and move the private file off the server. Only the `age1...` public key stays there, so someone who breaks into the server cannot read old backups. Without the private file, no backup can be restored.

   ```powershell
   age-keygen -o household-hub-backup-identity.txt
   ```

2. Create a folder on another drive, a network share, or a folder that a cloud storage program synchronizes. Then try the job:

   ```powershell
   python scripts/offsite_backup.py run --recipient age1... --to E:/household-hub-backups
   ```

   Add `--synced-folder` when the folder is on the server's own disk and another program copies it elsewhere. A synchronized folder also synchronizes deletions, so choose a service that keeps deleted files for a while.

3. Run the same command every night with Task Scheduler or cron, under an account that may use Docker. The job fails if the drive is not connected.
4. Once a month, check that the copies are recent and undamaged:

   ```powershell
   python scripts/offsite_backup.py verify E:/household-hub-backups
   ```

5. Every three months, and before any large upgrade, run the restore drill in [Before going public](go-live.md#5-prove-that-a-backup-can-be-restored).

The files in `secrets/` are not in the backup. A new installation makes its own passwords, and a restore does not need the old ones. If you use push notifications, keep a private copy of `push_key.txt`, or every device has to be turned on again.

## Updates

| What | How often | How |
|---|---|---|
| Server operating system, Docker, and reverse proxy | Turn on automatic security updates, or check weekly | The system's own updater |
| Household Hub, its base images, and packages | Monthly, or at once for a critical fix | Merge the Dependabot pull requests that pass every check, then deploy |

CI also scans `main` on the 1st of every month. A failed run means a new vulnerability was published in something already in use.

To deploy an update:

1. Run the backup job, and note the current version with `git rev-parse HEAD`.
2. Pull `main`, and confirm that **Security checks** passed for it.
3. Follow [Deploy the reviewed version](go-live.md#1-deploy-the-reviewed-version), then run `python scripts/security_check.py deployment --lan ...` again.

To go back, check out the noted version and restore the backup made in step 1, because an older app may not understand a newer database.

## Replacing passwords and keys

| Secret | How to replace it | What it affects |
|---|---|---|
| Both database passwords | `./scripts/Rotate-DatabasePasswords.ps1` | About a minute offline. Nobody is signed out. |
| A member's password | The member opens **Account → Change password** | Signs out that member's other devices |
| A lost or stolen phone or computer | The member opens **Account → Sign out all devices** on another device | Signs out every device of that member |
| Lost administrator password | `./scripts/Reopen-FirstAdminSetup.ps1`, then the setup code from `docker compose logs app` | Locks the old administrator account |
| Everyone's sign-in | `docker compose exec db psql -U householdhub -d householdhub -c "DELETE FROM householdhub.sessions"` | Everyone signs in again |
| Backup key | Make a new key, use its public key in the daily job, and keep the old private file as long as you keep backups made with it | New backups only |
| Push notification key | `./scripts/New-PushKey.ps1 -Contact mailto:YOU -Force`, then start the app again with `compose.push.yaml` | Every device has to be turned on again |
| ntfy access token | Revoke it in ntfy, then enter a new one under **Household accounts → Set up notifications through ntfy** | ntfy messages fail until the new one is saved. The token is stored in the database and its backups |

Sessions are random codes, and the database holds only their hashes.

## If something goes wrong

Act in this order. Restarting a container does not remove someone who has got further than the container.

1. **Cut it off.** Stop public access at the reverse proxy, or run `docker compose -f compose.yaml stop app`. If the server itself may be affected, disconnect it from the network but leave it on.
2. **Keep the evidence.** Do this before you rebuild anything:

   ```powershell
   docker compose -f compose.yaml logs --no-color --timestamps > incident-logs.txt
   docker compose -f compose.yaml exec -T db psql -U householdhub -d householdhub --csv -c "SELECT * FROM householdhub.audit_events ORDER BY id" > incident-activity.csv
   ```

   Also save the reverse proxy's logs. Container logs keep only the newest 50 MB.
3. **Find out what was reached.** Check the activity log for sign-ins at unknown addresses, new invitations, and removed accounts.
4. **Fix it**, using the table below.
5. **Return to service.** Run both parts of `scripts/security_check.py`, then watch the activity log for a few days.

| What happened | What to do |
|---|---|
| A member's account was used by someone else | Sign out everyone, have the member change the password on a clean device, and check what the account changed. Everything shared was visible to it. Under **Notifications**, remove devices the member does not recognize, because signing out does not remove them. |
| The administrator account was used by someone else | Stop the app. Run the lost administrator steps above, sign out everyone, then revoke invitations and remove accounts you do not recognize. |
| The app container was taken over | Treat all household data, the app's database password, and the push key as seen. Rebuild from a reviewed commit with `docker compose build --no-cache`, replace the database passwords and push key, sign out everyone, and have every member change their password. Restore a backup from before the break-in if data was changed. |
| A database password leaked | Replace both. The database is not reachable from outside, so also find out how it leaked. |
| A secret was committed to Git | Replace it at once. Removing it from the newest commit is not enough. |
| A harmful image or package was deployed | Same as a container takeover. Compare the image and its parts list with the build record from CI. |
| The server itself may be taken over | Do not clean it. Reinstall it, restore from an off-site backup made before the break-in, create new passwords, and change every other password that was stored on the server. |
