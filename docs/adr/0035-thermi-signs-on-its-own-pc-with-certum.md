# 0035. thermi signs on a PC of its own, with Certum's cloud certificate

**Status**: Accepted

## Context

Unsigned, thermi's MSI makes SmartScreen warn and Smart App Control block it, and the updater has nothing to pin: it takes a version only when thermi's Authenticode certificate signed its catalog (`docs/adr/0008-updates.md`). ADR 0008 counted on SignPath Foundation's free signing. SignPath Foundation turned thermi down for want of public visibility; its paid plans start at USD 500 a year and give EV certificates only to organizations. Azure Artifact Signing takes individuals only in the USA and Canada.

Certum's "Open Source Code Signing in the Cloud" is sold to a person, for EUR 49, valid at most 459 days, issued to "Open Source Developer, Claudio Pi". Its key never leaves Certum's cloud HSM. A program reaches it through SimplySign Desktop, which, once logged in with the account and a one-time code from the SimplySign app, shows the certificate in the user's `CurrentUser\My` store as a virtual smart card, where `signtool` signs with it. The code is a TOTP whose seed is the QR the app scans when SimplySign is activated.

## Decision

- **What is signed.** Every `.exe` and `.dll` of a version's folder that holds no valid signature: thermi's own, and the packages nuget.org ships unsigned, which ReadyToRun compiles too (`Directory.Build.targets`). A file its vendor signed, the .NET runtime's and WebView2's among them, keeps that signature. Then the catalog `thermi.cat`, made over the signed folder, is signed, and the zip is packed from it. Each MSI is built from the signed folder and signed itself. Linux is untouched: its packages are signed with the repositories' key (`docs/adr/0019-linux.md`).
- **How.** `signtool sign /fd sha256 /tr http://time.certum.pl /td sha256`, by the certificate whose SHA-256 thumbprint is the repository's variable `THERMI_SIGNING_CERT`. Every signature carries Certum's RFC 3161 timestamp, so it stays valid after the certificate expires; a timestamp that fails fails the job, and nothing ships signed without one. `scripts/signing.ps1` holds the steps, and the tests run them with a certificate of their own.
- **Where.** On Living, the owner's PC that runs thermi's test builds, through a self-hosted GitHub Actions runner labeled `thermi-signing`, as a standard local account, `thermi-signing`, that does nothing else, in its own signed-in session, where SimplySign Desktop runs. Never on the owner's daily PC, and never on GitHub's runners. The jobs that sign, in `.github/workflows/sign.yml`, log in, sign and log out (`SimplySignDesktop.exe /close`), so the certificate's key opens only while a job signs, one job at a time, as a one-time code works once.
- **The seed is a stored secret.** To log in unattended, the TOTP seed is kept on Living, encrypted with DPAPI for the `thermi-signing` account, and `scripts/simplysign.ps1` computes each code from it. This makes the second factor a stored secret: whoever runs code as that account, or as an administrator of Living, can sign as thermi. So the runner's job-started hook (`scripts/signing-hook.ps1`) refuses any job but `release.yml` on `main` and `preview.yml` on a `v*` tag of `claudiopi/thermi`: `main` takes only a pull request merged once the CI passes, and a `v*` tag only the owner pushes, as their rulesets hold; the `signing` environment deploys only from those, with no approval, so the day's beta and a tag's release are signed as they come, and what merges to `main` runs on Living with no further check, so nothing merges itself: Renovate's updates, too, wait for an agent's review and the owner's merge (`renovate.json`); the job runs copies of the scripts that only administrators change, never the checkout's, and no action but the two that move the run's artifacts, whose updates a person merges; the runner carries the label `thermi-signing` alone, and the account cannot change the setting that names the hook; the files it signed, kept in the account's own folder beside the seed by the hash of their bytes unsigned, are put back in place of the same bytes only while their signature is thermi's and valid, so whoever could plant one there could as well read the seed; and GitHub holds no part of the key, the seed or the account. The owner captures the seed through a hidden prompt; it is never typed into a chat, a log or the repository.
- **The gate.** With no `THERMI_SIGNING_CERT`, a tag's release ships unsigned and its run says so; the release workflow already needs it with its other variables. So the pipeline merges before the certificate exists.
- **Expiry and rotation.** The updater pins thumbprints, `THERMI_UPDATES_SIGNERS`, and a renewed certificate is another key and another thumbprint: a release made before the old one's last day lists both (`docs/RELEASES.md`). A job warns in its summary when the certificate has 60 days or less left. A seed lost or exposed is replaced by activating SimplySign again, which voids the old one, and capturing the new one; a certificate exposed is revoked through Certum, and the next release pins the new one alone.

## Rejected

- **The seed as a GitHub secret, signing on GitHub's runners**, as some projects do. The secret then reaches any job a workflow edit gives the environment, on machines thermi does not own, and a log or a step's output is one mistake away. On Living it never leaves one account's DPAPI.
- **ssign**, an unofficial client of Certum's API that needs no SimplySign Desktop: it signs programs alone, not the MSI or the catalog, and it is not Certum's.
- **Signing by hand on the owner's PC.** Main goes to beta signed each day, so no person could keep up, and the daily PC would hold the seed.

## Consequences

- Smart App Control and SmartScreen judge thermi's files by a named publisher, and the catalog the updater checks is thermi's own certificate, not a service's shared one.
- Signing depends on Living being on, with the `thermi-signing` account signed in. When it is not, the signing job waits in the queue and the release with it.
- The certificate costs EUR 49 per 459 days at most, and Certum's identity check is done again at each renewal.
- What to watch: SimplySign Desktop's `/autologin` is a switch of the app's, not a documented API, so an update of the app may change it; `scripts/signing-setup.ps1` installs a pinned version, checked by its SHA-256 and Asseco's signature.

## What it replaces in earlier ADRs

| ADR | Replaced | With |
| --- | --- | --- |
| 0008 | "Authenticode keys never leave SignPath's HSM." | Authenticode keys never leave Certum's HSM, reached only from Living's signing account. |
| 0008 | "If SignPath's certificate turns out to be shared by its projects, the catalog proves only that SignPath signed, and this key alone then runs code." | Nothing: the certificate is thermi's own. |
| 0008 | "The release depends on R2, SignPath and a GitHub environment holding the manifest key." | The release depends on R2, Certum, Living and a GitHub environment holding the manifest key. |
| 0008 | "SignPath Foundation's terms ask it, and it is fair." | It is fair. |
