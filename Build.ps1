param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch] $ExperimentalHeadsetLighting
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw ".NET Framework compiler not found at $compiler"
}

[void][System.IO.Directory]::CreateDirectory($OutputDirectory)
$executable = Join-Path $OutputDirectory 'PeripheralBatteryOverlay.exe'
$batterySource = Join-Path $PSScriptRoot 'Battery.cs'
$historySource = Join-Path $PSScriptRoot 'HeadsetChargeHistory.cs'
$equalizerSource = Join-Path $PSScriptRoot 'HeadsetEqualizer.cs'
$equalizerDialogSource = Join-Path $PSScriptRoot 'HeadsetEqualizerDialog.cs'
$presetSource = Join-Path $PSScriptRoot 'HeadsetPresets.cs'
$autoOffSource = Join-Path $PSScriptRoot 'HeadsetAutoOff.cs'
$autoOffMenuSource = Join-Path $PSScriptRoot 'HeadsetAutoOffMenu.cs'
$audioSources = 'CoreAudioInterop.cs', 'BarracudaAudio.cs', 'HeadsetMicrophone.cs', 'NocturneAudioDialog.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$lightingArgs = @()
if ($ExperimentalHeadsetLighting) {
    $lightingArgs = @('/define:EXPERIMENTAL_HEADSET_LIGHTING')
}
$lightingSources = 'HeadsetLighting.cs', 'LightingSettings.cs', 'LightingControl.cs', 'NocturneLightingPage.cs', 'NocturneColorDialog.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$dischargeSource = Join-Path $PSScriptRoot 'HeadsetDischarge.cs'
$overlaySource = Join-Path $PSScriptRoot 'Overlay.cs'
$basiliskSource = 'BasiliskCharge.cs', 'BasiliskProfiles.cs', 'NocturneHelp.cs', 'HelpTopics.cs', 'BasiliskActions.cs', 'BasiliskActionDialog.cs', 'BasiliskReader.cs', 'BasiliskLighting.cs', 'BasiliskWriter.cs', 'NocturneMousePage.cs', 'BasiliskPreview.cs', 'BasiliskControls.cs', 'BasiliskImportDialog.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$basiliskSource += "/resource:$(Join-Path $PSScriptRoot 'assets\basilisk.png'),basilisk.png"
$settingsSource = Join-Path $PSScriptRoot 'OverlaySettings.cs'
$startupSource = Join-Path $PSScriptRoot 'WindowsStartupRegistration.cs'
$nocturneSource = Join-Path $PSScriptRoot 'NocturneMenu.cs'
$settingsDialogSource = Join-Path $PSScriptRoot 'NocturneSettingsDialog.cs'
$changelogSource = Join-Path $PSScriptRoot 'AppChangelog.cs'
$deviceLinkVisualsSource = Join-Path $PSScriptRoot 'DeviceLinkVisuals.cs'
$synapseCloserSource = Join-Path $PSScriptRoot 'SynapseCloser.cs'
$updateSources = 'AppUpdates.cs', 'UpdateInstaller.cs', 'NocturneUpdatePage.cs', 'NocturneUpdateNotification.cs' |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$icon = Join-Path $PSScriptRoot 'assets\not-synapse.ico'
$releaseKey = Join-Path $PSScriptRoot 'assets\release-public-key.xml'
& $compiler /nologo /target:winexe /optimize+ "/out:$executable" "/win32icon:$icon" "/resource:$releaseKey,release-public-key.xml" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:System.Runtime.Serialization.dll $batterySource $historySource $equalizerSource $equalizerDialogSource $presetSource $autoOffSource $autoOffMenuSource $dischargeSource $overlaySource $basiliskSource $settingsSource $startupSource $nocturneSource $settingsDialogSource $changelogSource $deviceLinkVisualsSource $synapseCloserSource @audioSources @updateSources @lightingSources @lightingArgs
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }
Get-Item -LiteralPath $executable
