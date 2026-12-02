# Sprint Plan: Security Foundation A Completion

## Assessment

The repository is an intentionally minimal Docker foundation. It has no product modules yet, which matches the design spec's requirement to finish Security Foundation A before functional development. The current implementation already covers the app and PostgreSQL containers, non-root application execution, dropped app capabilities, no-new-privileges, a read-only app filesystem, resource limits, separate proxy/backend networks, a non-published database, health checks, persistent storage, a local secrets initializer, and an encrypted host-side backup/restore workflow. CI validates Compose, tests the backup workflow and app integration, and scans secrets, dependencies, and container images.

The next sprint should close the highest-impact deployment gaps before authentication or product features begin. In particular, the app currently connects as the PostgreSQL bootstrap/database owner, so database least privilege is not met. The backup guide also explicitly leaves restoration verification as an operator exercise, and public proxy/host firewall/egress controls are external deployment tasks that need concrete verification guidance. The security spec's later application, assurance, and public-exposure milestones remain future work and should not be represented as complete.

## Sprint goal

Advance Security Foundation A by separating the runtime database identity from database administration, documenting and automating the checks that can be performed in this repository, and clearly recording host/proxy controls that remain deployment-specific. Do not start functional modules until the A-level deployment boundary is verified.

## Proposed work

1. **Database least privilege**
   - Introduce a controlled initialization/migration path that creates the application schema and a restricted runtime role.
   - Configure the app to use only that runtime role; keep bootstrap credentials out of normal app execution.
   - Document credential rotation and behavior for existing volumes, where initialization scripts do not rerun automatically.
2. **Deployment boundary verification**
   - Add repeatable checks for Compose network membership, exposed ports, privilege settings, and app identity.
   - Document the operator checks for reverse-proxy HTTPS/trusted forwarding, host firewall rules, and container egress/LAN isolation that cannot be proven by static Compose validation alone.
3. **Recovery readiness**
   - Add a disposable-environment restore exercise to CI or a repeatable documented procedure, including a meaningful post-restore check.
   - Keep backup encryption, off-host retention, and recovery-key handling explicit.
4. **Acceptance mapping**
   - Map each Security Foundation A acceptance item to an automated check, documented operator check, or remaining external prerequisite. Do not imply public-deployment approval from a passing CI run.

## Implementation delivered on this branch

- Split the PostgreSQL bootstrap credential from the `householdhub_app` runtime password. Fresh volumes provision the runtime role; `Initialize-DatabaseRoles.ps1` upgrades existing volumes without deleting data.
- Restricted the runtime role to connect, use the application schema, and perform DML on admin-created tables. It cannot create schema objects or administer roles/databases.
- Added Compose boundary validation and live CI assertions for the app UID, database exposure/network placement, and runtime role attributes/privileges.
- Added an encrypted CI backup/restore round trip that checks a restored record through the runtime role; restore now retains database grants.
- Added [SECURITY-FOUNDATION-A-CHECKLIST.md](SECURITY-FOUNDATION-A-CHECKLIST.md) and documented host/proxy/network checks that remain operator work.

The target-host proxy, firewall, egress, public/LAN isolation, and off-host backup recovery checks remain incomplete until they are run in the actual deployment environment.

## Acceptance criteria

- Normal app connections use a non-superuser runtime database role with only the permissions required by the application.
- A fresh installation and the documented upgrade path both provision usable, separate credentials without silently granting runtime owner privileges.
- CI or documented commands verify database isolation, published ports, network membership, non-root execution, dropped capabilities, no-new-privileges, read-only root filesystem, resource limits, and persistent storage.
- An encrypted backup can be restored into a disposable database and the restored state is checked beyond command exit codes.
- Reverse-proxy, HTTPS, host-firewall, egress, and LAN-isolation prerequisites have explicit operator verification steps and are marked incomplete until run on the target host.
- Existing checks remain green; no product feature work is pulled into this sprint.

## Out of scope

Authentication and authorization (Security Foundation B), a complete CI security assurance pipeline (Foundation C), public-deployment sign-off (Foundation D), and all product modules. Those should be planned after the infrastructure boundary has credible evidence.

## Risks and dependencies

- PostgreSQL initialization is volume-sensitive: existing installations need an explicit, safe migration path rather than relying on first-boot scripts.
- Docker networking and host firewall behavior vary by host platform; repository checks cannot replace testing on the deployment host and from an unrelated LAN/container.
- Public exposure remains prohibited by the security spec until all Foundation D criteria are verified.
