param([Parameter(Mandatory)][string]$Output)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$app = Split-Path -Parent $PSScriptRoot
$inputs = @('MainWindow.cs','StandardAudio.cs','WindowsMedia.cs','AudioConverter.cs','CacheLibrary.cs','LibraryView.cs','CacheWindow.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$compilerOptions = @(
    '/nologo','/platform:x64','/target:winexe','/optimize+','/codepage:65001',
    ('/out:' + $Output),('/win32icon:' + (Join-Path $app 'app-icon.ico')),
    ('/win32manifest:' + (Join-Path $PSScriptRoot 'app.manifest')),
    '/reference:Microsoft.CSharp.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll'
)
& $compiler @compilerOptions @inputs
Get-Item -LiteralPath $Output | Select-Object FullName,Length
