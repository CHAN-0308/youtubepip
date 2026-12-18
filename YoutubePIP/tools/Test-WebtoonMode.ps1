param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assembly = [IO.Path]::GetFullPath($AssemblyPath)
if (-not [IO.File]::Exists($assembly)) { throw 'Build YoutubePIP first or supply -AssemblyPath.' }
$folder = Join-Path $workspace 'bin/Validation/webtoon-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllText((Join-Path $folder 'Program.cs'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'WebtoonModeTests.cs.txt')))
$hint = [Security.SecurityElement]::Escape($assembly)
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF><AssemblyName>whale</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include="YoutubePIPv3"><HintPath>$hint</HintPath></Reference></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'WebtoonTests.csproj'), $project)
dotnet build (Join-Path $folder 'WebtoonTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Webtoon test build failed.' }
# The test fixture is named whale for the browser allowlist; it only scrolls its own WPF window.
& (Join-Path $folder 'bin/Release/net8.0-windows/whale.exe')
if ($LASTEXITCODE -ne 0) { throw 'Webtoon tests failed.' }
