import * as vscode from 'vscode';
import { LanguageClient } from 'vscode-languageclient/node';

let client: LanguageClient | undefined;

// VS Code normalizes inserted text to the buffer's current EOL. Apply a separate
// EOL edit when the formatter returns a different line ending for the document.
function withLineEnding(document: vscode.TextDocument, edits: vscode.TextEdit[]) {
    const newline = edits[0]?.newText.match(/\r?\n/)?.[0];
    if (!newline) return edits;
    const eol = newline === '\r\n' ? vscode.EndOfLine.CRLF : vscode.EndOfLine.LF;
    return document.eol === eol ? edits : [...edits, vscode.TextEdit.setEndOfLine(eol)];
}

export async function activate(context: vscode.ExtensionContext) {
    const executable = process.platform === 'win32' ? 'sqlformat.exe' : 'sqlformat';
    const watcher = vscode.workspace.createFileSystemWatcher('**/.editorconfig');
    const output = vscode.window.createOutputChannel('Stebet SQL Formatter Settings');
    context.subscriptions.push(watcher, output);

    const server = new LanguageClient(
        'stebetSqlFormatter',
        'Stebet SQL Formatter',
        { command: context.asAbsolutePath(`bin/${executable}`), args: ['lsp'] },
        {
            documentSelector: [
                { scheme: 'file', language: 'sql' },
                { scheme: 'untitled', language: 'sql' }
            ],
            synchronize: { fileEvents: watcher },
            middleware: {
                async provideDocumentFormattingEdits(document, options, token, next) {
                    const edits = await next(document, options, token);
                    return edits && withLineEnding(document, edits);
                },
                async provideCodeActions(document, range, context, token, next) {
                    const actions = await next(document, range, context, token);
                    for (const action of actions ?? []) {
                        if (!('edit' in action) || !action.edit) continue;
                        const edits = action.edit.get(document.uri);
                        const adjusted = withLineEnding(document, edits);
                        if (edits === adjusted) continue;
                        action.edit = new vscode.WorkspaceEdit();
                        action.edit.set(document.uri, adjusted);
                    }
                    return actions;
                }
            }
        }
    );
    client = server;
    await server.start();

    context.subscriptions.push(vscode.commands.registerCommand('stebetSqlFormatter.showConfig', async () => {
        const document = vscode.window.activeTextEditor?.document;
        if (!document || document.languageId !== 'sql' || document.uri.scheme !== 'file') return;
        const report = await server.sendRequest<string>('sqlformat/config', {
            textDocument: server.code2ProtocolConverter.asTextDocumentIdentifier(document)
        });
        output.clear();
        output.appendLine(report);
        output.show(true);
    }));
}

export function deactivate() {
    return client?.stop();
}
