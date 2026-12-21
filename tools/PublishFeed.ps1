param([Parameter(Mandatory=$true)][string]$Tag,[string]$Repository='talmidhon/Tempo')
$ErrorActionPreference='Stop'
if($Repository -ne 'talmidhon/Tempo' -or $Tag -notmatch '^v\d+\.\d+\.\d+$') { throw 'Unexpected repository/tag' }
$release=gh api "repos/$Repository/releases/tags/$Tag" | ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $release.draft -or $release.prerelease) { throw 'Only published stable releases may update the feed' }
$latest=gh api "repos/$Repository/releases/latest" | ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or $latest.tag_name -ne $Tag) { throw 'Feed must point to latest stable release' }
$asset=@($release.assets | Where-Object name -EQ 'Tempo_Setup.exe')
if($asset.Count -ne 1) { throw 'Missing release installer' }
$temp=Join-Path ([IO.Path]::GetTempPath()) ('tempo-feed-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
 gh release download $Tag --repo $Repository --dir $temp --pattern 'Tempo_Setup.exe'
 if($LASTEXITCODE -ne 0) { throw 'Release asset download failed' }
 $exe=Join-Path $temp 'Tempo_Setup.exe'
 $hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
 # GitHub records the digest of each uploaded asset.
 if($asset[0].digest -and $asset[0].digest -ne "sha256:$hash") { throw 'Checksum mismatch' }
 # The installer must carry the version of the tag.
 $fileVersion=[version](Get-Item -LiteralPath $exe).VersionInfo.FileVersionRaw
 $version=$Tag.Substring(1)
 if([version]::new($fileVersion.Major,$fileVersion.Minor,$fileVersion.Build) -ne [version]$version) { throw 'Release/installer version mismatch' }
 $oldPath=Join-Path (Split-Path $PSScriptRoot -Parent) 'version.json'
 if(Test-Path -LiteralPath $oldPath) {
  $old=Get-Content -LiteralPath $oldPath -Raw -Encoding UTF8 | ConvertFrom-Json
  if([version]$old.latest_version -gt [version]$version) { throw 'Metadata downgrade rejected' }
 }
 # What is new comes from the release body (the section after the "what's new" heading), read as raw UTF-8 bytes.
 # Invoke-RestMethod decodes the JSON as UTF-8; piping gh output through the console code page would garble Hebrew.
 $token=if($env:GH_TOKEN) { $env:GH_TOKEN } else { gh auth token }
 $body=[string](Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases/tags/$Tag" -Headers @{Authorization="Bearer $token";'User-Agent'='tempo-feed'}).body
 $found=[regex]::Match($body,'(?ms)^##\s*מה\s+חדש[ \t]*\r?\n(.*?)(?=^##\s|^</div>|\z)')
 $notes=''
 if($found.Success) { $notes=(($found.Groups[1].Value -split '\r?\n' | ForEach-Object { ($_.Trim() -replace '^[-*]\s*','') } | Where-Object { $_ }) -join "`n") }
 if(-not $notes) { Write-Warning "Release $Tag has no what's-new section" }
 # Earlier releases stay, so someone who skipped versions sees all of them; the newest 20 are kept.
 $history=@()
 if($old -and $old.history) { $history=@($old.history | Where-Object { $_.version -ne $version }) }
 if($notes) { $history=@([pscustomobject]@{version=$version;text=$notes}) + $history }
 $history=@($history | Select-Object -First 20)
 $feed=[ordered]@{latest_version=$version;download_url=$asset[0].browser_download_url;sha256=$hash;message='';title='';whats_new=$notes;button_text='';button_url='';is_critical=$false;rules=@();history=$history}
 # HTTP JSON must not carry a UTF-8 BOM.
 [IO.File]::WriteAllText($oldPath, ($feed | ConvertTo-Json -Depth 5) + "`n", (New-Object Text.UTF8Encoding($false)))
 Write-Output "Verified published release $Tag, SHA256=$hash"
} finally {
 if([IO.Path]::GetFullPath($temp).StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()),[StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
