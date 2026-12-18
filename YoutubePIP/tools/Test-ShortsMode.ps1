param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assembly = [IO.Path]::GetFullPath($AssemblyPath)
if (-not [IO.File]::Exists($assembly)) { throw 'Build YoutubePIP first or supply -AssemblyPath.' }
$folder = Join-Path $workspace 'bin/Validation/shorts-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllText((Join-Path $folder 'Program.cs'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ShortsModeTests.cs.txt')))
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
[IO.File]::WriteAllText((Join-Path $folder 'ShortsTests.csproj'), $project)
dotnet build (Join-Path $folder 'ShortsTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Shorts regression harness build failed.' }
# The fixture is named whale only to test the browser allowlist. It creates its
# own non-activating offscreen windows; no real browser receives messages.
& (Join-Path $folder 'bin/Release/net8.0-windows/whale.exe')
if ($LASTEXITCODE -ne 0) { throw 'Shorts regression harness failed.' }
