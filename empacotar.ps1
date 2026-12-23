# Junta o Tato.exe, as fontes e o receptor em dist\Tato e cria o .zip. Rode antes compilar.ps1 e receptor/compilar.sh.
$ErrorActionPreference='Stop'
$out="$PSScriptRoot\dist\Tato"; $zip="$PSScriptRoot\dist\Tato-windows-x64.zip"
foreach ($f in "$PSScriptRoot\Tato.exe","$PSScriptRoot\receptor\pronto\uxplay.exe") { if (-not (Test-Path $f)) { throw "Falta $f" } }
if (Test-Path "$PSScriptRoot\dist") { Remove-Item "$PSScriptRoot\dist" -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
Copy-Item "$PSScriptRoot\Tato.exe","$PSScriptRoot\LICENSE" $out
Copy-Item "$PSScriptRoot\src\fontes" $out -Recurse
Copy-Item "$PSScriptRoot\receptor\pronto" "$out\receptor" -Recurse
Compress-Archive $out $zip
'{0}: {1:N1} MB' -f $zip,((Get-Item $zip).Length/1MB)
