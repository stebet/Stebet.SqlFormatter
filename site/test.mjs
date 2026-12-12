// Run against the published WebAssembly assets with Node 22.18+.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { dotnet } from './dist/_framework/dotnet.js';
import { activeSteps, comparison, options, sample, steps } from './src/steps.ts';

const runtime = await dotnet.create();
const { Program } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
const defaults = Object.fromEntries(steps.map(s => [s.key, s.initial]));
const format = (sql, values) => Program.Format(sql, Object.keys(values), Object.values(values));
const source = readFileSync('dist/AdventureWorks.sql.txt', 'utf8').replaceAll('\r\n', '\n');

for (const step of steps) {
  assert.ok(Object.hasOwn(step.choices, step.initial), step.key);
  const outputs = new Set();
  for (const value of Object.keys(step.choices)) {
    const { sql, values } = comparison(step, defaults, value);
    outputs.add(format(sql, values));
  }
  assert.ok(outputs.size > 1, 'No visible comparison for ' + step.key);
}

const sql = "/* untrusted\n<img src=x> */ select '<script>' as Message;";
const custom = comparison(steps[0], defaults, 'lower', sql);
assert.equal(custom.sql, sql);
assert.equal(custom.values.sql_keyword_case, 'lower');
assert.doesNotMatch(Program.Highlight(sql, false), /<(img|script)/);
assert.throws(() => format("select 'unclosed", {}));
assert.ok(activeSteps({ sql_dialect: 'standard' }).every(s => !s.key.startsWith('sql_tsql_')));

const folder = mkdtempSync(join(tmpdir(), 'sqlformat-site-'));
try {
  const binary = resolve('../src/Stebet.SqlFormat/bin/Release/net11.0/sqlformat.dll');
  const run = (args, input) => execFileSync('dotnet', [binary, ...args], { cwd: folder, input, encoding: 'utf8' });
  const config = join(folder, '.editorconfig');
  writeFileSync(config, 'root = true\n');
  const keys = [...run(['config', 'sample.sql']).matchAll(/^([a-z_]+)\s+/gm)].map(m => m[1]);
  assert.deepEqual(steps.map(s => s.key).sort(), keys.sort(), 'Wizard and CLI settings differ');

  const customized = Object.fromEntries(steps.map(s => [s.key, Object.keys(s.choices).find(v => v !== s.initial)]));
  for (const settings of [defaults, { ...customized, sql_dialect: 'tsql' }, customized]) {
    const values = options(settings);
    const script = sample(settings, source);
    const text = Object.entries(values).map(([key, value]) => key + ' = ' + value).join('\n');
    writeFileSync(config, 'root = true\n\n[*.sql]\n' + text + '\n');
    const expected = run(['format', '-', '--stdin-filename', 'sample.sql'], script);
    assert.equal(format(script, values), expected);
    if (settings === defaults) assert.equal(format(script, {}), expected);
  }
} finally {
  rmSync(folder, { recursive: true });
}
console.log(`Verified ${steps.length} comparisons and WebAssembly parity with the CLI.`);
