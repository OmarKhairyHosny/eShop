// Tests for git-guardrails.mjs. Run: node .claude/hooks/git-guardrails.test.mjs
// Each case pipes hook JSON into the guard and checks the exit code (2 = blocked, 0 = allowed).
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import os from 'node:os';
import fs from 'node:fs';

const guard = path.join(path.dirname(fileURLToPath(import.meta.url)), 'git-guardrails.mjs');
// A folder that is not a git repository, so the "commit on main" check stays quiet.
const cwd = os.tmpdir();

const blocked = [
  ['Bash', 'git push'],
  ['Bash', 'git push origin HEAD'],
  ['Bash', 'git push --force-with-lease origin kit/x'],
  ['Bash', 'git -C ../other push'],
  ['Bash', 'cd repo && git push -u origin feature'],
  ['Bash', 'git status; git push'],
  ['Bash', 'bash -c "git push origin main"'],
  ['Bash', "sh -c 'git fetch && git push'"],
  ['Bash', 'echo x | xargs git push'],
  ['Bash', 'git commit -m "$(git push)"'],
  ['Bash', '/usr/bin/git push'],
  ['PowerShell', 'git push origin main'],
  ['PowerShell', '& git push'],
  ['PowerShell', 'git.exe push'],
  ['PowerShell', 'powershell -Command "git push"'],
  ['PowerShell', 'git status; if ($?) { git push }'],
  ['Bash', 'git reset --hard'],
  ['Bash', 'git reset --hard origin/main'],
  ['Bash', 'git clean -fd'],
  ['Bash', 'git clean -xdf'],
  ['Bash', 'git clean --force'],
  ['Bash', 'git branch -D old'],
  ['Bash', 'git branch --delete --force old'],
  ['Bash', 'git branch -d -f old'],
  ['Bash', 'git checkout .'],
  ['Bash', 'git checkout -- .'],
  ['Bash', 'git restore .'],
  ['Bash', 'git commit --no-verify -m "x"'],
  ['Bash', 'git commit -nm "x"'],
  ['Bash', 'git commit -n -m "x"'],
  ['Bash', 'git config core.hooksPath /dev/null'],
  ['Bash', 'git config --local core.hookspath x'],
  ['Bash', 'git -c core.hooksPath=/dev/null commit -m x'],
  ['PowerShell', 'git config core.hooksPath scripts/hooks'],
];

const allowed = [
  ['Bash', 'git status'],
  ['Bash', 'git diff --stat'],
  ['Bash', 'git log --oneline -5'],
  ['Bash', 'git fetch origin'],
  ['Bash', 'git commit -m "Do not push to main; avoid git push --force"'],
  ['Bash', "git commit -m 'Explain git reset --hard in docs'"],
  ['Bash', "git commit -F - <<'EOF'\nNever git push or git clean -f here.\nEOF"],
  ['Bash', "git commit -m \"$(cat <<'EOF'\nNote: git push is blocked.\nEOF\n)\""],
  ['PowerShell', "git commit -m @'\nBlock git push in the hook\n'@"],
  ['Bash', 'git checkout -b feature/push-button'],
  ['Bash', 'git branch -d merged-branch'],
  ['Bash', 'git restore --staged .'],
  ['Bash', 'git clean -n'],
  ['Bash', 'git reset --soft HEAD~1'],
  ['Bash', 'grep -rn push src/'],
  ['Bash', 'dotnet test --project tests/Ordering.UnitTests/Ordering.UnitTests.csproj'],
  ['PowerShell', 'Get-ChildItem push'],
  ['Bash', 'git config user.name'],
];

const run = (input) => spawnSync(process.execPath, [guard], { input, encoding: 'utf8' });
let failures = 0;
const check = (label, input, want) => {
  const r = run(input);
  const ok = r.status === want;
  if (!ok) failures++;
  console.log(`${ok ? 'ok  ' : 'FAIL'} exit=${r.status} want=${want} ${label}${r.stderr ? '  -> ' + r.stderr.trim() : ''}`);
};

for (const [tool, command] of blocked) check(`[${tool}] ${JSON.stringify(command)}`, JSON.stringify({ tool_name: tool, tool_input: { command }, cwd }), 2);
for (const [tool, command] of allowed) check(`[${tool}] ${JSON.stringify(command)}`, JSON.stringify({ tool_name: tool, tool_input: { command }, cwd }), 0);
// Commit while on main: a throwaway repository on branch main, then on another branch.
const repo = fs.mkdtempSync(path.join(os.tmpdir(), 'guard-'));
try {
  spawnSync('git', ['init', '-q', '-b', 'main', repo]);
  const commit = JSON.stringify({ tool_name: 'Bash', tool_input: { command: 'git commit -m x' }, cwd: repo });
  check('[Bash] "git commit -m x" while on main', commit, 2);
  spawnSync('git', ['-C', repo, 'checkout', '-q', '-b', 'feature']);
  check('[Bash] "git commit -m x" while on a feature branch', commit, 0);
} finally {
  fs.rmSync(repo, { recursive: true, force: true });
}
check('unparseable input', 'not json', 2);
check('no command field', JSON.stringify({ tool_name: 'Bash', tool_input: {} }), 2);

console.log(failures ? `${failures} case(s) failed` : 'all cases passed');
process.exit(failures ? 1 : 0);
