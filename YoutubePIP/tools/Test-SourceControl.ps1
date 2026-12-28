param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assembly = [IO.Path]::GetFullPath($AssemblyPath)
if (-not [IO.File]::Exists($assembly)) { throw 'Build YoutubePIP first or supply -AssemblyPath.' }
$folder = Join-Path $workspace 'bin/Validation/source-control-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllText((Join-Path $folder 'Program.cs'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'SourceControlTests.cs.txt')))
$hint = [Security.SecurityElement]::Escape($assembly)
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF><AssemblyName>SourceControlTests</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include="YoutubePIPv3"><HintPath>$hint</HintPath></Reference></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'SourceControlTests.csproj'), $project)
dotnet build (Join-Path $folder 'SourceControlTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Source control test build failed.' }
& (Join-Path $folder 'bin/Release/net8.0-windows/SourceControlTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Source control tests failed.' }
