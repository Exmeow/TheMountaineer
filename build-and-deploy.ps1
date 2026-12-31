param([string]$GameRoot, [switch]$ForceNative, [int]$KeepBackups = 5)
$ErrorActionPreference = 'Stop'

if (!$GameRoot) {
    $GameRoot = & dotnet msbuild (Join-Path $PSScriptRoot 'TheMountaineer.csproj') -nologo -getProperty:GameRoot
    if ($LASTEXITCODE -ne 0 -or $GameRoot -isnot [string]) { throw 'Cannot resolve GameRoot from TheMountaineer.csproj.' }
    if (![IO.Path]::IsPathRooted($GameRoot)) { $GameRoot = Join-Path $PSScriptRoot $GameRoot }
}
$GameRoot = (Resolve-Path -LiteralPath $GameRoot).Path
& (Join-Path $PSScriptRoot 'build.ps1') -GameRoot $GameRoot -ForceNative:$ForceNative

$output = Join-Path $PSScriptRoot 'bin\Release\netstandard2.1'
$plugin = Join-Path $GameRoot 'BepInEx\plugins\TheMountaineer'
$backupRoot = $null
if ([IO.Directory]::Exists($plugin)) {
    $backupRoot = Join-Path $PSScriptRoot 'dist'
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    $backup = Join-Path $backupRoot ('rollback-local-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    Copy-Item -LiteralPath $plugin -Destination $backup -Recurse
    Write-Host "Backup: $backup"
}
$deployFiles = @(
    [pscustomobject]@{ Source = (Join-Path $output 'TheMountaineer.dll'); Destination = (Join-Path $plugin 'TheMountaineer.dll') }
    [pscustomobject]@{ Source = (Join-Path $output 'TheMountaineer.Native.dll'); Destination = (Join-Path $plugin 'TheMountaineer.Native.dll') }
    [pscustomobject]@{ Source = (Join-Path $PSScriptRoot 'shockwave.png'); Destination = (Join-Path $plugin 'Moodles\shockwave.png') }
    [pscustomobject]@{ Source = (Join-Path $PSScriptRoot 'planet.png'); Destination = (Join-Path $plugin 'Moodles\planet.png') }
)
$deployFiles += [pscustomobject]@{ Source = (Join-Path $output 'Lang\lang.json'); Destination = (Join-Path $plugin 'Lang\lang.json') }
foreach ($clip in Get-ChildItem -Path "$PSScriptRoot\Audio\*\*.wav","$PSScriptRoot\Audio\*\*.ogg" -File) {
    $file = $clip.FullName.Substring($PSScriptRoot.Length + 1)
    $deployFiles += [pscustomobject]@{ Source = (Join-Path $output $file); Destination = (Join-Path $plugin $file) }
}
foreach ($file in $deployFiles) {
    $directory = Split-Path -Parent $file.Destination
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    Copy-Item -LiteralPath $file.Source -Destination $file.Destination -Force
}
$hashes = @{}
foreach ($file in $deployFiles) {
    if (-not (Test-Path -LiteralPath $file.Source -PathType Leaf) -or -not (Test-Path -LiteralPath $file.Destination -PathType Leaf)) {
        throw "Deployment verification failed: missing source or destination for '$($file.Destination)'."
    }
    $sourceHash = (Get-FileHash -LiteralPath $file.Source -Algorithm SHA256).Hash
    $destinationHash = (Get-FileHash -LiteralPath $file.Destination -Algorithm SHA256).Hash
    if ($sourceHash -ne $destinationHash) { throw "Deployment SHA-256 mismatch: '$($file.Destination)'." }
    $hashes[(Split-Path -Leaf $file.Destination)] = $destinationHash
}
if ($backupRoot) {
    foreach ($clip in $deployFiles) {
        if ($clip.Destination -notlike '*.ogg' -or $clip.Destination -like '*\Audio\DSL\*') { continue }
        $oldWav = [IO.Path]::ChangeExtension($clip.Destination, '.wav')
        if (Test-Path -LiteralPath $oldWav -PathType Leaf) { Remove-Item -LiteralPath $oldWav }
    }
}
$oldLanguage = Join-Path $plugin 'Lang\zh-CN.json'
if ($backupRoot -and (Test-Path -LiteralPath $oldLanguage -PathType Leaf)) {
    Remove-Item -LiteralPath $oldLanguage
}
$legacy = Join-Path $plugin 'Dialogue'
if ($backupRoot -and (Test-Path -LiteralPath $legacy)) {
    foreach ($name in 'Administrator','DslLogs','EarthWarp','Observer','Protagonist') {
        $old = Join-Path $legacy "$name.json"
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old }
    }
    if (!(Get-ChildItem -LiteralPath $legacy -Force)) { Remove-Item -LiteralPath $legacy }
}
if ($backupRoot -and $KeepBackups -ge 1) {
    $oldBackups = @(Get-ChildItem -LiteralPath $backupRoot -Directory -Filter 'rollback-local-*' | Sort-Object Name -Descending | Select-Object -Skip $KeepBackups)
    foreach ($oldBackup in $oldBackups) { Remove-Item -LiteralPath $oldBackup.FullName -Recurse -Force }
    if ($oldBackups.Count -gt 0) { Write-Host "Removed $($oldBackups.Count) old rollback backup(s)." }
}
Write-Host "SHA-256 verified: $($deployFiles.Count) files; TheMountaineer.dll=$($hashes['TheMountaineer.dll']); TheMountaineer.Native.dll=$($hashes['TheMountaineer.Native.dll'])"
Write-Host "Deployed: $plugin"
