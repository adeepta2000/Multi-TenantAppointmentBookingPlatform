# Slotly public booking page (`/client-booking`)

The tenant's shopfront: Next.js 15 (App Router), TypeScript, Tailwind CSS 4. It is separate from
`/client-dashboard` on purpose (docs/spec.md §2.1): this page must be indexable, fast on 4G and carry the
tenant's brand from the first byte, and it has to stay up when the dashboard does not.

## Run it

```powershell
npm install
Copy-Item .env.example .env.local
npm run dev
```

Start the API too (http://localhost:5087), sign up a business, then open `http://{slug}.localhost:3000`.
Browsers resolve `*.localhost` by themselves, so no hosts file is needed.

| Script | What it does |
|---|---|
| `npm run dev` | Dev server on port 3000 |
| `npm run build`, `npm start` | Production build (type-checked) and server |
| `npm test` | Unit tests: theming and contrast, host rules, formatting |

## Theming (`src/theme`)

A tenant picks one accent colour and one of three presets. The server derives everything else and writes
it into the HTML as CSS variables, so there is no flash, no per-tenant stylesheet and no rebuild.

- `accent.ts` derives the palette in OKLCH. **Every text pair it returns is at least 4.5:1, whatever
  colour goes in**; the tests prove it for ten extreme accents and for 4,096 colours across sRGB.
- `presets.ts` holds Clean, Warm and Clinical. They change type, radius and density, never colour.
- Use the tokens (`bg-accent text-accent-fg`, `text-accent-text`, ...). Never put `text-accent` on a white
  card: a yellow accent cannot be read there, and `accent-text` is the version that can. Never fade text
  with opacity; that undoes the guarantee.

## Tenants and hosts

`next.config.ts` rewrites every request to `/sites/{host}/...`, so each tenant's page is cached (ISR, 60
seconds) under its own key. `src/tenancy/hosts.ts` decides which hosts could be a tenant, and the API,
called with that same `Host` header, decides which one is. Unknown hosts get a 404.

## Deploying

- Point `*.slotly.app` and each verified custom domain at this app.
- **The API's ingress must accept those same hosts** on `SLOTLY_API_URL`, because the API finds the tenant
  from the `Host` header. A platform that routes by hostname needs the wildcard bound to the API as well.
- Leave `BOOKING_LOCAL_ROOT_DOMAIN` empty in production.
- `BOOKING_*` and `SLOTLY_API_URL` are read when the server runs, so one build serves every environment.

## Not built yet

"Book" leads to a placeholder with the business's phone number (`/book/{serviceId}`). Staff, time, details
and confirmation (screens 2 to 7) need an availability endpoint in the API first.
