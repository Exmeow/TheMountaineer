param([string]$GameRoot, [switch]$ForceNative)
$ErrorActionPreference = 'Stop'
$nativeDll = Join-Path $PSScriptRoot 'obj\native\TheMountaineer.Native.dll'
$nativeInputs = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Native') -Recurse -File)
$latestNativeInputUtc = ($nativeInputs | Measure-Object -Property LastWriteTimeUtc -Maximum).Maximum
if (-not $ForceNative -and (Test-Path -LiteralPath $nativeDll) -and (Get-Item -LiteralPath $nativeDll).LastWriteTimeUtc -ge $latestNativeInputUtc) {
    Write-Host 'Native build skipped (inputs unchanged).'
} else {
    & cmd.exe /c (Join-Path $PSScriptRoot 'Native\build.cmd')
    if ($LASTEXITCODE -ne 0) { throw 'Native D3D11 sky build failed.' }
}
$buildArgs = @((Join-Path $PSScriptRoot 'TheMountaineer.csproj'), '-c', 'Release', '--nologo')
if ($GameRoot) { $buildArgs += "-p:GameRoot=$((Resolve-Path -LiteralPath $GameRoot).Path)" }
& dotnet build @buildArgs
if ($LASTEXITCODE -ne 0) { throw 'Managed build failed.' }
$outDir = Join-Path $PSScriptRoot 'bin\Release\netstandard2.1'
Copy-Item -LiteralPath $nativeDll -Destination (Join-Path $outDir 'TheMountaineer.Native.dll') -Force
foreach ($clip in 'bullet_time_start.wav','bullet_time_end.wav','dialogue.wav','hack_complete.ogg') {
    if (!(Test-Path -LiteralPath (Join-Path $outDir "Audio\DSL\$clip"))) { throw "Missing DSL audio: $clip" }
}
Write-Host (Join-Path $outDir 'TheMountaineer.dll')
Write-Host (Join-Path $outDir 'TheMountaineer.Native.dll')
