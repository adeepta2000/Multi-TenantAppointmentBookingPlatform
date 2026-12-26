# Slotly — tenant dashboard (`/client-dashboard`)

<!--
WHY THIS IS A REACT + VITE SPA AND NOT NEXT.JS (docs/spec.md §2.1)

This is deliberate, not a default. The dashboard has zero SEO value: it sits behind a login and must
never be indexed. It is heavily interactive with long sessions (a receptionist keeps it open all day)
and complex client state: calendar drag-drop, optimistic updates, drawers that must not lose your place.
A SPA is simpler, builds faster, and deploys as static files on a CDN. Next.js here would add SSR
complexity that buys nothing.

The public booking page (/client-booking) is the opposite case, which is why IT is Next.js: it is the
tenant's shopfront, needs to be indexable and fast on 4G, and renders per-tenant branding server-side.
The two apps deploy separately so the booking page survives dashboard problems. Do not merge them,
share a build, or move this app into Next.js. Shared TypeScript types may live in a small shared
package; shared UI may not (the two have different visual identities).
-->

React 19 · Vite · TypeScript · TanStack Router (file-based, lazy routes) · TanStack Query · Zustand ·
Tailwind CSS 4 with the **09 · Grape Lime** tokens from spec §4.2.

## Run it

```powershell
npm install
npm run dev
```

The dev server is on http://localhost:5173 and proxies `/api` to the API at http://localhost:5087
(override with `SLOTLY_API_URL`). One origin in dev means the httpOnly refresh cookie works with no CORS.

| Script | What it does |
|---|---|
| `npm run dev` | Dev server with the route generator watching `src/routes` |
| `npm run build` | Typecheck, then a static build into `dist/` |
| `npm run typecheck` | Types only |
| `npm test` | Unit tests (Vitest) |

Copy `.env.example` to `.env.local` to change the booking root domain or API base.

## How it is put together

- **Routes** live in `src/routes` (file-based; `routeTree.gen.ts` is generated, do not edit). Every
  route's component is code-split automatically, so each feature is its own lazy chunk.
  - `_auth/*` signed-out screens: sign-in, forgot and reset password, accept invitation
  - `_app/*` the dashboard inside the shell; every page guards its own permission
  - `onboarding/*` the five-step wizard (step 1 is signup and public)
- **Auth** (`src/lib/api/client.ts`, `src/lib/auth/*`): the access token is kept in memory only; the
  refresh token is an httpOnly, SameSite=Strict cookie scoped to `/api/auth`, set by the API when the
  request carries `X-Slotly-Session: cookie`. Requests refresh shortly before expiry and once on a 401,
  single-flight per tab and serialised across tabs with the Web Locks API (rotating refresh tokens
  revoke the whole family on reuse, so two tabs must never refresh at once). Sign-out reaches every tab.
- **Permissions** decide what the UI shows (`useCan`, `requirePermission`, the filtered sidebar). They
  are a courtesy, not a control: the API enforces every permission itself.
- **Setup screens** (`_app/services`, `_app/staff`, `_app/locations`, `_app/booking-rules`; spec screens
  32 to 44) share `src/features/setup`: the below-900px message, drafts with one save bar, and an
  unsaved-changes guard. Times are local wall-clock strings (`HH:mm`), never `Date` objects.
- **Theme** is `src/styles/theme.css`. Tailwind's default palette, type scale, radii and shadows are
  switched off, so only spec tokens exist and an off-spec class fails to style instead of shipping.

## Not wired yet (by design)

| What | Waits for |
|---|---|
| Saving hours, the first service and bookable staff in onboarding (drafts feed the preview) | Nothing: the endpoints and setup screens exist, the wizard still has to call them |
| Real booking page in the step 5 preview, and "Send yourself a test booking" | Phase 5 (`VITE_BOOKING_PAGE_LIVE=true`) |
| Forgot and reset password | API endpoints + email (phase 8) |
| Bookings listed in the schedule warning, time off and deactivation. The API checks for them, but there are none to find yet | Phase 5 bookings table |
| Staff photo upload | An upload endpoint |
| Calendar, customers, reports, billing pages | Their phases; routes and guards exist |

Development builds mark every stubbed save on screen with a dashed "Dev note"; production builds don't.

## Deploying

Static files from `dist/`. Serve the API under the same origin (`/api` → API) so the refresh cookie
stays first-party; a separate API origin would need CORS with credentials and is not configured.
Rewrite unknown paths to `index.html` for client-side routing.
