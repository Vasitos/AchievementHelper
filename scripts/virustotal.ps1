# Uploads the release downloads to VirusTotal API v3, waits for the scan results
# while respecting the free tier quota (4 requests/min), and updates the GitHub release notes.
param(
  [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
  [Parameter(Mandatory)][string]$Directory
)

$ErrorActionPreference = 'Stop'

if (-not $env:VIRUSTOTAL_API_KEY) {
  throw 'VIRUSTOTAL_API_KEY environment variable is required.'
}

$assets = @(
  'AchievementHelper-Setup-x64.exe',
  'AchievementHelper-Portable-x64.exe',
  'AchievementHelper-Linux-x64.tar.gz'
)

$sumsPath = Join-Path $Directory 'SHA256SUMS.txt'
if (-not (Test-Path -LiteralPath $sumsPath)) {
  throw "Missing $sumsPath"
}
$sumsContent = Get-Content -LiteralPath $sumsPath -Raw

# Verify every release download exists and matches SHA256SUMS.txt before uploading.
$targets = foreach ($name in $assets) {
  $filePath = Join-Path $Directory $name
  if (-not (Test-Path -LiteralPath $filePath)) {
    throw "Missing release asset: $filePath"
  }
  $actualHash = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
  $escapedName = [Regex]::Escape($name)
  if ($sumsContent -notmatch "(?m)^([0-9a-f]{64})  $escapedName\r?$") {
    throw "SHA256SUMS.txt has no entry for $name"
  }
  if ($Matches[1] -ne $actualHash) {
    throw "SHA-256 mismatch for ${name}: expected $($Matches[1]), got $actualHash"
  }
  [PSCustomObject]@{
    Name       = $name
    File       = Get-Item -LiteralPath $filePath
    Sha256     = $actualHash
    ReportUrl  = "https://www.virustotal.com/gui/file/$actualHash"
    AnalysisId = $null
    Completed  = $false
    Detections = $null
    Scanners   = $null
  }
}

$vtHeaders = @{
  'x-apikey' = $env:VIRUSTOTAL_API_KEY
  'Accept'   = 'application/json'
}
$script:lastVtRequestUtc = [DateTimeOffset]::MinValue
$minIntervalSeconds = 16 # Free tier allows 4 requests/minute (1 every 15s).
$directUploadMaxBytes = 30MB # VirusTotal /files limit is 32 MB including multipart boundaries.
$maxUploadBytes = 650MB

function Wait-VtQuota {
  $elapsed = ([DateTimeOffset]::UtcNow - $script:lastVtRequestUtc).TotalSeconds
  if ($elapsed -lt $minIntervalSeconds) {
    $wait = [Math]::Ceiling($minIntervalSeconds - $elapsed)
    if ($wait -gt 0) { Start-Sleep -Seconds $wait }
  }
  $script:lastVtRequestUtc = [DateTimeOffset]::UtcNow
}

function Invoke-VtApi {
  param(
    [Parameter(Mandatory)][string]$Method,
    [Parameter(Mandatory)][string]$Uri,
    [hashtable]$Form,
    [switch]$AllowNotFound
  )

  for ($attempt = 1; $attempt -le 3; $attempt++) {
    Wait-VtQuota
    try {
      if ($Form) {
        return Invoke-RestMethod -Method $Method -Uri $Uri -Headers $vtHeaders -Form $Form -TimeoutSec 300
      }
      return Invoke-RestMethod -Method $Method -Uri $Uri -Headers $vtHeaders -TimeoutSec 60
    } catch {
      $statusCode = $null
      if ($_.Exception.PSObject.Properties['Response'] -and $_.Exception.Response) {
        $statusCode = [int]$_.Exception.Response.StatusCode
      }
      if ($AllowNotFound -and $statusCode -eq 404) {
        return $null
      }
      if ($statusCode -eq 429 -and $attempt -lt 3) {
        Write-Host "VirusTotal rate limit hit (429). Waiting 65s before retry $attempt..."
        Start-Sleep -Seconds 65
        continue
      }
      throw
    }
  }
}

function Set-ScanCounts {
  param($Target, $Stats)
  if (-not $Stats) { return $false }
  $malicious  = if ($null -ne $Stats.malicious)  { [int]$Stats.malicious }  else { 0 }
  $suspicious = if ($null -ne $Stats.suspicious) { [int]$Stats.suspicious } else { 0 }
  $undetected = if ($null -ne $Stats.undetected) { [int]$Stats.undetected } else { 0 }
  $harmless   = if ($null -ne $Stats.harmless)   { [int]$Stats.harmless }   else { 0 }
  $total = $malicious + $suspicious + $undetected + $harmless
  if ($total -le 0) { return $false }

  $Target.Detections = $malicious + $suspicious
  $Target.Scanners   = $total
  $Target.Completed  = $true
  return $true
}

# 1. Check existing VirusTotal reports by SHA-256; upload any file not yet analyzed.
foreach ($item in $targets) {
  Write-Host "Checking VirusTotal for $($item.Name) ($($item.Sha256))..."
  $existing = Invoke-VtApi -Method Get -Uri "https://www.virustotal.com/api/v3/files/$($item.Sha256)" -AllowNotFound
  if ($existing -and (Set-ScanCounts -Target $item -Stats $existing.data.attributes.last_analysis_stats)) {
    Write-Host "Found existing report for $($item.Name): $($item.Detections) / $($item.Scanners)"
    continue
  }

  if ($item.File.Length -gt $maxUploadBytes) {
    Write-Warning "$($item.Name) exceeds VirusTotal 650 MB upload limit ($($item.File.Length) bytes)."
    continue
  }

  $uploadUri = 'https://www.virustotal.com/api/v3/files'
  if ($item.File.Length -gt $directUploadMaxBytes) {
    Write-Host "Requesting large-file upload URL for $($item.Name) ($([Math]::Round($item.File.Length / 1MB, 1)) MB)..."
    $urlResp = Invoke-VtApi -Method Get -Uri 'https://www.virustotal.com/api/v3/files/upload_url'
    if (-not $urlResp.data) { throw "VirusTotal did not return an upload_url for $($item.Name)" }
    $uploadUri = [string]$urlResp.data
  }

  Write-Host "Uploading $($item.Name) to VirusTotal..."
  $uploadResp = Invoke-VtApi -Method Post -Uri $uploadUri -Form @{ file = $item.File }
  $item.AnalysisId = [string]$uploadResp.data.id
  Write-Host "Uploaded $($item.Name) -> analysis $($item.AnalysisId)"
}

# 2. Poll pending analyses until completed or timeout (~20 minutes).
$deadline = [DateTimeOffset]::UtcNow.AddMinutes(20)
while (([DateTimeOffset]::UtcNow -lt $deadline) -and ($targets | Where-Object { -not $_.Completed -and $_.AnalysisId })) {
  foreach ($item in ($targets | Where-Object { -not $_.Completed -and $_.AnalysisId })) {
    if ([DateTimeOffset]::UtcNow -ge $deadline) { break }
    $analysis = Invoke-VtApi -Method Get -Uri "https://www.virustotal.com/api/v3/analyses/$($item.AnalysisId)"
    $status = [string]$analysis.data.attributes.status
    Write-Host "Analysis for $($item.Name): $status"
    if ($status -eq 'completed') {
      if (-not (Set-ScanCounts -Target $item -Stats $analysis.data.attributes.stats)) {
        $fileReport = Invoke-VtApi -Method Get -Uri "https://www.virustotal.com/api/v3/files/$($item.Sha256)" -AllowNotFound
        if ($fileReport) { [void](Set-ScanCounts -Target $item -Stats $fileReport.data.attributes.last_analysis_stats) }
      }
      $item.Completed = $true
    }
  }
}

# 3. Build the Markdown section and update the GitHub Release body idempotently.
$lines = @(
  '<!-- virustotal:start -->',
  '### VirusTotal',
  '',
  '| Archivo | Detecciones | Reporte |',
  '| --- | --- | --- |'
)
foreach ($item in $targets) {
  $resultCell = if ($null -ne $item.Scanners -and $item.Scanners -gt 0) {
    "``$($item.Detections) / $($item.Scanners)``"
  } else {
    'En análisis'
  }
  $lines += "| ``$($item.Name)`` | $resultCell | [Ver en VirusTotal]($($item.ReportUrl)) |"
}
$lines += '<!-- virustotal:end -->'
$vtBlock = ($lines -join "`n")

$tag = "v$Version"
$currentBody = gh release view $tag --json body --jq '.body'
if ($LASTEXITCODE -ne 0) { throw "Failed to read GitHub release $tag" }
if ($null -eq $currentBody) { $currentBody = '' }

$pattern = '(?s)<!-- virustotal:start -->.*?<!-- virustotal:end -->'
$updatedBody = if ($currentBody -match $pattern) {
  [Regex]::Replace($currentBody, $pattern, $vtBlock)
} elseif ([string]::IsNullOrWhiteSpace($currentBody)) {
  $vtBlock
} else {
  "$($currentBody.TrimEnd())`n`n$vtBlock"
}

$notesFile = Join-Path ([IO.Path]::GetTempPath()) "vt-release-notes-$Version.md"
[IO.File]::WriteAllText($notesFile, $updatedBody, [Text.UTF8Encoding]::new($false))
try {
  gh release edit $tag --notes-file $notesFile
  if ($LASTEXITCODE -ne 0) { throw "Failed to update GitHub release notes for $tag" }
  Write-Host "Updated GitHub release $tag with VirusTotal results."
} finally {
  Remove-Item -LiteralPath $notesFile -Force -ErrorAction SilentlyContinue
}
