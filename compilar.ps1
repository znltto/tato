$ErrorActionPreference='Stop'
# Compila o Tato.exe. Precisa do Visual Studio 2022 (ou Build Tools) com o SDK do Windows 10/11.
$csc = Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe','C:\Program Files (x86)\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
$winmd = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.*\Windows.winmd' | Sort-Object { [version]$_.Directory.Name } | Select-Object -Last 1
$fw="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $gac="$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"
$ref=@($winmd.FullName,"$fw\System.Runtime.WindowsRuntime.dll")+@('System.Runtime','System.Runtime.InteropServices.WindowsRuntime' | ForEach-Object { (Get-ChildItem "$gac\$_\*\$_.dll" | Select-Object -First 1).FullName })+@('System.Core','System.Drawing','System.Web.Extensions' | ForEach-Object { "$fw\$_.dll" })+@('PresentationFramework','PresentationCore','WindowsBase' | ForEach-Object { "$fw\WPF\$_.dll" })+@("$fw\System.Xaml.dll")
& $csc.FullName /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 /resource:"$PSScriptRoot\src\Janela.xaml,Janela.xaml" /resource:"$PSScriptRoot\src\marca.png,marca.png" /win32manifest:"$PSScriptRoot\src\app.manifest" /win32icon:"$PSScriptRoot\src\app.ico" /out:"$PSScriptRoot\Tato.exe" ($ref | ForEach-Object { "/r:$_" }) "$PSScriptRoot\src\Hid.cs" "$PSScriptRoot\src\App.cs" "$PSScriptRoot\src\Ia.cs"
if ($LASTEXITCODE -ne 0) { exit 1 }; 'Compilado'
