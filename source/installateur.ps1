# Compile l'app, puis WonderVision-Setup.exe avec l'app et les fonds fournis dedans.
param([string]$Out = "$PSScriptRoot\..\WonderVision-Setup.exe")
$ErrorActionPreference = 'Stop'
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$ffmpeg = "$PSScriptRoot\..\ffmpeg.exe"
if (-not (Test-Path $ffmpeg)) { throw "Placez ffmpeg.exe dans $(Split-Path $PSScriptRoot)" }
$gz = Join-Path ([IO.Path]::GetTempPath()) "WonderVision-$PID.gz"
$app = Join-Path ([IO.Path]::GetTempPath()) "WonderVision-$PID.exe"
try {
    & "$PSScriptRoot\build.ps1" -Out $app
    $de = [IO.File]::OpenRead($ffmpeg); $vers = [IO.File]::Create($gz)
    $zip = New-Object IO.Compression.GZipStream($vers, [IO.Compression.CompressionLevel]::Optimal)
    $de.CopyTo($zip); $zip.Dispose(); $vers.Dispose(); $de.Dispose()
    $capteurs = Get-ChildItem "$PSScriptRoot\capteurs" -File | ForEach-Object { "-resource:$($_.FullName),capteurs/$($_.Name)" }
    $licences = Get-ChildItem "$PSScriptRoot\licences" -File | ForEach-Object { "-resource:$($_.FullName),licences/$($_.Name)" }
    $fonds = Get-ChildItem "$PSScriptRoot\fonds-fournis" -File | ForEach-Object { "-resource:$($_.FullName),fonds/$($_.Name)" }
    & "$net\csc.exe" -nologo -optimize -codepage:65001 -platform:x64 -target:winexe "-out:$Out" `
        "-win32manifest:$PSScriptRoot\lcd.manifest" "-win32icon:$PSScriptRoot\wonder.ico" `
        "-resource:$app,app" "-resource:$PSScriptRoot\wonder.ico,wonder.ico" "-resource:$gz,ffmpeg.gz" "-resource:$PSScriptRoot\app.config,app.config" "-resource:$PSScriptRoot\pilote\PawnIO_setup.exe,PawnIO_setup.exe" $capteurs $fonds $licences "-lib:$net,$net\WPF" `
        -r:System.dll -r:System.Core.dll -r:System.Xaml.dll -r:WindowsBase.dll -r:PresentationCore.dll -r:PresentationFramework.dll `
        "$PSScriptRoot\Installateur.cs" "$PSScriptRoot\Version.cs"
    if ($LASTEXITCODE) { throw 'compilation echouee' }
}
finally { foreach ($f in $app, $gz) { if (Test-Path $f) { Remove-Item $f } } }
