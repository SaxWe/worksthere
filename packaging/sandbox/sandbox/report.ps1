# Turns results.jsonl into a page that's easy to read: problems first, then every step.
param([Parameter(Mandatory)][string]$Folder)

$rows = @(Get-Content (Join-Path $Folder 'results.jsonl') -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
function Escape($text) { [Security.SecurityElement]::Escape([string]$text) }
function Row($row) {
    $picture = if ($row.Picture) { "<br><a href=`"$(Escape $row.Picture)`"><img src=`"$(Escape $row.Picture)`" alt=`"The window at that moment`"></a>" }
    "<tr class=`"$(($row.Result -replace ' ', '').ToLowerInvariant())`"><td>$(Escape $row.Result)</td><td>$(Escape $row.Name)</td><td>$(Escape $row.Note)$picture</td><td>$($row.Seconds) s</td></tr>"
}

$failed = @($rows | Where-Object Result -EQ 'Failed')
$skipped = @($rows | Where-Object Result -EQ 'Not Tested')
$passed = $rows.Count - $failed.Count - $skipped.Count
$summary = if ($failed) { "$($failed.Count) of $($rows.Count) steps failed" } else { "All $passed steps passed" }
if ($skipped) { $summary += ", $($skipped.Count) not tested" }

$page = @"
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><title>WorksThere: $summary</title>
<style>
body { font: 15px/1.45 "Segoe UI", sans-serif; margin: 32px auto; max-width: 1000px; padding: 0 20px; color: #1b2422; background: #fff }
h1 { margin-bottom: 4px } h2 { margin-top: 32px; font-size: 18px }
table { border-collapse: collapse; width: 100% } td { border-top: 1px solid #d6dedb; padding: 7px 10px 7px 0; vertical-align: top; overflow-wrap: anywhere }
td:first-child { width: 92px; font-weight: 600; color: #0f6b5c } td:nth-child(2) { width: 300px } td:last-child { width: 60px; text-align: right }
.failed td:first-child { color: #a82e1a } .nottested td:first-child { color: #55606a }
img { max-width: 420px; margin-top: 8px; border: 1px solid #d6dedb } .looks img { width: 300px; margin: 0 8px 8px 0 }
</style></head><body>
<h1>$summary</h1><p>WorksThere feature test, $(Get-Date -Format 'MMMM d, yyyy, h:mm tt')</p>
"@
if ($failed) { $page += "<h2>What Failed</h2><table>$($failed | ForEach-Object { Row $_ })</table>" }
# In the order they happened. Group-Object can sort them by name.
foreach ($group in $rows.Group | Select-Object -Unique) {
    $page += "<h2>$(Escape $group)</h2><table>$($rows | Where-Object Group -EQ $group | ForEach-Object { Row $_ })</table>"
}
$looks = Get-ChildItem $Folder -Filter *.png | Where-Object Name -NotLike 'failed-*'
if ($looks) {
    $page += '<h2>Pictures Taken Along the Way</h2><div class="looks">'
    $page += -join ($looks | ForEach-Object { "<a href=`"$($_.Name)`"><img src=`"$($_.Name)`" alt=`"$($_.BaseName)`" title=`"$($_.BaseName)`"></a>" })
    $page += '</div>'
}
$page + '</body></html>' | Set-Content (Join-Path $Folder 'report.html') -Encoding UTF8
