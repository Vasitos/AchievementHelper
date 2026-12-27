# Packs the Linux binary. Windows has no executable permission, so the archive entry sets it explicitly.
param([Parameter(Mandatory)][string]$Binary, [Parameter(Mandatory)][string]$Archive)

$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$file = [IO.File]::Create([IO.Path]::Combine($root, $Archive))
$gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::Fastest)
$tar = [System.Formats.Tar.TarWriter]::new($gzip)
$data = [IO.File]::OpenRead([IO.Path]::Combine($root, $Binary))
try {
  $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, 'AchievementHelper')
  $entry.Mode = [IO.UnixFileMode][Convert]::ToInt32('755', 8)
  $entry.DataStream = $data
  $tar.WriteEntry($entry)
}
finally {
  $data.Dispose()
  $tar.Dispose()
  $gzip.Dispose()
  $file.Dispose()
}
