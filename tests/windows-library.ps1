$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root '.build\WindowsLibraryTests.exe'
New-Item -ItemType Directory -Force (Split-Path -Parent $output) | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Get-ChildItem -Path "$root\windows\*.cs" -File | ForEach-Object FullName
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /main:WindowsLibraryTests "/out:$output" `
    /reference:Microsoft.CSharp.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll @source "$PSScriptRoot\WindowsLibraryTests.cs"
& $output
