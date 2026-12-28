# Fills the winget manifests of packaging/winget with a version and its installer hash, into dist/winget.
# ci.yml checks them with 0.0.0; winget.yml sends them to microsoft/winget-pkgs.
param(
  [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
  [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$Sha256
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
$null = New-Item dist/winget -ItemType Directory -Force
Get-ChildItem packaging/winget -Filter *.yaml | ForEach-Object {
  (Get-Content $_ -Raw).Replace('PackageVersion: 0.0.0', "PackageVersion: $Version").Replace('/v0.0.0', "/v$Version").Replace('0' * 64, $Sha256.ToUpperInvariant()) |
    Set-Content "dist/winget/$($_.Name)" -NoNewline
}
