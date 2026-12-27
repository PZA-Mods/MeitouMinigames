# PZA's Cat Crawlers for Meitou: build the code mod and stage its install folder. Author: PZA. Licence: GPLv3 or later.
#
#   .\build.ps1            build Release, stage out\PZACatCrawlers\ (PZACatCrawlers.Meitou.dll, meitou.json, PZACatCrawlers.mod, art\, lang\)
#   .\build.ps1 -Check     build and run the fuzz harness (used by release checks; never starts the game)
#   .\build.ps1 -Fuzz      also run the fuzz harness (tests\fuzz, PZA's Meitou UI fuzz kit); it never starts the game
#   -MeitouDir <dir>       the unpacked Meitou release to build against (default: MeitouDir in mod\local.props, git-ignored)
#   -SceneMeitouDir <dir>  a Meitou 0.39+ (pose and camera modifiers) for the live arm-wrestling scene; without it that assembly is not built
#   -NetMeitouDir <dir>    a Meitou with the networked mod API for the net shim (default: the 0.27.1-nightly.20261213.3 build the csproj names)
#   -HooksMeitouDir <dir>  a Meitou 0.23.0+ for the official hooks (default: -NetMeitouDir; it then loads from that version on)
#   -Sanjin                the card duel Sanjin, not released yet (user, 2026-12-05: the Workshop update goes out "without ... sanjin yet"):
#                          defines SANJIN (its right-click row and debug command) and stages its card art (mod\art-sanjin\duel -> art\duel).
#                          Also on with the environment variable PZA_SANJIN=1. Without it the build is the released game: no Sanjin.
#
# The art (mod\art\*.png) is drawn by tools\art\make_cards.py and committed; this script only copies it.
# It installs nothing. out\ is git-ignored.
param(
    [switch]$Check,
    [switch]$Fuzz,
    [string]$MeitouDir = "",
    [string]$ShaderMeitouDir = "",
    [string]$NetMeitouDir = "",
    [string]$SceneMeitouDir = "",
    [string]$HooksMeitouDir = "",
    [switch]$Sanjin
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$localProps = Join-Path $here "local.props"
if ($MeitouDir -eq "" -and (Test-Path $localProps)) { $MeitouDir = ([xml](Get-Content $localProps -Raw)).Project.PropertyGroup.MeitouDir }
if (-not $MeitouDir) { throw "Set -MeitouDir <unpacked Meitou release> or create mod\local.props (see the comment in the csproj)" }
$MeitouDir = [System.IO.Path]::GetFullPath($MeitouDir)
if (-not (Test-Path (Join-Path $MeitouDir "MeitouClient.dll"))) { throw "MeitouClient.dll not found in $MeitouDir" }

if ($env:PZA_SANJIN -eq "1") { $Sanjin = $true }
& dotnet build (Join-Path $here "PZACatCrawlers.Meitou.csproj") -c Release -nologo "-p:MeitouDir=$MeitouDir" "-p:PzaSanjin=$(if ($Sanjin) { 'true' } else { 'false' })"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

$bin = Get-ChildItem (Join-Path $here "bin\Release") -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$stage = Join-Path $here "out\PZACatCrawlers"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force (Join-Path $stage "art") | Out-Null
New-Item -ItemType Directory -Force (Join-Path $stage "lang") | Out-Null
Copy-Item (Join-Path $bin.FullName "PZACatCrawlers.Meitou.dll") $stage -Force
# the shader-drawn Overcharge machine (prototype): its own assembly, built against a Meitou with PostTexture (0.27.1+); the main mod
# starts it by reflection only on such a game (ShaderLink), so the mod still loads on every Meitou its gameVersion allows
$shaderProj = Join-Path $here "..\shader\PZACatCrawlers.Shader.csproj"
$shaderArgs = @("build", $shaderProj, "-c", "Release", "-nologo")
if (-not $ShaderMeitouDir -and $NetMeitouDir) { $ShaderMeitouDir = $NetMeitouDir }
if ($ShaderMeitouDir) { $shaderArgs += "-p:ShaderMeitouDir=$ShaderMeitouDir" }
& dotnet @shaderArgs
if ($LASTEXITCODE -ne 0) { throw "shader build failed" }
Copy-Item (Join-Path $here "..\shader\bin\Release\net11.0\PZACatCrawlers.Shader.dll") $stage -Force
# the net shim (multiplayer): its own assembly, built against a Meitou with the networked mod API (0.27.1 nightlies); the main mod loads
# it by name only on such a game (NetLink), so the mod still loads on every Meitou its gameVersion allows. At the folder's root (multiplayer
# parity hashes it), not in meitou.json's assemblies.
$netProj = Join-Path $here "..\net\PZACatCrawlers.Net.csproj"
$netArgs = @("build", $netProj, "-c", "Release", "-nologo", "-p:MainDll=$(Join-Path $bin.FullName 'PZACatCrawlers.Meitou.dll')")
if ($NetMeitouDir) { $netArgs += "-p:NetMeitouDir=$NetMeitouDir" }
& dotnet @netArgs
if ($LASTEXITCODE -ne 0) { throw "net shim build failed" }
Copy-Item (Join-Path $here "..\net\bin\Release\net11.0\PZACatCrawlers.Net.dll") $stage -Force
# Meitou's official hooks (the dealer's "yes", the answer keys): its own assembly, built against 0.23.0+; the main mod loads it by name
# only on such a game (HookLink) and keeps its own patches otherwise. At the folder's root, not in meitou.json's assemblies.
if (-not $HooksMeitouDir) { $HooksMeitouDir = $NetMeitouDir }
if ($HooksMeitouDir) {
    & dotnet build (Join-Path $here "..\hooks\PZACatCrawlers.Hooks.csproj") -c Release -nologo "-p:MainDll=$(Join-Path $bin.FullName 'PZACatCrawlers.Meitou.dll')" "-p:HooksMeitouDir=$HooksMeitouDir"
    if ($LASTEXITCODE -ne 0) { throw "hooks build failed" }
    Copy-Item (Join-Path $here "..\hooks\bin\Release\net11.0\PZACatCrawlers.Hooks.dll") $stage -Force
} else { Write-Host "  (no -HooksMeitouDir: PZACatCrawlers.Hooks.dll not built; the mod's own patches are used)" }
# the live arm-wrestling scene: its own assembly, built against a Meitou with pose and camera modifiers (0.39+); the main mod loads it by
# name only on such a game (SceneLink). At the folder's root, not in meitou.json's assemblies.
if ($SceneMeitouDir) {
    $sceneProj = Join-Path $here "..\scene\PZACatCrawlers.Scene.csproj"
    & dotnet build $sceneProj -c Release -nologo "-p:MainDll=$(Join-Path $bin.FullName 'PZACatCrawlers.Meitou.dll')" "-p:SceneMeitouDir=$SceneMeitouDir"
    if ($LASTEXITCODE -ne 0) { throw "scene build failed" }
    Copy-Item (Join-Path $here "..\scene\bin\Release\net11.0\PZACatCrawlers.Scene.dll") $stage -Force
} else { Write-Host "  (no -SceneMeitouDir: PZACatCrawlers.Scene.dll not built; arm wrestling shows the painted arms)" }
Copy-Item (Join-Path $here "meitou.json") $stage -Force
Copy-Item (Join-Path $here "PZACatCrawlers.mod") $stage -Force
Copy-Item (Join-Path $here "art\*.png") (Join-Path $stage "art") -Force
# sub-folders of art (art\overcharge: Overcharge's sprites, toolsrt\overcharge) keep their folder
Get-ChildItem (Join-Path $here "art") -Directory | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $stage "art") -Recurse -Force
}
if ($Sanjin) {
    Copy-Item (Join-Path $here "art-sanjin\duel") (Join-Path $stage "art") -Recurse -Force
    # Sanjin's own type (SIL OFL 1.1, the licences go with the files)
    New-Item -ItemType Directory -Force (Join-Path $stage "fonts") | Out-Null
    Copy-Item (Join-Path $here "art-sanjin\fonts\*") (Join-Path $stage "fonts") -Force
    Write-Host "Sanjin: ON (card art and fonts staged)"
}
else { Write-Host "Sanjin: off (the released game)" }
if (Test-Path (Join-Path $here "lang\*.txt")) { Copy-Item (Join-Path $here "lang\*.txt") (Join-Path $stage "lang") -Force }
if (Test-Path (Join-Path $here "buildings")) { Copy-Item (Join-Path $here "buildings") $stage -Recurse -Force }
if (Test-Path (Join-Path $here "leveldata")) { Copy-Item (Join-Path $here "leveldata") $stage -Recurse -Force }
if (Test-Path (Join-Path $here "*.glsl")) { Copy-Item (Join-Path $here "*.glsl") $stage -Force }   # the casino N's lighting hook (meitou.json "lighting")
if (Test-Path (Join-Path $here "pit")) { Copy-Item (Join-Path $here "pit") $stage -Recurse -Force }   # pit fighting's data (creatures, moves, tiers)
if (Test-Path (Join-Path $here "race")) { Copy-Item (Join-Path $here "race") $stage -Recurse -Force }   # the foot race's data (track, classes, odds)
if (Test-Path (Join-Path $here "anim")) { Copy-Item (Join-Path $here "anim") $stage -Recurse -Force }   # the pit dogs' own clips (PZA's Kenshi Motion Lab, keys only)
if (Test-Path (Join-Path $here "sounds")) { Copy-Item (Join-Path $here "sounds") $stage -Recurse -Force }   # loose 16-bit WAVs (Meitou PostSound)

Write-Host "staged $stage :"
Get-ChildItem $stage | ForEach-Object { Write-Host ("  {0,-30} {1,8}" -f $_.Name, $(if ($_.PSIsContainer) { "{0} files" -f (Get-ChildItem $_.FullName).Count } else { "$($_.Length) bytes" })) }

if ($Fuzz -or $Check) {
    $fuzzRunner = Join-Path $here "..\..\PZAMeitouUi\fuzz\run_fuzz.ps1"
    if (Test-Path $fuzzRunner) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $fuzzRunner -Repo (Join-Path $here "..") -MeitouDir $MeitouDir
        if ($LASTEXITCODE -ne 0) { throw "fuzz FAILED ($LASTEXITCODE): report in tests\out\fuzz\fuzz-report.txt" }
    } elseif ($Fuzz) {
        throw "fuzz runner not found at $fuzzRunner"
    }
}
