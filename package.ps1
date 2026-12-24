# Builds the DLL and lays out out/GameData/KerbinFauna, ready to copy into a KSP install (this script never writes to one).
# -Zip also makes out/KerbinFauna-<version>.zip, the release download.
param([switch]$Zip)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet build KerbinFauna.csproj -c Release -v q -o "$PSScriptRoot\bin" "-p:NoTests=$($Zip.IsPresent.ToString().ToLower())" --no-incremental | Out-Null
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$dst = "$PSScriptRoot\out\GameData\KerbinFauna"
if (Test-Path "$PSScriptRoot\out") { Remove-Item -Recurse -Force "$PSScriptRoot\out" }
New-Item -ItemType Directory -Force "$dst\Plugins" | Out-Null
Copy-Item "$PSScriptRoot\bin\KerbinFauna.dll" "$dst\Plugins\"
Copy-Item -Recurse "$PSScriptRoot\GameData\*" $dst
# the models: built outside this repo (work\kk\fauna-tools\build-fauna-bundle.ps1) and too big for git; without them every species is a placeholder.
# In a fresh clone, put the fauna.bundle of a release zip next to this script.
$bundle = "$PSScriptRoot\..\..\work\kk\fauna-bundle\fauna.bundle", "$PSScriptRoot\fauna.bundle" | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($bundle) { Copy-Item $bundle "$dst\fauna.bundle" } elseif ($Zip) { throw 'no fauna.bundle: a release needs the models' } else { Write-Warning 'no fauna.bundle: placeholders only' }
# measured with another bundle, every model would be measured again at a player's first start
if ($Zip -and -not (Select-String -Quiet -SimpleMatch "// bundle $((Get-FileHash $bundle -Algorithm SHA1).Hash)" "$PSScriptRoot\GameData\measured.txt")) { throw 'GameData\measured.txt was made with another fauna.bundle: see its first lines' }
# KSP Retooled's (Unity 6) shaders, by work\kk\fauna-tools\build-fauna-bundle6.ps1; the models are the same (FaunaWorld.Shaders)
$six = Get-ChildItem "$PSScriptRoot\..\..\work\kk\fauna-bundle6\fauna-shaders-*.bundle" -ErrorAction SilentlyContinue
if ($six) { Copy-Item $six.FullName $dst }
Copy-Item "$PSScriptRoot\LICENSE", "$PSScriptRoot\CREDITS.md", "$PSScriptRoot\README.md", "$PSScriptRoot\CREATORS.md", "$PSScriptRoot\CHANGELOG.md" $dst
# the worked own-behaviour example as source; its cfg as .txt (KSP reads every .cfg in GameData, and the example's DLL isn't there)
New-Item -ItemType Directory -Force "$dst\Examples\Behaviour" | Out-Null
Copy-Item "$PSScriptRoot\Examples\Behaviour\ClapclapCircle.cs", "$PSScriptRoot\Examples\Behaviour\ClapclapCircle.csproj" "$dst\Examples\Behaviour\"
Copy-Item "$PSScriptRoot\Examples\Behaviour\GameData\KerbinFaunaExample\ClapclapCircle.cfg" "$dst\Examples\Behaviour\ClapclapCircle.cfg.txt"
Get-ChildItem -Recurse $dst | ForEach-Object { $_.FullName.Substring($dst.Length + 1) }
if ($Zip) {
    $v = (Get-Content "$dst\KerbinFauna.version" -Raw | ConvertFrom-Json).VERSION
    $file = "KerbinFauna-$($v.MAJOR).$($v.MINOR).$($v.PATCH).zip"
    & "$env:SystemRoot\System32\tar.exe" -a -c -f "$PSScriptRoot\out\$file" -C "$PSScriptRoot\out" GameData   # Compress-Archive here writes backslash paths
    if ($LASTEXITCODE) { throw 'zip failed' }
    "out\$file"
}
