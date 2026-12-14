import { execFileSync } from 'node:child_process';
import { copyFileSync, mkdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

const target = `${process.platform}-${process.arch}`;
const rid = { win32: 'win', darwin: 'osx', linux: 'linux' }[process.platform];
if (!rid || !['x64', 'arm64'].includes(process.arch)) throw new Error(`Unsupported target: ${target}`);

const binary = rid === 'win' ? 'sqlformat.exe' : 'sqlformat';
const publish = process.argv[2] ?? `../../src/Stebet.SqlFormat/bin/Release/net11.0/${rid}-${process.arch}/publish`;
const { version, name, publisher } = JSON.parse(readFileSync('package.json', 'utf8'));
mkdirSync('bin', { recursive: true });
copyFileSync(join(publish, binary), join('bin', binary));
copyFileSync('../../LICENSE', 'LICENSE');
copyFileSync('../../icon.png', 'icon.png');
mkdirSync('../../artifacts/vsix', { recursive: true });
execFileSync(process.execPath, [
    'node_modules/@vscode/vsce/vsce', 'package', '--target', target,
    '--out', `../../artifacts/vsix/${publisher}.${name}-${target}-${version}.vsix`
], { stdio: 'inherit' });
