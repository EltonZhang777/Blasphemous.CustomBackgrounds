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

## Background series terminology

**Display position**:
One in-game context that displays a background, including the main menu, loading, death, victory, arcade intro, arcade loading, and arcade death screens. Each display position applies its own eligibility rules and keeps its own selection progress.
_Avoid_: Background slot, location.

**Background series**:
A named rule for selecting a background from the candidates currently eligible for a display position. It fixes whether selection is random or sequential and whether the selected background remains until a timed rotation.
_Avoid_: Background group, playlist.

**Built-in series presets**:
The three always-present, read-only background series provided for each display position: Random Vanilla Backgrounds, Random Mod Backgrounds, and Random Backgrounds.
_Avoid_: Default series.

**Player-defined series**:
A background series authored by a player in configuration, separate from the built-in series presets and registered series.
_Avoid_: Custom random background.

**Registered series**:
A read-only background series supplied by a mod through `BackgroundRegister`. While its registering mod is present, it can be selected from the main-menu selector and through any other series-selection channel.
_Avoid_: Code copy, plugin series.

## Startup Logo terminology

**Startup Logo Page**:
The customized presentation of the native Landing press-any-key page, in which a custom background sits behind the page's unchanged text elements and native press-any-key behavior controls dismissal.
_Avoid_: Splash screen, startup video.

**Animated Startup Logo**:
A Startup Logo Candidate backed by one fixed PNG spritesheet whose complete equal-sized frames are prepared atomically and loop by configured per-frame duration while the native Landing session is active. Its frame clock is independent of opacity and native fades; transparency tracks the actual native prompt, and only native input dismisses the page.
_Avoid_: Startup video, animated splash screen, timer-driven logo.

## Implementation terminology

**Test Mod**:
The companion in-game `net35` plugin `Blasphemous.CustomBackgrounds.TestMod` (display name `Custom Backgrounds Test Mod`), version `0.1.0`. It is the read-only real-game observation seam: a `BlasMod` that logs `[Blasphemous.CustomBackgrounds.TestMod] STARTUP_READY`, registers static and Animated Startup Logo probe declarations through the public mod API, and reports scenario-tagged observations of actual Unity state. It is packaged with the main plugin and its own verification assets, without adding probes or fixtures to the main package. It is distinct from `Blasphemous.CustomBackgrounds.Tests`, the `net48` xUnit host that owns deterministic policy tests. See [ADR-0003](docs/adr/0003-startup-logo-test-mod-extension.md), which supersedes the empty-probe description in [ADR-0002](docs/adr/0002-test-mod-and-modding-api-3-persistence.md), and [ADR-0004](docs/adr/0004-animated-startup-logo-extension.md) for the Animated extension and its fixtures.
