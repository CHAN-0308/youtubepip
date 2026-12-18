$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$folder = Join-Path $projectRoot 'bin/Validation/rename-migration-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::Copy((Join-Path $PSScriptRoot 'RenameMigrationTests.cs.txt'), (Join-Path $folder 'Program.cs'), $true)
$source = [Security.SecurityElement]::Escape((Join-Path $projectRoot 'Services/AppDataMigration.cs'))
$assembly = [Security.SecurityElement]::Escape((Join-Path $projectRoot 'bin/Release/net8.0-windows/YoutubePIPv3.dll'))
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><UseWPF>true</UseWPF><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Compile Include="$source" Link="AppDataMigration.cs" /><Reference Include="YoutubePIPv3"><HintPath>$assembly</HintPath></Reference></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'RenameMigrationTests.csproj'), $project)
dotnet build (Join-Path $folder 'RenameMigrationTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Rename migration test build failed.' }
& (Join-Path $folder 'bin/Release/net8.0-windows/RenameMigrationTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Rename migration tests failed.' }
