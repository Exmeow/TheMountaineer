param([string]$GameRoot)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -GameRoot $GameRoot
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$version = ([xml](Get-Content -Raw (Join-Path $PSScriptRoot 'TheMountaineer.csproj'))).SelectSingleNode('/Project/PropertyGroup/Version').InnerText

function Write-Archive($Name, $Entries) {
    $path = Join-Path $dist $Name
    $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $Entries.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally { $zip.Dispose() }
    Write-Host $path
}

$install = [ordered]@{
    'BepInEx/plugins/TheMountaineer/TheMountaineer.dll' = (Join-Path $PSScriptRoot 'bin\Release\netstandard2.1\TheMountaineer.dll')
    'BepInEx/plugins/TheMountaineer/TheMountaineer.Native.dll' = (Join-Path $PSScriptRoot 'bin\Release\netstandard2.1\TheMountaineer.Native.dll')
}
$install['BepInEx/plugins/TheMountaineer/Moodles/shockwave.png'] = Join-Path $PSScriptRoot 'shockwave.png'
$install['BepInEx/plugins/TheMountaineer/Moodles/planet.png'] = Join-Path $PSScriptRoot 'planet.png'
foreach ($doc in @('README.md','VALIDATION.md')) {
    $path = Join-Path $PSScriptRoot $doc
    if (Test-Path -LiteralPath $path -PathType Leaf) { $install[$doc] = $path }
}
$source = [ordered]@{}
foreach ($file in @('.gitignore','AssemblyInfo.cs','Display.cs','FlowRules.cs','EntrancePassage.cs','TerrainRules.cs','TerrainGeneration.cs','PeakTerrain.cs','PeakRoute.cs','PeakWorld.cs','PeakEmp.cs','SkyRules.cs','SkyNative.cs','SkyConsole.cs','SkySystem.cs','ThunderAudioRules.cs','ThunderAudioPlayer.cs','ExternalAudioLoader.cs','PeakShockwaveAudioPlayer.cs','PostProcessRules.cs','PostProcessSystem.cs','PatchSet.cs','Plugin.cs','VersionWarning.cs','QoLBridge.cs','CuSaveManagerBridge.cs','CUCoreLibBridge.cs','TogetherBridge.cs','TeamDsl.cs','TeamLife.cs','TeamRoute.cs','TeamEnding.cs','WorldSetup.cs','TheMountaineer.csproj','Local.props.example','build.ps1','package.ps1','build-and-deploy.cmd','build-and-deploy.ps1','Native/TheMountaineerSky.hlsl','Native/PeakEmp.hlsl','Native/PeakStorm.hlsl','Native/PeakSurface.hlsl','Native/CloudVolume.hlsl','Native/SkyPipeline.hlsl','Native/CloudNoiseLut.h','Native/TheMountaineerSky.cpp','Native/build.cmd')) {
    $source['TheMountaineer/' + $file] = Join-Path $PSScriptRoot $file
}
$source['TheMountaineer/PeakMoodles.cs'] = Join-Path $PSScriptRoot 'PeakMoodles.cs'
$source['TheMountaineer/PeakSurvival.cs'] = Join-Path $PSScriptRoot 'PeakSurvival.cs'
foreach ($file in @('DslStructures.cs','DslLog.cs','MetadataItem.cs','DSL_chip.png','DslSequence.cs','DslProgress.cs','DslLayer10Controller.cs','DslDialogueEffect.cs','DslProtocolDestroyEffect.cs','DslOverseerEffect.cs','DslSensor.cs','DslAudio.cs','RunOptions.cs','ui_icon.png','DSL_base.png','DSL_emitting.png','DSL_screenTime.png','DslIntrusionEffect.cs','DslAbilities.cs','DslAbilityPanelView.cs','DslVisual.cs','DslClockGlitchEffect.cs','clock.png','oversee.png','bullet_time.png','DslBulletTime.cs','DslMinigameTime.cs','BulletTimeAudio.cs')) {
    $source['TheMountaineer/' + $file] = Join-Path $PSScriptRoot $file
}
foreach ($file in @('ScaffoldRules.cs','WoodenScaffold.cs','wooden_scaffolding.png','wooden_scaffolding_item.png')) {
    $source["TheMountaineer/$file"] = Join-Path $PSScriptRoot $file
}
$source['TheMountaineer/StoryText.cs'] = Join-Path $PSScriptRoot 'StoryText.cs'
$source['TheMountaineer/Lang/lang.json'] = Join-Path $PSScriptRoot 'Lang/lang.json'
$install['BepInEx/plugins/TheMountaineer/Lang/lang.json'] = Join-Path $PSScriptRoot 'Lang/lang.json'
$source['TheMountaineer/shockwave.png'] = Join-Path $PSScriptRoot 'shockwave.png'
$source['TheMountaineer/planet.png'] = Join-Path $PSScriptRoot 'planet.png'
$source['TheMountaineer/PeakStory.cs'] = Join-Path $PSScriptRoot 'PeakStory.cs'
foreach ($file in @('SummitFilm.cs','Native/EarthWarp.hlsl','Native/WarpLens.hlsl')) {
    $source["TheMountaineer/$file"] = Join-Path $PSScriptRoot $file
}
foreach ($file in Get-ChildItem -Path "$PSScriptRoot\Ending\*.png","$PSScriptRoot\Ending*.cs","$PSScriptRoot\art\Ending_*.png" -File) {
    $source['TheMountaineer/' + $file.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/')] = $file.FullName
}
foreach ($file in @('Disconnect.cs','disconnect_0.png','disconnect_1.png','disconnect_2.png','disconnect_3.png')) {
    $source["TheMountaineer/$file"] = Join-Path $PSScriptRoot $file
}
foreach ($clip in Get-ChildItem -Path "$PSScriptRoot\Audio\*\*.wav","$PSScriptRoot\Audio\*\*.ogg" -File | Sort-Object FullName) {
    $file = $clip.FullName.Substring($PSScriptRoot.Length + 1).Replace('\','/')
    $source["TheMountaineer/$file"] = $clip.FullName
    $install["BepInEx/plugins/TheMountaineer/$file"] = $clip.FullName
}
Write-Archive "TheMountaineer-$version.zip" $install
Write-Archive "TheMountaineer-$version-source.zip" $source
