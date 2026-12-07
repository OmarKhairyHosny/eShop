# Agent rules for this repository

This is a fork of eShop, a .NET reference application: an online shop split into
services (Catalog, Basket, Ordering, Identity, Webhooks, Payment) that are wired
together with .NET Aspire and talk through HTTP, gRPC and integration events.
AI agents and humans both work here. Agents work from a GitHub issue (the ticket)
and hand back a branch and a pull request; a human reviews and merges.

## Rules

| ID | Rule | Checked by |
| -- | ---- | ---------- |
| R1 | Never push, never commit to `main`, never merge. | Claude settings deny rules, `.claude/hooks/git-guardrails.mjs`, pre-push hook |
| R2 | Never weaken a test: no deleted tests or asserts, no `Skip` or `[Ignore]`. | gate check `weakened-tests` |
| R3 | Change only the folders the ticket allows. | gate check `allowed-paths` |
| R4 | Protected files are human-only: `.github/`, `.claude/`, `scripts/gate*`, `scripts/hooks/`, `scripts/install-hooks.ps1`, `AGENTS.md`, `CLAUDE.md`, `docs/agents/`, `docs/frozen-contracts.md` and build config (`Directory.Build.props`, `Directory.Build.targets`, `global.json`, `nuget.config`). | gate check `protected-files`, Claude settings ask rules |
| R5 | Frozen contracts (`docs/frozen-contracts.md`) change only with an accepted change request. | gate check `frozen-contracts` |
| R6 | No secrets: never read `.env` or key files, never put a token in code, logs or commits. | Claude settings deny rules, gate check `secrets` |
| R7 | Done means `scripts/gate.ps1` exits 0 and its output is shown. | the gate itself, the PR template |
| R8 | Do what the ticket says and nothing more. List extras under NOT IN THE SPEC in the PR. When blocked, stop and say why. | human review |

If a rule and a ticket disagree, the rule wins: stop and say so in the ticket.

## Build and test

Fast loop, no Docker needed:

```sh
dotnet test --project tests/Ordering.UnitTests/Ordering.UnitTests.csproj
dotnet test --project tests/Basket.UnitTests/Basket.UnitTests.csproj
```

Full build and test (the functional tests need Docker running):

```sh
dotnet build eShop.Web.slnf
dotnet test --solution eShop.Web.slnf --no-build
```

The gate (run before you say a task is done; pass the folders the ticket allows):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/gate.ps1 -AllowedPaths src/Ordering.API/,tests/Ordering.UnitTests/
```

It prints a table and a `gate:` line, and writes `artifacts/gate/<sha>/summary.json`.
Paste the `gate:` line into the PR. See `scripts/README.md`.

## Domain language

Read `CONTEXT.md` before naming things in the Ordering area. Use its terms.

## Agent skills

### Issue tracker

Tickets are GitHub issues on this repository, handled with the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default triage labels plus lane, type and security labels. See `docs/agents/triage-labels.md`.

### Domain docs

Single context: `CONTEXT.md` and `docs/adr/` at the repository root. See `docs/agents/domain.md`.
