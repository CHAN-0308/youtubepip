param([Parameter(Mandatory = $true)][string]$FilePath)
$ErrorActionPreference = 'Stop'
try {
    . (Join-Path $PSScriptRoot 'build/CodeSigning.ps1')
    $identity = Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'build/signing.psd1')
    Invoke-YoutubePIPCodeSigning -FilePath $FilePath -Thumbprint $identity.Thumbprint -Subject $identity.Subject
}
catch {
    [Console]::Error.WriteLine('[SIGNING ERROR] ' + $_.Exception.Message)
    exit 1
}
