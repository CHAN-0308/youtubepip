param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assembly = [IO.Path]::GetFullPath($AssemblyPath)
if (-not [IO.File]::Exists($assembly)) { throw 'Build YoutubePIP first or supply -AssemblyPath.' }
$folder = Join-Path $workspace 'bin/Validation/stability-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllText((Join-Path $folder 'Program.cs'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PipStabilityTests.cs.txt')))
$hint = [Security.SecurityElement]::Escape($assembly)
$project = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF>
    <AssemblyName>whale</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="YoutubePIPv3"><HintPath>$hint</HintPath></Reference>
  </ItemGroup>
</Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'PipStabilityTests.csproj'), $project)
dotnet build (Join-Path $folder 'PipStabilityTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'PIP stability harness build failed.' }
# Use the browser allowlist with a synthetic source window owned by the test.
& (Join-Path $folder 'bin/Release/net8.0-windows/whale.exe')
if ($LASTEXITCODE -ne 0) { throw 'PIP stability harness failed.' }
