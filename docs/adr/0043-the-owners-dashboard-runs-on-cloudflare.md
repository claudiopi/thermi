# 0043. The owner's dashboard runs on Cloudflare

**Status**: Accepted, by its owner with spec 018, on 2026-12-06.

## Context

thermi's owner tracks how it is doing in many places: GitHub's stars, downloads and traffic, the landing's visits and the update server's requests in Cloudflare, Hacker News, Reddit, the AUR and GNOME's extensions. GitHub keeps traffic for 14 days and its downloads only as totals; Cloudflare's free plan keeps a zone's detailed requests for days. A count not stored each day is lost. The landing, `thermi.app`, and the update server, `updates.thermi.app`, already run on the owner's Cloudflare account, which also holds an Access organization with Google as its sign-in.

## Decision

- **One Worker, `thermi-admin`, serves both the page and its data** on `admin.thermi.app`, as Static Assets with the Worker run first: one origin, no CORS, one Access application.
- **Cloudflare Access lets in the owner's Google account alone**, and the Worker checks Access's token on every request against its application's audience, so a request that skips Access, or a route added by mistake, gets nothing. The Worker has no `workers.dev` or preview address.
- **An hourly cron asks every source and keeps it in D1**, each source on its own so one failing leaves the others: what changes within a day, as open issues and main's CI, each hour, and the day's counts once a day, one row per day, source and key. The page reads D1 alone, so opening it asks no source anything.
- **The traffic GitHub keeps 14 days is read from the stats branch**, where `.github/workflows/traffic.yml` already archives it each day.
- **It reads counts, never people**: Web Analytics' visits, the zone's requests by path and status, never an IP address or user agent. Nothing thermi sends changes: an update check is still a GET with nothing of the PC's.
- **The code lives in the repo, the secrets in Cloudflare.** `src/Thermi.Admin` is checked as the settings window's page is, with Vitest and Playwright, and deployed from a PC with `wrangler`. The Worker's tokens are Cloudflare secrets, each reading only what its source needs.

## Rejected

- **A GitHub Action writing every count into the stats branch, and a page on Cloudflare Pages.** The stats branch is public, and the landing's and the update server's counts are the owner's. A page would still need a Worker behind Access to read Cloudflare's analytics.
- **The admin console of another of the owner's products, extended.** It is that product's console, deployed with its auth gate, and thermi's would share its failures and its access list.
- **A third-party dashboard** such as a social listening service: a paid plan, terms of its own and the owner's tokens in someone else's hands, for counts the free APIs give.

## Consequences

- Workers' free plan, D1's free tier, Access' free plan for one person and the analytics' GraphQL API cost nothing at this scale.
- History starts the day it deploys for what GitHub and Cloudflare keep only briefly: downloads by day, update requests and the landing's referrers. Stars and the archived traffic come with their past.
- Reddit, X and Bluesky are links to their searches: their APIs need an account's app or a paid plan, which waits for the owner's call.
- The CI checks `src/Thermi.Admin` and deploys nothing, so no Cloudflare secret goes to GitHub.
