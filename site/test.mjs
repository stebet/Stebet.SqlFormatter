// Run against the published WebAssembly assets with Node 22.18+.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { dotnet } from './dist/_framework/dotnet.js';
import { activeSteps, comparison, options, sample, steps } from './src/steps.ts';
import { agentPrompt, editorConfig } from './src/install.ts';

const runtime = await dotnet.create();
const { Program } = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
const defaults = Object.fromEntries(steps.map(s => [s.key, s.initial]));
const format = (sql, values) => Program.Format(sql, Object.keys(values), Object.values(values));
const source = readFileSync('dist/AdventureWorks.sql.txt', 'utf8').replaceAll('\r\n', '\n');

for (const step of steps) {
  assert.ok(Object.hasOwn(step.choices, step.initial), step.key);
  const outputs = new Set();
  const settings = step.key === 'tab_width' ? { ...defaults, indent_style: 'tab', indent_size: 'tab' } : defaults;
  for (const value of Object.keys(step.choices)) {
    const { sql, values } = comparison(step, settings, value);
    outputs.add(format(sql, values));
  }
  assert.ok(outputs.size > 1, 'No visible comparison for ' + step.key);
}

const chosen = { ...defaults, sql_keyword_case: 'lower', sql_clause_alignment: 'left', indent_size: '4',
  sql_dml_collapse_length: '0', sql_blank_line_between_statements: 'false', sql_tsql_declare_assignment_new_line: 'true' };
for (const target of ['cli', 'analyzer', 'both']) {
  const settings = { ...chosen, sql_dialect: 'standard', unrelated: 'private.sql' };
  const prompt = agentPrompt(target, settings);
  assert.equal(prompt.includes('dotnet tool run sqlformat'), target !== 'analyzer');
  assert.equal(prompt.includes('Stebet.SqlFormatter.Analyzers'), target !== 'cli');
  assert.equal(prompt.includes('SqlFormatIncludeSqlFiles'), target !== 'cli');
  assert.ok(prompt.includes(editorConfig(settings)));
  assert.match(prompt, /sql_keyword_case = lower/);
  assert.doesNotMatch(prompt, /private\.sql|sql_tsql_|end_of_line =/);
}
for (const step of steps) {
  for (const value of Object.keys(step.choices)) {
    const { values } = comparison(step, chosen, value);
    assert.deepEqual(values, options({ ...chosen, [step.key]: value }), step.key);
  }
}
const caseStep = steps.find(s => s.key === 'sql_case_collapse_length');
const expanded = comparison(caseStep, chosen, '0');
assert.equal(format(expanded.sql, expanded.values),
  "select case Status\n           when 5 then 'Sent'\n           else 'Open'\n       end\nfrom Orders;\n");
const spacingStep = steps.find(s => s.key === 'sql_blank_line_between_statements');
const grouped = comparison(spacingStep, defaults, 'true');
assert.equal(format(grouped.sql, grouped.values),
  'DECLARE @id INT;\nDECLARE @qty INT;\n\nSET @id = 707;\nSET @qty = 6;\n\n' +
  'SELECT * FROM Stock WHERE ProductID = @id;\n\nUPDATE Stock SET Quantity = @qty WHERE ProductID = @id;\n');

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
    writeFileSync(config, 'root = true\n\n' + editorConfig(settings));
    const expected = run(['format', '-', '--stdin-filename', 'sample.sql'], script);
    assert.equal(format(script, values), expected);
    if (settings === defaults) assert.equal(format(script, {}), expected);
  }
} finally {
  rmSync(folder, { recursive: true });
}
console.log(`Verified ${steps.length} comparisons and WebAssembly parity with the CLI.`);
