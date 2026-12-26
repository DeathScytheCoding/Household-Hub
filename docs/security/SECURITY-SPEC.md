Household Hub — Security-First Docker Foundation and Deployment Plan

1. Security Objectives

Security must be a foundational requirement of Household Hub, established before implementing the application’s functional modules.

The application will be self-hosted and externally accessible through a reverse proxy. It will contain personal information, household information, user accounts, schedules, and potentially sensitive documents.

The application must therefore be designed under the assumption that:

* It will be exposed to the public internet.
* Automated scanners and malicious actors will discover it.
* Application dependencies may contain vulnerabilities.
* A vulnerability in one component could eventually be exploited.
* Authentication credentials may be targeted.
* A compromised application process must not automatically grant access to the Docker host, other containers, or the household’s internal network.

Primary security goals

1. Prevent unauthorized access to household information.
2. Prevent privilege escalation from application containers to the Docker host.
3. Prevent application containers from accessing unrelated containers and internal network devices.
4. Prevent unauthorized access to the database and persistent storage.
5. Protect authentication credentials, sessions, and secrets.
6. Minimize the attack surface of every container.
7. Detect vulnerabilities and suspicious activity.
8. Support secure updates without introducing unverified software.
9. Provide reliable backups and recovery procedures.
10. Make secure configuration the default rather than relying on the administrator to remember individual hardening steps.

Security assurance

It is not possible to guarantee that software has zero vulnerabilities. The project should instead establish measurable security requirements, automated testing, regular review, and layered defenses.

A successful security design must limit the impact of a compromise rather than relying on the assumption that compromise will never happen.

⸻

2. Security Standards and References

Use the following references as the foundation of the security implementation.

Reference	Purpose
OWASP ASVS 5.0.0, Level 2	Application security verification requirements
OWASP Cheat Sheet Series	Secure implementation guidance
CIS Docker Benchmark	Docker host and container hardening
NIST SP 800-190	Container security architecture and risk management
Docker Security Documentation	Docker runtime, namespaces, capabilities, and isolation
Docker Build Best Practices	Secure image construction
Docker Compose Security Documentation	Network isolation and secrets management

The project should maintain a security checklist mapping implemented controls to these standards.

OWASP ASVS Level 2 should be the initial application security target because the application stores household information and requires meaningful protection against common web application attacks.

Higher-assurance controls may be introduced as the application matures.

⸻

3. Initial Docker Architecture

3.1 Proposed container structure

Start with the smallest practical production deployment.

Initial containers:

1. Application server.
2. PostgreSQL database.

A background worker can be introduced as a separate container when scheduled processing and notification delivery are implemented.

The application and worker should use the same trusted application image but run as separate services with different permissions and network access.

Do not introduce Redis, additional databases, monitoring platforms, or other services unless a concrete requirement justifies them.

3.2 Container responsibilities

Application container

* Serves the web application and API.
* Handles authentication and authorization.
* Processes application requests.
* Connects to PostgreSQL.
* Does not have access to Docker administration.
* Does not have access to arbitrary host directories.
* Does not run as root.

Database container

* Runs PostgreSQL only.
* Stores application data.
* Accepts connections only from the application and authorized maintenance processes.
* Has no published host port.
* Has no public network connection.
* Does not expose its management interface externally.

Background worker, when introduced

* Processes scheduled tasks and notifications.
* Connects to PostgreSQL.
* Has no public-facing HTTP listener unless specifically required.
* Receives only the permissions and secrets needed for its jobs.
* Does not have access to the Docker socket.

3.3 Architectural diagram

                     PUBLIC INTERNET
                            |
                            |
                    HTTPS / TLS
                            |
                            v
                  EXISTING REVERSE PROXY
                            |
                            |
                 Dedicated proxy network
                            |
                            v
                 HOUSEHOLD HUB APPLICATION
                            |
                            |
                 Private backend network
                            |
                            v
                       POSTGRESQL
                            |
                            v
                    Persistent volume

The reverse proxy is responsible for public ingress.

The application should not independently publish a public port or bypass the reverse proxy.

The database must never be reachable through the reverse proxy or from the public internet.

⸻

4. Network Isolation — Critical Requirement

Network isolation is one of the most important security requirements for this deployment.

A compromised application should not automatically gain access to the household’s internal network, other Docker services, or the Docker host.

4.1 Dedicated Docker networks

Use separate networks for different trust boundaries.

Proxy network

* Dedicated Docker network shared with the existing reverse proxy.
* Contains only the application service and reverse proxy.
* Allows the reverse proxy to reach the application.
* Must not include the database.

Private backend network

* Dedicated to Household Hub.
* Marked as an internal Docker network.
* Contains the application, database, and worker.
* Used for application-to-database communication.
* Must not be shared with unrelated applications.

Example:

networks:
  proxy:
    external: true
    name: household-proxy
  backend:
    internal: true

The external proxy network name should be configured to match the existing reverse proxy’s actual network.

4.2 Service network assignments

Service	Proxy network	Backend network
Reverse proxy	Yes	No
Application	Yes	Yes
PostgreSQL	No	Yes
Background worker	No	Yes

The application is the only service that needs to communicate with both networks.

The database must never join the proxy network.

4.3 No host networking

Never use:

network_mode: host

Host networking bypasses normal network isolation and exposes the host’s network stack to the container.

There is no expected Household Hub requirement that justifies host networking.

4.4 No Docker socket access

Never mount:

/var/run/docker.sock

into any application, worker, or database container.

Access to the Docker socket can effectively grant control over the Docker host, including the ability to create privileged containers and mount host filesystems.

The application must not have the ability to create, modify, stop, or inspect arbitrary Docker containers.

4.5 Internal network access restrictions

Important distinction: Docker’s internal network setting isolates the backend network, but it does not automatically prevent an application container attached to another network from accessing every other network reachable through the host.

A container with outbound connectivity may still be able to attempt connections to:

* Household LAN devices.
* Router administration interfaces.
* Other services on the Docker host.
* Internal network addresses.
* Other reachable private subnets.

Therefore, Docker network separation alone is insufficient.

Implement host-level firewall restrictions for the application container’s network and other container subnets.

At minimum:

* Block container-originated connections to household LAN subnets.
* Block access to host management services.
* Block access to unrelated private subnets.
* Block access to other Docker networks unless explicitly permitted.
* Allow only the application-specific connections required for normal operation.

Use explicit allowlisting for required outbound destinations.

Because Docker manages its own networking and firewall rules, firewall implementation must account for Docker’s packet-filtering behavior. Do not assume that ordinary host firewall rules automatically restrict forwarded container traffic.

Document and test the firewall rules after Docker restarts and network recreation.

4.6 Outbound connectivity

The initial application should have no unnecessary internet access.

Possible future outbound requirements include:

* Push notification delivery.
* Email delivery.
* External API integrations.
* Time synchronization, if required by the host.

These should be introduced as explicit requirements.

The database should have no general outbound connectivity.

The worker should receive only the outbound access necessary for the services it uses.

Do not provide unrestricted access to arbitrary internal or external destinations merely because an application feature might eventually need it.

4.7 Network security acceptance tests

The deployment must demonstrate that:

* The application can reach PostgreSQL.
* The reverse proxy can reach the application.
* The reverse proxy cannot directly reach PostgreSQL.
* A public internet client cannot reach PostgreSQL.
* An unrelated Docker container cannot reach PostgreSQL.
* The application cannot reach unrelated household LAN devices.
* The application cannot access Docker administration interfaces.
* The application cannot access unrelated Docker services.
* Only explicitly permitted inbound and outbound connections work.

⸻

5. Container Hardening

Every container must run with the minimum privileges required to perform its intended function.

5.1 Non-root execution

Application processes must run as an unprivileged Linux user.

The application must not run as UID 0 inside its container.

The Dockerfile should explicitly create a dedicated application user and switch to it before the production image starts.

The database should use its image’s supported unprivileged execution model.

Do not solve filesystem permission problems by running containers as root.

5.2 Drop Linux capabilities

Use:

cap_drop:
  - ALL

Only add an individual capability if a documented application requirement proves it necessary.

The initial application, database, and worker should not need elevated Linux capabilities.

5.3 Prevent privilege escalation

Use:

security_opt:
  - no-new-privileges:true

This prevents processes from gaining additional privileges through mechanisms such as setuid executables.

5.4 Read-only container filesystem

Use:

read_only: true

The application should not be able to modify its own image filesystem during normal operation.

Provide explicitly writable locations only where necessary.

For example:

tmpfs:
  - /tmp

Persistent application data must use dedicated volumes or explicitly mounted storage paths.

Do not make the entire container writable simply because one component needs temporary storage.

5.5 Seccomp

Retain Docker’s default seccomp profile.

Do not disable seccomp with an unconfined security profile.

The default profile restricts access to selected system calls and provides a useful security boundary.

Only introduce a custom profile if application requirements demand it and the resulting profile has been tested.

5.6 AppArmor or SELinux

Use the host’s supported mandatory access control system.

* Keep Docker’s default AppArmor profile enabled where available.
* Use SELinux enforcement where the host supports it.
* Avoid disabling these controls to resolve deployment problems.

5.7 Resource limits

Every container should have reasonable resource limits.

Configure:

* Memory limits.
* CPU limits where appropriate.
* Process count limits.
* File descriptor limits where appropriate.
* Storage limits where supported.

This reduces the impact of runaway processes and denial-of-service conditions.

The application must also implement request size, upload size, and execution limits.

5.8 No unnecessary tools

Production images should not contain unnecessary:

* Shell utilities.
* Compilers.
* Package managers.
* Debugging tools.
* Development dependencies.
* SSH servers.
* Administrative utilities.

Use a separate development image or development stage when these tools are needed.

⸻

6. Secure Docker Image Construction

6.1 Minimal base images

Choose a reputable, maintained base image.

Prefer a minimal distribution or suitable hardened image that supports the application’s runtime requirements.

Do not select an image solely because it is small. Maintainability, security updates, and compatibility are also important.

6.2 Multi-stage builds

Use multi-stage Docker builds.

Separate:

* Dependency installation.
* Compilation and asset generation.
* Testing.
* Production runtime.

The final production image should contain only the files and dependencies needed to run the application.

Do not include source-control history, development tools, test data, build caches, or unnecessary dependencies in the final image.

6.3 Pin image versions and digests

Do not use floating tags such as:

FROM node:latest

Use a specific supported version and pin the corresponding image digest for production builds.

Image updates should be deliberate, reviewed, and tested.

Digest pinning must not become an excuse to remain on outdated images. Automated update checks should identify when a pinned image needs updating.

6.4 Trusted image sources

Use official or otherwise independently verified upstream images.

Do not use random community images or images of unknown origin.

Verify:

* Image publisher.
* Repository ownership.
* Image provenance.
* Version history.
* Vulnerability status.
* Available signatures or attestations.

6.5 Docker build hygiene

Create a strict .dockerignore.

Exclude at minimum:

* .git
* .env files.
* Secret files.
* Private keys.
* Database files.
* Local backups.
* Runtime logs.
* Local uploads.
* Development dependencies.
* Temporary files.

Never copy production secrets into the build context.

Never place passwords, API keys, private keys, or tokens in Dockerfile instructions, image layers, build arguments, or committed configuration.

6.6 Image immutability

Production containers should be replaceable.

Application state must be stored outside the container image.

Do not modify running containers manually to apply permanent configuration changes.

Build a new image, test it, and deploy it.

⸻

7. Secrets Management

Secrets must be treated as sensitive data.

Examples:

* PostgreSQL passwords.
* Application signing keys.
* Session encryption keys.
* Email credentials.
* Push notification credentials.
* External API keys.

7.1 Docker Compose secrets

Use Docker Compose secrets where practical.

Mount secrets only into services that need them.

For example:

* PostgreSQL receives its database credentials.
* The application receives its database connection credentials and application signing secret.
* The worker receives only the secrets needed for its jobs.

Secrets should be read from files under /run/secrets/ rather than embedded in application configuration.

7.2 File permissions

Secret files on the host must:

* Be excluded from version control.
* Be readable only by the appropriate administrator.
* Have restrictive filesystem permissions.
* Be stored outside publicly accessible directories.
* Be included in secure backup procedures when necessary.

Compose file-backed secrets are mounted files, not a full encrypted secrets vault. Protect the underlying host files and understand the storage and backup implications.

7.3 Secret generation

Generate cryptographically random secrets.

Never use:

* Default passwords.
* Predictable signing keys.
* Hardcoded credentials.
* Shared example secrets.
* Secrets committed to Git.

The application should refuse to start in production if required secrets are missing or obviously insecure.

Do not silently fall back to development credentials.

7.4 Secret rotation

Document a process for rotating:

* Database credentials.
* Application signing keys.
* Session secrets.
* External API credentials.

Rotation should include appropriate session invalidation and service restarts.

⸻

8. Application Security Foundation

Container hardening cannot compensate for an insecure web application.

The initial application must include secure authentication, authorization, session management, and request handling before additional modules are developed.

8.1 Authentication

Requirements:

* Secure password hashing using Argon2id or another appropriately configured modern password-hashing algorithm.
* Unique salts.
* No plaintext password storage.
* No reversible password storage.
* Login rate limiting.
* Protection against credential stuffing.
* Secure password reset workflows.
* Secure account recovery.
* Session invalidation after password changes.
* Generic login failure messages that do not disclose whether an account exists.

Use sufficiently strong password requirements without relying on arbitrary complexity rules as the primary security control.

Multi-factor authentication (TOTP or passkeys/WebAuthn) is a possible future feature. It is deferred from the MVP and is not a current release requirement.

8.2 Account creation

Do not allow unrestricted public registration by default.

Initial deployment should use:

* Administrator-controlled account creation.
* Invitation-based registration.
* No public account enumeration.
* No default administrator password.

The initial administrator should be created through a deliberate first-run setup process.

That setup process must become unavailable after successful initialization.

Never leave a public setup endpoint capable of creating another administrator.

8.3 Authorization

Authorization must be enforced by the backend.

Never rely on frontend visibility controls to protect private information.

Every operation involving personal or shared content must validate:

* Authenticated user.
* Resource ownership.
* Visibility.
* User role.
* Assignment permissions.
* Requested operation.

A user must not be able to access another user’s personal records by changing an ID in an API request.

Use centralized authorization logic rather than implementing permissions independently in every module.

When an account is removed, deny its login and revoke its sessions immediately. Deny everyone access to its personal content during the configurable recovery window, including administrators. Restore access to that content only if the account is restored within the window; delete the personal content after expiry. Shared content must remain accessible to authorized household members through removal and expiry. Enforce these rules in every content module, including attachments and downloads.

When deployed behind a reverse proxy, configure the application to accept `X-Forwarded-For` and `X-Forwarded-Proto` only from explicitly trusted proxy IPs or CIDRs. Keep the forwarding hop limit bounded and do not consume forwarded host headers unless there is a separately validated requirement. Use the trusted forwarded client IP for authentication throttling.

8.4 Administrator protection

Administrators have elevated capabilities.

Implement:

* Strong session controls.
* Audit logging of administrative actions.
* Explicit confirmation for destructive operations.
* Protection against unauthorized role changes.
* Reauthentication for particularly sensitive actions.

Avoid using administrator accounts for ordinary everyday browsing where practical.

8.5 Session management

Use secure server-managed sessions.

Session cookies should include:

* HttpOnly.
* Secure.
* Appropriate SameSite policy.
* Narrow cookie scope.

Additional requirements:

* Rotate session identifiers after authentication and privilege changes.
* Expire inactive sessions.
* Support logout from all devices.
* Invalidate sessions after password resets.
* Prevent session tokens from appearing in URLs.
* Protect against session fixation.
* Store session state securely.

Prefer server-side session storage rather than long-lived browser-held authentication tokens.

8.6 CSRF protection

Implement CSRF protection for state-changing requests when using cookie-based authentication.

Validate request origins where appropriate.

Do not treat SameSite cookies as the only CSRF defense.

8.7 API security

All API endpoints must:

* Require authentication where appropriate.
* Enforce authorization.
* Validate request methods.
* Validate input types and lengths.
* Reject unexpected fields where practical.
* Apply rate limits.
* Return safe error messages.
* Avoid disclosing internal stack traces.
* Avoid exposing database queries or filesystem paths.

Use strict request validation and centralized error handling.

8.8 Input validation and injection prevention

Use parameterized database queries or a properly configured ORM.

Never construct SQL queries by concatenating untrusted input.

Validate and safely encode:

* User-provided text.
* Search queries.
* Rich-text content.
* URLs.
* File names.
* API parameters.
* Imported data.

Prevent:

* SQL injection.
* Cross-site scripting.
* Command injection.
* Path traversal.
* Server-side request forgery.
* Unsafe deserialization.

8.9 Browser security headers

Configure appropriate security headers, including:

* Content-Security-Policy.
* Strict-Transport-Security.
* X-Content-Type-Options.
* Referrer-Policy.
* Frame protection through CSP frame-ancestors.
* Appropriate Permissions-Policy.

Avoid overly permissive Content-Security-Policy directives such as unrestricted unsafe-inline and unsafe-eval unless there is a documented requirement and compensating protection.

8.10 File uploads

The knowledge base will eventually support images and attachments, making file handling an important attack surface.

Implement:

* Maximum upload sizes.
* Allowed file type lists.
* File signature verification rather than trusting extensions.
* Randomized server-side filenames.
* Path traversal protection.
* Safe storage outside executable application directories.
* No direct execution of uploaded content.
* Authorization checks for every download.
* Protection against malicious SVG and HTML uploads.
* Malware scanning where practical.

Uploaded files must not automatically become publicly accessible.

8.11 SSRF protection

The application must not act as an unrestricted proxy into the household network.

If future features retrieve external URLs, import remote images, or contact external APIs:

* Restrict permitted protocols.
* Block loopback destinations.
* Block private IP ranges.
* Block link-local addresses.
* Block cloud metadata addresses.
* Validate DNS resolution and redirects.
* Prevent DNS rebinding bypasses.
* Apply outbound network restrictions.

External URL retrieval should be disabled unless a feature explicitly requires it.

Exception (D-023): an administrator may set one ntfy server, which may be on the home network. The app only publishes messages to it, does not follow redirects, and never shows its answers. Members choose a topic, not an address.

⸻

9. Reverse Proxy and HTTPS

The existing reverse proxy will be the only public ingress point.

Requirements

* HTTPS only.
* Valid TLS certificates.
* HTTP-to-HTTPS redirection.
* Modern TLS configuration.
* HSTS after confirming HTTPS is correctly configured.
* Request size limits.
* Appropriate connection and request timeouts.
* Rate limiting for authentication endpoints.
* Security headers.
* No direct public application port.

The application should listen on its container network interface and be reachable through the proxy network.

Do not publish the application port to all host interfaces.

Trusted proxy configuration

The application must correctly understand that it operates behind a reverse proxy.

Only trust forwarded headers from the known reverse proxy.

Do not blindly trust arbitrary client-supplied:

* X-Forwarded-For.
* X-Forwarded-Proto.
* X-Forwarded-Host.
* Forwarded.

Configure the trusted proxy addresses or network explicitly.

Otherwise, attackers may spoof client IP addresses, interfere with secure cookie decisions, or bypass IP-based security controls.

Proxy access

The application should not expose its administrative interface through a separate unauthenticated port.

All application routes must remain authenticated and authorized regardless of whether they are accessed through the public domain or an internal Docker connection.

⸻

10. Database Security

PostgreSQL is a critical security boundary.

Requirements:

* No public database port.
* No proxy-network membership.
* Strong unique credentials.
* Least-privilege database accounts.
* Application database user must not be a PostgreSQL superuser.
* Separate migration/administration credentials where practical.
* Restricted database permissions.
* Encrypted connections where required by the deployment topology.
* Secure persistent storage.
* Regular backups.
* Tested restoration procedures.

Do not use the PostgreSQL superuser account for normal application operations.

The application should have only the database privileges necessary to operate its own schema.

Database migrations should be run through a controlled deployment process rather than giving the running application unrestricted administrative privileges.

⸻

11. Data Protection

11.1 Data minimization

Do not collect information that the application does not need.

Avoid storing unnecessary:

* Personal identifiers.
* Authentication information.
* Sensitive device information.
* Detailed network information.
* Unneeded telemetry.

11.2 Encryption in transit

All externally accessible traffic must use HTTPS.

Internal traffic should use encrypted transport where the deployment’s trust boundaries require it, especially if components are hosted across different machines or networks.

11.3 Encryption at rest

Protect:

* Database files.
* Uploaded files.
* Backups.
* Secret files.
* Persistent volumes.

For a self-hosted installation, host-level full-disk encryption is an important protection against physical theft.

Application-level encryption may be appropriate for particularly sensitive fields, but it introduces key-management complexity and should be designed deliberately.

Do not claim that Docker volumes are encrypted simply because they are Docker volumes.

11.4 Backups

Backups must be:

* Automated.
* Encrypted.
* Stored outside the running application container.
* Protected by separate credentials.
* Retained according to a documented policy.
* Tested through actual restoration exercises.

A backup that has never been restored successfully should not be considered a verified recovery mechanism.

⸻

12. Software Supply Chain and Dependency Security

A compromised dependency or malicious image can undermine every other security measure.

12.1 Dependency management

* Use maintained dependencies.
* Avoid unnecessary packages.
* Pin production dependency versions.
* Maintain lockfiles.
* Review dependency changes.
* Remove unused dependencies.
* Monitor known vulnerabilities.
* Apply security updates promptly.

12.2 Automated vulnerability scanning

Integrate image and dependency scanning into CI.

Potential tools:

* Trivy.
* Grype.
* Docker Scout.
* OSV-Scanner.

Scan:

* Base images.
* Final production images.
* Application dependencies.
* Operating system packages.
* Build artifacts.

Establish severity-based policies.

Suggested initial policy:

* Block releases with known exploitable critical vulnerabilities.
* Block high-severity vulnerabilities unless a documented exception is approved.
* Track medium and low findings.
* Reassess accepted exceptions regularly.

A vulnerability scanner is not proof that an image is safe. It can only identify vulnerabilities it knows about.

12.3 Secret scanning

Use automated secret detection in CI and before commits.

Potential tool:

* Gitleaks.

Scan for:

* API keys.
* Passwords.
* Private keys.
* Tokens.
* Database credentials.
* Accidentally committed environment files.

If a secret is committed, removing it from the latest commit is insufficient. Rotate the exposed credential.

12.4 Image provenance

Where practical:

* Generate an SBOM for production images.
* Record image digests.
* Verify trusted image signatures.
* Preserve build provenance.
* Keep release artifacts traceable to their source commit.
* Use protected release workflows.

Production deployments should use verified release artifacts rather than arbitrary images pulled from unknown sources.

⸻

13. CI/CD Security Requirements

Security checks must run automatically before a production release.

Required checks

1. Automated application tests.
2. Static analysis.
3. Dependency vulnerability scanning.
4. Container image vulnerability scanning.
5. Secret scanning.
6. Dockerfile linting.
7. Compose configuration validation.
8. Authorization tests.
9. Authentication and session tests.
10. Security header checks.
11. Container configuration checks.
12. Build provenance and SBOM generation.

Potential tooling:

* Gitleaks.
* Trivy.
* Semgrep.
* Hadolint.
* Docker Scout.
* OWASP ZAP.

Release requirements

A production release should not be accepted if:

* Required security checks fail.
* Secrets are detected in source or build artifacts.
* The image contains an unapproved critical vulnerability.
* The application runs as root.
* A service exposes an unintended port.
* The database is attached to a public-facing network.
* A privileged container is configured.
* The Docker socket is mounted.
* Required authentication or authorization tests fail.

Security exceptions must be documented, justified, and reviewed.

⸻

14. Runtime Monitoring and Logging

Security must continue after deployment.

Implement useful logging without recording sensitive information.

Log:

* Authentication successes and failures.
* Account creation and removal.
* Password changes and resets.
* MFA enrollment and changes.
* Role changes.
* Administrative actions.
* Authorization failures.
* Unusual request patterns.
* Application errors.
* Database connection failures.

Never log:

* Passwords.
* Session tokens.
* Secret values.
* Private keys.
* Full authentication headers.
* Unnecessary personal information.

Monitoring

Monitor:

* Repeated login failures.
* Unusual administrative activity.
* Unexpected application crashes.
* Abnormal resource consumption.
* Unexpected container restarts.
* Unexpected network connections.
* Changes to deployed images.
* Disk usage and database growth.

Keep logs separate from permanent task completion history.

Set a configurable retention period.

⸻

15. Host Security Requirements

Container security depends on the host.

The Docker host is part of the application’s security boundary.

Requirements

* Keep the host operating system updated.
* Keep Docker Engine and Compose updated.
* Use supported versions.
* Restrict SSH access.
* Use SSH keys rather than password-based remote administration where practical.
* Do not expose the Docker daemon over an unauthenticated TCP interface.
* Restrict access to the Docker socket.
* Do not grant ordinary users unnecessary Docker administration privileges.
* Enable a supported host firewall.
* Use AppArmor or SELinux where available.
* Monitor host logs.
* Maintain secure backups.
* Disable unnecessary host services.

Docker group membership is effectively highly privileged. Do not treat membership in the Docker group as an ordinary low-privilege permission.

Rootless Docker

Evaluate Docker rootless mode for the deployment.

Rootless mode reduces the consequences of certain Docker daemon and container-runtime vulnerabilities by running the daemon and containers without host-root privileges.

However, it has operational limitations and must be tested with the reverse proxy, networking, storage, and required container features.

If rootless Docker is impractical, evaluate user namespace remapping and retain all other hardening controls.

Neither approach removes the need for host patching and network isolation.

⸻

16. Secure Initial Setup and Deployment

The first-run experience is a potential security weakness and must be designed carefully.

Initial deployment process

1. Administrator prepares the Docker host.
2. Administrator creates the dedicated Docker networks.
3. Administrator configures firewall restrictions.
4. Administrator creates required secret files.
5. Administrator configures the reverse proxy.
6. Administrator deploys the application and database.
7. Application checks that required production configuration exists.
8. Administrator accesses the application through HTTPS.
9. Administrator completes first-run account creation.
10. Application permanently disables first-run setup.
11. Administrator configures MFA if that future feature has been enabled.
12. Administrator creates invitations for household members.
13. Administrator verifies network isolation and application security.

Production configuration validation

The application should refuse to start in production if:

* Required secrets are missing.
* Development mode is enabled.
* Debug endpoints are enabled.
* Default credentials remain configured.
* Insecure cookie settings are enabled.
* The application is configured to trust arbitrary proxies.
* Critical production security settings are invalid.

Do not silently downgrade to insecure settings.

⸻

17. Security Testing Before Public Exposure

The application must undergo security testing before being connected to the public reverse proxy.

Container tests

Verify:

* All application processes run as non-root.
* All unnecessary capabilities are dropped.
* No container is privileged.
* No Docker socket is mounted.
* No host filesystem directories are unnecessarily mounted.
* The root filesystem is read-only where supported.
* Resource limits are configured.
* No unnecessary ports are exposed.
* The database is not publicly reachable.
* Containers cannot access unrelated network services.

Application tests

Verify:

* Unauthenticated users cannot access protected routes.
* Standard users cannot access another user’s personal content.
* Users cannot modify their own roles.
* Users cannot create unauthorized administrators.
* Session identifiers rotate after login.
* Logout invalidates sessions.
* Password reset invalidates old sessions.
* CSRF protection works.
* API rate limits work.
* Input validation rejects malicious data.
* Uploaded files cannot execute.
* Authorization checks are performed server-side.

Network tests

Test from:

* A public internet connection.
* An unrelated Docker container.
* The application container.
* The database container.
* A household LAN device.

Verify that each environment can access only the services explicitly permitted by the network design.

External security testing

Before public release, perform:

* Automated dynamic application scanning.
* Manual authorization testing.
* Dependency and image review.
* Configuration review.
* A penetration test of the deployed application.

Repeat testing after major architectural or authentication changes.

⸻

18. Security Maintenance and Incident Response

Security is an ongoing operational responsibility.

Updates

Establish a regular update process for:

* Host operating system.
* Docker Engine.
* Base images.
* PostgreSQL.
* Application dependencies.
* Reverse proxy.
* Application code.

Critical security updates should be evaluated and deployed promptly.

Do not blindly auto-update production containers without validating the update and having a rollback strategy.

Incident response

Document how to respond if:

* An account is compromised.
* An administrator account is compromised.
* An application container is compromised.
* Database credentials are exposed.
* A secret is leaked.
* A malicious image is deployed.
* A host-level compromise is suspected.

The procedure should include:

1. Isolate the affected service or host.
2. Preserve relevant logs and evidence.
3. Revoke affected credentials and sessions.
4. Identify the compromise scope.
5. Restore from a verified clean backup where necessary.
6. Rebuild from trusted images and source.
7. Rotate affected secrets.
8. Patch the underlying vulnerability.
9. Verify that the attacker no longer has access.

Do not assume that restarting a compromised container removes an attacker from the host or other systems.

⸻

19. Initial Security Implementation Milestones

Security work should be completed in stages, with the first stage required before any functional modules are developed.

Security Foundation A — Hardened Base Deployment

* Minimal Docker Compose project.
* Application container.
* PostgreSQL container.
* Dedicated proxy and backend networks.
* No public database port.
* No host networking.
* No Docker socket access.
* Non-root execution.
* Dropped Linux capabilities.
* No-new-privileges.
* Read-only application filesystem.
* Resource limits.
* Docker secrets.
* Minimal production images.
* Secure reverse proxy integration.
* HTTPS.
* Host firewall and container egress restrictions.
* Health checks.
* Persistent storage.
* Secure backup foundation.

Security Foundation B — Application Security

* Secure first-run administrator setup.
* Authentication.
* Password hashing.
* MFA support (deferred possible future feature; excluded from MVP acceptance).
* Server-side sessions.
* Secure cookies.
* CSRF protection.
* Centralized authorization.
* Personal/shared ownership enforcement.
* API validation.
* Rate limiting.
* Security headers.
* Secure error handling.
* Audit logging.

Security Foundation C — Automated Security Assurance

* CI security pipeline.
* Dependency scanning.
* Container image scanning.
* Secret scanning.
* Static analysis.
* Compose and Dockerfile linting.
* SBOM generation.
* Image provenance.
* Security acceptance tests.
* Documented release requirements.

Security Foundation D — Public Deployment Approval

Before connecting the application to the public internet:

* Complete network isolation tests.
* Complete authentication and authorization tests.
* Verify reverse proxy configuration.
* Verify host firewall behavior.
* Verify no unintended exposed ports.
* Verify backup restoration.
* Complete automated security scanning.
* Complete a manual security review.
* Resolve critical and high-severity findings or formally document an approved exception.

⸻

20. Initial Security Acceptance Criteria

The initial Docker application is not considered ready for public deployment until all mandatory requirements are satisfied.

Infrastructure

* [ ]	Application and database run in separate containers.
* [ ]	Application runs as a non-root user.
* [ ]	Database is not publicly exposed.
* [ ]	Application has no Docker socket access.
* [ ]	No service uses host networking.
* [ ]	No container runs privileged.
* [ ]	Unnecessary capabilities are dropped.
* [ ]	Privilege escalation is disabled.
* [ ]	Application filesystem is read-only where supported.
* [ ]	Resource limits are configured.
* [ ]	Dedicated Docker networks are configured.
* [ ]	Database is isolated from the reverse proxy network.
* [ ]	Host firewall restricts container access to the household LAN.
* [ ]	Unnecessary outbound access is blocked.
* [ ]	Persistent storage is separated from container filesystems.

Application

* [ ]	No default production credentials.
* [ ]	First-run setup cannot be reused after initialization.
* [ ]	Secure password hashing.
* [ ]	MFA for administrators (deferred possible future feature; excluded from MVP acceptance).
* [ ]	Server-side authorization.
* [ ]	Secure session management.
* [ ]	CSRF protection.
* [ ]	API rate limiting.
* [ ]	Input validation.
* [ ]	Secure HTTP headers.
* [ ]	Safe error handling.
* [ ]	No sensitive information in logs.

Supply chain and operations

* [ ]	Base images are trusted and pinned.
* [ ]	Dependencies are locked and scanned.
* [ ]	Secrets are not committed to source control.
* [ ]	Image vulnerability scanning is integrated.
* [ ]	Secret scanning is integrated.
* [ ]	SBOM is generated.
* [ ]	Production images are traceable to source.
* [ ]	Backup and restore procedures are tested.
* [ ]	Update and incident response procedures are documented.

External exposure

* [ ]	HTTPS is enforced.
* [ ]	Only the reverse proxy exposes public ingress.
* [ ]	Trusted proxy configuration is restrictive.
* [ ]	No unintended ports are published.
* [ ]	Public network testing is complete.
* [ ]	Container-to-LAN isolation testing is complete.
* [ ]	Security review is complete.

⸻

21. Final Security Principles

1. Security takes precedence over convenience when the two conflict.
2. Assume that externally accessible services will be attacked.
3. Never trust a request merely because it originates from another container.
4. Never expose the database publicly.
5. Never mount the Docker socket into application containers.
6. Never run application processes as root.
7. Never grant unnecessary Linux capabilities.
8. Never give the application unrestricted access to the household LAN.
9. Never trust user input.
10. Never store passwords in plaintext.
11. Never hardcode production secrets.
12. Never rely exclusively on frontend authorization.
13. Never deploy unverified production images.
14. Never treat vulnerability scanning as proof of security.
15. Keep the host, runtime, images, and dependencies updated.
16. Make security checks part of the normal development and release process.
17. Preserve the ability to restore the application from known-good backups.
18. Minimize the impact of a compromise through layered isolation.
19. Document security decisions and exceptions.
20. Do not expose the application publicly until its security acceptance criteria are satisfied.
