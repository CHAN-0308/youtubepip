$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $workspace 'build/CodeSigning.ps1')
$identity = Import-PowerShellDataFile -LiteralPath (Join-Path $workspace 'build/signing.psd1')
$script:certificate = [pscustomobject]@{
    Thumbprint = $identity.Thumbprint; Subject = $identity.Subject; HasPrivateKey = $true
    NotBefore = (Get-Date).AddDays(-1); NotAfter = (Get-Date).AddDays(1)
    EnhancedKeyUsageList = @([pscustomobject]@{ ObjectId = '1.3.6.1.5.5.7.3.3' })
}
$script:storePresent = $true; $script:targetPresent = $true; $script:status = 'Valid'
$script:signer = $identity.Thumbprint; $script:signThrows = $false; $script:signResult = 'Valid'
$script:hashAlgorithm = ''; $script:storePath = ''; $script:signCount = 0
function Test-Path {
    [CmdletBinding()]param([string]$LiteralPath, [string]$PathType)
    if ($LiteralPath.StartsWith('Cert:')) { return $script:storePresent }
    return $script:targetPresent
}
function Get-Item {
    [CmdletBinding()]param([string]$LiteralPath)
    $script:storePath = $LiteralPath; return $script:certificate
}
function Set-AuthenticodeSignature {
    [CmdletBinding()]param([string]$FilePath, $Certificate, [string]$HashAlgorithm)
    $script:signCount++; $script:hashAlgorithm = $HashAlgorithm
    if ($script:signThrows) { throw 'Simulated signing failure' }
    return [pscustomobject]@{ Status = $script:signResult; StatusMessage = 'test' }
}
function Get-AuthenticodeSignature {
    [CmdletBinding()]param([string]$LiteralPath)
    return [pscustomobject]@{ Status = $script:status; StatusMessage = 'test'; SignerCertificate = [pscustomobject]@{ Thumbprint = $script:signer } }
}
function Check([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }; Write-Host "PASS $Message"
}
function Reject([scriptblock]$Action, [string]$Message) {
    $rejected = $false; try { & $Action } catch { $rejected = $true }
    Check $rejected $Message
}
function Sign-Fixture { Invoke-YoutubePIPCodeSigning -FilePath 'fixture.exe' -Thumbprint $identity.Thumbprint -Subject $identity.Subject }
Sign-Fixture
Check ($script:hashAlgorithm -eq 'SHA256') 'signing explicitly selects SHA256'
Check ($script:storePath -eq ('Cert:\CurrentUser\My\' + $identity.Thumbprint)) 'certificate selected only by pinned CurrentUser thumbprint'
$script:status = 'NotTrusted'; Reject { Sign-Fixture } 'untrusted signature rejects publication'; $script:status = 'Valid'
$script:signer = '0000000000000000000000000000000000000000'; Reject { Sign-Fixture } 'different signer cannot pass Valid-only check'; $script:signer = $identity.Thumbprint
$script:signThrows = $true; Reject { Sign-Fixture } 'signing exception propagates as failure'; $script:signThrows = $false
$script:signResult = 'UnknownError'; Reject { Sign-Fixture } 'failed signing return status is rejected'; $script:signResult = 'Valid'
$script:certificate.Subject = 'CN=AnotherPublisher'; Reject { Sign-Fixture } 'wrong certificate subject rejected'; $script:certificate.Subject = $identity.Subject
$script:certificate.HasPrivateKey = $false; Reject { Sign-Fixture } 'missing private key rejected'; $script:certificate.HasPrivateKey = $true
$script:certificate.NotAfter = (Get-Date).AddDays(-1); Reject { Sign-Fixture } 'expired certificate rejected'; $script:certificate.NotAfter = (Get-Date).AddDays(1)
$script:certificate.NotBefore = (Get-Date).AddDays(1); Reject { Sign-Fixture } 'future certificate rejected'; $script:certificate.NotBefore = (Get-Date).AddDays(-1)
$script:certificate.EnhancedKeyUsageList = @(); Reject { Sign-Fixture } 'certificate without code-signing usage rejected'; $script:certificate.EnhancedKeyUsageList = @([pscustomobject]@{ ObjectId = '1.3.6.1.5.5.7.3.3' })
$script:storePresent = $false; Reject { Sign-Fixture } 'missing pinned certificate fails without fallback'; $script:storePresent = $true
$script:targetPresent = $false; Reject { Sign-Fixture } 'missing final executable rejected'; $script:targetPresent = $true
$before = $script:signCount
Reject { Invoke-YoutubePIPCodeSigning -FilePath 'fixture.exe' -Thumbprint '[copied value]' -Subject $identity.Subject } 'placeholder thumbprint cannot sign'
Check ($before -eq $script:signCount) 'invalid configuration never invokes signing'

# Run the real publisher against an isolated workspace with an intentionally missing pinned certificate.
# No certificates are created and the real user's executable is never touched by this negative test.
$fixture = Join-Path $workspace ('YoutubePIP/bin/Validation/signing-negative-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory((Join-Path $fixture 'build')) | Out-Null
[IO.File]::Copy((Join-Path $workspace 'build-release.ps1'), (Join-Path $fixture 'build-release.ps1'))
[IO.File]::Copy((Join-Path $workspace 'build/CodeSigning.ps1'), (Join-Path $fixture 'build/CodeSigning.ps1'))
[IO.File]::WriteAllText((Join-Path $fixture 'build/signing.psd1'), "@{ Thumbprint = '0000000000000000000000000000000000000000'; Subject = 'CN=YouTubePIP' }")
$previous = Join-Path $fixture 'YoutubePIPv3.exe'; [IO.File]::WriteAllText($previous, 'previous executable sentinel')
$processInfo = New-Object Diagnostics.ProcessStartInfo
$processInfo.FileName = 'powershell.exe'; $processInfo.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $fixture 'build-release.ps1') + '"'
$processInfo.UseShellExecute = $false; $processInfo.CreateNoWindow = $true
$processInfo.RedirectStandardOutput = $true; $processInfo.RedirectStandardError = $true
$process = [Diagnostics.Process]::Start($processInfo)
$output = $process.StandardOutput.ReadToEnd(); $errorOutput = $process.StandardError.ReadToEnd(); $process.WaitForExit()
Check ($process.ExitCode -ne 0 -and ($output + $errorOutput).Contains('Signing certificate not found')) 'publisher stops with clear error for missing certificate'
Check ([IO.File]::ReadAllText($previous) -eq 'previous executable sentinel') 'failed signing preflight keeps previous executable unchanged'
$process.Dispose()
