param([string]$OutputPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'PinPure.exe'))

$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = $OutputPath
$source = Join-Path $PSScriptRoot 'PortableLauncher.cs'
$script = Join-Path $PSScriptRoot 'PureRef Pinterest.ps1'
$sdk = Join-Path $PSScriptRoot 'webview2'
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/reference:System.Windows.Forms.dll',
    "/out:$output", "/resource:$script,companion", "/resource:$(Join-Path $PSScriptRoot 'About.png'),about")
foreach ($file in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll','LICENSE.txt','NOTICE.txt') {
    $options += "/resource:$(Join-Path $sdk $file),$file"
}
& $csc @options $source
if ($LASTEXITCODE -ne 0) { throw "Portable build failed with exit code $LASTEXITCODE." }
Get-Item -LiteralPath $output
