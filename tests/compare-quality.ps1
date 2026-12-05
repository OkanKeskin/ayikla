param(
    [Parameter(Mandatory = $true)][string]$Before,
    [Parameter(Mandatory = $true)][string]$After
)
$ErrorActionPreference = 'Stop'
$baseline = Get-Content -LiteralPath $Before -Raw -Encoding UTF8 | ConvertFrom-Json
$candidate = Get-Content -LiteralPath $After -Raw -Encoding UTF8 | ConvertFrom-Json
if ($baseline.Frames -ne $candidate.Frames) { throw 'Frame counts differ; compare the same corpus.' }
if ($candidate.Violations -gt $baseline.Violations) { throw 'More explicitly forbidden findings.' }
if ($candidate.FacesFound -lt $baseline.FacesFound) { throw 'Fewer labeled faces found.' }
if ($candidate.FalseFaces -gt $baseline.FalseFaces) { throw 'More false face detections.' }
$rows = foreach ($old in $baseline.Categories) {
    $new = @($candidate.Categories | Where-Object Reason -eq $old.Reason)
    if ($new.Count -ne 1) { throw "Missing or duplicated category: $($old.Reason)" }
    if ($new[0].FalseNegatives -gt $old.FalseNegatives -or $new[0].FalsePositives -gt $old.FalsePositives) {
        throw "Accuracy regression: $($old.Reason)"
    }
    [pscustomobject]@{
        Category = $old.Reason
        HitsBefore = $old.TruePositives
        HitsAfter = $new[0].TruePositives
        MissesBefore = $old.FalseNegatives
        MissesAfter = $new[0].FalseNegatives
        UnexpectedBefore = $old.FalsePositives
        UnexpectedAfter = $new[0].FalsePositives
    }
}
$rows | Format-Table -AutoSize
Write-Output 'No measured regression. Filename labels are not exhaustive; inspect unexpected findings before treating them as confirmed errors.'
