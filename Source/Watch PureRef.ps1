$ErrorActionPreference = 'Stop'
$firstInstance = $false
$instance = [Threading.Mutex]::new($false, 'Local\PureRefPinterest.Watcher', [ref]$firstInstance)
if (!$firstInstance) { $instance.Dispose(); return }

$launcher = Join-Path $PSScriptRoot 'Start PureRef Pinterest.vbs'
$wscript = Join-Path $env:SystemRoot 'System32\wscript.exe'
$previous = @()
try {
    while ($true) {
        $current = @(Get-Process -Name PureRef -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
        foreach ($processId in $current) {
            if ($processId -notin $previous) {
                Start-Process -FilePath $wscript -ArgumentList ('"{0}"' -f $launcher) -WindowStyle Hidden
                break
            }
        }
        $previous = $current
        Start-Sleep -Milliseconds 400
    }
} finally {
    $instance.Dispose()
}
