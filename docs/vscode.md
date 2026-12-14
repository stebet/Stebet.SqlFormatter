# Stebet SQL Formatter for VS Code

## Install a build

Download the `.vsix` for your platform from the [latest GitHub Release](https://github.com/stebet/Stebet.SqlFormatter/releases/latest). For branch builds, extract the matching **vsix-<rid>** artifact from [Build and test](https://github.com/stebet/Stebet.SqlFormatter/actions/workflows/package.yml). Run **Extensions: Install from VSIX…** in VS Code and choose the file. For SSH, WSL or a dev container, use the remote host's platform.

Open a SQL file in a trusted workspace. Use **Format Document With…** to choose **Stebet SQL Formatter** as your default formatter for SQL. The extension bundles the native server and needs no separate installation of .NET, the CLI, the C# extension or a database driver.

[Editor commands, format on save and configuration](../extensions/vscode/README.md)

## Language server

Other clients can launch `sqlformat lsp` over standard input and output. The optional `--stdio` flag is accepted. The server reads full document snapshots and reports diagnostics for open buffers using zero-based UTF-16 positions. It offers document and range formatting, a Quick Fix for SQL001, and the `source.fixAll.stebetSqlFormatter` action. Edits apply to the current document. SQL002 reports invalid input or settings and has no automatic fix.

The URI determines the EditorConfig hierarchy. Untitled documents use `untitled.sql` under the initialization root when available, otherwise the formatter defaults. Clients can forward changes to `.editorconfig` with `workspace/didChangeWatchedFiles` to refresh diagnostics. The extension's **Show Effective Configuration** command sends a `sqlformat/config` request with a `textDocument` identifier and displays the same report as `sqlformat config`.

## Build and test

Use .NET 11 with the [Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) and Node.js 24. This example builds on Windows x64. Replace `win-x64` with the RID for your host on other platforms.

```console
dotnet publish src/Stebet.SqlFormat -c Release -r win-x64
cd extensions/vscode
npm ci --ignore-scripts
npm run package
npm test
npm run test:editor
```

The package script copies the host executable, logo and license, checks TypeScript, bundles the client and writes a platform-specific VSIX to `artifacts/vsix` at the repository root. Run it again after changing the server or client. `npm test` exercises the staged native server over stdio. The editor test extracts the VSIX and launches an isolated VS Code profile. It downloads VS Code unless `VSCODE_EXECUTABLE_PATH` points to an installed executable. Use `xvfb-run -a npm run test:editor` on headless Linux.

## Publish to Visual Studio Marketplace

The extension ID is `stebet.sqlformatter`. Confirm ownership of the `stebet` publisher before the first release. The ID combines the Marketplace publisher and the extension name. If another ID is needed, update the manifest, tests and example settings before publishing.

### One-time setup

1. Sign in to [Visual Studio Marketplace publisher management](https://marketplace.visualstudio.com/manage) and create or select the publisher.
2. Create a GitHub environment named `vscode-marketplace` in this repository. Restrict deployment to `main` and configure any required reviewers.
3. Under the publisher's **Trusted Publishing** tab, create a [GitHub Actions policy](https://code.visualstudio.com/api/working-with-extensions/publishing-extension#publish-with-github-actions-and-trusted-publishing) using these exact values.

| Policy field | Value |
| --- | --- |
| Repository owner | `stebet` |
| Repository | `Stebet.SqlFormatter` |
| Workflow | `package.yml` |
| Environment | `vscode-marketplace` |

Only the Marketplace release job uses that environment. It obtains a short-lived credential with GitHub OIDC. No Marketplace token is stored in the repository.

### Release

1. Choose a new three-part extension version in `extensions/vscode/package.json` and its lockfile. The initial version is `0.1.0`. For subsequent patch releases run `npm version patch --no-git-tag-version` in that directory. The bundled executable retains its independent CLI build version.
2. Merge the changes to `main`. Verify a VSIX from a successful build before releasing.
3. Go to **Actions → Build and test → Run workflow**, select `main`, check **Publish all six VSIX packages to the Visual Studio Marketplace** and start the run.
4. Approve the GitHub environment deployment if configured. The workflow tests the language server on each platform and runs the packaged Linux x64 extension in VS Code. It publishes the six packages with `vsce publish --oidc --packagePath` under one listing. Verify the version and platform availability in the Marketplace.

The publish option defaults to off. Pull requests and regular pushes build VSIX artifacts without releasing them to the Marketplace. A manual Marketplace release skips the site deployment and NuGet publish jobs.
