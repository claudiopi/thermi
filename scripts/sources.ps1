# Dot-sourced by scripts/test-count.ps1 and scripts/check-steps.ps1.

# A project's C# files, never entering bin or obj: a walk through bin holds open the folders the Windows tests, run
# beside it, are moving there, so the move is refused.
function Get-SourceFiles([string]$Project) {
    Get-ChildItem $Project -File -Filter '*.cs'
    Get-ChildItem $Project -Directory | Where-Object Name -NotIn 'bin', 'obj' | Get-ChildItem -Recurse -File -Filter '*.cs'
}

# A C# source with its comments and strings blanked, so what they say is never read as code, at the same places.
function Get-BlankedCode([string]$Source) {
    $blank = '//[^\n]*|/\*[\s\S]*?\*/|\$*"""[\s\S]*?"""|(@\$?|\$@)"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*"|''(?:[^''\\\n]|\\.)*'''
    [regex]::Replace($Source, $blank, { param($m) $m.Value -replace '[^\n]', ' ' })
}

# The test $Method of $Class, in each file of its project that declares it in that class's body: the file's lines, the
# line its [Theory] or [Fact] is on, and its attributes, each its name and line.
function Find-Test([string]$Class, [string]$Method, [string]$Project) {
    $name = [regex]::Escape(($Class -split '[.+]')[-1])
    $signature = "(?m)^[ \t]*public\s+(static\s+)?(async\s+)?(void|Task|ValueTask)\s+$([regex]::Escape($Method))\s*[(<]"
    foreach ($file in Get-SourceFiles $Project) {
        $source = (Get-Content $file.FullName -Raw) -replace "`r", ''
        $code = Get-BlankedCode $source
        foreach ($type in [regex]::Matches($code, "\b(class|record|struct)\s+$name\b")) {
            $open = $code.IndexOf('{', $type.Index)
            $body = $code.Substring($open, (Get-BlockEnd $code $open) - $open)
            # A test of a type nested in it is that type's.
            $own = [regex]::Matches($body, $signature) | Where-Object {
                $before = $body.Substring(0, $_.Index)
                ($before -replace '[^{]', '').Length - ($before -replace '[^}]', '').Length -eq 1
            }
            foreach ($test in $own) {
                $attributes = @(Get-Attributes $code ($open + $test.Index))
                $first = $attributes | Where-Object Name -in 'Theory', 'Fact' | Select-Object -First 1
                [pscustomobject]@{ Lines = $source -split "`n"; At = $first ? $first.Line : -1; Attributes = $attributes }
            }
        }
    }
}

function Get-BlockEnd([string]$Code, [int]$Open) {
    $depth = 0
    for ($index = $Open; $index -lt $Code.Length; $index++) {
        if ($Code[$index] -eq '{') { $depth++ }
        elseif ($Code[$index] -eq '}' -and --$depth -eq 0) { return $index }
    }
    $Code.Length
}

# The attributes above the member that starts at $Member, back to the end of the member before it, each its name,
# without its namespace or "Attribute", and its line.
function Get-Attributes([string]$Code, [int]$Member) {
    $start = $Member
    for ($depth = 0; $start -gt 0; $start--) {
        $char = $Code[$start - 1]
        if ($char -eq ']') { $depth++ } elseif ($char -eq '[') { $depth-- } elseif ($depth -eq 0 -and $char -in ';', '{', '}') { break }
    }
    $lines = ($Code.Substring(0, $start) -split "`n").Count - 1
    $brackets, $nested, $named = 0, 0, $false
    for ($index = $start; $index -lt $Member; $index++) {
        $char = $Code[$index]
        if ($char -eq "`n") { $lines++ }
        elseif ($char -eq '[') { $named = $brackets++ -eq 0 }
        elseif ($char -eq ']') { $brackets-- }
        elseif ($char -in '(', '{') { $nested++ }
        elseif ($char -in ')', '}') { $nested-- }
        elseif ($char -eq ',' -and $brackets -eq 1 -and $nested -eq 0) { $named = $true }
        elseif ($named -and $Code.Substring($index) -match '^[\w.:]+') {
            [pscustomobject]@{ Name = ($Matches[0] -split '[.:]')[-1] -replace 'Attribute$', ''; Line = $lines }
            $index += $Matches[0].Length - 1
            $named = $false
        }
    }
}
