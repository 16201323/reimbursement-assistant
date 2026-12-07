$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion.Major -lt 7){throw 'Update signing requires PowerShell 7.'}
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dir=Join-Path $root '.private';New-Item -ItemType Directory -Path $dir -Force | Out-Null
$private=Join-Path $dir 'update-signing-key.pem'
$rsa=[Security.Cryptography.RSA]::Create(3072)
try {
  if(Test-Path -LiteralPath $private){$rsa.ImportFromPem([IO.File]::ReadAllText($private))}
  else{[IO.File]::WriteAllText($private,$rsa.ExportPkcs8PrivateKeyPem())}
  $configPath=Join-Path $root 'src/Reimbursement.Core/Config/settings.default.json'
  $config=Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
  $config | Add-Member -NotePropertyName UpdateRepository -NotePropertyValue '16201323/reimbursement-assistant' -Force
  $config.UpdatePublicKeyPem=$rsa.ExportSubjectPublicKeyInfoPem()
  $config | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $configPath -Encoding utf8
  Write-Host 'Update public key configured. Private key stays in ignored .private directory; back it up securely.'
} finally {$rsa.Dispose()}
