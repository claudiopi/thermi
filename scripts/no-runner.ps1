# Dot-sourced by scripts/runner-loss.ps1 and scripts/stress.ps1: whether a job that failed is one GitHub found no runner for,
# as its Apple silicon runners are few. It ran no step, and GitHub's annotation says why: a job a person or a newer run
# cancelled runs no step either.
function Test-NoRunner($Job, [object[]]$Annotations) {
    $ran = @($Job.steps | Where-Object { $_.conclusion -notin $null, 'skipped' }).Count
    $said = @($Annotations | Where-Object { $_.message -eq 'The job was not acquired by Runner of type hosted even after multiple attempts' }).Count
    -not $ran -and $said -gt 0
}
