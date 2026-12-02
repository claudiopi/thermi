# Sets up Living to sign thermi's releases (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md), once, from an
# administrator's PowerShell 7 on it: the standard account thermi-signing, SimplySign Desktop, and a GitHub Actions
# runner labeled thermi-signing that runs as that account in its own session, started at its sign-in, behind
# scripts/signing-hook.ps1. Then the owner signs in as thermi-signing, runs the copy of `scripts/simplysign.ps1 capture` it leaves, and
# leaves the session signed in (docs/RELEASES.md). -Token is the runner's registration token, from the repository's
# Settings, Actions, Runners, New self-hosted runner; it is asked for, hidden, when not given.
param([string]$Token)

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
$hook = Join-Path $home_ 'signing-hook.ps1'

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

# The account: standard, with a password the owner types, which only its sign-in asks for.
if (-not (Get-LocalUser $account -ErrorAction SilentlyContinue)) {
    $password = Read-Host "A password for the new standard account $account" -AsSecureString
    $description = 'Signs thermi''s releases; runs nothing else.'
    New-LocalUser $account -Password $password -FullName 'thermi signing' -Description $description -PasswordNeverExpires | Out-Null
}

# SimplySign Desktop, the version pinned, signed by Certum's company.
if (-not (Test-Path (Join-Path $env:ProgramFiles 'Certum\SimplySign Desktop\SimplySignDesktop.exe'))) {
    $msi = Get-Checked $simplySign
    $signature = Get-AuthenticodeSignature $msi
    if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate.Subject.Contains($simplySign.Signer)) {
        throw 'SimplySign''s MSI is not Certum''s.'
    }
    Start-Process msiexec -ArgumentList '/i', "`"$msi`"", '/qn', '/norestart' -Wait
}

# The hook, and the scripts the owner captures the seed with, where only administrators write: the account it guards
# cannot change them.
New-Item $home_ -ItemType Directory -Force | Out-Null
foreach ($script in 'signing-hook.ps1', 'signing.ps1', 'simplysign.ps1') { Copy-Item (Join-Path $PSScriptRoot $script) $home_ -Force }
icacls $home_ /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' "${account}:(OI)(CI)RX" | Out-Null

# The runner, in a folder of its own that the account writes, its hook named in its .env.
New-Item $runnerFolder -ItemType Directory -Force | Out-Null
icacls $runnerFolder /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' "${account}:(OI)(CI)M" | Out-Null
if (-not (Test-Path (Join-Path $runnerFolder 'config.cmd'))) {
    Expand-Archive (Get-Checked $runner) $runnerFolder
}
if (-not $Token) { $Token = [Net.NetworkCredential]::new('', (Read-Host 'The runner''s registration token (hidden)' -AsSecureString)).Password }
& (Join-Path $runnerFolder 'config.cmd') --unattended --url $repository --token $Token --name living-signing --labels thermi-signing --work _work --replace
if ($LASTEXITCODE -ne 0) { throw 'The runner did not register.' }
Set-Content (Join-Path $runnerFolder '.env') "ACTIONS_RUNNER_HOOK_JOB_STARTED=$hook"

# Started as the account at its sign-in, in its session, where SimplySign Desktop shows the certificate.
$action = New-ScheduledTaskAction -Execute (Join-Path $runnerFolder 'run.cmd') -WorkingDirectory $runnerFolder
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
Register-ScheduledTask 'thermi signing runner' -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null

"Done. Sign in as $account, run 'pwsh $home_\simplysign.ps1 capture' there, then switch user without signing out."
