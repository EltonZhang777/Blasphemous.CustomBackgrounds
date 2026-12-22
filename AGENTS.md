## Agent skills

### Issue tracker

GitHub Issues are the issue tracker, managed through the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

Use the five default triage labels: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, and `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

The repository uses the single-context layout documented in `docs/agents/domain.md`.

<!-- extra-setup-matt-pocock-skills:root-operations:start -->
<a id="session-and-checkout-operations"></a>
## Session and checkout operations

At session start, take a read-only snapshot of the checkout before any mutation: repository root, branch or detached state, full object ID when the version-control system provides one, and complete working-tree status. Do not update remote state merely to create this snapshot.

Immediately before the first local mutation or branch creation in the session, repeat the read-only snapshot. Compare exact values only when a handoff supplies expected values. Stop if a supplied expected repository root, branch or detached state, full object ID, or status no longer matches. Do not invent expected values. Do not require a worktree unless the target repository or a valid handoff explicitly selects one. A selected worktree is the authoritative execution location. When the repository identifies a shared checkout as integration-only, do not execute ticket work there.

Report existing tracked, untracked, or ignored changes. Preserve them. Never stash, clean, reset, checkout over, or otherwise overwrite another session's work. If the requested mutation cannot be isolated from existing changes, stop and ask before writing.

<!-- extra-setup-matt-pocock-skills:root-operations:end -->
