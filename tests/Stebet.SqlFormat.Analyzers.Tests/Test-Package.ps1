param([Parameter(Mandatory)][string]$Feed)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$package = @(Get-ChildItem -LiteralPath $Feed -Filter 'Stebet.SqlFormatter.Analyzers.*.nupkg')
if ($package.Count -ne 1) { throw 'Expected one Roslyn analyzer package.' }
$version = $package[0].Name.Substring('Stebet.SqlFormatter.Analyzers.'.Length) -replace '\.nupkg$', ''
$path = [IO.Directory]::CreateDirectory((Join-Path $repo "artifacts/analyzer-smoke/$([guid]::NewGuid())")).FullName
$project = Join-Path $path 'Consumer.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Stebet.SqlFormatter.Analyzers" Version="$version" PrivateAssets="all" />
    <AdditionalFiles Include="Database/**/*.sql" Condition="'`$(UseExplicitSqlFiles)' == 'true'" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project
$database = [IO.Directory]::CreateDirectory((Join-Path $path 'Database')).FullName
[IO.File]::WriteAllText((Join-Path $path 'Consumer.cs'), 'public class Consumer { }')
$sql = Join-Path $database 'test.sql'
[IO.File]::WriteAllText($sql, 'SELECT   1;')
[IO.File]::WriteAllText((Join-Path $path '.editorconfig'), "root=true`n[*.sql]`nsql_keyword_case=upper`n")
[IO.File]::WriteAllText((Join-Path $database '.editorconfig'), "[*.sql]`nsql_keyword_case=lower`n")
$packages = Join-Path $path 'packages'
dotnet restore $project --source $package[0].DirectoryName --packages $packages
if ($LASTEXITCODE) { throw 'Consumer restore failed.' }
dotnet build $project --no-restore
if ($LASTEXITCODE) { throw 'SQL discovery must be opt-in.' }
foreach ($property in 'UseExplicitSqlFiles', 'SqlFormatIncludeSqlFiles') {
    $output = dotnet build $project --no-restore --no-incremental "-p:$property=true" 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or $output -notmatch 'test\.sql\(1,1\).*error SQL001' -or $output -match 'CS8032|AD0001') {
        throw "Expected a SQL001 diagnostic at the first character with $property enabled. $output"
    }
}
foreach ($folder in 'bin', 'obj') {
    [IO.File]::WriteAllText((Join-Path $path "$folder/generated.sql"), "select 'invalid")
}
$items = dotnet msbuild $project -getItem:AdditionalFiles -p:SqlFormatIncludeSqlFiles=true -p:UseExplicitSqlFiles=true | ConvertFrom-Json
$scripts = @($items.Items.AdditionalFiles | Where-Object { $_.Extension -eq '.sql' })
if ($scripts.Count -ne 1 -or $scripts[0].FullPath -ne $sql) {
    throw "Expected only the explicitly included file, without duplicates or build outputs. $($scripts.FullPath)"
}
dotnet (Join-Path $repo 'src/Stebet.SqlFormat/bin/Release/net11.0/sqlformat.dll') format $sql
if ($LASTEXITCODE) { throw 'CLI formatting failed.' }
dotnet build $project --no-restore -p:SqlFormatIncludeSqlFiles=true
if ($LASTEXITCODE) { throw 'Formatted SQL still has diagnostics.' }
