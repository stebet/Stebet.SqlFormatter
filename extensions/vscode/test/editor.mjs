import { runTests } from '@vscode/test-electron';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

// Exercise the actual VSIX contents in an isolated extension host.
const { name, publisher, version } = JSON.parse(readFileSync('package.json', 'utf8'));
const target = `${process.platform}-${process.arch}`;
const vsix = resolve('../../artifacts/vsix', `${publisher}.${name}-${target}-${version}.vsix`);
mkdirSync('.vscode-test', { recursive: true });
const temp = mkdtempSync(resolve('.vscode-test', 'test-'));
if (process.platform === 'win32') execFileSync('tar', ['-xf', vsix, '-C', temp]);
else execFileSync('unzip', ['-q', vsix, '-d', temp]);

const workspace = join(temp, 'workspace');
mkdirSync(join(workspace, '.vscode'), { recursive: true });
writeFileSync(join(workspace, '.vscode', 'settings.json'), JSON.stringify({
    '[sql]': { 'editor.defaultFormatter': publisher + '.' + name, 'editor.formatOnSave': true }
}));
writeFileSync(join(workspace, '.editorconfig'), 'root=true\n[*.sql]\nsql_keyword_case=upper\n');
writeFileSync(join(workspace, 'Orders.sql'), 'SELECT 1;\n');
await runTests({
    vscodeExecutablePath: process.env.VSCODE_EXECUTABLE_PATH,
    extensionDevelopmentPath: join(temp, 'extension'),
    extensionTestsPath: resolve('test/suite.cjs'),
    launchArgs: [workspace, '--disable-extensions', '--disable-telemetry', '--disable-gpu']
});
