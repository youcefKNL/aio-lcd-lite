# Compile WonderVision.exe avec le compilateur fourni par Windows.
param([string]$Out = "$PSScriptRoot\..\WonderVision.exe", [string]$Manifest = "$PSScriptRoot\lcd.manifest")
$ErrorActionPreference = 'Stop'
$net = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
& "$net\csc.exe" -nologo -optimize -codepage:65001 -platform:x64 -target:winexe -main:App "-out:$Out" `
    "-win32manifest:$Manifest" "-win32icon:$PSScriptRoot\wonder.ico" `
    "-resource:$PSScriptRoot\Fenetre.xaml,Fenetre.xaml" "-resource:$PSScriptRoot\wonder.ico,wonder.ico" "-lib:$net,$net\WPF" `
    "-r:$PSScriptRoot\capteurs\LibreHardwareMonitorLib.dll" -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Web.Extensions.dll -r:System.Xaml.dll -r:Microsoft.VisualBasic.dll `
    -r:WindowsBase.dll -r:PresentationCore.dll -r:PresentationFramework.dll `
    "$PSScriptRoot\WonderVision.cs" "$PSScriptRoot\Contenu.cs" "$PSScriptRoot\Scene.cs" "$PSScriptRoot\Lcd.cs" "$PSScriptRoot\Version.cs" "$PSScriptRoot\Capteurs.cs" "$PSScriptRoot\MiseAJour.cs"
if ($LASTEXITCODE) { throw 'compilation echouee' }
