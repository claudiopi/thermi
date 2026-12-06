# 018. The owner's dashboard

**Status**: approved

**Budget**: 0 .NET and 14 page cases

How thermi is doing is spread over many places: GitHub's stars, downloads and traffic, the landing's visits in Cloudflare, the update server's requests, Hacker News and Reddit, the AUR and GNOME's extensions. Its owner asked on 2026-12-06 for "something to see thermi's things easily, from GitHub, from Reddit, to track how thermi is doing without going into each place". Its owner approved it on 2026-12-06. This spec adds `admin.thermi.app`, one private page that only its owner opens, which gathers them each day, keeps their history and shows it at a glance. It ships nothing to thermi's users and changes nothing they send, as `docs/adr/0043-the-owners-dashboard-runs-on-cloudflare.md` decides.

## Requirements

### Who opens it

- R1. Only the owner's Google account opens `admin.thermi.app`: Cloudflare Access asks for it before any request reaches the page, and the Worker answers 403 to any request without a valid Access token for its own application, the page's files and its data alike. It has no `workers.dev` address and no preview address.
- R2. The page and its data are never cached by anything but the owner's browser, and the page loads nothing from another site.

### What it gathers

- R3. Once a day, at 04:00 UTC, the Worker stores the day's counts, each source on its own, so one that fails leaves the others stored and is tried again an hour later, until the day ends. Storing a day again replaces it, and a day missed stays a gap.
- R4. GitHub: the stars, each with its day, from GitHub's stargazers; the downloads of each release's files, summed by platform, Windows from the MSIs, macOS from the `.dmg` and the app's zip, Linux from the packages and archives, and none from the checksums or the driver's source; open issues and pull requests; main's last CI run; and the views, clones and referrers the stats branch's `traffic` folder holds.
- R5. The landing: thermi.app's visits and page views by day, and its top referrers and pages over the last 30 days, from Cloudflare's Web Analytics, which counts browsers that run the page and not bots.
- R6. Updates: the requests by day to each channel's manifest on `updates.thermi.app`, Windows' and the Mac's apart, and the downloads of each version's files, counting only answers of 200, from Cloudflare's analytics of the zone. With no channel on, it shows that none is.
- R7. Mentions: the posts and comments of Hacker News and the issues and pull requests of other repositories on GitHub that name `thermi.app` or `claudiopi/thermi`, the newest first, each with its link, title and day; and one link each to Reddit's, X's and Bluesky's search for thermi.
- R8. Stores: the AUR's votes and popularity of `thermi-bin`, and the downloads of `thermi@claudiopi.github.io` on extensions.gnome.org; a store that does not list thermi says so.
- R9. Nothing gathered names a person: no IP address, user agent or account of a visitor, an installer or a PC is asked for or stored, only counts by day, and the names and links of public posts as each site shows them. GitHub's stargazers come with their accounts, of which only the day is kept.

### What it shows

- R10. One page shows a card per source: its headline count, its change over the last 7 days, and its last 90 days as a line, in the OS's light or dark theme. Downloads show a table by release and platform; mentions and referrers, a list of links.
- R11. A source that failed shows when it last worked and keeps its last counts, and the other cards show as they are.
- R12. The page shows only what helps to decide: no decoration, no control that does nothing, and it reads in 360 px and in 2560 px with nothing cut.

## Design

| Where | What |
| --- | --- |
| `src/Thermi.Admin/worker` | The Worker `thermi-admin`: Access's token checked on every request, `/api/summary` from D1 alone, and the hourly cron that asks each source and stores what it said, and once a day its counts, in D1. Each source is one file: its fetch, and a pure reader of its answer, tested on recorded answers. |
| `src/Thermi.Admin/src` | The page: React and Fluent UI, as the settings window's, with a small SVG line of its own; it holds no logic, and draws what `/api/summary` says. |
| `src/Thermi.Admin/tests` | Vitest on the readers, the cron and the token check, with recorded answers; Playwright with axe on the built page against a fake `/api/summary`. |
| `scripts/check.ps1`, `scripts/check-scope.ps1`, `scripts/ci-plan.ps1`, `scripts/test-count.ps1` | `-Part Admin`, run when `src/Thermi.Admin` changes, and its cases counted as `admin` in `tests/test-count.json`. |
| `RepoRulesTests` | An acceptance step's check may name a Vitest or Playwright case of `src/Thermi.Admin`. |

**Secrets.** The Worker's secrets live in Cloudflare alone: `GITHUB_TOKEN`, a fine-grained token that reads public repositories and nothing else, and `CF_ANALYTICS_TOKEN`, which reads thermi.app's analytics and the account's Web Analytics, nothing else. None is in the repo or in GitHub.

**Deploy.** `npm run deploy` in `src/Thermi.Admin`, from a PC logged in to Cloudflare with `wrangler`, after its check passes. The CI checks it and deploys nothing.

**Rejected:** a GitHub Action writing every count into the public stats branch, as `traffic.yml` does, with the page on Cloudflare Pages. The landing's and the update server's counts are the owner's, not the public's, and a page would still need a Worker behind Access to read them.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
