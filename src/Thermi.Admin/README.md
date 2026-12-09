# Thermi.Admin

The owner's dashboard at `admin.thermi.app`: one private page that shows how thermi is doing, from GitHub, the landing, the update server, mentions on other sites and the package stores (`docs/specs/018-admin/spec.md`). It ships to no user and changes nothing thermi sends.

A Cloudflare Worker serves both the page and its data, behind Cloudflare Access, which lets in the owner's Google account alone; the Worker checks Access's token on every request too (`docs/adr/0043-the-owners-dashboard-runs-on-cloudflare.md`). Each hour it asks every source what changed, each on its own, and from 04:00 UTC stores the day's counts in D1, so what GitHub and Cloudflare keep only for days is kept.

| Folder | What lives there |
| --- | --- |
| `worker` | The Worker: Access's check, `/api/summary`, the hourly run, D1's store, and the cards the page draws. |
| `worker/sources` | One file a source: its fetch, and a pure reader of its answer. |
| `migrations` | D1's tables. |
| `src` | The page, in React and Fluent UI: it draws the summary and decides nothing. |
| `tests` | Vitest on the readers, the hourly run and Access's check; Playwright with axe on the built page. |
| `tests/answers` | The sources' answers, recorded and trimmed to the fields read, naming no person. |

## Run and deploy

`npm ci`, then `npm run test:unit`, `npm run build` and `npm run test:e2e` here, or `pwsh scripts/check.ps1 -Part Admin` from the repo's root. `npm run deploy` applies D1's migrations and deploys, from a PC logged in to the owner's Cloudflare account with `wrangler`; the CI checks and deploys nothing.

The Worker's secrets live in Cloudflare alone, set with `wrangler secret put`: `ACCESS_TEAM` and `ACCESS_AUD`, Access's team domain and the application's audience; `ACCOUNT_ID`, `ZONE_ID` and `SITE_TAG`, thermi.app's account, zone and Web Analytics site; `CF_ANALYTICS_TOKEN`, which reads their analytics alone; and `GITHUB_TOKEN`, a fine-grained token that reads public repositories, without which GitHub answers fewer asks an hour.
