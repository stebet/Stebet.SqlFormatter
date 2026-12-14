import { options, type Settings } from './steps.ts';

export function editorConfig(settings: Settings) {
  const lines = Object.entries(options(settings)).map(([key, value]) => key + ' = ' + value);
  return ['[*.sql]', ...lines, ''].join('\n');
}

export function agentPrompt(target: 'cli' | 'analyzer' | 'both', settings: Settings) {
  const tasks = [
    'Set up SQL formatting in this repository. Inspect the project structure, existing .editorconfig files and .NET conventions first.',
  ];
  if (target !== 'analyzer') {
    tasks.push('Add Stebet.SqlFormatter from NuGet as a repository-local .NET 11 tool. Reuse the tool manifest or create one if needed. ' +
      'Restore the tools and document these commands for checking SQL and previewing changes.\n' +
      'dotnet tool run sqlformat -- lint .\ndotnet tool run sqlformat -- format --diff .');
  }
  if (target !== 'cli') {
    tasks.push('Add Stebet.SqlFormatter.Analyzers from NuGet to the C# or Visual Basic projects that own SQL files. ' +
      'Follow existing package version management and use PrivateAssets="all". Set SqlFormatIncludeSqlFiles to true in a PropertyGroup for automatic discovery, ' +
      'or reuse explicit SQL AdditionalFiles where appropriate. Build the affected projects and report any SQL001 or SQL002 diagnostics.');
  }
  tasks.push('Merge the following section into the appropriate .editorconfig before verifying the setup. Preserve unrelated settings and more specific overrides. Leave existing SQL files unchanged.');
  tasks.push(editorConfig(settings).trimEnd());
  tasks.push((target !== 'analyzer' ? 'Run the lint check on the relevant SQL directories. ' : '') +
    'Summarize the changes, checks and any remaining issues.');
  return tasks.join('\n\n');
}
