<!-- extra-setup-matt-pocock-skills:glossary:start -->
## Operating contract terminology

**Authoritative checkout**:
The read-only repository root, branch or detached state, full object ID, and status snapshot taken at session start and rechecked before the first local mutation or branch creation. See [Session and checkout operations](AGENTS.md#session-and-checkout-operations).

**Authoritative issue read**:
A fresh direct read of tracker state used for requirements, writes, or closure decisions. See [Issue operations](docs/agents/issue-tracker.md#issue-operations).

**Tested tree state**:
The repository tree state covered by a verification result, recorded with the repository-native full object ID that produced it. See [Closure evidence](docs/agents/issue-tracker.md#closure-evidence).

**PARTIAL closure evidence**:
Closure evidence allowed only when all original ticket deliverables are complete but required verification evidence is missing, or when remaining scope has a clearly linked follow-up issue. It keeps the issue open unless separate approval records remaining scope and current or linked follow-up coverage. See [Closure evidence](docs/agents/issue-tracker.md#closure-evidence).

<!-- extra-setup-matt-pocock-skills:glossary:end -->

## Implementation terminology

**Test Mod**:
The companion in-game `net35` plugin `Blasphemous.CustomBackgrounds.TestMod` (display name `Custom Backgrounds Test Mod`), version `0.1.0`. It is an intentionally empty `BlasMod` probe whose only output is `[Blasphemous.CustomBackgrounds.TestMod] STARTUP_READY`, packaged with the main plugin for managed real-game verification. It is distinct from `Blasphemous.CustomBackgrounds.Tests`, the `net48` xUnit host that still discovers zero tests. See [ADR-0002](docs/adr/0002-test-mod-and-modding-api-3-persistence.md).
