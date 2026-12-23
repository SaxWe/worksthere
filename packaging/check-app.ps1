# Opens an app and checks that the right window appears and stays open.
param([Parameter(Mandatory)][string]$App, [string]$Open, [string]$Title = 'WorksThere', [string]$Screenshot)

$ErrorActionPreference = 'Stop'
$process = if ($Open) { Start-Process $App -ArgumentList "`"$Open`"" -PassThru } else { Start-Process $App -PassThru }
try {
    for ($i = 0; $i -lt 60 -and -not $process.HasExited -and $process.MainWindowHandle -eq 0; $i++) {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
    }
    if ($process.HasExited) { throw "The app closed by itself with code $($process.ExitCode)." }
    if ($process.MainWindowTitle -ne $Title) { throw "No window appeared (title: '$($process.MainWindowTitle)')." }
    Start-Sleep -Seconds 3
    if ($Screenshot) {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $picture = [System.Drawing.Bitmap]::new($area.Width, $area.Height)
        [System.Drawing.Graphics]::FromImage($picture).CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
        $picture.Save($Screenshot)
    }
    $process.Refresh()
    if ($process.HasExited) { throw 'The app closed soon after opening.' }
    Write-Host 'The window opened and stayed open.'
}
finally {
    if (-not $process.HasExited) { $process.Kill() }
}
