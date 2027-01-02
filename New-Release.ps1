param(
    [string] $OutputDirectory,
    [switch] $InitializeKey
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security

$keyDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'not-synapse-release-signing'
$privateKey = Join-Path $keyDirectory 'key.dpapi'
$publicKey = Join-Path $PSScriptRoot 'assets\release-public-key.xml'
$utf8 = New-Object Text.UTF8Encoding($false)
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$csp = New-Object Security.Cryptography.CspParameters(24)
$csp.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider(3072, $csp)
try {
    if ($InitializeKey -and -not (Test-Path -LiteralPath $privateKey)) {
        if (Test-Path -LiteralPath $publicKey) {
            throw 'The public key already exists. Restore its original private key.'
        }
        [void][IO.Directory]::CreateDirectory($keyDirectory)
        $clearKey = $utf8.GetBytes($rsa.ToXmlString($true))
        try {
            $encryptedKey = [Security.Cryptography.ProtectedData]::Protect($clearKey, $null, $scope)
            $keyFile = [IO.File]::Open($privateKey, [IO.FileMode]::CreateNew)
            try { $keyFile.Write($encryptedKey, 0, $encryptedKey.Length) } finally { $keyFile.Dispose() }
        } finally { [Array]::Clear($clearKey, 0, $clearKey.Length) }
    }
    if (-not (Test-Path -LiteralPath $privateKey)) {
        throw 'Run New-Release.ps1 -InitializeKey on the release-signing PC first.'
    }
    $clearKey = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($privateKey), $null, $scope)
    try { $rsa.FromXmlString($utf8.GetString($clearKey)) } finally { [Array]::Clear($clearKey, 0, $clearKey.Length) }
    $expectedKey = $rsa.ToXmlString($false)
    if ($InitializeKey -and -not (Test-Path -LiteralPath $publicKey)) {
        [IO.File]::WriteAllText($publicKey, $expectedKey, $utf8)
    }
    if ($expectedKey -cne ([IO.File]::ReadAllText($publicKey).Trim())) {
        throw 'The private key does not match the public key embedded in the application.'
    }
    if ($InitializeKey -and -not $OutputDirectory) {
        Write-Output 'Release public key is ready.'
        return
    }

    $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'AppChangelog.cs'))
    $appVersion = [regex]::Match($source, 'CurrentVersion\s*=\s*"(\d+\.\d+\.\d+)"').Groups[1].Value
    if (-not $appVersion) { throw 'Cannot find the release version in AppChangelog.cs.' }
    if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot "dist\releases\v$appVersion" }
    $OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
    $manifest = Join-Path $OutputDirectory 'update.json'
    if (Test-Path -LiteralPath $manifest) { throw 'The release already has a signed manifest. Use an empty output directory.' }
    $executable = & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $OutputDirectory
    $releases = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($executable.FullName)).GetType('BarracudaOverlay.AppChangelog')
    $binding = [Reflection.BindingFlags]'Static,NonPublic'
    $release = $releases.GetField('Releases', $binding).GetValue($null)[0]
    $notes = $release.GetType().GetField('Summary', [Reflection.BindingFlags]'Instance,NonPublic').GetValue($release)
    $payload = $utf8.GetBytes((@{
        product = 'str1kzz/not_synapse'
        version = $appVersion
        sha256 = (Get-FileHash -LiteralPath $executable.FullName -Algorithm SHA256).Hash
        size = $executable.Length
        notes = $notes
    } | ConvertTo-Json -Compress))
    $signature = $rsa.SignData($payload, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
    $signedManifest = @{ payload = [Convert]::ToBase64String($payload); signature = [Convert]::ToBase64String($signature) }
    # Older updaters use this exact attachment name.
    $legacyAsset = Join-Path $OutputDirectory 'PeripheralBatteryOverlay.exe'
    [IO.File]::Copy($executable.FullName, $legacyAsset, $true)
    [IO.File]::WriteAllText($manifest, ($signedManifest | ConvertTo-Json -Compress), $utf8)
    Write-Output "Release v$appVersion`: $($executable.FullName), $legacyAsset and $manifest"
} finally {
    $rsa.Dispose()
}
