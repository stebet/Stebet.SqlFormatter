const assert = require('node:assert/strict');
const { readFileSync, writeFileSync } = require('node:fs');
const { setTimeout: delay } = require('node:timers/promises');
const vscode = require('vscode');

async function waitForDiagnostic(uri, code) {
    for (let i = 0; i < 150; i++) {
        const diagnostics = vscode.languages.getDiagnostics(uri).filter(d => d.source === 'Stebet SQL Formatter');
        if (diagnostics[0]?.code === code) return diagnostics[0];
        await delay(100);
    }
    assert.fail('Expected ' + code + ', got ' + JSON.stringify(vscode.languages.getDiagnostics(uri)));
}

exports.run = async () => {
    const folder = vscode.workspace.workspaceFolders[0].uri;
    const uri = vscode.Uri.joinPath(folder, 'Orders.sql');
    const document = await vscode.workspace.openTextDocument(uri);
    const editor = await vscode.window.showTextDocument(document);
    const command = vscode.commands.executeCommand;
    async function replace(text) {
        const range = new vscode.Range(document.positionAt(0), document.positionAt(document.getText().length));
        assert.ok(await editor.edit(edit => edit.replace(range, text)));
    }

    assert.equal(document.languageId, 'sql');
    await vscode.extensions.getExtension('stebet.sqlformatter').activate();
    await replace('select  2;');
    const warning = await waitForDiagnostic(uri, 'SQL001');
    const fixes = await command('vscode.executeCodeActionProvider', uri, warning.range, 'quickfix');
    const fix = fixes.find(action => action.title === 'Format SQL file');
    assert.ok(fix?.edit, 'Expected SQL001 Quick Fix');
    assert.ok(await vscode.workspace.applyEdit(fix.edit));
    assert.equal(document.getText(), 'SELECT 2;\n');
    assert.equal(readFileSync(uri.fsPath, 'utf8'), 'SELECT 1;\n');
    await waitForDiagnostic(uri, undefined);
    await command('stebetSqlFormatter.showConfig');

    writeFileSync(vscode.Uri.joinPath(folder, '.editorconfig').fsPath, 'root=true\n[*.sql]\nsql_keyword_case=lower\n');
    const changed = await waitForDiagnostic(uri, 'SQL001');
    const fixesAll = await command('vscode.executeCodeActionProvider', uri, changed.range, 'source.fixAll.stebetSqlFormatter');
    assert.ok(fixesAll.some(a => a.title === 'Fix all SQL formatting' && a.edit));
    const edits = await command('vscode.executeFormatDocumentProvider', uri, { tabSize: 2, insertSpaces: true });
    assert.equal(edits[0].newText, 'select');
    await replace("select 'oops");
    const error = await waitForDiagnostic(uri, 'SQL002');
    assert.equal(error.range.start.character, 7);
    const invalidFixes = await command('vscode.executeCodeActionProvider', uri, error.range, 'quickfix');
    assert.ok(!invalidFixes.some(a => a.title === 'Format SQL file'));
    await replace('SELECT   42;');
    assert.ok(await document.save());
    assert.equal(readFileSync(uri.fsPath, 'utf8'), 'select 42;\n');
    await waitForDiagnostic(uri, undefined);
    writeFileSync(vscode.Uri.joinPath(folder, '.editorconfig').fsPath, 'root=true\n[*.sql]\nsql_keyword_case=lower\nend_of_line=crlf\n');
    await waitForDiagnostic(uri, 'SQL001');
    await command('editor.action.formatDocument');
    assert.equal(document.getText(), 'select 42;\r\n');
    await waitForDiagnostic(uri, undefined);
    writeFileSync(vscode.Uri.joinPath(folder, '.editorconfig').fsPath, 'root=true\n[*.sql]\nend_of_line=lf\n');
    await waitForDiagnostic(uri, 'SQL001');
    // Execute the action directly. Returning an edit via executeCodeActionProvider drops newEol.
    await command('editor.action.codeAction', { kind: 'source.fixAll.stebetSqlFormatter', apply: 'first' });
    await waitForDiagnostic(uri, undefined);
    assert.equal(document.getText(), 'SELECT 42;\n');
    await command('workbench.action.files.revert');
    console.log('VSIX diagnostics, Quick Fix, Fix All, formatting, configuration and unsaved edits passed.');
};
