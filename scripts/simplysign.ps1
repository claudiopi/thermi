# SimplySign Desktop on the signing PC, logged in unattended (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md):
#   capture     asks for the otpauth:// URI of SimplySign's activation QR, in a hidden prompt, and keeps it encrypted for
#               this account alone; shows the code it makes now, to compare with the SimplySign app's.
#   connect     logs SimplySign in with the code of now, and waits until the certificate whose SHA-256 thumbprint is
#               -Certificate shows in the user's store; without it, shows the thumbprint of Certum's, for
#               THERMI_SIGNING_CERT (docs/RELEASES.md), and logs out.
#   disconnect  logs SimplySign out, and the certificate leaves the store.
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
    # Without a key, ConvertFrom-SecureString encrypts with DPAPI for the current user.
    $secure | ConvertFrom-SecureString | Set-Content $Seed -NoNewline
    "Kept for $($totp.Account) at $Seed. The code of now is $(Get-Totp $totp ([DateTimeOffset]::UtcNow)): the SimplySign app should show the same."
}

# A one-time code works once, and Certum refuses one already refused in the same period, so each try waits for a period
# no try used, with 15 s or more left in it.
function Connect-SimplySign {
    if (Find-SigningCertificate $Certificate) { return }
    $totp = Read-Seed
    $used = -1
    foreach ($try in 1..3) {
        do {
            Start-Sleep -Seconds 1
            $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
            $period = [Math]::Floor($now / $totp.Period)
        } while ($period -eq $used -or ($totp.Period - $now % $totp.Period) -lt 15)
        $used = $period
        Start-Process $app -ArgumentList '/autologin', $totp.Account, (Get-Totp $totp ([DateTimeOffset]::UtcNow))
        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline) {
            if ($found = Find-SigningCertificate $Certificate) {
                if ($Certificate) { return Write-SigningExpiry $Certificate }
                "THERMI_SIGNING_CERT: $($found.GetCertHashString('SHA256')), $($found.Subject), until $($found.NotAfter.ToString('yyyy-MM-dd'))."
                return Disconnect-SimplySign
            }
            Start-Sleep -Seconds 2
        }
        Disconnect-SimplySign
    }
    throw "SimplySign showed no certificate $Certificate after 3 logins: its logs are in $([Environment]::GetFolderPath('MyDocuments'))\SimplySignLog."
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
