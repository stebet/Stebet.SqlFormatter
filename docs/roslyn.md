# SQL formatting in Roslyn projects

`Stebet.SqlFormatter.Analyzers` checks standalone SQL files included as `AdditionalFiles` in a C# or Visual Basic project. Install the [analyzer from NuGet](https://www.nuget.org/packages/Stebet.SqlFormatter.Analyzers) in the consuming project.

```console
dotnet add package Stebet.SqlFormatter.Analyzers
```

To discover all SQL files, add the following property to the project. Set `PrivateAssets="all"` on the generated package reference to avoid passing the analyzer to downstream projects.

```xml
<PropertyGroup>
  <SqlFormatIncludeSqlFiles>true</SqlFormatIncludeSqlFiles>
</PropertyGroup>
```

Automatic discovery is off by default. Enabling it adds `**/*.sql` under the project directory, respects the SDK's default exclusions such as `bin` and `obj`, and skips files already included as `AdditionalFiles`. To enable it across projects using the package, set the property in `Directory.Build.props`.

To check only selected scripts, leave the property off and specify the files explicitly.

```xml
<ItemGroup>
  <AdditionalFiles Include="Database/**/*.sql" />
</ItemGroup>
```

Run `dotnet build` to check the files. The analyzer uses the effective EditorConfig settings Roslyn supplies for each additional file. For example, these settings enable T-SQL and scoped joins.

```ini
[*.sql]
sql_dialect = tsql
sql_join_indentation = scoped
```

## SQL001

**SQL formatting differs.** This warning marks the first difference in each file. In a Roslyn editor that offers fixes for additional documents, select **Format SQL file** to reformat the entire document and preserve its encoding. Use `sqlformat format Database` to fix a directory and its subdirectories.

To enforce formatting on a build, add `SQL001` to the project’s `WarningsAsErrors`.

## SQL002

**Invalid SQL input or formatter settings.** For a settings error, check the accepted values in the diagnostic and the matching `.editorconfig` sections. Run `sqlformat config path/to/file.sql` to locate the setting in the CLI’s configuration hierarchy. For malformed SQL, check the reported location for an unterminated string, comment or unmatched parenthesis. Correct the error before formatting.

## Compatibility

The diagnostic analyzer and editor code fix target .NET Standard 2.0 and use Roslyn 4.14 APIs. The CLI and the analyzer share the lexer, rule implementations and option parser. The .NET 11 CLI uses the .NET 11 build of the engine and its own directory traversal. The analyzer package contains the portable engine, diagnostic analyzer and code fix. The host supplies the Roslyn assemblies. [Roslyn additional-document code fix API](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.codefixes.exportcodefixproviderattribute.documentkinds)

## License

The software is licensed under MIT. The Stebet logo is excluded from the software license.
