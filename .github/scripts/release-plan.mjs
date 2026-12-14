import { execFileSync } from 'node:child_process';
import { appendFileSync, writeFileSync } from 'node:fs';

function git(...args) {
    return execFileSync('git', args, { encoding: 'utf8' }).trimEnd();
}

// Compare the whole push, including deletes and both sides of a move between projects.
export function packagesFor(paths) {
    let cli = false, analyzer = false;
    for (const path of paths) {
        if (!/\.(cs|csproj|targets|props)$/.test(path) && path !== 'global.json') continue;
        if (/^(global\.json|Directory\.(Build|Packages)\.(props|targets)|src\/[^/]+\.(props|targets))$/.test(path)
            || path.startsWith('src/Stebet.SqlFormat.Core/')) {
            cli = analyzer = true;
        }
        if (path.startsWith('src/Stebet.SqlFormat/')) cli = true;
        if (/^src\/Stebet\.SqlFormat\.(Analyzers|CodeFixes)\//.test(path)) analyzer = true;
    }
    return { cli, analyzer };
}

export function changelist(previous, head, repository) {
    const range = previous ? `${previous}..${head}` : head;
    const commits = git('log', '--no-merges', '--format=%H %s', range).split('\n').filter(Boolean);
    const lines = ['## Changes', ''];
    for (const commit of commits) {
        const hash = commit.slice(0, 40);
        // Commit subjects are untrusted Markdown, including mentions and links.
        const subject = commit.slice(41).replace(/[&<>@]/g, c => `&#${c.charCodeAt(0)};`)
            .replace(/[\\`*_[\]~]/g, '\\$&');
        lines.push(`- [${hash.slice(0, 7)}](${repository}/commit/${hash}) ${subject}`);
    }
    if (!commits.length) lines.push('No new non-merge commits.');
    if (previous) lines.push('', `[Compare with ${previous}](${repository}/compare/${previous}...${head})`);
    return lines.join('\n');
}

if (process.argv[2] === '--prepare') {
    const { BEFORE, VERSION, GITHUB_SHA: head, GITHUB_REPOSITORY, GITHUB_SERVER_URL,
        GITHUB_OUTPUT, GITHUB_STEP_SUMMARY } = process.env;
    // Exclude this run's own tag on retries. With no earlier tag --always returns the commit ID.
    const tag = git('describe', '--first-parent', '--tags', '--abbrev=0', '--always',
        '--match', 'v[0-9]*.[0-9]*.[0-9]*.[0-9]*', '--exclude', 'v' + VERSION, head);
    const previous = /^v\d+\.\d+\.\d+\.\d+$/.test(tag) ? tag : undefined;
    const paths = BEFORE && !/^0+$/.test(BEFORE)
        ? git('diff', '--name-only', '--no-renames', '-z', BEFORE, head)
        : git('ls-tree', '-r', '--name-only', '-z', head);
    const { cli, analyzer } = packagesFor(paths.split('\0'));
    appendFileSync(GITHUB_OUTPUT, `cli=${cli}\nanalyzer=${analyzer}\n`);
    const packages = [cli && 'CLI and runtimes', analyzer && 'Roslyn analyzer'].filter(Boolean);
    const summary = packages.length ? 'NuGet.org publication planned for ' + packages.join(' and ') + '.' :
        'No package code changed. NuGet.org publication skipped.';
    appendFileSync(GITHUB_STEP_SUMMARY, summary + '\n');
    const changes = changelist(previous, head, `${GITHUB_SERVER_URL}/${GITHUB_REPOSITORY}`);
    writeFileSync('release-notes.md', changes + '\n\n## Downloads\n\n' +
        'Use a native CLI archive or VSIX for your platform. The NuGet packages and NuGet.Config form a local feed. ' +
        'The site, coverage report and SHA-256 checksums are also attached.\n\n' +
        (packages.length ? 'This build published the ' + packages.join(' and ') + ' to NuGet.org.' : summary) + '\n');
}
