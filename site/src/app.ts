import { steps, activeSteps, sample, comparison, options, type Step, type Settings } from './steps.ts';
import { agentPrompt, editorConfig } from './install.ts';

interface Formatter {
  Format(sql: string, keys: string[], values: string[]): string;
  Highlight(sql: string, standard: boolean): string;
  Download(config: string): Uint8Array<ArrayBuffer>;
}
type Script = { name: string; sql: string };
type Panel = { element: HTMLElement; lines: string[] };

function $<T extends HTMLElement = HTMLElement>(selector: string): T {
  const element = document.querySelector<T>(selector);
  if (!element) throw new Error('Missing element ' + selector);
  return element;
}
const initial = Object.fromEntries(steps.map(s => [s.key, s.initial]));
const storageKey = 'stebet.builder.v1';
const settings = { ...initial };
let current = steps[0];
let engine: Formatter;
let source: string;
let personal: Script | null = null;
let lastScript: Script | null = null;

function restore() {
  try {
    const saved = JSON.parse(localStorage.getItem(storageKey) ?? 'null');
    if (!saved) return;
    for (const s of steps) {
      const value = saved.settings[s.key];
      if (typeof value === 'string' && (Object.hasOwn(s.choices, value) ||
          (s.number && /^\d+$/.test(value) && +value >= s.number.min && +value <= s.number.max))) {
        settings[s.key] = value;
      }
    }
    current = activeSteps(settings).find(s => s.key === saved.key) ?? steps[0];
  } catch { /* Storage is optional. */ }
}

function save() {
  try { localStorage.setItem(storageKey, JSON.stringify({ settings, key: current.key })); }
  catch { /* Private browsing can disable storage. */ }
}

function format(sql: string, values: Settings) {
  return engine.Format(sql, Object.keys(values), Object.values(values));
}

function linesFor(element: HTMLElement, sql: string, values: Settings, key?: string) {
  const tab = Number(values.tab_width) || Number(values.indent_size) || 2;
  element.style.tabSize = String(tab);
  const html = engine.Highlight(sql, values.sql_dialect === 'standard');
  const endings = sql.match(/\r\n|\r|\n/g) ?? [];
  const lines = html.split(/\r\n|\r|\n/);
  if (key !== 'insert_final_newline' && lines.at(-1) === '') lines.pop();
  return lines.map((line, i) => {
    if (key === 'indent_style' || key === 'tab_width') {
      line = line.replace(/^[ \t]+/, space => '<em>' +
        space.replaceAll(' ', '·').replaceAll('\t', '→' + ' '.repeat(tab - 1)) + '</em>');
    }
    if (key === 'end_of_line' && endings[i]) {
      const ending = endings[i] === '\r\n' ? 'CRLF' : endings[i] === '\r' ? 'CR' : 'LF';
      line += ' <em>' + ending + '</em>';
    }
    if (key === 'insert_final_newline' && i === lines.length - 1) line += '<em>⏹ EOF</em>';
    return '<span class="line">' + line + '</span>';
  });
}

function choices() {
  const { initial, key, choices } = current;
  const pairs = Object.entries(choices).sort(([a], [b]) => Number(b === initial) - Number(a === initial));
  const value = settings[key];
  if (current.number && !Object.hasOwn(choices, value)) pairs.push([value, value + ' ' + current.number.unit]);
  return pairs;
}

function renderCards() {
  const grid = $('#choices');
  const pairs = choices();
  grid.replaceChildren();
  grid.dataset.count = String(pairs.length);
  $('#keys').innerHTML = pairs.map((_, i) => `<kbd>${i + 1}</kbd>`).join('');
  const panels: Panel[] = [];
  for (const [index, [value, name]] of pairs.entries()) {
    const button = document.createElement('button');
    button.className = 'card';
    button.ariaPressed = String(settings[current.key] === value);
    button.setAttribute('aria-label', name);
    button.innerHTML = `<span class="card-head"><span class="radio"><svg><use href="#tick"/></svg></span>
      <strong></strong>${value === current.initial ? '<small>Default</small>' : ''}
      <kbd>${index + 1}</kbd></span><span class="code"></span>`;
    button.querySelector('strong')!.textContent = name;
    const element = button.querySelector<HTMLElement>('.code')!;
    element.id = 'comparison-' + index;
    button.setAttribute('aria-describedby', element.id);
    try {
      const { values, sql } = comparison(current, settings, value, personal?.sql);
      panels.push({ element, lines: linesFor(element, format(sql, values), values, current.key) });
    } catch (error) {
      if (!personal) throw error;
      element.textContent = 'Unable to format this script with this option. Check the dialect or edit your SQL.';
      button.disabled = true;
    }
    button.onclick = () => {
      settings[current.key] = value;
      save();
      render();
      grid.querySelectorAll('button')[index].focus({ preventScroll: true });
    };
    grid.append(button);
  }
  showComparisons(panels);
}

function showComparisons(panels: Panel[]) {
  const length = Math.max(0, ...panels.map(p => p.lines.length));
  const size = personal ? 12 : length;
  let first = 0;
  while (first < length && panels.every(p => p.lines[first] === panels[0].lines[first])) first++;
  $('#feedback').textContent = first === length && panels.length > 1
    ? personal ? 'These options look the same for this script. Use the example to compare them.'
      : 'These options produce the same result for this example with your current settings.'
    : '';

  // Keep all cards on the same range, starting just before the first change.
  $('#pager').hidden = length <= size;
  function show(start: number) {
    const end = Math.min(start + size, length);
    for (const { element, lines } of panels) {
      element.style.counterReset = 'line ' + start;
      element.innerHTML = lines.slice(start, end).join('');
    }
    $('#range').textContent = `Lines ${start + 1}–${end} of ${length}`;
    $<HTMLButtonElement>('#earlier').disabled = start === 0;
    $<HTMLButtonElement>('#later').disabled = end === length;
    $('#earlier').onclick = () => show(Math.max(0, start - size));
    $('#later').onclick = () => show(end);
  }
  const focus = first < length ? first : 0;
  show(Math.max(0, Math.min(focus - 3, length - size)));
}

const track = $('#track');

// A stationary pointer can still hover a different step while the keyboard moves focus.
track.addEventListener('focusin', () => track.classList.add('keyboard'));
track.addEventListener('focusout', () => track.classList.remove('keyboard'));
track.onpointermove = () => track.classList.remove('keyboard');

function renderProgress(list: Step[], index: number) {
  $('#count').innerHTML = `<b>Step ${index + 1}</b> of ${list.length}`;
  track.style.setProperty('--mobile-columns', String(Math.ceil(list.length / 2)));
  track.replaceChildren(...list.map((step, i) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.ariaLabel = `Step ${i + 1} · ${step.title}`;
    button.ariaCurrent = i === index ? 'step' : 'false';
    button.tabIndex = i === index ? 0 : -1;
    button.classList.toggle('filled', i <= index);
    button.onclick = () => go(step);
    return button;
  }));
}

// Keep one tab stop for the whole bar. Moving focus previews a name without changing steps.
track.onkeydown = event => {
  const button = event.target;
  if (!(button instanceof HTMLButtonElement)) return;
  let target: Element | null;
  switch (event.key) {
    case 'ArrowLeft': target = button.previousElementSibling; break;
    case 'ArrowRight': target = button.nextElementSibling; break;
    case 'Home': target = track.firstElementChild; break;
    case 'End': target = track.lastElementChild; break;
    default: return;
  }
  event.preventDefault();
  if (target instanceof HTMLButtonElement) {
    button.tabIndex = -1;
    target.tabIndex = 0;
    target.focus();
  }
};

function render() {
  const list = activeSteps(settings);
  const index = list.indexOf(current);
  renderProgress(list, index);
  $('h1').textContent = current.title;
  $('#key').textContent = current.key;
  $('#intro').textContent = current.description;
  $('#personal').hidden = !personal;
  $('#use-sql').textContent = personal ? 'Edit SQL' : 'Use my SQL';
  $('#filename').textContent = personal?.name ?? '';
  $('#source-name').textContent = $('#script-title').textContent = personal?.name ?? 'AdventureWorks.sql';
  $('#script footer').hidden = !!personal;
  $<HTMLButtonElement>('#back').disabled = index === 0;
  $('#next span').textContent = index === list.length - 1 ? 'Review config' : 'Next step';
  $('#skip').hidden = index === list.length - 1;
  $('#custom').hidden = !current.number;
  if (current.number) {
    const { min, max, unit } = current.number;
    const value = settings[current.key];
    Object.assign($('#amount'), { min, max, value: /^\d+$/.test(value) ? value : '' });
    $('#unit').textContent = unit;
  }
  renderCards();
}

$('#amount').oninput = () => {
  const input = $<HTMLInputElement>('#amount');
  if (!input.value || !input.validity.valid) {
    $('#feedback').textContent = `Enter a whole number from ${input.min} to ${input.max}. The selected card still applies.`;
    return;
  }
  settings[current.key] = String(input.valueAsNumber);
  save();
  renderCards();
};

function go(step: Step | undefined) {
  if (!step) return review();
  current = step;
  save();
  render();
  $('h1').focus({ preventScroll: true });
  window.scrollTo(0, 0);
}

$('#next').onclick = () => {
  const list = activeSteps(settings);
  go(list[list.indexOf(current) + 1]);
};
$('#back').onclick = () => {
  const list = activeSteps(settings);
  go(list[list.indexOf(current) - 1]);
};

for (const dialog of document.querySelectorAll('dialog')) {
  const close = document.createElement('button');
  close.className = 'close plain';
  close.ariaLabel = 'Close';
  close.innerHTML = '<svg><use href="#close"/></svg>';
  close.onclick = () => dialog.close();
  dialog.prepend(close);
  dialog.onclick = event => {
    if (event.target !== dialog) return;
    const box = dialog.getBoundingClientRect();
    if (event.clientX < box.left || event.clientX > box.right ||
        event.clientY < box.top || event.clientY > box.bottom) dialog.close();
  };
}

$('#all').onclick = () => {
  const jump = $('#jump');
  jump.replaceChildren();
  activeSteps(settings).forEach((step, index) => {
    const button = document.createElement('button');
    button.className = 'plain';
    button.ariaCurrent = step === current ? 'step' : 'false';
    button.innerHTML = `<span>${index + 1}</span>${step.title}<small></small>`;
    button.querySelector('small')!.textContent = step.choices[settings[step.key]] ?? settings[step.key];
    button.onclick = () => {
      $<HTMLDialogElement>('#settings').close();
      go(step);
    };
    jump.append(button);
  });
  $<HTMLDialogElement>('#settings').showModal();
  $('#jump [aria-current=step]').scrollIntoView({ block: 'nearest' });
};

$('#reset').onclick = () => {
  if (!confirm('Reset all settings and return to the first step?')) return;
  Object.assign(settings, initial);
  $<HTMLDialogElement>('#settings').close();
  go(steps[0]);
};

// Never put script content or file names in localStorage.
let file: Script | null;
$('#use-sql').onclick = () => {
  file = lastScript;
  $<HTMLTextAreaElement>('#sql').value = file?.sql ?? '';
  $('#input-error').textContent = '';
  $<HTMLDialogElement>('#input').showModal();
  $<HTMLTextAreaElement>('#sql').focus();
};
$('#open-file').onclick = () => $('#file-input').click();
$('#file-input').onchange = async () => {
  const input = $<HTMLInputElement>('#file-input');
  const selected = input.files?.[0];
  if (!selected) return;
  input.value = '';
  try {
    const bytes = new Uint8Array(await selected.arrayBuffer());
    const encoding = bytes[0] === 255 && bytes[1] === 254 ? 'utf-16le'
      : bytes[0] === 254 && bytes[1] === 255 ? 'utf-16be' : 'utf-8';
    const sql = new TextDecoder(encoding, { fatal: true }).decode(bytes);
    if (sql.includes('\0')) throw new Error();
    file = { name: selected.name, sql };
    $<HTMLTextAreaElement>('#sql').value = sql;
    $('#input-error').textContent = '';
  } catch {
    $('#input-error').textContent = 'Could not read that file. Try UTF-8 text or paste the SQL here.';
  }
};
$<HTMLTextAreaElement>('#sql').oninput = () => {
  file = null;
  $('#input-error').textContent = '';
};
$('#apply').onclick = () => {
  const candidate = file ?? { name: 'My script.sql', sql: $<HTMLTextAreaElement>('#sql').value };
  if (!candidate.sql.trim()) {
    $('#input-error').textContent = 'Paste some SQL or open a file first.';
    return;
  }
  try {
    format(candidate.sql, options(settings));
  } catch (error) {
    $('#input-error').textContent = error instanceof Error ? error.message.split('\n')[0] : 'Cannot format this SQL.';
    return;
  }
  lastScript = personal = candidate;
  $<HTMLDialogElement>('#input').close();
  render();
};
$<HTMLDialogElement>('#input').onclose = () => {
  file = null;
  $<HTMLTextAreaElement>('#sql').value = '';
};
$('#use-example').onclick = () => {
  personal = null;
  render();
};

function showScript(original: boolean) {
  const values = options(settings);
  const sql = personal?.sql ?? sample(settings, source);
  const target = $('#script pre');
  $('#original').ariaPressed = String(original);
  $('#formatted').ariaPressed = String(!original);
  target.innerHTML = linesFor(target, original ? sql : format(sql, values), values).join('');
}
$('#preview').onclick = () => {
  showScript(false);
  $<HTMLDialogElement>('#script').showModal();
  $('#script pre').scrollTo(0, 0);
};
$<HTMLDialogElement>('#script').onclose = () => $('#script pre').replaceChildren();
$('#original').onclick = () => showScript(true);
$('#formatted').onclick = () => showScript(false);

function review() {
  $<HTMLDialogElement>('#settings').close();
  $('#config pre').textContent = editorConfig(settings);
  $('#copy-config span').textContent = 'Copy';
  $<HTMLDialogElement>('#config').showModal();
  $('#config pre').scrollTo(0, 0);
}
$('#review').onclick = $('#view').onclick = $('#skip').onclick = review;

const packages = $<HTMLDialogElement>('#packages');
const promptPreview = $('#agent-prompt');
const copyStatus = $('#copy-status');
const targets = packages.querySelectorAll<HTMLButtonElement>('[data-target]');
let copyTimer: number | undefined;
function clearFeedback() {
  clearTimeout(copyTimer);
  copyStatus.textContent = '';
  const button = packages.querySelector('.copied');
  button?.classList.remove('copied');
  button?.querySelector('use')!.setAttribute('href', '#copy');
}

function chooseTarget(button: HTMLButtonElement) {
  const target = button.dataset.target;
  if (target !== 'cli' && target !== 'analyzer' && target !== 'both') return;
  for (const item of targets) item.ariaPressed = String(item === button);
  promptPreview.textContent = agentPrompt(target, settings);
  clearFeedback();
}
for (const button of targets) button.onclick = () => chooseTarget(button);
$('#install').onclick = $('#install-config').onclick = () => {
  chooseTarget($<HTMLButtonElement>('#packages [data-target][aria-pressed=true]'));
  $<HTMLDetailsElement>('#packages details').open = false;
  packages.showModal();
  $('#packages .scroll').scrollTo(0, 0);
};
for (const button of packages.querySelectorAll<HTMLButtonElement>('[data-copy]')) {
  button.onclick = async () => {
    clearFeedback();
    const content = $('#' + button.dataset.copy);
    try {
      await navigator.clipboard.writeText(content.textContent);
      copyStatus.textContent = content === promptPreview ? 'Prompt copied' : 'Install command copied';
      button.classList.add('copied');
      button.querySelector('use')!.setAttribute('href', '#tick');
    } catch {
      if (content === promptPreview) $<HTMLDetailsElement>('#packages details').open = true;
      window.getSelection()?.selectAllChildren(content);
      copyStatus.textContent = 'Selected for copying. Press Ctrl/Cmd+C';
    }
    copyTimer = window.setTimeout(clearFeedback, 2000);
  };
}

$('#copy-config').onclick = async () => {
  const pre = $('#config pre');
  try {
    await navigator.clipboard.writeText(pre.textContent);
    $('#copy-config span').textContent = 'Copied!';
  } catch {
    window.getSelection()?.selectAllChildren(pre);
    $('#copy-config span').textContent = 'Press Ctrl/Cmd+C';
  }
};
$('#download').onclick = () => {
  const link = document.createElement('a');
  const bytes = engine.Download($('#config pre').textContent);
  link.href = URL.createObjectURL(new Blob([bytes], { type: 'application/zip' }));
  link.download = 'sql-editorconfig.zip';
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
};

document.addEventListener('keydown', event => {
  if ($('#builder').hidden || document.querySelector('dialog[open]') || event.altKey || event.ctrlKey || event.metaKey ||
      event.repeat || !(event.target instanceof Element) || event.target.matches('input')) return;
  if (/^[1-4]$/.test(event.key)) $('#choices').querySelectorAll('button')[+event.key - 1]?.click();
  if (event.key === 'Enter' && !event.target.closest('button:not(.card), a')) {
    event.preventDefault();
    $('#next').click();
  }
});

async function start() {
  // The absolute URL keeps Vite from rewriting the .NET runtime as a source module.
  const modulePath = new URL('/_framework/dotnet.js', location.origin).href;
  const { dotnet } = await import(/* @vite-ignore */ modulePath);
  const runtime = await dotnet.create();
  const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
  engine = exports.Program;
  const response = await fetch('AdventureWorks.sql.txt');
  if (!response.ok) throw new Error('Could not load AdventureWorks');
  source = (await response.text()).replaceAll('\r\n', '\n');
  render();
  $('#builder').hidden = false;
  $<HTMLButtonElement>('#view').disabled = false;
  $<HTMLButtonElement>('#use-sql').disabled = false;
  $('#loading').remove();
}
restore();
start().catch(error => {
  console.error(error);
  $('#loading').textContent = 'Could not load the formatter. Check that WebAssembly is enabled and reload this page.';
});
