# Builds the two Windows downloads into dist/: portable .exe and Inno Setup installer.
# semantic-release runs this with the version it computed; ci.yml runs it with 0.0.0.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
if (Test-Path dist) { Remove-Item dist -Recurse -Force }

# Asset names carry no version so releases/latest/download/<name> links never change.
$portable = 'dist/AchievementHelper-Portable-x64.exe'
$setup = 'dist/AchievementHelper-Setup-x64.exe'

# Without IncludeAllContentForSelfExtract, WPF cannot load DirectWriteForwarder.dll and the app never starts.
dotnet publish src/AchievementHelper -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeAllContentForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:Version=$Version `
  -o dist/app
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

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

Get-Item $setup, $portable | ForEach-Object {
  "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
} | Set-Content dist/SHA256SUMS.txt
Get-ChildItem dist | Select-Object Name, Length
