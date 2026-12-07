param([string]$OutputDirectory=(Join-Path $PSScriptRoot '../artifacts/publish/win-x64'))
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$logs=Join-Path $root ('artifacts/logs/'+$stamp)
New-Item -ItemType Directory -Path $logs,$OutputDirectory -Force | Out-Null
$project=Join-Path $root 'src/Reimbursement.Desktop/Reimbursement.Desktop.csproj'
& dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $OutputDirectory *> (Join-Path $logs 'publish.log')
if($LASTEXITCODE -ne 0){throw ('Publish failed. See '+(Join-Path $logs 'publish.log'))}
$exe=Get-Item -LiteralPath (Join-Path $OutputDirectory 'Chengwei.Reimbursement.Desktop.exe')
$release=Join-Path $root 'artifacts/release'
New-Item -ItemType Directory -Path $release -Force | Out-Null
$asset=Join-Path $release 'ReimbursementAssistant-0.2.0-win-x64.exe'
Copy-Item -LiteralPath $exe.FullName -Destination $asset -Force
$hash=(Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash
($hash+'  '+[IO.Path]::GetFileName($asset)) | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
@{file=$asset;bytes=$exe.Length;MB=[Math]::Round($exe.Length/1e6,2);sha256=$hash;logs=$logs} | ConvertTo-Json