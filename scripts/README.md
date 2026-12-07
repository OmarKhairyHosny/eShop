# The gate and the git hooks

`gate.ps1` is the one check every change must pass before it is called done,
whoever made it (an agent or a person) and wherever it ran. It compares your
branch with `origin/main` (from the point where they split) and checks:

| Check | Fails when |
| ----- | ---------- |
| real-work | there is no commit after the split point |
| allowed-paths | a changed file is outside `-AllowedPaths` (no list: fail for agents, warning for humans) |
| weakened-tests | a test file under `tests/` is deleted, loses test attributes or assertions, or gains a Skip, Ignore or commented-out assertion |
| protected-files | a protected file changed (see `gate.config.json`); fail for agents, warning for humans |
| frozen-contracts | a file listed in `docs/frozen-contracts.md` was modified, deleted or renamed without `-ChangeRequest` |
| secrets | an added line looks like a token, private key or hard-coded password (file and line are shown, never the value) |
| build-and-tests | `dotnet test --project` fails for one of the test projects (skip with `-SkipTests`) |

## Run it

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/gate.ps1 -AllowedPaths src/Ordering.API/,tests/Ordering.UnitTests/
```

Options: `-Base <ref>`, `-TestProject <file,file>`, `-Actor agent|human` (or the
`GATE_ACTOR` environment variable; default `agent`), `-ChangeRequest "#123"`,
`-SkipTests`. Works in Windows PowerShell 5.1 and PowerShell 7.

It prints a table and a `gate:` line for the PR, and writes
`artifacts/gate/<commit>/summary.json` (git ignores `artifacts/`).
Exit code: 0 pass, 1 fail, 2 bad usage.

`gate.selftest.ps1` plants known problems on temporary branches and checks that
the gate catches each one. Run it on a clean tree.

## What the test check can miss

It counts lines, it does not understand code. It will not notice an assertion
made weaker (`AreEqual` changed to `IsNotNull`), a test whose body was emptied
while its attribute and one assert stay, logic moved into a helper that never
fails, or a test project dropped from the solution. Human review still matters.

## Exceptions

`gate-exceptions.json` can turn one check's failure on one path into a warning:

```json
{
  "exceptions": [
    { "check": "allowed-paths", "path": "src/Shared/**", "reason": "why", "expires": "2027-01-31", "addedBy": "name" }
  ]
}
```

All five fields are required. `expires` must be a future date at most 90 days
ahead. Expired or incomplete entries are ignored and shown as warnings. The file
is protected, so only a human can add an entry.

## The pre-push hook

`hooks/pre-push` blocks pushes to `main` or `master`. For other branches it
allows the push when `artifacts/gate/<commit>/summary.json` says the gate passed
with tests run on a clean tree; otherwise it runs the gate (as human) and
allows the push only if it passes.

- Turn it on for this clone: `powershell -File scripts/install-hooks.ps1`
- Turn it off: `powershell -File scripts/install-hooks.ps1 -Uninstall`
- One-off bypass, with a reason that gets logged to `artifacts/gate/bypass.log`:
  set the environment variable `GATE_BYPASS_PREPUSH` to the reason before pushing.
