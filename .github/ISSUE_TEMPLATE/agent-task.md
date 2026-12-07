---
name: Agent task
about: A ticket small and clear enough for an AI agent to finish on its own
labels: needs-triage
---
<!-- markdownlint-disable-file MD041 -->

## Summary

One or two sentences: what should change and why.

## Current behaviour

What happens today. Include the exact error or output if there is one.

## Wanted behaviour

What should happen when this is done.

## Key interfaces

Types, endpoints, events or files the change will touch or must respect.

## Allowed folders

The only folders the change may touch (passed to the gate as `-AllowedPaths`):

- `src/...`
- `tests/...`

## Acceptance criteria

- [ ] ...
- [ ] ...
- [ ] `scripts/gate.ps1` passes and its `gate:` line is in the PR

## Out of scope

What must not change in this ticket.

## Verify command

A command that fails today and passes when the work is done:

```sh
dotnet test --project tests/Ordering.UnitTests/Ordering.UnitTests.csproj
```

## Verification

- Status: `reproduced` / `confirmed-in-code` (file and line) / `needs-verification`
- Found on commit:

## Spec

Parent issue: #
