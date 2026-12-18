$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$folder = Join-Path $projectRoot 'bin/Validation/webtoon-click-tests'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::Copy((Join-Path $PSScriptRoot 'WebtoonClickTests.cs.txt'), (Join-Path $folder 'Program.cs'), $true)
$source = [Security.SecurityElement]::Escape((Join-Path $projectRoot 'Services/WebtoonClickRouter.cs'))
$restoreSource = [Security.SecurityElement]::Escape((Join-Path $projectRoot 'Services/WebtoonFocusRestore.cs'))
$historySource = [Security.SecurityElement]::Escape((Join-Path $projectRoot 'Services/WebtoonForegroundHistory.cs'))
$project = @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Compile Include="$source" Link="WebtoonClickRouter.cs" /><Compile Include="$restoreSource" Link="WebtoonFocusRestore.cs" /><Compile Include="$historySource" Link="WebtoonForegroundHistory.cs" /></ItemGroup></Project>
"@
[IO.File]::WriteAllText((Join-Path $folder 'WebtoonClickTests.csproj'), $project)
dotnet build (Join-Path $folder 'WebtoonClickTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Click test build failed.' }
& (Join-Path $folder 'bin/Release/net8.0-windows/WebtoonClickTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Click tests failed.' }
