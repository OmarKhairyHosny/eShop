#!/usr/bin/env node
// PreToolUse guard for the Bash and PowerShell tools.
// Reads the hook JSON from stdin. Exit 0 lets the command run. Exit 2 blocks it
// and the one-line reason on stderr is shown to Claude.
//
// Blocks: git push (any form), git reset --hard, git clean -f, git branch -D,
// git checkout . / git checkout -- . / git restore ., --no-verify (and
// git commit -n), setting core.hooksPath, and (best effort) committing while on
// main or master. Input it cannot parse is blocked too.
//
// Words inside a commit, tag or merge message are not treated as commands, but
// command substitutions inside a double-quoted message are still checked.

import { execFileSync } from 'node:child_process';
import path from 'node:path';

const MAX_DEPTH = 4;

function block(reason) {
  process.stderr.write(`git-guardrails: blocked: ${reason}\n`);
  process.exit(2);
}

// Remove the bodies of heredocs with a quoted delimiter (<<'EOF' or <<"EOF").
// Their text is literal and never runs.
function stripQuotedHeredocs(text) {
  return text.replace(/<<-?\s*(['"])([A-Za-z_][A-Za-z0-9_]*)\1[^\n]*\n[\s\S]*?\n\s*\2\s*(?=\n|$)/g, ' ');
}

// Split a command line into segments of tokens. A token is
// { v: text, parts: [{ kind: 'plain'|'single'|'double', text }] }.
function tokenize(text) {
  const segments = [];
  let seg = [];
  let tok = null;
  const startTok = () => { if (!tok) tok = { v: '', parts: [] }; };
  const addPart = (kind, s) => {
    startTok();
    tok.v += s;
    const last = tok.parts[tok.parts.length - 1];
    if (last && last.kind === kind && kind === 'plain') last.text += s;
    else tok.parts.push({ kind, text: s });
  };
  const endTok = () => { if (tok) { seg.push(tok); tok = null; } };
  const endSeg = () => { endTok(); if (seg.length) segments.push(seg); seg = []; };

  let i = 0;
  while (i < text.length) {
    const c = text[i];
    const two = text.slice(i, i + 2);
    // PowerShell here-strings: @' ... '@ and @" ... "@
    if (two === "@'" || two === '@"') {
      const q = two[1];
      const end = text.indexOf(`\n${q}@`, i + 2);
      const stop = end < 0 ? text.length : end;
      addPart(q === "'" ? 'single' : 'double', text.slice(i + 2, stop));
      i = end < 0 ? text.length : end + 3;
      continue;
    }
    if (c === "'") {
      const end = text.indexOf("'", i + 1);
      const stop = end < 0 ? text.length : end;
      addPart('single', text.slice(i + 1, stop));
      i = stop + 1;
      continue;
    }
    if (c === '"') {
      let j = i + 1;
      let s = '';
      while (j < text.length && text[j] !== '"') {
        if ((text[j] === '\\' || text[j] === '`') && j + 1 < text.length && text[j + 1] === '"') { s += '"'; j += 2; continue; }
        s += text[j];
        j++;
      }
      addPart('double', s);
      i = j + 1;
      continue;
    }
    if (c === '\\' && i + 1 < text.length && text[i + 1] !== '\n') { addPart('plain', text[i + 1]); i += 2; continue; }
    if (c === '\\' && text[i + 1] === '\n') { i += 2; continue; } // bash line continuation
    if (c === '`' && text[i + 1] === '\n') { i += 2; continue; } // PowerShell line continuation
    if (two === '&&' || two === '||' || two === '$(') { endSeg(); i += 2; continue; }
    if (';|&\n\r(){}`'.includes(c)) { endSeg(); i++; continue; }
    if (c === ' ' || c === '\t') { endTok(); i++; continue; }
    addPart('plain', c);
    i++;
  }
  endSeg();
  return segments;
}

// Command substitutions inside double-quoted text: $( ... ) and ` ... `.
function substitutions(text) {
  const found = [];
  let i = 0;
  while (i < text.length) {
    if (text.startsWith('$(', i)) {
      let depth = 1;
      let j = i + 2;
      while (j < text.length && depth > 0) {
        if (text[j] === '(') depth++;
        else if (text[j] === ')') depth--;
        j++;
      }
      found.push(text.slice(i + 2, depth === 0 ? j - 1 : j));
      i = j;
      continue;
    }
    if (text[i] === '`') {
      const end = text.indexOf('`', i + 1);
      if (end > i) { found.push(text.slice(i + 1, end)); i = end + 1; continue; }
    }
    i++;
  }
  return found;
}

const isGit = (t) => /^git(\.exe)?$/i.test(path.basename(t.v.replace(/\\/g, '/')));
const isShortCluster = (v) => /^-[A-Za-z]+$/.test(v);

// Analyse one git invocation. Returns { reason, messageIdx } where messageIdx
// are indexes into args that hold message text.
function analyzeGit(args, cwd) {
  const messageIdx = new Set();
  let j = 0;
  let dir = cwd;
  while (j < args.length && args[j].v.startsWith('-')) {
    const v = args[j].v;
    if (['-C', '-c', '--git-dir', '--work-tree', '--namespace', '--config-env'].includes(v)) {
      if (v === '-C' && args[j + 1]) dir = path.resolve(dir, args[j + 1].v);
      j += 2;
    } else {
      j += 1;
    }
  }
  const sub = (args[j] ? args[j].v : '').toLowerCase();
  const rest = args.slice(j + 1);
  const restStart = j + 1;

  // Message values (commit, tag, merge, ...): -m X, -mX, --message X, --message=X, -F X, --file X.
  rest.forEach((t, k) => {
    const v = t.v;
    if (v === '--message' || v === '--file') messageIdx.add(restStart + k + 1);
    else if (v.startsWith('--message=') || v.startsWith('--file=')) messageIdx.add(restStart + k);
    else if (/^-[A-Za-z]/.test(v) && !v.startsWith('--')) {
      // Short flag cluster such as -m, -am, -mfoo, -F file.
      const at = v.slice(1).search(/[mF]/);
      if (at >= 0 && isShortCluster(v.slice(0, at + 2))) {
        messageIdx.add(at + 2 === v.length ? restStart + k + 1 : restStart + k);
      }
    }
  });
  const words = args.filter((_, k) => !messageIdx.has(k)).map((t) => t.v);
  const restWords = rest.filter((_, k) => !messageIdx.has(restStart + k)).map((t) => t.v);

  if (words.some((w) => /core\.hookspath/i.test(w))) return { reason: 'changing core.hooksPath', messageIdx };
  if (words.includes('--no-verify')) return { reason: '--no-verify skips the git hooks', messageIdx };

  switch (sub) {
    case 'push':
    case 'send-pack':
      return { reason: 'git push is never allowed for agents (rule R1)', messageIdx };
    case 'reset':
      if (restWords.includes('--hard')) return { reason: 'git reset --hard throws away work', messageIdx };
      break;
    case 'clean':
      if (restWords.some((w) => w === '--force' || (isShortCluster(w) && w.includes('f')))) {
        return { reason: 'git clean -f deletes untracked files', messageIdx };
      }
      break;
    case 'branch': {
      const del = restWords.some((w) => w === '--delete' || (isShortCluster(w) && w.includes('d')));
      const force = restWords.some((w) => w === '--force' || (isShortCluster(w) && w.includes('f')));
      if (restWords.some((w) => isShortCluster(w) && w.includes('D')) || (del && force)) {
        return { reason: 'git branch -D force-deletes a branch', messageIdx };
      }
      break;
    }
    case 'checkout':
      if (restWords.some((w) => w === '.' || w === './' || w === ':/')) {
        return { reason: 'git checkout . throws away uncommitted changes', messageIdx };
      }
      break;
    case 'restore': {
      const all = restWords.some((w) => w === '.' || w === './' || w === ':/');
      const stagedOnly = restWords.some((w) => w === '--staged' || w === '-S')
        && !restWords.some((w) => w === '--worktree' || w === '-W');
      if (all && !stagedOnly) return { reason: 'git restore . throws away uncommitted changes', messageIdx };
      break;
    }
    case 'commit': {
      // -n is --no-verify for commit. Stop reading a cluster at a flag that takes a value.
      for (const w of restWords) {
        if (!isShortCluster(w)) continue;
        for (const ch of w.slice(1)) {
          if ('mFcCt'.includes(ch)) break;
          if (ch === 'n') return { reason: 'git commit -n skips the git hooks', messageIdx };
        }
      }
      try {
        const branch = execFileSync('git', ['-C', dir, 'symbolic-ref', '--short', '-q', 'HEAD'], {
          encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout: 5000,
        }).trim();
        if (branch === 'main' || branch === 'master') {
          return { reason: `committing on ${branch} is not allowed (rule R1); create a branch first`, messageIdx };
        }
      } catch {
        // Not a repository or detached HEAD: nothing to check.
      }
      break;
    }
    default:
      break;
  }
  return { reason: null, messageIdx };
}

function analyze(text, cwd, depth) {
  if (depth > MAX_DEPTH) return null;
  for (const seg of tokenize(stripQuotedHeredocs(text))) {
    let messageIdx = new Set();
    let gitAt = seg.findIndex(isGit);
    if (gitAt >= 0) {
      const r = analyzeGit(seg.slice(gitAt + 1), cwd);
      if (r.reason) return r.reason;
      messageIdx = new Set([...r.messageIdx].map((k) => k + gitAt + 1));
    }
    // Quoted text can still run as a command (bash -c "...", powershell -Command "...", "$(...)").
    for (let k = 0; k < seg.length; k++) {
      for (const part of seg[k].parts) {
        if (part.kind === 'plain') continue;
        const inner = messageIdx.has(k)
          ? (part.kind === 'double' ? substitutions(part.text) : [])
          : [part.text];
        for (const s of inner) {
          if (!/git/i.test(s)) continue;
          const r = analyze(s, cwd, depth + 1);
          if (r) return r;
        }
      }
    }
  }
  return null;
}

function main() {
  let raw = '';
  process.stdin.setEncoding('utf8');
  process.stdin.on('data', (d) => { raw += d; });
  process.stdin.on('end', () => {
    let input;
    try {
      input = JSON.parse(raw);
    } catch {
      block('could not parse the hook input as JSON');
    }
    const command = input && input.tool_input && input.tool_input.command;
    if (typeof command !== 'string') block('hook input has no tool_input.command string');
    const cwd = typeof input.cwd === 'string' && input.cwd ? input.cwd : process.cwd();
    let reason;
    try {
      reason = analyze(command, cwd, 0);
    } catch (e) {
      block(`could not analyse the command (${e.message})`);
    }
    if (reason) block(reason);
    process.exit(0);
  });
}

main();
