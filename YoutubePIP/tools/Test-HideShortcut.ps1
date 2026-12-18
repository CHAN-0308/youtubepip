param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot '../bin/Validation/hide-shortcut-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::Copy((Join-Path $PSScriptRoot 'HideShortcutTests.cs.txt'), (Join-Path $folder 'Program.cs'), $true)
$assembly = [Security.SecurityElement]::Escape([IO.Path]::GetFullPath($AssemblyPath))
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include="YoutubePIPv3"><HintPath>$assembly</HintPath></Reference></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'HideShortcutTests.csproj'), $project)
dotnet build (Join-Path $folder 'HideShortcutTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Hide shortcut test build failed.' }
& (Join-Path $folder 'bin/Release/net8.0-windows/HideShortcutTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Hide shortcut tests failed.' }
