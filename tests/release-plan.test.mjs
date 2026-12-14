import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { test } from 'node:test';
import { packagesFor } from '../.github/scripts/release-plan.mjs';

test('NuGet publication follows project dependencies', () => {
    const both = { cli: true, analyzer: true };
    for (const path of ['src/Stebet.SqlFormat.Core/Style.cs', 'src/Package.props', 'Directory.Build.props', 'global.json'])
        assert.deepEqual(packagesFor([path]), both);
    assert.deepEqual(packagesFor(['src/Stebet.SqlFormat/LanguageServer.cs']), { cli: true, analyzer: false });
    for (const path of ['src/Stebet.SqlFormat.CodeFixes/Stebet.SqlFormatter.Analyzers.targets',
        'src/Stebet.SqlFormat.Analyzers/SqlFileAnalyzer.cs', 'src/Stebet.SqlFormat.CodeFixes/SqlFileCodeFix.cs'])
        assert.deepEqual(packagesFor([path]), { cli: false, analyzer: true });
    assert.deepEqual(packagesFor(['src/Stebet.SqlFormat/Program.cs', 'src/Stebet.SqlFormat.Analyzers/SqlFileAnalyzer.cs']), both);
    assert.deepEqual(packagesFor(['README.md', 'docs/roslyn.md', 'src/Stebet.SqlFormat/README.md',
        '.github/workflows/package.yml', 'src/Stebet.SqlFormat.Analyzers/AnalyzerReleases.Shipped.md',
        'tests/Stebet.SqlFormat.Tests/Program.cs', 'site/Program.cs', 'extensions/vscode/src/extension.ts']),
        { cli: false, analyzer: false });
});

test('release notes cover history once, while NuGet decisions cover the current push', t => {
    const cwd = mkdtempSync(join(tmpdir(), 'sqlformat-release-'));
    t.after(() => rmSync(cwd, { recursive: true, force: true }));
    const git = (...args) => execFileSync('git', ['-c', 'user.name=Release test', '-c',
        'user.email=test@example.invalid', '-c', 'commit.gpgsign=false', ...args], { cwd, encoding: 'utf8' }).trim();
    function commit(subject) {
        git('commit', '--allow-empty', '-qm', subject);
        return git('rev-parse', 'HEAD');
    }
    function plan(before, head, version) {
        const output = join(cwd, 'outputs');
        writeFileSync(output, '');
        execFileSync(process.execPath, [resolve('.github/scripts/release-plan.mjs'), '--prepare'], {
            cwd, env: { ...process.env, BEFORE: before, GITHUB_SHA: head, VERSION: version,
                GITHUB_SERVER_URL: 'https://github.com', GITHUB_REPOSITORY: 'owner/project',
                GITHUB_OUTPUT: output, GITHUB_STEP_SUMMARY: join(cwd, 'summary') }
        });
        return { notes: readFileSync(join(cwd, 'release-notes.md'), 'utf8'), output: readFileSync(output, 'utf8') };
    }
    git('init', '-q');
    const initial = commit('Initial commit');
    const first = plan('0'.repeat(40), initial, '2612.1412.0001.1');
    assert.match(first.notes, /Initial commit/);
    git('tag', 'v2612.1412.0001.1');
    writeFileSync(join(cwd, 'Directory.Build.props'), '<Project />');
    git('add', 'Directory.Build.props');
    const code = commit('Update shared settings');
    const docs = commit('Document [changes] for @team');
    const next = plan(initial, docs, '2612.1412.0002.2');
    assert.equal(next.output, 'cli=true\nanalyzer=true\n');
    assert.ok(next.notes.includes('/commit/' + code));
    assert.ok(next.notes.includes('&#64;team'));
    assert.doesNotMatch(next.notes, /Initial commit/);
    git('tag', 'v2612.1412.0002.2');
    assert.equal(plan(initial, docs, '2612.1412.0002.2').notes, next.notes);
    assert.equal(plan(docs, commit('Documentation'), '2612.1412.0003.3').output, 'cli=false\nanalyzer=false\n');
});
