# Triage Labels

The skills speak in terms of five canonical triage roles. This file maps those roles to the actual label strings used in this repo's issue tracker.

| Label in mattpocock/skills | Label in our tracker | Meaning                                  |
| -------------------------- | -------------------- | ---------------------------------------- |
| `needs-triage`             | `needs-triage`       | Maintainer needs to evaluate this issue  |
| `needs-info`               | `needs-info`         | Waiting on reporter for more information |
| `ready-for-agent`          | `ready-for-agent`    | Fully specified, ready for an AFK agent  |
| `ready-for-human`          | `ready-for-human`    | Requires human implementation            |
| `wontfix`                  | `wontfix`            | Will not be actioned                     |

When a skill mentions a role (e.g. "apply the AFK-ready triage label"), use the corresponding label string from this table.

Edit the right-hand column to match whatever vocabulary you actually use.

## Other labels in this repo

| Label | Meaning |
| ----- | ------- |
| `bug` | Something is broken. |
| `enhancement` | New or better behaviour. |
| `lane:pair` | Runs with a human at the keyboard (interactive session). |
| `lane:box` | Runs unattended in a local Docker sandbox. |
| `lane:cloud` | Runs unattended in the cloud. |
| `security` | A security issue. Pair lane only. |

Lane labels say where a ticket runs. Only the owner adds them. The Cloud lane
starts only when the owner adds `lane:cloud` to a ticket that already has
`ready-for-agent`.

Security details are never written in a public issue. Report them in a private
security advisory on this repository, and keep the public ticket (if any) vague.

## Verification rule for bugs

- Every bug or finding states one of: `reproduced`, `confirmed-in-code` (with
  file and line), or `needs-verification`, plus the commit it was found on.
- A `needs-verification` item never gets `ready-for-agent`.
- Before work starts, re-check old items against today's `main`.
