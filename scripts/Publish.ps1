param([string]$OutputDirectory=(Join-Path $PSScriptRoot '../artifacts/publish/win-x64'),[ValidateSet('Preview','Stable')][string]$Channel='Preview')
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$channelId=$Channel.ToLowerInvariant()
$keyPath=Join-Path $root '.private/update-signing-key.pem'
$canSign=Test-Path -LiteralPath $keyPath
if(-not $canSign -and $Channel -eq 'Stable'){throw 'Stable releases require the maintainer signing key. Run Initialize-UpdateSigning.ps1 only when configuring your own release key.'}
if($canSign -and $PSVersionTable.PSVersion.Major -lt 7){if($Channel -eq 'Stable'){throw 'Stable signing requires PowerShell 7.'};$canSign=$false;Write-Host 'PowerShell 7 is needed for signing. Building an unsigned development preview.'}
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$logs=Join-Path $root ('artifacts/logs/'+$stamp)
New-Item -ItemType Directory -Path $logs,$OutputDirectory -Force | Out-Null
$project=Join-Path $root 'src/Reimbursement.Desktop/Reimbursement.Desktop.csproj'
& dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None ('-p:ReleaseChannel='+$channelId) -o $OutputDirectory *> (Join-Path $logs 'publish.log')
if($LASTEXITCODE -ne 0){throw ('Publish failed. See '+(Join-Path $logs 'publish.log'))}
$exe=Get-Item -LiteralPath (Join-Path $OutputDirectory 'Chengwei.Reimbursement.Desktop.exe')
$release=Join-Path $root ('artifacts/release/'+$channelId)
New-Item -ItemType Directory -Path $release -Force | Out-Null
$version=([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1
$assetName='诚纬报销单批量代填助手-'+$version+'-win-x64.exe'
$asset=Join-Path $release $assetName
$githubAssetName='-'+$version+'-win-x64.exe'
Copy-Item -LiteralPath $exe.FullName -Destination $asset -Force
$hash=(Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash
$sumPath=Join-Path $release 'SHA256SUMS.txt'
[IO.File]::WriteAllText($sumPath,($hash+'  '+$githubAssetName),[Text.UTF8Encoding]::new($false))
if($canSign){
$configuration=Get-Content -LiteralPath (Join-Path $root 'src/Reimbursement.Core/Config/settings.default.json') -Raw | ConvertFrom-Json
$notesPath=Join-Path $root ('docs/release-notes-'+$version+'.md')
$releaseNotes=if(Test-Path -LiteralPath $notesPath){(Get-Content -LiteralPath $notesPath -Raw) -replace '(?m)^#{1,6}\s*',''}else{'报销单代填工具 '+$version}
$manifest=[ordered]@{Version=$version;Url=('https://github.com/'+$configuration.UpdateRepository+'/releases/download/v'+$version+'/'+$githubAssetName);Sha256=$hash;Signature='';Notes=$releaseNotes;Architecture='x64';Channel=$channelId;SchemaVersion=2}
$rsa=[Security.Cryptography.RSA]::Create()
try {
  $rsa.ImportFromPem([IO.File]::ReadAllText($keyPath))
  $configuration=Get-Content -LiteralPath (Join-Path $root 'src/Reimbursement.Core/Config/settings.default.json') -Raw | ConvertFrom-Json
  if($rsa.ExportSubjectPublicKeyInfoPem() -ne $configuration.UpdatePublicKeyPem){throw 'Private signing key does not match embedded public key.'}
  $payload=[Text.Encoding]::UTF8.GetBytes(($version,$manifest.Url,$hash.ToUpperInvariant(),'x64',$channelId,'2' -join "`n"))
  $manifest.Signature=[Convert]::ToBase64String($rsa.SignData($payload,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1))
} finally {$rsa.Dispose()}
$manifestPath=Join-Path $release 'update-manifest.json'
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
}else{
  $stale=Join-Path $release 'update-manifest.json';if(Test-Path -LiteralPath $stale){Remove-Item -LiteralPath $stale}
  Write-Host 'Unsigned development preview built; it cannot be offered as an online update.'
}
@{channel=$channelId;manifest=(Join-Path $release 'update-manifest.json');file=$asset;bytes=$exe.Length;MB=[Math]::Round($exe.Length/1e6,2);sha256=$hash;logs=$logs} | ConvertTo-Json
