#Requires -Version 7
# How scripts/notices.ps1 writes the notices: each program's table, and each license's text with the libraries and
# copyrights it holds. Dot-sourced, it reads the lists and patterns the script set.

# A library that ships within another, or that no package names, is named with its version and what it is.
function Get-Label($Row) {
    if (-not $Row.Note) { return $Row.Name }
    "$($Row.Name)$(if ($Row.Version) { " $($Row.Version)" }), $($Row.Note)"
}

function Format-Table([string]$Title, [string]$Lead, $Rows) {
    "## $Title"
    ''
    $Lead
    ''
    '| Library | License | Source |'
    '| --- | --- | --- |'
    # A library installed in two versions shows its last one's license and source.
    $byLibrary = @{}
    foreach ($row in $Rows) { $byLibrary["$($row.Name) $($row.Version)"] = $row }
    $byName = @{}
    foreach ($library in Get-Sorted $byLibrary.Keys) { $byName[$byLibrary[$library].Name] = $byLibrary[$library] }
    foreach ($name in Get-Sorted $byName.Keys) { "| $(Get-Label $byName[$name]) | $($byName[$name].License) | $($byName[$name].Source) |" }
    ''
}

function Get-Sorted($Items) {
    $sorted = [Collections.Generic.List[string]]::new([string[]]@($Items))
    $sorted.Sort([StringComparer]::Ordinal)
    $sorted
}

# A license text's lines, without the trailing spaces, the runs of blank lines, the blank lines at either end, nor a
# line that only names the library, as Fluent's licenses each begin.
function Read-Text([string]$Path, [string]$Name) {
    $lines = (Get-Content $Path -Raw) -replace "`r", '' -split "`n" | ForEach-Object { $_.TrimEnd() } | Where-Object { $_.Trim() -ne $Name }
    (($lines -join "`n") -replace "`n{3,}", "`n`n").Trim("`n") -split "`n"
}

# Each license text once, keyed by its words without its copyright lines; each copyright line once, where it was said.
function Add-Text($Texts, [string]$Kind, [string[]]$Lines, [string]$Library, [string[]]$Copyrights) {
    # A notice's copyright lines each belong to the part they head, so a notice stays as it was written.
    $isCopyright = { param($line) $Kind -ne 'NOTICE' -and $line -match $copyrightLine -and $line -notmatch $ofLicense }
    $own = @($Lines | Where-Object { & $isCopyright $_ } | ForEach-Object Trim)
    $body = @($Lines | Where-Object { -not (& $isCopyright $_) })
    $body = ((($body -join "`n") -replace "`n{3,}", "`n`n").Trim("`n"))
    $key = "$Kind|$(($body -replace '\s+', ' ').Trim())"
    if (-not $Texts.ContainsKey($key)) {
        $Texts[$key] = [pscustomobject]@{
            Kind = $Kind; Body = $body
            Libraries = [Collections.Generic.HashSet[string]]::new(); Copyrights = [Collections.Generic.HashSet[string]]::new()
        }
    }
    [void]$Texts[$key].Libraries.Add($Library)
    $given = @($Copyrights | Where-Object { $_ } | ForEach-Object { if ($_ -match $copyrightLine) { $_ } else { "Copyright (c) $_" } })
    foreach ($line in $own + $given) { [void]$Texts[$key].Copyrights.Add(($line -replace '\s+', ' ').Trim()) }
}

function Get-Texts($Rows) {
    $texts = @{}
    foreach ($row in $Rows) {
        $library = $row.Name
        # A library under a choice of licenses shows the text of the one thermi takes.
        $kind = $row.Text ?? $row.License
        if ($row.Licenses.Count) {
            foreach ($file in $row.Licenses) { Add-Text $texts $kind (Read-Text $file $row.Name) (Get-Label $row) @() }
        }
        else {
            $template = Join-Path $templates "$kind.txt"
            if (-not (Test-Path $template)) { throw "$library holds no license file, and scripts/licenses has no $kind.txt: add SPDX's text of it." }
            $label = if ($row.Note) { Get-Label $row } else { "$library, whose package holds no license file" }
            Add-Text $texts $kind (Read-Text $template $row.Name) $label @($row.Copyright)
        }
        foreach ($file in $row.Notices) { Add-Text $texts 'NOTICE' (Read-Text $file $row.Name) $library @() }
    }
    $texts.Values
}

function Format-Texts($Rows) {
    '## License texts'
    ''
    ('Each text once, after the libraries under it and every copyright line they carry. A library whose package holds ' +
        'no license file has SPDX''s text of the license its package names, with the copyright its package states, or its author, ' +
        'or else the license in its source. So does a library inside another, with the copyright its source states.')
    ''
    $byKind = @{}
    foreach ($text in Get-Texts $Rows) {
        if (-not $byKind.ContainsKey($text.Kind)) { $byKind[$text.Kind] = @{} }
        $byKind[$text.Kind][@(Get-Sorted $text.Libraries)[0]] = $text
    }
    foreach ($kind in Get-Sorted $byKind.Keys) {
        $all = @(Get-Sorted $byKind[$kind].Keys | ForEach-Object { $byKind[$kind][$_] })
        for ($i = 0; $i -lt $all.Count; $i++) {
            $text = $all[$i]
            "### $kind$(if ($all.Count -gt 1) { ", text $($i + 1) of $($all.Count)" })"
            ''
            (Get-Sorted $text.Libraries) -join '; '
            ''
            '````text'
            Get-Sorted $text.Copyrights
            if ($text.Copyrights.Count) { '' }
            $text.Body -split "`n"
            '````'
            ''
        }
    }
}
