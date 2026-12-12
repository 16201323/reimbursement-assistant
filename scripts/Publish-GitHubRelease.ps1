param([ValidateSet('Preview','Stable')][string]$Channel='Preview',[string]$GhPath='gh')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dirty=git -C $root status --porcelain
if($LASTEXITCODE -ne 0 -or $dirty){throw 'Commit and push the reviewed source before publishing a release.'}
& (Join-Path $PSScriptRoot 'Publish.ps1') -Channel $Channel
$version=([xml](Get-Content -LiteralPath (Join-Path $root 'src/Reimbursement.Desktop/Reimbursement.Desktop.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1
$config=Get-Content -LiteralPath (Join-Path $root 'src/Reimbursement.Core/Config/settings.default.json') -Raw | ConvertFrom-Json
$directory=Join-Path $root ('artifacts/release/'+$Channel.ToLowerInvariant())
$manifestPath=Join-Path $directory 'update-manifest.json'
if(-not (Test-Path -LiteralPath $manifestPath)){throw 'A signed manifest is required for GitHub publication.'}
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if($manifest.Channel -ne $Channel.ToLowerInvariant()){throw 'Release channel and manifest channel differ.'}
$head=git -C $root rev-parse HEAD
$notes=Join-Path $root ('docs/release-notes-'+$version+'.md')
if(-not (Test-Path -LiteralPath $notes)){throw 'Release notes are missing.'}
$arguments=@('release','create',('v'+$version),(Join-Path $directory ('诚纬报销单批量代填助手-'+$version+'-win-x64.exe')),(Join-Path $directory 'SHA256SUMS.txt'),$manifestPath,'--repo',$config.UpdateRepository,'--target',$head,'--title',($version+' · '+$Channel),'--notes-file',$notes)
if($Channel -eq 'Preview'){$arguments+='--prerelease'}else{$arguments+='--latest'}
& $GhPath @arguments
if($LASTEXITCODE -ne 0){throw 'GitHub publication failed; an existing tag is never overwritten automatically.'}
$releaseData=& $GhPath api ('repos/'+$config.UpdateRepository+'/releases/tags/v'+$version) | ConvertFrom-Json
if($LASTEXITCODE -ne 0){throw 'Could not read the newly published GitHub release.'}
$exeAsset=$releaseData.assets | Where-Object {$_.digest -eq ('sha256:'+$manifest.Sha256.ToLowerInvariant())} | Select-Object -First 1
if(-not $exeAsset){throw 'Could not find the uploaded EXE by SHA-256.'}
$assetName='诚纬报销单批量代填助手-'+$version+'-win-x64.exe'
$labelJson=[System.Text.Json.JsonSerializer]::Serialize($assetName)
$patchPath=Join-Path $env:TEMP ('release-asset-label-'+[guid]::NewGuid().ToString('N')+'.json')
try {
  [IO.File]::WriteAllText($patchPath,('{"label":'+$labelJson+'}'),[Text.UTF8Encoding]::new($false))
  & $GhPath api --method PATCH ('repos/'+$config.UpdateRepository+'/releases/assets/'+$exeAsset.id) --input $patchPath | Out-Null
  if($LASTEXITCODE -ne 0){throw 'Could not set the GitHub asset display label.'}
} finally {if(Test-Path -LiteralPath $patchPath){Remove-Item -LiteralPath $patchPath}}
$manifest.Url=$exeAsset.browser_download_url
$rsa=[Security.Cryptography.RSA]::Create()
try {
  $rsa.ImportFromPem([IO.File]::ReadAllText((Join-Path $root '.private/update-signing-key.pem')))
  if($rsa.ExportSubjectPublicKeyInfoPem() -ne $config.UpdatePublicKeyPem){throw 'Private signing key does not match embedded public key.'}
  $payload=[Text.Encoding]::UTF8.GetBytes(($manifest.Version,$manifest.Url,$manifest.Sha256.ToUpperInvariant(),$manifest.Architecture,$manifest.Channel,[string]$manifest.SchemaVersion -join "`n"))
  $manifest.Signature=[Convert]::ToBase64String($rsa.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1))
} finally {$rsa.Dispose()}
$sumPath=Join-Path $directory 'SHA256SUMS.txt'
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText($sumPath,($manifest.Sha256.ToUpperInvariant()+'  '+$exeAsset.name),[Text.UTF8Encoding]::new($false))
& $GhPath release upload ('v'+$version) $sumPath $manifestPath --repo $config.UpdateRepository --clobber
if($LASTEXITCODE -ne 0){throw 'Could not upload the corrected checksum and signed update manifest.'}
