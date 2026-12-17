# Builds the game and the release zip.
# Usage: .\build.ps1            -> dist\LastTitanStanding\ (exe, raylib.dll, software\) + dist\LastTitanStanding-win-x64.zip
#        .\build.ps1 -Test      -> also runs the automated play-throughs
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Mesa software renderer (fallback for PCs without a usable graphics driver), fetched once and verified
$mesaDir = Join-Path $PSScriptRoot 'third_party\mesa'
if (-not (Test-Path (Join-Path $mesaDir 'libgallium_wgl.dll'))) {
  New-Item -ItemType Directory -Force -Path $mesaDir | Out-Null
  $archive = Join-Path $env:TEMP 'mesa3d-26.3.1-release-msvc.7z'
  Invoke-WebRequest 'https://github.com/pal1000/mesa-dist-win/releases/download/26.3.1/mesa3d-26.3.1-release-msvc.7z' -OutFile $archive
  $hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLower()
  if ($hash -ne '64e84cf13d67dd354640bf443ed0445e6a83afd06a5729f0750b3744d633b3f1') { throw "Mesa archive checksum mismatch: $hash" }
  $tmp = Join-Path $env:TEMP 'mesa_extract'; New-Item -ItemType Directory -Force -Path $tmp | Out-Null
  & "$env:WINDIR\System32\tar.exe" -xf $archive -C $tmp x64/opengl32.dll x64/libgallium_wgl.dll
  Copy-Item "$tmp\x64\*.dll" $mesaDir -Force
}

if (Test-Path dist) { Remove-Item dist -Recurse -Force }
$out = 'dist\LastTitanStanding'
# raylib.dll is shipped next to the exe (not unpacked to %TEMP% at every start, which antivirus tools dislike)
dotnet publish LastTitan.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
New-Item -ItemType Directory -Force -Path "$out\software" | Out-Null
Copy-Item "$mesaDir\*.dll" "$out\software" -Force
Copy-Item 'third_party\MESA-NOTICE.txt' "$out\software\NOTICE.txt" -Force
@"
LAST TITAN STANDING
===================
Start: LastTitanStanding.exe   (keep raylib.dll and the "software" folder next to it)

If Windows shows "Windows protected your PC": click "More info" -> "Run anyway".
The game checks your graphics on first start and picks the right quality automatically.
No compatible graphics driver? It switches to software graphics by itself (slower).
Needs Windows 10 or 11 (64-bit).
"@ | Set-Content "$out\README.txt" -Encoding UTF8
Compress-Archive -Path "$out\*" -DestinationPath dist\LastTitanStanding-win-x64.zip -Force

if ($Test) {
  $at = Join-Path $PSScriptRoot 'dist\autotest'
  Start-Process -Wait "$out\LastTitanStanding.exe" -ArgumentList '--autotest', $at
  Start-Process -Wait "$out\LastTitanStanding.exe" -ArgumentList '--autotest', "$at\bosses", '--bosses'
  Get-Content "$at\log.txt", "$at\bosses\log.txt" | Select-String 'Graphics|PERF|STATE victory|FATAL|failed'
}
Get-ChildItem $out -Recurse -File | Format-Table @{n='File';e={$_.FullName.Substring((Resolve-Path $out).Path.Length+1)}}, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
Get-Item dist\LastTitanStanding-win-x64.zip | Format-Table Name, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
