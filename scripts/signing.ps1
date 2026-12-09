# Authenticode signing of a version of thermi and its MSIs, and the one-time codes SimplySign logs in with
# (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md). Dot-source it.

$TimestampServer = 'http://time.certum.pl'

$CodeSigning = '1.3.6.1.5.5.7.3.3'

# The code-signing certificate with its key in the user's store whose SHA-256 thumbprint is $Sha256, or with none given
# the first Certum issued: on the signing PC, Certum's virtual card while SimplySign is logged in. Null when there is none.
function Find-SigningCertificate([string]$Sha256) {
    @(Get-ChildItem Cert:\CurrentUser\My | Where-Object {
            $_.HasPrivateKey -and $_.EnhancedKeyUsageList.ObjectId -contains $CodeSigning -and
            ($Sha256 ? $_.GetCertHashString('SHA256') -eq $Sha256 : $_.Issuer -match 'Certum')
        })[0]
}

function Get-SignTool {
    $processor = if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'arm64' } else { 'x64' }
    $tool = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin') -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq $processor -and $_.Directory.Parent.Name -match '^\d+(\.\d+){3}$' } |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (-not $tool) { throw "No Windows SDK signtool for $processor is installed." }
    $tool.FullName
}

# An empty $Timestamp signs with none, as only a test's own certificate does. A failing timestamp server is tried twice
# more, as Certum's sometimes refuses one request; a file is never shipped signed without a timestamp.
function Invoke-SignTool([string[]]$Files, [string]$Sha256, [string]$Timestamp = $TimestampServer) {
    $certificate = Find-SigningCertificate $Sha256
    if (-not $certificate) { throw "The user's store has no code-signing certificate with its key whose SHA-256 thumbprint is $Sha256." }
    $signtool = Get-SignTool
    $stamp = if ($Timestamp) { '/tr', $Timestamp, '/td', 'sha256' } else { @() }
    # In batches, as a command line holds 32767 characters.
    for ($first = 0; $first -lt $Files.Count; $first += 40) {
        $batch = $Files[$first..([Math]::Min($first + 39, $Files.Count - 1))]
        foreach ($try in 1..3) {
            & $signtool sign /q /sha1 $certificate.Thumbprint /fd sha256 @stamp /d thermi /du 'https://github.com/claudiopi/thermi' @batch
            if ($LASTEXITCODE -eq 0) { break }
            if ($try -eq 3) { throw "signtool failed on $($batch -join ', ')." }
            Start-Sleep -Seconds 10
        }
    }
}

# Where the signing account keeps each file it signed, by the SHA-256 of its bytes unsigned: whoever writes there could
# as well read the seed beside it.
$SignedCache = Join-Path $env:LOCALAPPDATA 'thermi-signing\signed'

# Puts back, in place of each of $Files, the copy $Cache keeps of the same bytes, by their hash in $Hashes, signed with the
# certificate $Sha256 names, valid still, and returns the files it had none of, which are left to sign. Copies no one used
# in 30 days go.
function Restore-Signed([string[]]$Files, [hashtable]$Hashes, [string]$Sha256, [string]$Cache = $SignedCache) {
    New-Item $Cache -ItemType Directory -Force | Out-Null
    Get-ChildItem $Cache -File | Where-Object LastWriteTime -lt (Get-Date).AddDays(-30) | Remove-Item
    foreach ($file in $Files) {
        $kept = Join-Path $Cache "$($Hashes[$file])$([IO.Path]::GetExtension($file))"
        $signature = (Test-Path $kept) ? (Get-AuthenticodeSignature $kept) : $null
        if ($signature.Status -eq 'Valid' -and $signature.SignerCertificate.GetCertHashString('SHA256') -eq $Sha256) {
            Copy-Item $kept $file -Force
            (Get-Item $kept).LastWriteTime = Get-Date
        }
        else { $file }
    }
}

# Keeps a signed copy of each of $Files, by the hash its bytes had unsigned, in $Hashes.
function Save-Signed([string[]]$Files, [hashtable]$Hashes, [string]$Cache = $SignedCache) {
    foreach ($file in $Files) { Copy-Item $file (Join-Path $Cache "$($Hashes[$file])$([IO.Path]::GetExtension($file))") -Force }
}

# Signs the version published in $Folder in place: every .exe and .dll that holds no valid signature, thermi's own and
# the packages nuget.org ships unsigned, while a vendor's keeps its own, each signed before put back from $Cache, as each
# signature spends Certum's quota and most libraries change in no beta; then the catalog over every file, which the
# updater takes a version by (docs/adr/0008-updates.md), signed too. Fails on any file left without a valid signature.
function Protect-Version([string]$Folder, [string]$Sha256, [string]$Timestamp = $TimestampServer, [string]$Cache = $SignedCache) {
    $Folder = (Resolve-Path $Folder).Path
    $programs = @(Get-ChildItem $Folder -Recurse -File -Include *.exe, *.dll)
    $unsigned = @($programs | Where-Object { (Get-AuthenticodeSignature $_.FullName).Status -ne 'Valid' }).FullName
    $hashes = @{}
    foreach ($file in $unsigned) { $hashes[$file] = (Get-FileHash $file -Algorithm SHA256).Hash }
    $left = @(Restore-Signed $unsigned $hashes $Sha256 $Cache)
    if ($left) {
        Invoke-SignTool $left $Sha256 $Timestamp
        Save-Signed $left $hashes $Cache
    }
    "Signed $($left.Count + 1) files of $Folder, its catalog among them; $($unsigned.Count - $left.Count) more were signed before."
    $catalog = Join-Path $Folder 'thermi.cat'
    Remove-Item $catalog -ErrorAction SilentlyContinue
    # Made beside the folder, so the catalog never lists itself.
    $made = Join-Path ([IO.Path]::GetTempPath()) "thermi-$([guid]::NewGuid().ToString('N')).cat"
    New-FileCatalog -Path $Folder -CatalogFilePath $made -CatalogVersion 2.0 | Out-Null
    Move-Item $made $catalog
    Invoke-SignTool @($catalog) $Sha256 $Timestamp
    $bad = @($programs + (Get-Item $catalog) | Where-Object { (Get-AuthenticodeSignature $_.FullName).Status -ne 'Valid' }).FullName
    if ($bad) { throw "These hold no valid signature once signed: $($bad -join ', ')." }
}

# A warning in the job's summary once the certificate has 60 days or less left: a renewal is another thumbprint, which a
# release must list before the old one's last day (docs/RELEASES.md).
function Write-SigningExpiry([string]$Sha256) {
    $left = ((Find-SigningCertificate $Sha256).NotAfter - (Get-Date)).Days
    if ($left -le 60) { "::warning::thermi's signing certificate expires in $left days: renew it, and list both thumbprints in a release before then." }
}

function ConvertFrom-OtpAuth([string]$Uri) {
    $parsed = [Uri]$Uri
    if ($parsed.Scheme -ne 'otpauth' -or $parsed.Host -ne 'totp') { throw 'That is no otpauth://totp/ URI.' }
    $query = @{}
    foreach ($pair in $parsed.Query.TrimStart('?') -split '&' | Where-Object { $_ }) {
        $name, $value = $pair -split '=', 2
        $query[[Uri]::UnescapeDataString($name).ToLowerInvariant()] = [Uri]::UnescapeDataString($value)
    }
    if (-not $query.secret) { throw 'The URI holds no secret.' }
    $label = [Uri]::UnescapeDataString($parsed.AbsolutePath.TrimStart('/'))
    [pscustomobject]@{
        Account   = ($label -split ':', 2)[-1]
        Secret    = $query.secret
        Algorithm = if ($query.algorithm) { $query.algorithm.ToUpperInvariant() } else { 'SHA1' }
        Digits    = if ($query.digits) { [int]$query.digits } else { 6 }
        Period    = if ($query.period) { [int]$query.period } else { 30 }
    }
}

# RFC 6238's code for $Totp, as ConvertFrom-OtpAuth gives it, at $Time.
function Get-Totp($Totp, [DateTimeOffset]$Time) {
    $alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
    $bits = ($Totp.Secret.ToUpperInvariant().TrimEnd('=') -replace '\s', '').ToCharArray() | ForEach-Object {
        $index = $alphabet.IndexOf($_)
        if ($index -lt 0) { throw 'The secret is not base32.' }
        [Convert]::ToString($index, 2).PadLeft(5, '0')
    }
    $bits = -join $bits
    $key = [byte[]](0..([Math]::Floor($bits.Length / 8) - 1) | ForEach-Object { [Convert]::ToByte($bits.Substring($_ * 8, 8), 2) })
    $counter = [BitConverter]::GetBytes([long][Math]::Floor($Time.ToUnixTimeSeconds() / $Totp.Period))
    if ([BitConverter]::IsLittleEndian) { [Array]::Reverse($counter) }
    $mac = switch ($Totp.Algorithm) {
        'SHA1' { [Security.Cryptography.HMACSHA1]::HashData($key, $counter) }
        'SHA256' { [Security.Cryptography.HMACSHA256]::HashData($key, $counter) }
        'SHA512' { [Security.Cryptography.HMACSHA512]::HashData($key, $counter) }
        default { throw "No TOTP with $($Totp.Algorithm)." }
    }
    $offset = $mac[-1] -band 0xF
    $number = (([int]$mac[$offset] -band 0x7F) -shl 24) -bor ([int]$mac[$offset + 1] -shl 16) -bor ([int]$mac[$offset + 2] -shl 8) -bor [int]$mac[$offset + 3]
    ([long]$number % [long][Math]::Pow(10, $Totp.Digits)).ToString().PadLeft($Totp.Digits, '0')
}
