# Before Household Hub goes on the public internet

These steps need your server, accounts, or home network, so no test in this repository can do them. Do them in order. Household Hub is not approved for the public internet until every box is checked.

Run commands from the repository folder. Python 3.11 or newer, Docker, and `age` must be installed on the server.

## 1. Deploy the reviewed version

- [ ] Check out `main`, and confirm that **Security checks** passed for that commit on GitHub.
- [ ] Set `TRUSTED_PROXY_IPS` to the reverse proxy container's fixed address and `PROXY_NETWORK` to its network, as described in the [Reverse proxy deployment](../self-hosting.md#reverse-proxy-deployment). Do not use the development or LAN overlay.
- [ ] On Linux, run `chmod 700 secrets`.
- [ ] Build, update the database, and start:

  ```powershell
  $env:SOURCE_REVISION = git rev-parse HEAD
  docker compose -f compose.yaml build
  docker compose -f compose.yaml up -d db
  ./scripts/Initialize-AuthSchema.ps1
  docker compose -f compose.yaml up -d
  ```

  If you use push notifications, add `-f compose.push.yaml` after `-f compose.yaml` in the last command.

- [ ] On a new installation, create the first administrator. The form asks for a setup code, which is in `docker compose logs app`.

## 2. Test network isolation from the server

- [ ] Pick a device on the home network that is on and has a web page, such as the router. Then run:

  ```powershell
  python scripts/security_check.py deployment --lan 192.168.1.1:80 --report security-reports/deployment.md
  ```

- [ ] Fix every `FAIL`. Read each `REVIEW` and decide whether it is acceptable.

The app container needs firewall rules on the server, because it shares a network with the reverse proxy and that network has a way out. Block the app's address from `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `100.64.0.0/10`, and `169.254.0.0/16`, except its own two Docker networks. Allow HTTPS to the internet only if you use push notifications. If you use an ntfy server on the home network, allow its address and port too, and nothing else there. On Linux, forwarded container traffic is filtered in the `DOCKER-USER` chain, not by ordinary host rules. The server's own ports are the other way round: containers reach SSH and other services on the server unless its ordinary incoming rules block both Docker networks. Restart Docker once and run the check again, because rules can be lost then.

## 3. Test from another device at home

- [ ] From a laptop on the home network, confirm that `http://SERVER:8080`, `http://SERVER:8081`, and port `5432` on the server do not answer.

## 4. Test the public address

- [ ] From outside the home network, such as a laptop on a phone hotspot, run:

  ```powershell
  python scripts/security_check.py public https://YOUR-ADDRESS --report security-reports/public.md
  ```

- [ ] Sign in with a wrong password 11 times within a minute. The last attempt should say **Too many requests**. Then sign in from home straight away. It should work, which shows that visitors are limited separately.
- [ ] As administrator, open **View sign-in and administrator activity**. The failed attempts should show the hotspot's address, not the proxy's.

## 5. Prove that a backup can be restored

- [ ] Set up the daily off-site copy, as described in [Operations](operations.md#backups).
- [ ] Put one copy of the recovery key somewhere that is not on the server and not beside the backups, such as a password manager.
- [ ] Take a backup from the off-site copy, not from the server's `backups` folder, and restore it with the key you stored:

  ```powershell
  python scripts/restore_drill.py PATH/household-hub-DATE.dump.age --identity PATH/household-hub-backup-identity.txt
  ```

- [ ] Compare the counts it prints with the real app.

## 6. Approve

- [ ] Read the newest security review, currently [24 December 2026](review-2026-12-24.md). Confirm that nothing critical or high is open, and that you accept the listed risks and the lack of an independent penetration test.
- [ ] Record the results below, and update SEC-02, SEC-03, and SEC-08 in the [board](../scrum/KANBAN.md).

| Date | Version (commit) | Deployment check | Public check | Restore drill | Approved by |
|---|---|---|---|---|---|
| | | | | | |
