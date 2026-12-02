# Sprint Plan: Responsive App Shell and PWA Foundation

**Sprint status: Complete.** Backlog item P1-02. Implementation is on `feat/responsive-app-shell-pwa`. The project builds; the full integration suite passed against a fresh disposable Compose database; disposable admin and member sessions verified the dashboard and role-aware navigation; desktop layout was inspected in the in-app browser, and the user confirmed the mobile layout looks good. The manifest and install assets were served and inspected from the trusted `localhost` origin. The sprint prepares a usable home for future household modules; it does not claim the dashboard data, task, calendar, or notification features are complete.

## Starting point

The application has sign-in, account management, and administrator account controls, rendered as standalone server-generated pages. There is no authenticated dashboard route, shared navigation, responsive app layout, web app manifest, or installable icon set. The account and authorization boundary is already in place, so the shell can require an active session without changing the database schema.

## Sprint goal

Give signed-in members a consistent, accessible, mobile-first home that adapts to desktop and can be installed as a PWA over a secure origin. Keep account management available through the shell and make future modules easy to add without presenting unfinished features as working destinations.

## Work

1. **Shared authenticated layout**
   - Add a reusable page layout for authenticated routes with a skip link, clear page title, main landmark, account access, and sign-out.
   - Route successful setup, sign-in, and invitation enrollment to `/dashboard`; redirect `/` there for an active session. Require an active session for the dashboard and preserve administrator-only checks on account management.
   - Give `/account` and `/admin/accounts` the shared layout while preserving their existing forms, CSRF controls, and behavior. Keep public setup, sign-in, and enrollment pages usable on small screens.
2. **Responsive navigation**
   - Make Dashboard the primary destination. Use a bottom navigation bar on narrow screens and a sidebar on wider screens, with the current destination identified visually and with `aria-current="page"`.
   - Include only routes that work in this sprint: Dashboard, Account, and administrator-only household account management. Do not offer dead links for future modules. Provide keyboard and touch access with readable focus states and suitably large targets.
   - Account for device safe areas, text enlargement, reduced motion, and viewport changes. Treat horizontal swipe as an enhancement only where it can be added without interfering with scrolling or assistive technology; direct tap and keyboard navigation must always work.
3. **Dashboard landing and installability**
   - Create an honest dashboard landing state that explains which household views are coming and offers the available account actions. Do not invent task, event, or reminder data or show empty feature sections.
   - Add a web app manifest, appropriate icons, theme color, and display settings. Serve these assets with the existing CSP and security headers intact. If a service worker is needed for the chosen install path, keep it limited to public shell assets and exclude authenticated HTML, API responses, and account data from caches.
   - Document that installation requires HTTPS or a browser-trusted local origin; the optional LAN HTTP mode is not a general installability guarantee. Push delivery and offline household data are later work.
4. **Verification and docs**
   - Check anonymous redirects, signed-in navigation, standard-user versus administrator links and endpoint access, sign-out, and existing account mutations.
   - Inspect narrow and wide layouts, keyboard and screen-reader semantics, text zoom, focus visibility, safe-area spacing, and the manifest/install path in a browser. Run the existing build and integration checks.
   - Update the README and backlog with delivered behavior and remaining PWA limitations when implementation is complete.

## Acceptance criteria

- An active member lands on `/dashboard` after authentication and can reach every available member page through the shell. An anonymous visitor cannot view authenticated pages.
- Mobile presents a bottom bar; desktop presents a sidebar. Both identify the current destination, remain usable by touch and keyboard, and avoid links to unimplemented modules.
- Standard members never see administrator navigation, and direct requests to administrator endpoints remain denied. Existing account forms continue to work with origin and CSRF protections.
- The dashboard has a useful, truthful empty state and does not imply that tasks, calendar, reminders, or alerts already exist.
- The manifest and icons are valid, and installation is verified on a secure origin or trusted localhost. Sensitive authenticated responses are not stored by a service worker.
- Automated checks pass and manual browser evidence covers small and wide viewports and core accessibility interactions.

## Verification record

- `dotnet build HouseholdHub/HouseholdHub.csproj --no-restore` passed; NU1900 remained because vulnerability metadata could not be accessed.
- The rebuilt LAN app served its manifest, stylesheet, and icons. Anonymous `/dashboard` returned a login redirect. On the disposable deployment, administrator and invited member sessions both reached `/dashboard`; admin navigation appeared only for the administrator. Desktop dashboard and account-management pages were visually inspected. The user confirmed the mobile presentation.
- The full integration suite passed against a fresh disposable `shellcheck` Compose project. Its database volume was reset between attempts; the regular household volume was not modified by the test run.
- The manifest was inspected in the in-app browser at `http://localhost:18082/manifest.webmanifest`. It declared `/dashboard` as its start URL, standalone display, theme colors, and SVG/192/512 PNG icons. Static asset endpoints returned successfully. The phone session used the private LAN HTTP overlay, which is not itself an installability guarantee.
- No service worker or offline cache was added, so authenticated pages and household data are not stored by a service worker. Push notifications and offline household data remain future work.

## Dependencies and boundaries

- This sprint uses the current server-rendered ASP.NET Core app and existing session model. No schema migration or frontend framework is required by the plan.
- P1-03 dashboard data, P1-04 tasks, P1-08 calendar, P1-10 push notifications, and offline household data remain separate backlog work. Add navigation for them when their routes become real.
- Quick task creation and quick capture depend on their respective modules. The shell should leave room for those actions without showing nonfunctional controls.
- Public deployment still requires the deferred host network-isolation and off-host backup recovery checks plus Security Foundations C and D.
