# EditorConfig builder

Choose an option with a click or a number key, then press Enter for the next setting. Hover over a progress bar segment to see the step name and click it to jump there. With a keyboard, Tab into the bar, use the left and right arrows to browse, and press Enter to jump.

Use **All settings** to see every rule or reset your choices. **View config** lets you copy the SQL section or download a ZIP containing `.editorconfig`. The ZIP preserves the leading dot in browsers that rename downloads.

Each comparison uses your current settings and varies only the option on that card. Some choices can look identical together, such as tab widths when you indent with spaces. **View full script** applies the entire configuration. **Use my SQL** accepts pasted text, UTF-8 files and UTF-16 files with a byte order mark. Its comparisons start near the first difference. Switch to **Use example** when your script lacks the relevant construct. You can reopen your script with **Use my SQL** until you reload the page.

The site saves only settings and the current step to local storage. Scripts stay in memory in the tab. The browser runs the shared .NET formatter, option parser and lexer through WebAssembly. It never executes SQL or connects to a database.

Open **Install** in the header or **Install tools** in the config review to find NuGet links and commands. Choose **Both**, **CLI only** or **Analyzer only** to preview and copy a coding agent prompt. The prompt uses the same SQL section as the download and excludes scripts and filenames.

## Build and preview

Use the .NET 11 SDK, Node 24 and the pnpm version pinned in [package.json](package.json). From the repository root, run

```console
cd site
pnpm install --frozen-lockfile
pnpm run build
pnpm run preview
```

Open [the Wrangler preview](http://127.0.0.1:8788). For local development use `pnpm run dev` to run Vite with hot reload. Restart it after changing the C# code. Both modes publish the .NET runtime to `artifacts/wasm/wwwroot` at the repository root. Vite serves these files unchanged and bundles the TypeScript interface separately.

## Verify

After building, run the following in `site`.

```console
pnpm test
```

The checks compare the settings list and formatted scripts with the CLI and exercise each comparison against the published WebAssembly module.

## Cloudflare Pages

The [Wrangler configuration](wrangler.jsonc) points to `site/dist`. CI builds and checks this directory and saves it as the **cloudflare-pages** artifact. After tests pass on a push to `main`, the [deployment workflow](../.github/workflows/deploy-site.yml) publishes that same artifact to [sqlformat.stebet.net](https://sqlformat.stebet.net). Pull requests only build and test. To redeploy, run **Build and test** manually on `main`. Superseded commits are skipped.

Deployment uses the GitHub Actions variable `CLOUDFLARE_ACCOUNT_ID` and secret `CLOUDFLARE_API_TOKEN`. The token only needs Pages Write on the Cloudflare account that owns the project. The custom domain and DNS record are managed separately in Cloudflare.

## Example and fonts

The T-SQL sample combines focused adaptations with seven views, functions and stored procedures selected from Microsoft's [AdventureWorks installation script](https://github.com/microsoft/sql-server-samples/blob/master/samples/databases/adventure-works/oltp-install-script/instawdb.sql). It includes a fiscal-year pivot and recursive queries for parts and employee reporting lines. The sample is for formatting and is not a runnable installer. [Microsoft MIT license](wwwroot/adventureworks-license.txt)

The site uses the Aurora artwork and typography from [stebet.net](https://stebet.net/). All three fonts are served locally. [Manrope license](wwwroot/fonts/manrope-LICENSE.txt) · [Space Grotesk license](wwwroot/fonts/space-grotesk-LICENSE.txt) · [IBM Plex Mono license](wwwroot/fonts/ibm-plex-mono-LICENSE.txt)
