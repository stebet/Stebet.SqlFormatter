namespace Stebet.SqlFormat;

internal static class Completions
{
    public const string Usage = "sqlformat completions <powershell|bash|zsh|fish>       Print a shell completion script.";

    public static int WriteScript(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? script = args switch
        {
            [_, "powershell"] => PowerShell,
            [_, "bash"] => Bash,
            [_, "zsh"] => Zsh,
            [_, "fish"] => Fish,
            [_, "--help" or "-h"] => Usage,
            _ => null
        };
        if (script is null)
        {
            stderr.WriteLine(Usage);
            return 2;
        }
        // Unix shells also run on Windows, where Console.Out normally uses CRLF.
        stdout.Write(script.ReplaceLineEndings("\n"));
        stdout.Write('\n');
        return 0;
    }

    // Shells pass only complete words, then filter by prefix and handle path quoting themselves.
    public static void Suggest(ReadOnlySpan<string> words, TextWriter output)
    {
        if (words.IsEmpty)
        {
            Write("format", "lint", "config", "lsp", "completions", "--check", "--version", "--help", "-h");
            return;
        }
        if (words.Contains("--") || words.Contains("--help") || words.Contains("-h") || words[^1] == "--stdin-filename")
            return;

        switch (words[0])
        {
            case "lsp" when words.Length == 1:
                Write("--stdio", "--help", "-h");
                return;
            case "completions" when words.Length == 1:
                Write("powershell", "bash", "zsh", "fish");
                return;
            case "config" when words.Length == 1:
                Write("--help", "-h");
                return;
            case "format" or "lint" or "--check":
                Write("--help", "-h", "--");
                if (!words.Contains("--stdout"))
                {
                    if (!words.Contains("--diff")) Write("--diff");
                    if (words[0] == "format" && !words.Contains("--check"))
                    {
                        Write("--check");
                        if (!words.Contains("--diff")) Write("--stdout");
                    }
                }
                if (!words.Contains("-r") && !words.Contains("--recursive") && !words.Contains("--no-recursive"))
                    Write("--recursive", "-r", "--no-recursive");
                foreach (var word in words)
                    if (word == "--stdin-filename" || word.StartsWith("--stdin-filename=", StringComparison.Ordinal)) return;
                Write("--stdin-filename");
                return;
        }

        void Write(params ReadOnlySpan<string> candidates)
        {
            foreach (var candidate in candidates) output.WriteLine(candidate);
        }
    }

    private const string PowerShell = """
        Register-ArgumentCompleter -Native -CommandName sqlformat,sqlformat.exe,sqlformat.cmd -ScriptBlock {
            param($wordToComplete, $commandAst, $cursorPosition)
            # Keep paths and expressions out of the Windows .cmd shim.
            $previous = @($commandAst.CommandElements | Select-Object -Skip 1 |
                Where-Object { $_.Extent.EndOffset -lt $cursorPosition } |
                ForEach-Object {
                    if ($_.Extent.Text -cmatch '^[a-z-]+$') { $_.Extent.Text }
                    elseif ($_.Extent.Text.StartsWith('--stdin-filename=')) { '--stdin-filename=file' }
                    else { 'file' }
                })
            sqlformat __complete @previous | Where-Object { $_.StartsWith($wordToComplete, 'OrdinalIgnoreCase') }
        }
        """;

    private const string Bash = """
        _sqlformat() {
            local choices
            choices=$(sqlformat __complete "${COMP_WORDS[@]:1:COMP_CWORD-1}")
            COMPREPLY=( $(compgen -W "$choices" -- "${COMP_WORDS[COMP_CWORD]}") )
        }
        complete -o default -F _sqlformat sqlformat
        """;

    private const string Zsh = """
        _sqlformat() {
            local -a choices
            choices=( ${(f)"$(sqlformat __complete "${(@)words[2,CURRENT-1]}")"} )
            compadd -- "$choices[@]" || _files
        }
        compdef _sqlformat sqlformat
        """;

    private const string Fish = """
        complete -c sqlformat -f -n 'test (count (commandline -opc)) -eq 1; or test (commandline -opc)[2] = completions'
        complete -c sqlformat -a '(sqlformat __complete (commandline -opc)[2..])'
        """;
}
