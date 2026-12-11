# SQL formatting in Roslyn projects

`Stebet.SqlFormatter.Analyzers` checks standalone SQL files included as `AdditionalFiles` in a C# or Visual Basic project. Download the **roslyn-analyzer** artifact from CI, extract the package into a local NuGet source, and add the following to the consuming project. Adjust the glob to the location of your scripts.

```xml
<ItemGroup>
  <PackageReference Include="Stebet.SqlFormatter.Analyzers" Version="0.1.0" PrivateAssets="all" />
  <AdditionalFiles Include="Database/**/*.sql" />
</ItemGroup>
```

Run `dotnet build` to check the files. The analyzer uses the effective EditorConfig settings Roslyn supplies for each additional file. It reports `SQL001` at the first formatting difference in each file. In a Roslyn editor that offers fixes for additional documents, select **Format SQL file** to apply the same formatter used by the CLI to the whole file. The fix updates the workspace document and preserves its encoding. Use `sqlformat format --recursive Database` for a project-wide fix.

`SQL002` reports invalid formatter settings or malformed SQL input. Correct the reported problem before applying formatting. To enforce formatting on a build, add `SQL001` to the project’s `WarningsAsErrors`.

```ini
[*.sql]
sql_dialect = tsql
sql_join_indentation = scoped
```

The diagnostic analyzer and editor code fix target .NET Standard 2.0 and use Roslyn 4.14 APIs. The CLI and the analyzer share the lexer, rule implementations and option parser. The .NET 11 CLI uses the .NET 11 build of the engine and its own directory traversal. The analyzer package contains the portable engine, diagnostic analyzer and code fix. The host supplies the Roslyn assemblies. [Roslyn additional-document code fix API](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.codefixes.exportcodefixproviderattribute.documentkinds)
