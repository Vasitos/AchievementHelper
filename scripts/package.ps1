# Builds the downloads into dist/: Windows portable .exe, Windows Inno Setup installer and Linux .tar.gz.
# semantic-release runs this on Windows with the version it computed; ci.yml runs it with 0.0.0.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
if (Test-Path dist) { Remove-Item dist -Recurse -Force }

# Asset names carry no version so releases/latest/download/<name> links never change.
$portable = 'dist/AchievementHelper-Portable-x64.exe'
$setup = 'dist/AchievementHelper-Setup-x64.exe'
$linux = 'dist/AchievementHelper-Linux-x64.tar.gz'

function Publish-App([string]$Rid, [string]$Output) {
  # Avalonia's native libraries (Skia, HarfBuzz) go inside the single file.
  dotnet publish src/AchievementHelper -c Release -r $Rid --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=false `
    -p:DebugType=none `
    -p:Version=$Version `
    -p:IncludeSourceRevisionInInformationalVersion=false `
    -o $Output
  if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $Rid ($LASTEXITCODE)" }
}

Publish-App win-x64 dist/app

# A build that does not start must stop the release before the tag exists.
$app = Start-Process dist/app/AchievementHelper.exe -PassThru
Start-Sleep 8
if ($app.HasExited) { throw "App closed on startup with code $($app.ExitCode)" }
Stop-Process -Id $app.Id -Force
$app.WaitForExit()

$iscc = (Get-Command iscc -ErrorAction SilentlyContinue)?.Source ?? "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
& $iscc "/DAppVersion=$Version" packaging\windows\installer.iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }

Move-Item dist/app/AchievementHelper.exe $portable
Remove-Item dist/app -Recurse -Force

# scripts/check-linux.sh starts this same build on Linux before a release.
Publish-App linux-x64 dist/linux
& "$PSScriptRoot/pack-linux.ps1" -Binary dist/linux/AchievementHelper -Archive $linux
Remove-Item dist/linux -Recurse -Force

Get-Item $setup, $portable, $linux | ForEach-Object {
  "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
} | Set-Content dist/SHA256SUMS.txt
Get-ChildItem dist | Select-Object Name, Length
