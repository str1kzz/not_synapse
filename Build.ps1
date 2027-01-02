param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch] $ExperimentalHeadsetLighting,
    [switch] $UpdateAsset
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw ".NET Framework compiler not found at $compiler"
}

[void][System.IO.Directory]::CreateDirectory($OutputDirectory)
# Published versions request the original GitHub attachment name.
$fileName = if ($UpdateAsset) { 'PeripheralBatteryOverlay.exe' } else { 'Nocturne.exe' }
$executable = Join-Path $OutputDirectory $fileName
# Explicit list keeps local probes and verification entry points out of the application.
$sources = @(
    'BasiliskActionDialog.cs', 'BasiliskActions.cs', 'BasiliskCalibration.cs', 'BasiliskCalibrationDialog.cs',
    'BasiliskCharge.cs', 'BasiliskChroma.cs', 'BasiliskChromaDialog.cs', 'BasiliskChromaFrames.cs',
    'BasiliskChromaInput.cs', 'BasiliskChromaLedEditor.cs', 'BasiliskChromaProfiles.cs', 'BasiliskChromaSdk.cs',
    'BasiliskControls.cs', 'BasiliskDirectFrames.cs', 'BasiliskDpiMeter.cs', 'BasiliskDpiWheel.cs',
    'BasiliskGameSlot.cs', 'BasiliskGameSlotRuntime.cs', 'BasiliskHypershift.cs', 'BasiliskHypershiftDialog.cs',
    'BasiliskImportDialog.cs', 'BasiliskLayerDialog.cs', 'BasiliskLightOptions.cs', 'BasiliskLightRuntime.cs',
    'BasiliskLightSleep.cs', 'BasiliskLighting.cs', 'BasiliskLocalActions.cs', 'BasiliskLocalBindings.cs',
    'BasiliskLocalDialog.cs', 'BasiliskLocalLaunch.cs', 'BasiliskLocalRuntime.cs', 'BasiliskMacroCatalog.cs',
    'BasiliskMacroEncoder.cs', 'BasiliskMacroImport.cs', 'BasiliskMacroLibrary.cs', 'BasiliskMacroLink.cs',
    'BasiliskMacroLinkDialog.cs', 'BasiliskMacroReferences.cs', 'BasiliskMacroStorage.cs',
    'BasiliskMacroUpload.cs', 'BasiliskMacroUploadDialog.cs', 'BasiliskMacroXml.cs', 'BasiliskMemory.cs', 'BasiliskMemoryDialog.cs',
    'BasiliskMicrophone.cs', 'BasiliskPcSlot.cs', 'BasiliskPreview.cs', 'BasiliskProfileDialog.cs',
    'BasiliskProfiles.cs', 'BasiliskReader.cs', 'BasiliskServiceDialog.cs', 'BasiliskSlotBackup.cs',
    'BasiliskSlotBackupDialog.cs', 'BasiliskSlotComparison.cs', 'BasiliskSlotCopy.cs', 'BasiliskSlotDialog.cs',
    'BasiliskStageOptions.cs', 'BasiliskSynapseAssignments.cs', 'BasiliskSynapseComparison.cs',
    'BasiliskSynapseExport.cs', 'BasiliskSynapseImport.cs', 'BasiliskSynapseOriginal.cs',
    'BasiliskWritePreview.cs', 'BasiliskWritePreviewDialog.cs', 'BasiliskWriter.cs',

    'BarracudaAudio.cs', 'CoreAudioInterop.cs', 'HeadsetAutoOff.cs', 'HeadsetAutoOffMenu.cs',
    'HeadsetChargeHistory.cs', 'BatteryForecast.cs', 'BatteryPage.cs', 'HeadsetEqualizer.cs', 'HeadsetEqualizerDialog.cs',
    'HeadsetLighting.cs', 'HeadsetMicrophone.cs', 'HeadsetNavigation.cs', 'HeadsetPresets.cs',
    'LightingControl.cs', 'LightingSettings.cs', 'HeadsetSnapshot.cs', 'HeadsetPage.cs',
    'HeadsetSoundPage.cs', 'HeadsetTuningPage.cs', 'HeadsetManagementPage.cs',
    'HeadsetProfileStore.cs', 'HeadsetProfileDialog.cs', 'HeadsetStudio.cs', 'HeadsetTransfer.cs',
    'HeadsetProfileSynapse.cs', 'HeadsetSdk.cs', 'HeadsetReviewDialog.cs',

    'HelpTopics.cs', 'MouseDraftComparison.cs', 'MouseDraftDialog.cs', 'MouseDraftHistory.cs',
    'MouseAssignmentsPage.cs', 'MouseLightingPage.cs', 'MouseToolsPage.cs', 'MouseSavePlan.cs', 'MouseSaveFlow.cs',
    'NocturneAudioDialog.cs', 'NocturneChangelogDialog.cs', 'NocturneColorDialog.cs', 'NocturneHelp.cs', 'NocturneLightingPage.cs',
    'NocturneMenu.cs', 'NocturneMousePage.cs', 'NocturneSettingsDialog.cs', 'NocturneUpdateNotification.cs',
    'NocturneUpdatePage.cs', 'SettingsSidebar.cs', 'SettingsGuidePage.cs',

    'AppBrand.cs', 'AppChangelog.cs', 'AppUpdates.cs', 'Battery.cs', 'DeviceLinkVisuals.cs', 'Overlay.cs',
    'OverlaySettings.cs', 'SynapseCloser.cs', 'UpdateInstaller.cs', 'WindowsStartupRegistration.cs'
) | ForEach-Object { Join-Path $PSScriptRoot $_ }

$compilerArgs = @(
    '/nologo', '/target:winexe', '/optimize+', "/out:$executable",
    "/win32icon:$(Join-Path $PSScriptRoot 'assets\nocturne.ico')",
    "/resource:$(Join-Path $PSScriptRoot 'assets\release-public-key.xml'),release-public-key.xml",
    "/resource:$(Join-Path $PSScriptRoot 'assets\basilisk.png'),basilisk.png",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/r:System.ServiceProcess.dll', '/r:System.Runtime.Serialization.dll'
)
if ($ExperimentalHeadsetLighting) { $compilerArgs += '/define:EXPERIMENTAL_HEADSET_LIGHTING' }

& $compiler @compilerArgs @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }
Get-Item -LiteralPath $executable
