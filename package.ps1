# Builds the DLL and lays out out/GameData/KerbinFauna, ready to copy into a KSP install (this script never writes to one).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet build KerbinFauna.csproj -c Release -v q -o "$PSScriptRoot\bin" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$dst = "$PSScriptRoot\out\GameData\KerbinFauna"
if (Test-Path "$PSScriptRoot\out") { Remove-Item -Recurse -Force "$PSScriptRoot\out" }
New-Item -ItemType Directory -Force "$dst\Plugins" | Out-Null
Copy-Item "$PSScriptRoot\bin\KerbinFauna.dll" "$dst\Plugins\"
Copy-Item -Recurse "$PSScriptRoot\GameData\*" $dst
Copy-Item "$PSScriptRoot\LICENSE", "$PSScriptRoot\CREDITS.md", "$PSScriptRoot\README.md" $dst
Get-ChildItem -Recurse $dst | ForEach-Object { $_.FullName.Substring($dst.Length + 1) }
