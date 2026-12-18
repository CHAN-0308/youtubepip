$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath($PSScriptRoot)
$project = Join-Path $workspace 'YoutubePIP/YoutubePIP.csproj'
$staging = Join-Path $workspace 'YoutubePIP/bin/publish-latest'
$executable = Join-Path $workspace 'YoutubePIPv3.exe'
$pendingExecutable = Join-Path $workspace 'YoutubePIPv3.exe.pending'

try {
    . (Join-Path $workspace 'build/CodeSigning.ps1')
    $signingIdentity = Import-PowerShellDataFile -LiteralPath (Join-Path $workspace 'build/signing.psd1')
    # Fail early if the pinned existing certificate is unavailable. Never create or rotate certificates.
    $null = Get-YoutubePIPSigningCertificate -Thumbprint $signingIdentity.Thumbprint -Subject $signingIdentity.Subject
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 8 SDK is required.' }
    # Never stop a running app or delete its executable before a successful build.
    if (Test-Path -LiteralPath $executable) {
        $probe = [IO.File]::Open($executable, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $probe.Dispose()
    }
    Write-Host '[YoutubePIP] Publishing the latest root executable...'
    & dotnet publish $project -c Release -r win-x64 --self-contained true '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' -o $staging
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed. The previous root executable was kept.' }
    $publishedExecutable = Join-Path $staging 'YoutubePIPv3.exe'
    if (-not (Test-Path -LiteralPath $publishedExecutable)) { throw 'Published YoutubePIPv3.exe was not found.' }
    # The project's Publish target signed the completed single-file EXE. Recheck before replacing anything.
    Assert-YoutubePIPSignature -FilePath $publishedExecutable -Thumbprint $signingIdentity.Thumbprint
    [IO.File]::Copy($publishedExecutable, $pendingExecutable, $true)
    Assert-YoutubePIPSignature -FilePath $pendingExecutable -Thumbprint $signingIdentity.Thumbprint
    if ([IO.File]::Exists($executable)) { [IO.File]::Replace($pendingExecutable, $executable, [NullString]::Value) }
    else { [IO.File]::Move($pendingExecutable, $executable) }
    Assert-YoutubePIPSignature -FilePath $executable -Thumbprint $signingIdentity.Thumbprint
    Write-Host "[SUCCESS] Latest executable: $executable"
    exit 0
}
catch {
    if (Test-Path -LiteralPath $pendingExecutable) { Remove-Item -LiteralPath $pendingExecutable -Force }
    Write-Host ('Build stopped: ' + $_.Exception.Message)
    Write-Host 'If YoutubePIPv3.exe is in use, exit it completely (including the tray icon), then retry.'
    exit 1
}
