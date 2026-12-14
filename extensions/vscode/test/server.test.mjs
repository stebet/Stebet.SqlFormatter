import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempDisposableSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { test } from 'node:test';
import { pathToFileURL } from 'node:url';

const binary = resolve('bin', process.platform === 'win32' ? 'sqlformat.exe' : 'sqlformat');
const quickFix = { source: 'Stebet SQL Formatter', code: 'SQL001' };
const request = (method, params, id) => ({ jsonrpc: '2.0', method, params, id });
const open = (uri, text) => request('textDocument/didOpen', { textDocument: { uri, text, languageId: 'sql', version: 1 } });
const change = (uri, text, version) => request('textDocument/didChange', {
    textDocument: { uri, version }, contentChanges: [{ text }]
});
const format = uri => request('textDocument/formatting', { textDocument: { uri }, options: {} }, 'format');
const actions = (uri, diagnostics, only) => request('textDocument/codeAction', {
    textDocument: { uri }, context: { diagnostics, only }
}, 'actions');
const pos = (line, character) => ({ line, character });
const range = (start, end) => ({ start, end });

function run(rootUri, messages, documentChanges = true) {
    const input = [
        request('initialize', { rootUri, capabilities: { workspace: { workspaceEdit: { documentChanges } } } }, 0),
        request('initialized', {}), ...messages, request('shutdown', null, 99), request('exit')
    ].map(message => {
        const json = JSON.stringify(message);
        return 'Content-Length: ' + Buffer.byteLength(json) + '\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n' + json;
    }).join('');
    const { stdout, stderr, status, error } = spawnSync(binary, ['lsp'], { input, timeout: 10000 });
    assert.ifError(error);
    assert.equal(status, 0, stderr.toString());
    assert.equal(stderr.length, 0);
    const replies = [];
    for (let offset = 0; offset < stdout.length;) {
        const header = stdout.indexOf('\r\n\r\n', offset);
        assert.ok(header > offset);
        const length = Number(stdout.toString('ascii', offset, header).match(/Content-Length: (\d+)/i)[1]);
        offset = header + 4;
        const reply = JSON.parse(stdout.toString('utf8', offset, offset + length));
        assert.equal(reply.jsonrpc, '2.0');
        replies.push(reply);
        offset += length;
    }
    assert.equal(replies.shift().result.capabilities.textDocumentSync.change, 1);
    assert.deepEqual(replies.pop(), { id: 99, result: null, jsonrpc: '2.0' });
    return replies;
}

test('unsaved Unicode SQL, scoped settings, versioned Quick Fix, Fix All and close', () => {
    using directory = mkdtempDisposableSync(join(tmpdir(), 'sqlformat-lsp-'));
    const path = join(directory.path, 'Æ & #.sql');
    const uri = pathToFileURL(path).href.replace(/^file:\/\/\/([a-z]):/i, 'file:///$1%3A');
    writeFileSync(join(directory.path, '.editorconfig'), 'root=true\n[*.sql]\nsql_keyword_case=lower\n');
    const [warning, response, fix, all, other, report, clean, unchanged, closed] = run(null, [
        open(uri, "SELECT '😀';\r\n"), format(uri), actions(uri, [quickFix], ['quickfix']),
        actions(uri, [], ['source.fixAll']), actions(uri, [{ ...quickFix, source: 'another extension' }]),
        request('sqlformat/config', { textDocument: { uri } }, 2),
        change(uri, "select '😀';\r\n", 3), change(uri, 'stale', 2), format(uri),
        request('textDocument/didClose', { textDocument: { uri } })
    ]);
    assert.equal(warning.method, 'textDocument/publishDiagnostics');
    assert.equal(warning.params.diagnostics[0].code, 'SQL001');
    assert.equal(warning.params.uri, uri);
    assert.deepEqual(response.result, [{ range: range(pos(0, 0), pos(0, 6)), newText: 'select' }]);
    assert.equal(fix.result[0].kind, 'quickfix');
    assert.deepEqual(fix.result[0].edit.documentChanges, [{ textDocument: { uri, version: 1 }, edits: response.result }]);
    assert.equal(all.result[0].kind, 'source.fixAll.stebetSqlFormatter');
    assert.deepEqual(all.result[0].edit, fix.result[0].edit);
    assert.deepEqual(other.result, []);
    assert.match(report.result, /sql_keyword_case\s+lower/);
    assert.deepEqual(clean.params, { uri, version: 3, diagnostics: [] });
    assert.deepEqual(unchanged.result, []);
    assert.deepEqual(closed.params.diagnostics, []);
    assert.equal(existsSync(path), false);
});

test('invalid SQL and settings produce errors with no edits, and subsequent requests work', () => {
    using directory = mkdtempDisposableSync(join(tmpdir(), 'sqlformat-lsp-'));
    const root = pathToFileURL(directory.path).href;
    const uri = 'untitled:Untitled-1';
    const file = pathToFileURL(join(directory.path, 'bad.sql')).href;
    writeFileSync(join(directory.path, '.editorconfig'), 'root=true\n[bad.sql]\nsql_dialect=nope\n');
    const [invalid, edit, all, settings, unknown, fixed, fix] = run(root, [
        open(uri, "SELECT 1;\r\nSELECT '😀', 'oops"), format(uri), actions(uri, [], ['source']),
        open(file, 'SELECT 1;'), request('unknown', {}, 4),
        change(uri, 'select 1;', 2), actions(uri, [quickFix])
    ], false);
    const error = invalid.params.diagnostics[0];
    assert.equal(error.code, 'SQL002');
    assert.deepEqual(error.range.start, pos(1, 13));
    assert.deepEqual(edit.result, []);
    assert.deepEqual(all.result, []);
    assert.equal(settings.params.diagnostics[0].code, 'SQL002');
    assert.match(settings.params.diagnostics[0].message, /\.editorconfig\(3\).*sql_dialect/);
    assert.equal(unknown.error.code, -32601);
    assert.equal(fixed.params.diagnostics[0].code, 'SQL001');
    assert.equal(fix.result[0].edit.changes[uri][0].newText, 'SELECT 1;\n');
});

test('format selection preserves surrounding text, and whole-file edits preserve CRLF boundaries', () => {
    const uri = 'untitled:Untitled-2';
    const [, selection, , edit] = run(null, [
        open(uri, 'SELECT 1;\r\n  select 2;\r\nSELECT 3;\r\n'),
        request('textDocument/rangeFormatting', { textDocument: { uri }, range: range(pos(1, 0), pos(2, 0)) }, 3),
        change(uri, 'SELECT 1;\r\n\r\n', 2), format(uri)
    ]);
    assert.deepEqual(selection.result, [{ range: range(pos(1, 2), pos(1, 8)), newText: 'SELECT' }]);
    assert.deepEqual(edit.result, [{ range: range(pos(1, 0), pos(2, 0)), newText: '' }]);
});

test('editor edits reproduce the formatter fixtures in both dialects and are stable', () => {
    const directory = resolve('../../tests/Stebet.SqlFormat.Tests/Fixtures');
    const fixtures = readdirSync(directory, { recursive: true })
        .filter(name => name.endsWith('.input.sql'))
        .map(file => ({
            file, uri: pathToFileURL(join(directory, file)).href,
            input: readFileSync(join(directory, file), 'utf8'),
            expected: readFileSync(join(directory, file.replace('.input.sql', '.expected.sql')), 'utf8')
        }));
    assert.ok(fixtures.length > 0);
    const replies = run(null, fixtures.flatMap(({ uri, input, expected }) => [
        open(uri, input), format(uri), change(uri, expected, 2), format(uri)
    ]));
    for (const { file, input, expected } of fixtures) {
        const [initial, edits, clean, unchanged] = replies.splice(0, 4);
        let text = input;
        function offset({ line, character }) {
            let start = 0;
            for (let i = 0; i < line; i++) start = text.indexOf('\n', start) + 1;
            return start + character;
        }
        assert.equal(initial.params.diagnostics[0]?.code, text === expected ? undefined : 'SQL001', file);
        for (const edit of edits.result) {
            text = text.slice(0, offset(edit.range.start)) + edit.newText + text.slice(offset(edit.range.end));
        }
        assert.equal(text, expected, file);
        assert.deepEqual(clean.params.diagnostics, [], file);
        assert.deepEqual(unchanged.result, [], file);
    }
});
