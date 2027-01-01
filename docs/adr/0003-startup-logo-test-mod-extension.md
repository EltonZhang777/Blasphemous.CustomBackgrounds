# Startup Logo Test Mod observation extension

- Status: Accepted for the working-tree revision dated 2026-12-24
- Partially superseded for Animated scope, packaged assets, and probe events by [ADR-0004](0004-animated-startup-logo-extension.md); the #33 static decisions remain in force.
- Date: 2026-12-24
- Supersedes: only the deliberately empty companion, sole `STARTUP_READY` output, no-resources/no-business-API-calls, and two-DLL-only archive clauses of [ADR-0002: Companion Test Mod and Modding API 3.0.1 persistence](0002-test-mod-and-modding-api-3-persistence.md). All other decisions in that ADR remain in force.
- Related: [ADR-0002: Startup Logo Page boundaries](0002-startup-logo-page-boundaries.md), parent issue #32, and static implementation ticket #33.

## Context

ADR-0002 recorded a minimally invasive launch probe: an empty `TestMod : BlasMod`, one informational `STARTUP_READY` line, and an archive containing only the companion and main plugin assemblies. That description was accurate for its revision and remains part of the historical [verification record](../verification/2026-12-23-test-mod-modding-api-3.md); it is not evidence about this revision.

The maintainer-approved Startup Logo work in #32 and #33 needs observations of the actual Unity Landing page during named manual runs. A build, a unit test result, or `STARTUP_READY` alone cannot show that native text survived, which native graphics were hidden, how custom opacity followed the native prompt, or whether generated resources were released. The existing Test Mod is the only authorized real-game seam, so it is extended rather than adding production probes or a second harness.

## Decisions

### Seam and ownership

- `Blasphemous.CustomBackgrounds.TestMod` remains a distinct `net35` BepInEx companion and `BlasMod`; its project, assembly, identity, author, display name, and version are unchanged. It remains separate from the `net48` xUnit project, which owns deterministic policy coverage.
- The companion's `OnRegisterServices` calls the same public `ModServiceProvider.RegisterStartupLogo` entry available to any mod and uses the normal player configuration selection path. It does not add a selector UI, an enable switch, a private production API, reflection into production state, or an alternate startup policy.
- Production code contains no test-only branch, backdoor, probe, or fixture. The companion contains no copy of Startup Logo validation, selection, preparation, lifecycle, fallback, or fade policy. It observes actual Unity objects and logs values; it does not mutate scenes, drive input, change animation timing, or declare success.
- The probe initializes once at plugin start and persists across scenes. It logs registration outcomes and author diagnostics, the first presented native state, layer stacking, opacity samples read from the real native `CanvasGroup` and custom `Image`, native state after Landing is disabled while still alive, unload observations, and a later-frame generated-resource audit. Absence of a log means only that the observer did not record that event in that run.

### Assets and archive

- At #33 delivery the package contained the two plugin assemblies plus read-only Startup Logo verification assets under its own `data/Custom Backgrounds Test Mod/` directory. Those real encoded PNG files and static declarations are fully transparent, letterboxed in each of the four fit modes, missing, non-PNG corrupt, bad-checksum, and structurally valid PNG rejected by the decoder. [ADR-0004](0004-animated-startup-logo-extension.md) records the later Animated fixtures in the same companion package; none are inputs to the main distributable.
- Pure metadata cases (legacy-field warnings, duplicate ownership, and the accepted Animated contract) are not packaged as real-game media scenarios. They belong to deterministic tests and are not represented as runtime observations here. The companion likewise provides no controlled real-game valid-but-not-ready scenario or timing hook. Validated PNG bytes or a typed preparation failure are produced inline when the candidate is prepared during registration/initialization, with no worker thread. The runtime admits main-thread Unity decoding and complete resource creation once within the first `Landing.Start`, before its first Update or render. In ModdingAPI 3.0.1, `Landing.Start`'s original body initializes and registers mods, so a Start prefix that precedes initialization defers without spending the admission; the matching postfix of that same Start admits the completed result after the original body. If the runtime was already initialized, the prefix admits it instead. Activation of a fully created result occurs only at the first Landing boundary. Valid-but-not-ready reports, one-shot fallback, and rejection of late reports remain deterministic core-rule cases in xUnit, not normal runtime scheduling. [ADR-0004](0004-animated-startup-logo-extension.md) records the authorized real-game observations and the revisions made in response.
- The companion archive remains a self-contained verification input built by its existing packaging target. Probe code and data stay outside the main distributable package and production build inputs.

### Scope and evidence

- This extension originally served #33's static Startup Logo path only; that was the state delivered for #33 and is not the current Animated behavior. [ADR-0004](0004-animated-startup-logo-extension.md) extends the same dedicated path and companion, and the adapter no longer diagnoses valid Animated declarations as unsupported. ADR-0004 records the first authorized real-game observation of the integrated path: native-only presentation on that run, not runtime acceptance.
- Manual runs must be named through the probe scenario tag and interpreted from the emitted Unity observations for that exact run. Local build success, archive creation, and passing unit tests are not real-game runtime evidence. No runtime observation is recorded by this ADR itself.

## Consequences

The Test Mod is no longer intentionally empty: it has read-only observation code, public registration calls, and packaged verification assets. Its historical launch-only verification stays valid for the earlier revision but does not describe this companion. The two-plugin archive layout and packaging path remain, the main package boundary is preserved, and any real-game verification must be reported separately with its scenario names and observed log evidence.
