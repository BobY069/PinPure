param([Parameter(Mandatory)][string]$Candidate, [switch]$CandidateOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$Candidate = (Resolve-Path $Candidate).Path
$source = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$root = Join-Path $env:TEMP ("PinPure-comparison-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $root | Out-Null
$env:PINPURE_BENCH_SDK = Join-Path $source 'webview2'
$env:PINPURE_BENCH_PROFILE = Join-Path $root 'baseline-profile'
$baseline = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $source 'PureRef Pinterest.ps1')
$baseline = $baseline.Replace('Join-Path $PSScriptRoot ''webview2''', '$env:PINPURE_BENCH_SDK')
$baseline = $baseline.Replace('Join-Path $env:LOCALAPPDATA ''PureRefPinterest''', '$env:PINPURE_BENCH_PROFILE')
$baseline = $baseline.Replace('$source = if ($OfflineTest)', '$source = if ($true)')
$baseline = $baseline.Replace('if (!$Test) {', 'if (!$Test -and !$env:PINPURE_BENCH_PID) {')
$find = @'
function Find-PureRef {
    $targetId = [uint32]$env:PINPURE_BENCH_PID
    $handle = [PureRefDock]::Find($targetId)
    if ($handle -ne [IntPtr]::Zero) { return @{ Handle = $handle; Id = $targetId } }
    return
'@
$baseline = $baseline.Replace('function Find-PureRef {', $find)
$instrumentation = @'
$state.ControlsReadyMs = 0
$state.PageReadyMs = 0
$state.ProbeProcess = [Diagnostics.Process]::GetCurrentProcess()
$controls.Add_ContentRendered({
    if ($state.ControlsReadyMs) { return }
    $state.ControlsReadyMs = [long]([datetime]::UtcNow - $state.ProbeProcess.StartTime.ToUniversalTime()).TotalMilliseconds
    if (!$state.Collapsed -or ($window.IsVisible -and $window.Opacity -ne 0)) { throw 'Beta did not start collapsed.' }
    [void]$window.Dispatcher.BeginInvoke([Action]{ Switch-PanelVisibility })
})
$browser.add_NavigationCompleted({
    param($sender,$event)
    if (!$event.IsSuccess -or $state.PageReadyMs) { return }
    $state.PageReadyMs = [long]([datetime]::UtcNow - $state.ProbeProcess.StartTime.ToUniversalTime()).TotalMilliseconds
})
$benchmark = [Windows.Threading.DispatcherTimer]::new()
$benchmark.Interval = [TimeSpan]::FromSeconds(1)
$benchmark.Add_Tick({
    if (!$state.PageReadyMs) { return }
    $p = $state.ProbeProcess
    $p.Refresh()
    if (!$state.SampleStart) {
        $state.SampleCpu = $p.TotalProcessorTime
        $state.SampleStart = [Diagnostics.Stopwatch]::StartNew()
        return
    }
    if ($state.SampleStart.ElapsedMilliseconds -lt 5000) { return }
    @{
        ControlsMs = $state.ControlsReadyMs; PageMs = $state.PageReadyMs
        HostCpuMs = ($p.TotalProcessorTime - $state.SampleCpu).TotalMilliseconds
        SampleMs = $state.SampleStart.ElapsedMilliseconds
        HostWorkingSetMiB = [Math]::Round($p.WorkingSet64 / 1MB, 2)
    } | ConvertTo-Json -Compress | Set-Content -Encoding UTF8 -LiteralPath $env:PINPURE_BENCH_REPORT
    $benchmark.Stop()
    $window.Close()
})
$benchmark.Start()
'@
$baseline = $baseline -replace '\r\n', [string][char]10
$anchor = 'try {' + [char]10 + '    $window.Show()'
if (!$baseline.Contains($anchor)) { throw 'Could not instrument the beta entry point.' }
$baseline = $baseline.Replace($anchor, $instrumentation + [char]10 + $anchor)
$legacyPath = Join-Path $root 'Baseline.ps1'
[IO.File]::WriteAllText($legacyPath, $baseline, [Text.UTF8Encoding]::new($true))
$window = New-Object Windows.Window -Property @{
    Title = 'PinPure test board'; Width = 400; Height = 320
    WindowStartupLocation = 'CenterScreen'; ShowActivated = $false
}
$window.Show()
$child = $null
try {
    $versions = if ($CandidateOnly) { 'candidate' } else { 'baseline','candidate' }
    foreach ($version in $versions) {
        $report = Join-Path $root "$version.json"
        if ($version -eq 'baseline') {
            $env:PINPURE_BENCH_PID = "$PID"
            $env:PINPURE_BENCH_REPORT = $report
            $powershell = Join-Path $PSHOME 'powershell.exe'
            $errors = Join-Path $root 'baseline-errors.txt'
            $child = Start-Process $powershell -ArgumentList ('-NoProfile -STA -ExecutionPolicy Bypass -File "{0}" -Portable' -f $legacyPath) -RedirectStandardError $errors -WindowStyle Hidden -PassThru
        } else {
            $profile = Join-Path $root 'candidate-profile'
            $child = Start-Process $Candidate -ArgumentList ('--comparison {0} "{1}" "{2}"' -f $PID,$profile,$report) -WindowStyle Hidden -PassThru
        }
        $null = $child.Handle
        $clock = [Diagnostics.Stopwatch]::StartNew()
        while (!$child.HasExited -and $clock.Elapsed.TotalSeconds -lt 45) {
            $window.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::Background)
            if ($version -eq "candidate" -and $window.IsVisible -and (Test-Path -LiteralPath ($report + ".close-board"))) {
                $window.Hide()
            }
            Start-Sleep -Milliseconds 80
        }
        if (!$child.HasExited) { throw "$version timed out. Reports are in $root." }
        if ($child.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
            $detail = if (Test-Path -LiteralPath $report) { Get-Content -Raw -LiteralPath $report }
            throw "$version exited with $($child.ExitCode). $detail Reports are in $root."
        }
        $numbers = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
        [pscustomobject]@{
            Version = $version; ControlsMs = $numbers.ControlsMs; PageMs = $numbers.PageMs
            HostCpuPercentOfOneCore = [Math]::Round(100 * $numbers.HostCpuMs / $numbers.SampleMs, 2)
            HostWorkingSetMiB = $numbers.HostWorkingSetMiB
        }
    }
} finally {
    if ($child -and !$child.HasExited) { Stop-Process -Id $child.Id }
    $window.Close()
}
Write-Verbose "Reports and isolated profiles are in $root."
