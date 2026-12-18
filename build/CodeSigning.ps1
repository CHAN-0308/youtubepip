# MSBuild may inherit a PowerShell 7 PSModulePath; use this host's built-in modules explicitly.
foreach ($moduleName in @('Microsoft.PowerShell.Utility', 'Microsoft.PowerShell.Security')) {
    Import-Module -Name (Join-Path $PSHOME "Modules/$moduleName/$moduleName.psd1") -ErrorAction Stop
}
Set-StrictMode -Version 3.0

function Get-YoutubePIPSigningCertificate {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$Thumbprint,
        [Parameter(Mandatory = $true)][string]$Subject
    )
    $certificatePath = 'Cert:\CurrentUser\My\' + $Thumbprint.ToUpperInvariant()
    if (-not (Test-Path -LiteralPath $certificatePath)) {
        throw "Signing certificate not found: $certificatePath. Install the existing certificate in CurrentUser\My; no replacement is generated."
    }
    $certificate = Get-Item -LiteralPath $certificatePath -ErrorAction Stop
    if ($certificate.Thumbprint -ne $Thumbprint -or $certificate.Subject -ne $Subject) {
        throw 'Signing certificate identity does not match the pinned Thumbprint and subject.'
    }
    if (-not $certificate.HasPrivateKey) { throw 'The pinned signing certificate has no accessible private key.' }
    $now = Get-Date
    if ($now -lt $certificate.NotBefore -or $now -ge $certificate.NotAfter) { throw 'The pinned signing certificate is not currently valid.' }
    $codeSigningUsage = @($certificate.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq '1.3.6.1.5.5.7.3.3' })
    if ($codeSigningUsage.Count -eq 0) { throw 'The pinned certificate does not allow code signing.' }
    return $certificate
}

function Assert-YoutubePIPSignature {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][string]$Thumbprint
    )
    $signature = Get-AuthenticodeSignature -LiteralPath $FilePath -ErrorAction Stop
    if ($signature.Status -ne 'Valid') {
        throw "Signature verification failed for '$FilePath': $($signature.Status) - $($signature.StatusMessage)"
    }
    if ($null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $Thumbprint) {
        throw "The signature on '$FilePath' does not belong to the pinned certificate."
    }
}

function Invoke-YoutubePIPCodeSigning {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$Thumbprint,
        [Parameter(Mandatory = $true)][string]$Subject
    )
    if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) { throw "Signing target does not exist: $FilePath" }
    $certificate = Get-YoutubePIPSigningCertificate -Thumbprint $Thumbprint -Subject $Subject
    $result = Set-AuthenticodeSignature -FilePath $FilePath -Certificate $certificate -HashAlgorithm SHA256 -ErrorAction Stop
    # Always independently read the signature back instead of treating a completed cmdlet as success.
    Assert-YoutubePIPSignature -FilePath $FilePath -Thumbprint $Thumbprint
    if ($result.Status -ne 'Valid') { throw "Signing failed: $($result.Status) - $($result.StatusMessage)" }
    Write-Host "[SIGNED] SHA-256 / Valid / $($certificate.Thumbprint) / $FilePath"
}
