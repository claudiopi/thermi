# SimplySign Desktop on the signing PC, logged in unattended (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md):
#   capture     asks for the otpauth:// URI of SimplySign's activation QR, in a hidden prompt, and keeps it encrypted for
#               this account alone; shows the code it makes now, to compare with the SimplySign app's.
#   connect     logs SimplySign in with the code of now, unless the certificate whose SHA-256 thumbprint is
#               -Certificate is in the user's store with a key that opens, and waits until it is; without it, shows the
#               thumbprint of Certum's, for THERMI_SIGNING_CERT (docs/RELEASES.md), and logs out.
#   disconnect  logs SimplySign out, and the certificate leaves the store; ended otherwise, SimplySign may leave it there,
#               with a key that opens no more.
# Only the signing account runs it: whoever reads the kept seed can sign as thermi.
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('capture', 'connect', 'disconnect')][string]$Command,
    [string]$Certificate,
    [string]$Seed = (Join-Path $env:LOCALAPPDATA 'thermi-signing\seed.dat')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'signing.ps1')

$app = Join-Path $env:ProgramFiles 'Certum\SimplySign Desktop\SimplySignDesktop.exe'

# The URI kept by capture, which DPAPI decrypts for this account alone.
function Read-Seed {
    if (-not (Test-Path $Seed)) { throw "No seed is kept at ${Seed}: run 'scripts/simplysign.ps1 capture' as this account." }
    $secure = Get-Content $Seed -Raw | ConvertTo-SecureString
    ConvertFrom-OtpAuth ([Net.NetworkCredential]::new('', $secure).Password)
}

function Save-Seed {
    $secure = Read-Host "The otpauth:// URI of SimplySign's activation QR (hidden)" -AsSecureString
    $totp = ConvertFrom-OtpAuth ([Net.NetworkCredential]::new('', $secure).Password)
    New-Item (Split-Path $Seed) -ItemType Directory -Force | Out-Null
    # SimplySign then takes the certificate out of the store when it logs out, so connect logs in whenever it is missing or
    # its key opens no more.
    $settings = 'HKCU:\Software\Certum\SimplySign'
    if (-not (Test-Path $settings)) { New-Item $settings -Force | Out-Null }
    Set-ItemProperty $settings UnregisterCertificatesOnDisconnect 1 -Type DWord
    # Without a key, ConvertFrom-SecureString encrypts with DPAPI for the current user.
    $secure | ConvertFrom-SecureString | Set-Content $Seed -NoNewline
    "Kept for $($totp.Account) at $Seed. The code of now is $(Get-Totp $totp ([DateTimeOffset]::UtcNow)): the SimplySign app should show the same."
}

# A one-time code works once, and Certum refuses one already refused in the same period, so each login waits for a
# period no login used, the last one kept beside the seed across jobs, with 15 s or more left in it.
function Connect-SimplySign {
    if (-not ($found = Find-SigningCertificate $Certificate)) {
        $totp = Read-Seed
        $last = "$Seed.period"
        foreach ($try in 1..3) {
            $used = (Test-Path $last) ? [long](Get-Content $last -Raw) : -1
            do {
                Start-Sleep -Seconds 1
                $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
                $period = [long][Math]::Floor($now / $totp.Period)
            } while ($period -le $used -or ($totp.Period - $now % $totp.Period) -lt 15)
            Set-Content $last $period
            Start-Process $app -ArgumentList '/autologin', $totp.Account, (Get-Totp $totp ([DateTimeOffset]::FromUnixTimeSeconds($now)))
            $deadline = (Get-Date).AddSeconds(60)
            while (-not ($found = Find-SigningCertificate $Certificate) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
            if ($found) { break }
            Disconnect-SimplySign
        }
        if (-not $found) {
            throw "SimplySign showed no certificate $Certificate with a key that opens after 3 logins: its logs are in $SimplySignLogs."
        }
    }
    if ($Certificate) { return Write-SigningExpiry $Certificate }
    "THERMI_SIGNING_CERT: $($found.GetCertHashString('SHA256')), $($found.Subject), until $($found.NotAfter.ToString('yyyy-MM-dd'))."
    Disconnect-SimplySign
}

function Disconnect-SimplySign {
    if (-not (Get-Process SimplySignDesktop -ErrorAction SilentlyContinue)) { return }
    Start-Process $app -ArgumentList '/close'
    Wait-Process SimplySignDesktop -Timeout 15 -ErrorAction SilentlyContinue
    Get-Process SimplySignDesktop -ErrorAction SilentlyContinue | Stop-Process -Force
}

switch ($Command) {
    'capture' { Save-Seed }
    'connect' { Connect-SimplySign }
    'disconnect' { Disconnect-SimplySign }
}
