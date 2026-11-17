param(
    [Parameter(Mandatory)][string]$PublicKeyPath,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9-]{1,32}$')][string]$KeyId,
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$ContentPath,
    [ValidatePattern('^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$')][string]$ClientVersion = '0.1.0',
    [ValidateRange(0,2147483647)][int]$MinimumScript = 0
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not $ContentPath) { $ContentPath = Join-Path $taskProject 'Library/com.unity.addressables/aa/Windows' }
$taskContent = (Resolve-Path -LiteralPath $ContentPath).Path
if (-not (Test-Path -LiteralPath (Join-Path $taskContent 'settings.json'))) { throw 'Build Addressables content first.' }
$taskKey = [Security.Cryptography.RSA]::Create()
try {
    $taskPem = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $PublicKeyPath).Path)
    if ($taskPem -match 'PRIVATE KEY') { throw 'Only a public key may enter the build trust configuration.' }
    $taskKey.ImportFromPem($taskPem)
    $taskPublic = $taskKey.ExportParameters($false)
    if ($taskKey.KeySize -ne 3072) { throw 'An RSA-3072 public key is required.' }
} finally { $taskKey.Dispose() }
$taskRows = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
foreach ($taskFile in Get-ChildItem -LiteralPath $taskContent -File -Recurse) {
    if ($taskFile.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked content files are not supported.' }
    $taskRelative = [IO.Path]::GetRelativePath($taskContent,$taskFile.FullName).Replace('\','/')
    $taskRows.Add($taskRelative,(Get-FileHash -LiteralPath $taskFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant())
}
if ($taskRows.Count -eq 0) { throw 'Content is empty.' }
$taskText = [Text.StringBuilder]::new()
foreach ($taskPair in $taskRows.GetEnumerator()) { [void]$taskText.Append($taskPair.Key + "`n" + $taskPair.Value + "`n") }
$taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskText.ToString()))).ToLowerInvariant()
$taskConfig = [ordered]@{ keyId=$KeyId; modulus=[Convert]::ToBase64String($taskPublic.Modulus)
    exponent=[Convert]::ToBase64String($taskPublic.Exponent); client=$ClientVersion
    protocol=2; presentation=1; resources=$taskHash; minimumScript=$MinimumScript }
$taskOutput = Join-Path $taskProject 'Assets/StarEra/GeneratedUpdates/Resources'
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $taskOutput 'StarEraStartupTrust.json.txt'),($taskConfig | ConvertTo-Json),[Text.UTF8Encoding]::new($false))
Write-Output "Startup trust prepared: key=$KeyId resources=$taskHash minimumScript=$MinimumScript"
