$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root ('.build\export-check-' + [guid]::NewGuid().ToString('N'))
$inputDir = New-Item -ItemType Directory -Path (Join-Path $work 'source') -Force
$outputDir = New-Item -ItemType Directory -Path (Join-Path $work 'output')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Get-ChildItem -Path "$root\windows\*.cs" -File | ForEach-Object FullName
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /main:WindowsExportTests "/out:$work\Check.exe" `
    /reference:Microsoft.CSharp.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
    @source "$PSScriptRoot\WindowsExportTests.cs"

# Short, silent fixtures. No external media or local music library is used.
$cases = @(
    @('studio.wav','96000','stereo','pcm_s24le'),
    @('studio.flac','96000','stereo','flac'),
    @('radio.mp3','44100','stereo','libmp3lame'),
    @('recording.m4a','48000','stereo','aac'),
    @('voice.aac','44100','mono','aac')
)
foreach ($case in $cases) {
    $options = if ($case[0] -eq 'studio.flac') { @('-sample_fmt','s32','-bits_per_raw_sample','24') } else { @() }
    ffmpeg -v error -nostdin -f lavfi -i "anullsrc=r=$($case[1]):cl=$($case[2])" -t 1.5 -c:a $case[3] `
        @options -metadata 'title=Silent test' -n (Join-Path $inputDir.FullName $case[0])
}
& "$work\Check.exe" $inputDir.FullName $outputDir.FullName
$exports = Get-ChildItem -LiteralPath $outputDir.FullName -File -Filter '*.mp3' |
    Where-Object Name -in @('studio.mp3','studio (1).mp3','radio (1).mp3','voice.mp3','recording.mp3')
if ($exports.Count -ne 5) { throw 'Missing MP3 files' }
foreach ($file in $exports) {
    $stream = (ffprobe -v error -of json -select_streams a:0 -show_entries stream=codec_name,bit_rate $file.FullName |
        ConvertFrom-Json).streams[0]
    if ($stream.codec_name -ne 'mp3' -or [int]$stream.bit_rate -ne 320000) { throw "Wrong output format for $file" }
    "OK  $($file.Name) 320 kbps"
}
