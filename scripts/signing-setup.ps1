# Sets up Living to sign thermi's releases (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md), from an
# administrator's PowerShell 7 on it: the standard account thermi-signing, SimplySign Desktop, the scripts the signing
# job runs, and a GitHub Actions runner labeled thermi-signing alone that runs as that account in its own session,
# started at its sign-in, behind scripts/signing-hook.ps1. It asks, hidden, for the runner's registration token, from the
# repository's Settings, Actions, Runners, New self-hosted runner. Then the owner signs in as thermi-signing, runs the
# copy of scripts/simplysign.ps1 it leaves, `capture` and `connect`, and leaves the session signed in (docs/RELEASES.md).
# -ScriptsOnly copies the scripts again, after a change to any of them: the job never runs the checkout's. An argument
# it does not know ends it before it does anything, as cmd, which takes no ; between commands, passes one.
[CmdletBinding()]
param([switch]$ScriptsOnly)

$ErrorActionPreference = 'Stop'

$account = 'thermi-signing'
$repository = 'https://github.com/claudiopi/thermi'
$runner = @{
    Url    = 'https://github.com/actions/runner/releases/download/v2.338.2/actions-runner-win-x64-2.338.2.zip'
    Sha256 = 'A1F17AA987FC8158BC7521D284912267A0D01B7C2C4684B33C86783B5E8221CC'
}
# The version of SimplySign Desktop whose /autologin scripts/simplysign.ps1 drives, as Certum serves it.
$simplySign = @{
    Url    = 'https://files.certum.eu/software/SimplySignDesktop/Windows/9.4.5.95/SimplySignDesktop-9.4.5.95-64-bit-en.msi'
    Sha256 = '6309E8B46F1F4E786288E777AEF515A2C30D885165B71A21191E9941BADEBD6B'
    Signer = 'O=Asseco Data Systems S.A.,'
}
$home_ = Join-Path $env:ProgramData 'thermi-signing'
$runnerFolder = Join-Path $home_ 'runner'

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
    throw 'Run it from an administrator''s PowerShell 7.'
}
. (Join-Path $PSScriptRoot 'signing.ps1')
Get-SignTool | Out-Null

function Get-Checked([hashtable]$File) {
    $path = Join-Path $env:TEMP (Split-Path $File.Url -Leaf)
    Invoke-WebRequest $File.Url -OutFile $path
    if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $File.Sha256) { throw "$($File.Url) is not the file this script pins." }
    $path
}

# Where only administrators write, so the account the hook guards changes neither the hook nor what the job runs.
function Copy-Scripts {
    New-Item $home_ -ItemType Directory -Force | Out-Null
    foreach ($script in 'signing-hook.ps1', 'signing.ps1', 'simplysign.ps1') {
        Copy-Item (Join-Path $PSScriptRoot $script) $home_ -Force
    }
    Set-Access $home_ "${account}:(OI)(CI)RX"
}

# Administrators and SYSTEM in full, by their SIDs, which every language of Windows names alike, and $Grant.
function Set-Access([string]$Path, [string]$Grant) {
    $inherit = (Test-Path $Path -PathType Container) ? '(OI)(CI)' : ''
    icacls $Path /inheritance:r /grant:r "*S-1-5-32-544:${inherit}F" "*S-1-5-18:${inherit}F" $Grant | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls could not set $Path's access." }
}

if ($ScriptsOnly) {
    Copy-Scripts
    return
}

# The account: standard, with a password the owner types, which only its sign-in asks for.
if (-not (Get-LocalUser $account -ErrorAction SilentlyContinue)) {
    $password = Read-Host "A password for the new standard account $account" -AsSecureString
    $description = 'Signs thermi''s releases; runs nothing else.'
    New-LocalUser $account -Password $password -FullName 'thermi signing' -Description $description -PasswordNeverExpires | Out-Null
    # Users, by its SID: an account in no group may not sign in at the console.
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $account
}

if (-not (Test-Path (Join-Path $env:ProgramFiles 'Certum\SimplySign Desktop\SimplySignDesktop.exe'))) {
    $msi = Get-Checked $simplySign
    $signature = Get-AuthenticodeSignature $msi
    if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate.Subject.Contains($simplySign.Signer)) {
        throw 'SimplySign''s MSI is not Certum''s.'
    }
    $installed = Start-Process msiexec -ArgumentList '/i', "`"$msi`"", '/qn', '/norestart' -Wait -PassThru
    if ($installed.ExitCode -notin 0, 3010) { throw "SimplySign's MSI failed with $($installed.ExitCode)." }
}

Copy-Scripts

# The runner updates itself, as GitHub stops giving jobs to one a release behind for 30 days, so the account writes its
# folder, all but the .env that names the hook. Only the label thermi-signing, so no job asking for any self-hosted
# runner lands here.
New-Item $runnerFolder -ItemType Directory -Force | Out-Null
if (-not (Test-Path (Join-Path $runnerFolder 'config.cmd'))) {
    Expand-Archive (Get-Checked $runner) $runnerFolder
}
if (-not (Test-Path (Join-Path $runnerFolder '.runner'))) {
    $token = [Net.NetworkCredential]::new('', (Read-Host 'The runner''s registration token (hidden)' -AsSecureString)).Password
    & (Join-Path $runnerFolder 'config.cmd') --unattended --url $repository --token $token --name living-signing `
        --labels thermi-signing --no-default-labels --work _work
    if ($LASTEXITCODE -ne 0) { throw 'The runner did not register.' }
}
$environment = Join-Path $runnerFolder '.env'
Set-Content $environment "ACTIONS_RUNNER_HOOK_JOB_STARTED=$(Join-Path $home_ 'signing-hook.ps1')"
Set-Access $runnerFolder "${account}:(OI)(CI)M"
Set-Access $environment "${account}:R"

# Started as the account at its sign-in, in its session, where SimplySign Desktop shows the certificate.
$action = New-ScheduledTaskAction -Execute (Join-Path $runnerFolder 'run.cmd') -WorkingDirectory $runnerFolder
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
Register-ScheduledTask 'thermi signing runner' -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null

"Done. Sign in as $account and run 'pwsh $home_\simplysign.ps1 capture' there, then 'connect'; switch user without signing out."
