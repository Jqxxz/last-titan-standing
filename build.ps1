# Builds the standalone game exe and the release zip.
# Usage: .\build.ps1            -> dist\LastTitanStanding.exe + dist\LastTitanStanding-win-x64.zip
#        .\build.ps1 -Test      -> also runs the automated play-through (screenshots in dist\autotest)
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
dotnet publish LastTitan.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Compress-Archive -Path dist\LastTitanStanding.exe -DestinationPath dist\LastTitanStanding-win-x64.zip -Force
if ($Test) {
  $out = Join-Path $PSScriptRoot 'dist\autotest'
  Start-Process -Wait dist\LastTitanStanding.exe -ArgumentList '--autotest', $out
  Start-Process -Wait dist\LastTitanStanding.exe -ArgumentList '--autotest', "$out\bosses", '--bosses'
  Get-Content "$out\log.txt", "$out\bosses\log.txt" | Select-String 'PERF|STATE victory|FATAL|failed'
}
Get-Item dist\LastTitanStanding.exe, dist\LastTitanStanding-win-x64.zip | Format-Table Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
