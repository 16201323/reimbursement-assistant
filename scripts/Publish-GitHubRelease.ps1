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
$arguments=@('release','create',('v'+$version),(Join-Path $directory ('ReimbursementAssistant-'+$version+'-win-x64.exe')),(Join-Path $directory 'SHA256SUMS.txt'),$manifestPath,'--repo',$config.UpdateRepository,'--target',$head,'--title',($version+' · '+$Channel),'--notes-file',$notes)
if($Channel -eq 'Preview'){$arguments+='--prerelease'}else{$arguments+='--latest'}
& $GhPath @arguments
if($LASTEXITCODE -ne 0){throw 'GitHub publication failed; an existing tag is never overwritten automatically.'}
