# The signing runner's job-started hook (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md): it refuses, before a
# step runs, every job but those of the two workflows that sign, from their own refs of thermi's repository, so a pull
# request or a branch can never run code as the account that holds SimplySign's seed. scripts/signing-setup.ps1 copies it
# out of the runner's reach and points ACTIONS_RUNNER_HOOK_JOB_STARTED at the copy.
$repository = 'claudiopi/thermi'
$workflows = "^$([regex]::Escape($repository))/\.github/workflows/" +
    '(release\.yml@refs/heads/main|preview\.yml@refs/tags/v[0-9]+\.[0-9]+\.[0-9]+(-preview\.[0-9]+)?)$'

if ($env:GITHUB_REPOSITORY -ceq $repository -and $env:GITHUB_WORKFLOW_REF -cmatch $workflows) { exit 0 }
"This runner signs thermi's releases alone, and refuses $env:GITHUB_WORKFLOW_REF."
exit 1
