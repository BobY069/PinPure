param([Parameter(Mandatory)][string]$Candidate, [switch]$LiveArtwork, [switch]$WeeklyArtwork, [switch]$PixivArtwork)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$Candidate = (Resolve-Path -LiteralPath $Candidate).Path
$root = Join-Path $env:TEMP ('PinPure-check-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
$report = Join-Path $root 'result.json'
$profile = Join-Path $root 'profile'
if ($WeeklyArtwork) {
    New-Item -ItemType Directory -Path $profile | Out-Null
    [IO.File]::WriteAllText((Join-Path $profile 'ArtworkWebsites.json'), '["https://rule34.xxx/index.php?page=post&s=list&tags=all"]')
} elseif ($PixivArtwork) {
    New-Item -ItemType Directory -Path $profile | Out-Null
    [IO.File]::WriteAllText((Join-Path $profile 'ArtworkWebsites.json'), '["https://www.pixiv.net/"]')
} elseif ($LiveArtwork) {
    New-Item -ItemType Directory -Path $profile | Out-Null
    [IO.File]::WriteAllText((Join-Path $profile 'ArtworkWebsites.json'), '["https://www.metmuseum.org/","https://www.clevelandart.org/"]')
}
$window = New-Object Windows.Window -Property @{
    Title = 'PinPure test board'; Width = 400; Height = 320
    WindowStartupLocation = 'CenterScreen'; ShowActivated = $false
}
$window.Show()
$child = $null
try {
    $arguments = '--comparison {0} "{1}" "{2}"' -f $PID, $profile, $report
    $child = Start-Process -FilePath $Candidate -ArgumentList $arguments -PassThru
    $null = $child.Handle
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while (!$child.HasExited -and $clock.Elapsed.TotalSeconds -lt 60) {
        $window.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::Background)
        if ($window.IsVisible -and (Test-Path -LiteralPath ($report + '.close-board'))) { $window.Hide() }
        Start-Sleep -Milliseconds 80
    }
    if (!$child.HasExited) { throw "PinPure checks timed out. Reports are in $root." }
    if ($child.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
        $detail = if (Test-Path -LiteralPath $report) { Get-Content -Raw -LiteralPath $report }
        throw "PinPure exited with $($child.ExitCode). $detail Reports are in $root."
    }
    Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
} finally {
    if ($child -and !$child.HasExited) { Stop-Process -Id $child.Id }
    $window.Close()
}
