# 018-admin: Tasks

**Status**: approved by its owner on 2026-12-06. Progress: 7 of 9 tasks. Current block: B1's harness, then B5 once the owner wants Reddit's counts.

Each step's layer: A1 to A5 in `src/Thermi.Admin/tests`' Vitest, on the Worker's readers, cron and token check with recorded answers; A6 in its Playwright tests with axe, on the built page.

## B1. Red first, and the harness

- [x] T1. `src/Thermi.Admin` with its README, the acceptance tests skipped until their code lands, and the recorded answers, with nothing naming a person (R1 to R12).
- [ ] T2. `-Part Admin` in `scripts/check.ps1`, `check-scope.ps1` and `ci-plan.ps1`, its cases as `admin` in `test-count.ps1`, and `RepoRulesTests` taking its tests as checks.

## B2. The Worker

- [x] T3. Access's token checked on every request, no cache, and the config with no `workers.dev` or preview address (R1, R2).
- [x] T4. The readers of GitHub, Cloudflare's analytics, Hacker News, the AUR and extensions.gnome.org (R4 to R9).
- [x] T5. D1's table, the daily cron with each source on its own and retried hourly, and `/api/summary` (R3, R11).

## B3. The page

- [x] T6. The cards, their lines, the tables and the lists, light and dark, from 360 px to 2560 px (R10 to R12).

## B4. Live

- [x] T7. The D1 database, the Access application for the owner's Google account alone, the Worker's secrets and `admin.thermi.app`, deployed (R1).
- [x] T8. `AGENTS.md`'s map, `docs/ARCHITECTURE.md`'s line and `docs/PRIVACY.md`'s, which says the update server's requests are counted by day and file alone.

## B5. Later

- [ ] T9. Reddit's posts and comments that name thermi, in R7's list, through a Reddit app of the owner's, once the owner creates it; until then a link to Reddit's search (R7).
