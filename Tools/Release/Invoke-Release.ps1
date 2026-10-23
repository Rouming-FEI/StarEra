param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PublicKeyPath,
    [Parameter(Mandatory)][string]$SigningKeyPath,
    [Parameter(Mandatory)][string]$KeyId,
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe'
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
function Invoke-Stage([string]$Name,[string]$Script,[hashtable]$Arguments) {
    Write-Output "Release stage: $Name"
    & (Join-Path $taskProject $Script) @Arguments
    if (-not $?) { throw "Release stage failed: $Name" }
}
$taskUnity = @{ProjectPath=$taskProject;EditorPath=$EditorPath}
if (-not (Test-Path -LiteralPath (Join-Path $taskProject 'Assets/StarEra/GeneratedLua/dependency-source.json'))) {
    Invoke-Stage 'Prepare Lua' 'Tools/Lua/Prepare-Lua.ps1' @{ProjectPath=$taskProject}
}
Invoke-Stage 'Generate bridge' 'Tools/Lua/Generate-Lua.ps1' $taskUnity
Invoke-Stage 'Addressables' 'Tools/Unity/Build-StreamingContent.ps1' $taskUnity
Invoke-Stage 'Trusted identity' 'Tools/Updates/Prepare-StartupTrust.ps1' @{ProjectPath=$taskProject;PublicKeyPath=$PublicKeyPath;KeyId=$KeyId}
Invoke-Stage 'EditMode' 'Tools/Unity/Run-Tests.ps1' ($taskUnity + @{Mode='EditMode';TimeoutSeconds=1800})
Invoke-Stage 'PlayMode' 'Tools/Unity/Run-Tests.ps1' ($taskUnity + @{Mode='PlayMode';TimeoutSeconds=1800})
Invoke-Stage 'Player IL2CPP' 'Tools/Unity/Build-Windows.ps1' ($taskUnity + @{Target='Player';Configuration='Release';TimeoutSeconds=3600})
Invoke-Stage 'Dedicated IL2CPP' 'Tools/Unity/Build-Windows.ps1' ($taskUnity + @{Target='Server';Configuration='Release';TimeoutSeconds=3600})
Invoke-Stage 'Package' 'Tools/Release/New-ReleasePackage.ps1' @{ProjectPath=$taskProject;Version=$Version;SigningKeyPath=$SigningKeyPath;OutputPath=$OutputPath}
. (Join-Path $PSScriptRoot 'Release.Common.ps1')
[void](Test-ReleasePackage $OutputPath $PublicKeyPath)
Write-Output "Release pipeline completed: $OutputPath"
