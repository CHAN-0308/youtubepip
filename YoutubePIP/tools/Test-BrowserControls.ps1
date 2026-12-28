param([string]$AssemblyPath = (Join-Path $PSScriptRoot '../bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assembly = [IO.Path]::GetFullPath($AssemblyPath)
if (-not [IO.File]::Exists($assembly)) { throw 'Build YoutubePIP first or supply -AssemblyPath.' }
$folder = Join-Path $workspace 'bin/Validation/browser-controls-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllText((Join-Path $folder 'Program.cs'), [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'BrowserControlsTests.cs.txt')))
$hint = [Security.SecurityElement]::Escape($assembly)
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF><AssemblyName>BrowserControlsTests</AssemblyName><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include="YoutubePIPv3"><HintPath>$hint</HintPath></Reference></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'BrowserControlsTests.csproj'), $project)
dotnet build (Join-Path $folder 'BrowserControlsTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Browser controls test build failed.' }
& (Join-Path $folder 'bin/Release/net8.0-windows/BrowserControlsTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Browser controls tests failed.' }
