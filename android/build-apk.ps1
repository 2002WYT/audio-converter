param(
    [Parameter(Mandatory)][string]$Sdk,
    [Parameter(Mandatory)][string]$Libraries,
    [Parameter(Mandatory)][string]$BuildWorkspace,
    [string]$Output
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$android = $PSScriptRoot
$app = Split-Path -Parent $android
$source = Join-Path $android 'app\src\main'
$tools = Join-Path $Sdk 'build-tools\36.0.0'
$platform = Join-Path $Sdk 'platforms\android-36\android.jar'
$jump3r = Join-Path $Libraries 'jump3r-1.0.6.jar'
$stage = Join-Path $BuildWorkspace ('apk-' + [Guid]::NewGuid().ToString('N'))
$release = Join-Path $app 'release'
$assets = Join-Path $stage 'assets'
$web = Join-Path $assets 'web'
$classes = Join-Path $stage 'classes'
$dex = Join-Path $stage 'dex'
New-Item -ItemType Directory -Path $web,$classes,$dex,$release -Force | Out-Null
if (-not $Output) { $Output = Join-Path $release '音轨转换-Android.apk' }

foreach ($name in @('index.html','app.js','styles.css','entrance.js','app-icon.svg','assets')) {
    $asset = Get-Item -LiteralPath (Join-Path $app $name)
    if ($asset.PSIsContainer) {
        Copy-Item -LiteralPath $asset.FullName -Destination $web -Recurse
    } else {
        Copy-Item -LiteralPath $asset.FullName -Destination $web
    }
}

$resources = Join-Path $stage 'res'
Copy-Item -LiteralPath (Join-Path $source 'res') -Destination $resources -Recurse
$iconFolder = Join-Path $resources 'drawable-nodpi'
New-Item -ItemType Directory -Path $iconFolder | Out-Null
@'
import pathlib
import struct
import sys

source, output = map(pathlib.Path, sys.argv[1:])
data = source.read_bytes()
reserved, kind, count = struct.unpack_from('<HHH', data)
if reserved != 0 or kind != 1:
    raise SystemExit('Expected a Windows icon file.')

images = []
for index in range(count):
    width, height, _, _, _, depth, size, offset = struct.unpack_from('<BBBBHHII', data, 6 + index * 16)
    image = data[offset:offset + size]
    if image.startswith(b'\x89PNG\r\n\x1a\n'):
        images.append(((width or 256) * (height or 256), depth, image))
if not images:
    raise SystemExit('The Windows icon does not contain a PNG image.')
output.write_bytes(max(images, key=lambda entry: entry[:2])[2])
'@ | py -3 - (Join-Path $app 'app-icon.ico') (Join-Path $iconFolder 'app_icon.png')

$compiled = Join-Path $stage 'res.zip'
$packed = Join-Path $stage 'resources.apk'
& (Join-Path $tools 'aapt2.exe') compile --dir $resources -o $compiled
$linkArgs = @('link','-I',$platform,'--manifest',(Join-Path $source 'AndroidManifest.xml'),
    '--min-sdk-version','29','--target-sdk-version','34','--version-code','7',
    '--version-name','1.3.0','-A',$assets,'-o',$packed,$compiled)
& (Join-Path $tools 'aapt2.exe') @linkArgs

$codecJar = Join-Path $stage 'jump3r-core.jar'
@'
import sys
import zipfile

source, target = sys.argv[1:]
with zipfile.ZipFile(source) as jar, zipfile.ZipFile(target, "w", compression=zipfile.ZIP_DEFLATED) as core:
    for name in jar.namelist():
        if name.startswith(("de/sciss/jump3r/mp3/", "de/sciss/jump3r/mpg/")) and name.endswith(".class"):
            core.writestr(name, jar.read(name))
'@ | py -3 - $jump3r $codecJar

$classpath = @($platform,$codecJar) -join ';'
$sources = Get-ChildItem -LiteralPath (Join-Path $source 'java\local\ncmstudio\audio') -Filter '*.java'
$javacArgs = @('--release','11','-encoding','UTF-8','-classpath',$classpath,'-d',$classes) + @($sources.FullName)
javac @javacArgs
$jar = Join-Path $stage 'app.jar'
jar --create --file $jar -C $classes .
& (Join-Path $tools 'd8.bat') --release --min-api 29 --lib $platform --output $dex $jar $codecJar

$unsigned = Join-Path $stage 'unsigned.apk'
@'
import pathlib
import sys
import zipfile

resources, dex, output = map(pathlib.Path, sys.argv[1:])
with zipfile.ZipFile(resources) as base, zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED) as apk:
    for entry in base.infolist():
        apk.writestr(entry.filename, base.read(entry), compress_type=entry.compress_type)
    for bytecode in sorted(dex.glob("classes*.dex")):
        apk.write(bytecode, bytecode.name)
'@ | py -3 - $packed $dex $unsigned

$aligned = Join-Path $stage 'aligned.apk'
& (Join-Path $tools 'zipalign.exe') -P 16 -f 4 $unsigned $aligned

$signing = Join-Path $env:LOCALAPPDATA 'AudioConverter\signing'
$key = Join-Path $signing 'audio-converter.p12'
$secret = Join-Path $signing 'password.dpapi'
New-Item -ItemType Directory -Path $signing -Force | Out-Null
if (Test-Path -LiteralPath $secret -PathType Leaf) {
    $protected = (Get-Content -LiteralPath $secret -Raw).Trim()
    $env:AUDIO_CONVERTER_KS_PASSWORD = ConvertTo-SecureString $protected | ConvertFrom-SecureString -AsPlainText
} else {
    if (Test-Path -LiteralPath $key) { throw 'The Android signing key exists without its stored password.' }
    $env:AUDIO_CONVERTER_KS_PASSWORD = [Convert]::ToBase64String(
        [Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $protected = ConvertTo-SecureString $env:AUDIO_CONVERTER_KS_PASSWORD -AsPlainText -Force |
        ConvertFrom-SecureString
    Set-Content -LiteralPath $secret -Value $protected
}
try {
    if (-not (Test-Path -LiteralPath $key -PathType Leaf)) {
        $keyArgs = @('-genkeypair','-storetype','PKCS12','-keystore',$key,'-alias','audio-converter',
            '-keyalg','RSA','-keysize','3072','-validity','8250','-dname','CN=Audio Converter',
            '-storepass:env','AUDIO_CONVERTER_KS_PASSWORD')
        keytool @keyArgs
    }
    $signed = $Output
    $signArgs = @('sign','--ks',$key,'--ks-key-alias','audio-converter','--ks-pass',
        'env:AUDIO_CONVERTER_KS_PASSWORD','--v4-signing-enabled','false','--out',$signed,$aligned)
    & (Join-Path $tools 'apksigner.bat') @signArgs
    & (Join-Path $tools 'apksigner.bat') verify --verbose $signed
    & (Join-Path $tools 'zipalign.exe') -c -P 16 4 $signed
    Get-Item -LiteralPath $signed | Select-Object FullName,Length
} finally {
    $env:AUDIO_CONVERTER_KS_PASSWORD = $null
}
