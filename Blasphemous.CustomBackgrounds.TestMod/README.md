# Custom Backgrounds Test Mod — manual series observation

This is a separate verification plugin, not part of the ordinary mod package. It is an operator-controlled real-game harness; it never chooses product candidates, implements selection/persistence rules, fakes clock or random inputs, or declares acceptance. Keep `STARTUP_READY` as its startup probe.

## Registered fixtures

The plugin registers its own real, static backgrounds through the public `RegisterBackground` contract during service registration. All use unlocked `OnInitialize` assets in the **Test Mod** archive only; the main mod neither references nor knows about these fixtures.

| Position | Background IDs | Localized names | Sprite |
| --- | --- | --- | --- |
| Main menu | `series_fixture_a`, `series_fixture_b` | Kytarra Fixture A, Kytarra Fixture B | `test_static.png`, `git_gud.png` |
| Loading | `series_loading_fixture_a`, `series_loading_fixture_b` | Kytarra Loading Fixture A, Kytarra Loading Fixture B | `test_static.png`, `git_gud.png` |

Loading fixtures are static, fill the screen ratio, and declare `disablesVanillaCounterpart=true`. Their ordinary conditional `activeFlag` is `custom_backgrounds_series_fixture_conditional`, not an always-on flag. Their purpose is to give Random Mod / Random All and explicit series real eligible mod candidates without changing authored product configuration.

The plugin also registers two code-owned series through the public `RegisterBackgroundSeries` extension on `BackgroundRegister`:

| Series ID | Label | Candidates | Rules |
| --- | --- | --- | --- |
| `fixture.registered-kytarra-pair` | Test Registered Fixture Pair | Main-menu `series_fixture_a`, `series_fixture_b` | Explicit, Random, Once Per Display |
| `fixture.registered-loading-pair` | Test Registered Loading Pair | Loading `series_loading_fixture_a`, `series_loading_fixture_b` | Explicit, Random, Once Per Display |

Both belong to the Test Mod lifetime and are never supplied by a player fixture or written to the generated player configuration. `[SERIES_FIXTURE]` reports preparation and registration results; only live availability confirms eligibility. Rejection diagnostics explain invalid or colliding definitions.

## Operator controls

Hold either Control key and press the number-row key. These are verification controls only: each invokes the main mod's actual public method and logs the product's returned state. They must not be used to infer that a rule is correct merely because a marker was emitted.

| Keys | Public API call | What to inspect in the real game |
| --- | --- | --- |
| Ctrl+1 | `TrySetBackgroundSeries(MainMenu, "fixture.registered-kytarra-pair")` | The visible menu directly presents fixture A or B, the label is `Test Registered Fixture Pair`, and the selector occupies the appended series entry. |
| Ctrl+2 | `TrySetBackgroundSeries(MainMenu, "builtin.random-vanilla")` | A native original menu background is shown directly; state reports `original=True` and a `vanilla.main-menu.N` candidate. |
| Ctrl+3 | `ClearBackgroundSeries(MainMenu)` | Ordinary main-menu visuals, label and manual navigation return immediately; state is ordinary with no displayed candidate. |
| Ctrl+4 | `TrySetBackgroundSeries(Loading, "fixture.player-loading-pair")` | Only succeeds when a player fixture defines this series (Profile C). The next visible loading appearance, or the current one when pressed on it, directly shows fixture A or B with `original=False`. |
| Ctrl+5 | `TrySetBackgroundSeries(Loading, "fixture.registered-loading-pair")` | The current/next loading appearance directly shows fixture A or B with `original=False`, independent of authored configuration. |
| Ctrl+6 | `TrySetBackgroundSeries(Loading, "builtin.random-vanilla")` | The current/next loading appearance directly shows the singleton native loading original; state reports `displayed=vanilla.loading` and `original=True`. |
| Ctrl+7 | `TrySetBackgroundSeries(Loading, "builtin.random-mod")` | The current/next loading appearance directly shows an eligible loading mod asset, normally fixture A or B; `original=False`. |
| Ctrl+8 | `ClearBackgroundSeries(Loading)` | If the loading screen is visible, its fixture layer disappears immediately and the native ordinary loading image returns. If hidden, the next loading appearance is ordinary. State records ordinary. |
| Ctrl+9 | `TrySetBackgroundSeries(Loading, "fixture.unavailable-loading")` | Intentionally invalid ID: returns `accepted=False`, warns, and leaves the current effective/persisted choice and presentation unchanged. |
| Ctrl+0 | All public query methods for both positions | Emits `[SERIES_API] action=query ...` with each position's returned state and available entries. Querying never draws or selects. |

After a set or clear that changes the active candidate while the loading screen is visible, inspect that exact screen immediately, not only the later gameplay scene. Loading screens can be brief: you may first invoke a loading control from the main menu so it is persisted and armed while hidden, then enter a save and inspect the next loading appearance. Use a control while the screen is actually visible when verifying immediate cleanup or switching. If a screen was missed, the log still reports the returned product state, but note honestly that the visual observation was missed.

## Read-only observation markers

The observer polls public queries every frame and logs only product-returned data:

- `[SERIES_OBSERVED] available position=MainMenu ...` and `[SERIES_OBSERVED] loading.available ...` report deterministic entry order, labels and live pool availability when they change.
- `[SERIES_OBSERVED] selection ... | previous=...` and `[SERIES_OBSERVED] loading.selection ... | previous=...` report `position`, `effective` (`<ordinary>` or stable ID), `usable`, `active`, `displayed` (`<none>` or managed candidate ID), and `original` (`True` only for a currently displayed managed native original).
- `[SERIES_API] ... accepted=True|False ...` is the Test Mod control's report of the return value and the immediately queried public state. A rejected operation has no visual side effect to demonstrate; compare its marker with the preceding state.
- Optional frame evidence: set environment variable `CB_SERIES_CAPTURE_DIR` to an absolute directory before launching the game. On each loading state change while active, including a change back to ordinary, the observer logs `[SERIES_CAPTURE] requested file=...` and asks Unity's `ScreenCapture.CaptureScreenshot` to save that rendered frame there. This is read-only capture for fleeting loading screens; no capture is requested when the variable is unset. A requested marker alone is not proof the PNG exists or depicts the expected layer, so inspect the actual PNG and correlate it with the adjacent observed/API marker.
- `[SERIES_SCENARIO]` lines are static manual expectations emitted once, not results. `[SERIES_FIXTURE]` is preparation, not proof of presentation.

A visible loading series with a mod candidate should report `effective=<series id> usable=True active=True displayed=series_loading_fixture_a|b original=False`. Clearing it immediately should report ordinary with `usable=False active=False displayed=<none> original=False`, while the actual native loading image is visible. After the loading screen hides, a still-selected series reports `effective=<series id> usable=True active=False displayed=<none> original=False`; that ordinary hidden state is not a fallback. A remembered but unavailable series can retain `effective=<id>` with `usable=False active=False displayed=<none>` and ordinary visuals.

## Applying a player fixture

The files under `fixtures/` are test-only authored inputs for the **main mod's generated player configuration**. Before a manual verification launch, back it up and replace its contents with one fixture; never overwrite a file inside either published archive. Fixtures are not packaged, and the build never installs one into a player profile. Configuration is read once when the main mod creates its series runtime; editing it during a process does not reload it. The API never writes this authored document.

| Profile | Source fixture | Player-defined entry / configured selection | Purpose |
| --- | --- | --- | --- |
| A | `fixtures/background-series-config.json` | `fixture.player-vanilla-pair` — Test Player Vanilla Pair; no loading selection | Main-menu explicit Random pair of native originals `.0` and `.1`. |
| B | `fixtures/background-series-mod-pair-config.json` | `fixture.player-mod-pair` — Test Player Mod Pair; no loading selection | Main-menu explicit Random pair of fixture A/B mod assets. |
| C | `fixtures/background-series-loading-config.json` | `fixture.player-loading-pair` — Test Player Loading Pair; `selections.loading` selects it | Loading configuration defines a player mod pair and selects it on a fresh profile. |
| D | `fixtures/background-series-loading-unavailable-config.json` | No definitions; `selections.loading` still names `fixture.player-loading-pair` | Fallback observation after that same ID was saved as the effective loading choice under C. |

Profiles A/B/C/D are mutually exclusive replacements of the generated player configuration. Preserve any ordinary main-menu choices already saved by the game when switching fixtures; the fixtures do not edit global save data so that API persistence can be observed honestly. Use Profile C as the normal public-API/loading fixture and D only for the unavailable-memory check.

## Manual real-game observations

These are operator steps, not evidence that a run occurred. A successful compile, package inspection, startup marker, or number of log lines is not acceptance. Record the actual run's markers, screenshots/visual notes, generated config hash/contents and global-save effects.

### Existing main-menu series checks

1. With A or B and the Test Mod installed, check that first availability reports the built-ins in order `builtin.random-vanilla`, `builtin.random-mod`, `builtin.random-all`, the code-registered main series, then the profile's player entry. An unavailable series is omitted, never forced. Ordinary originals and unlocked ordinary mod entries remain first with their existing labels/navigation.
2. Manually scroll through the appended entries. Labels stay series display names, not candidate IDs. With no remembered choice the menu stays ordinary; selecting built-ins/registered/player entries directly presents their eligible candidates. The code-registered and player two-candidate series alternate across consecutive appearances while both candidates stay eligible. Ordinary choices end managed presentation and remain in control.
3. Select a main series, quit normally, and relaunch with the same fixture/plugins. Inspect the first state: the saved stable ID is directly presented with `active=True`; runtime progress is fresh. The generated player config must still equal its authored fixture bytes. Optional unavailable-memory checks remain as previously described for main-menu saved IDs.

### #25 public API and loading checks

1. **Main menu uses one shared state.** Start with Profile C. Press Ctrl+0 at the ordinary main menu: the query reports ordinary state for MainMenu and Loading with no invented candidate; available loading entries include built-ins whose pools are nonempty, `fixture.registered-loading-pair`, and `fixture.player-loading-pair`. Ctrl+1 must make the menu itself jump to and display `Test Registered Fixture Pair` (fixture A or B) with `active=True original=False`. Ctrl+2 must switch the same menu to a native original with `original=True`. Ctrl+3 must immediately restore ordinary visuals/label with `effective=<ordinary> usable=False active=False displayed=<none>`; manually scroll and save an ordinary choice to confirm API and UI still share one selector/persistence. Query again with Ctrl+0. Pressing Ctrl+1 twice while displayed should leave the same displayed candidate and emit no new random draw (same marker state); persistence writes are not directly counted by this harness.
2. **Authored configuration drives loading.** Relaunch with Profile C and do not invoke a loading set/clear before entering a save. Confirm the generated player config is still the unedited C fixture. Before loading, `loading.selection` should already report `effective=fixture.player-loading-pair usable=True active=False displayed=<none>`. On the real loading appearance, observe the static fixture image (A or B), and confirm the marker changes to `active=True displayed=series_loading_fixture_a|b original=False`. After it hides, it returns to inactive/none while retaining effective/usable. No menu or API step should be needed to draw it.
3. **API selects loading directly, including the native original.** While a loading appearance is visible, Ctrl+6 must replace it with the native loading original and report `effective=builtin.random-vanilla usable=True active=True displayed=vanilla.loading original=True`. Ctrl+5 switches directly to a registered loading fixture candidate with `original=False`; Ctrl+4 switches directly to the player loading pair with `original=False` and persists `fixture.player-loading-pair`. Ctrl+7 selects the built-in random-mod series and displays an eligible loading mod candidate (fixture A/B in this profile) with `original=False`. You may also press these while the menu is visible/hidden and inspect the next loading appearance; state then stays `active=False displayed=<none>` until that appearance. Verify the visible fixture image is replaced by the stated candidate rather than merely relying on IDs in the log.
4. **Clear, rejection and ordinary return.** During a visible managed loading appearance press Ctrl+8: the fixture image must disappear immediately and the ordinary native loading image must be visible again. State becomes ordinary (`usable=False active=False displayed=<none> original=False`), and after loading hides no fixture layer remains on the game screen. Repeating Ctrl+8 is accepted and leaves ordinary behavior. Press Ctrl+9 from an active managed loading appearance: it must return `accepted=False`, keep the same effective/usable/active/displayed/original state and keep the visible fixture unchanged. Pressing an unavailable ID from ordinary must not force a selection.
5. **Restart restores the newest persisted API choice without rewriting config.** With Profile C, Ctrl+5 to select the registered loading pair, finish loading and quit through the normal game flow. Capture the generated player config before/after: it must remain byte-for-byte the authored C fixture, with no registered definition/name/candidates added and no API-written selection. Record the global save's managed series selection. Relaunch same Profile C: first loading must directly present fixture A/B with `effective=fixture.registered-loading-pair usable=True active=True original=False`, even though config still selects `fixture.player-loading-pair`. Then select Ctrl+6 (API original), quit, and relaunch same C: first loading must directly present the native original with `original=True`; unchanged config must not undo either newer API choice. Finally press Ctrl+8 to clear, quit and relaunch same C: loading must be ordinary immediately (no managed fixture), showing API clear persists over unchanged configured player selection. Capture state, visuals and unchanged authored config after each launch.
6. **Unavailable remembered loading choice falls back, and explicit API selection recovers.** Under Profile C save `fixture.player-loading-pair` as the newest choice (Ctrl+4, then normal quit), keeping a record of its raw configured value. Replace the generated player config with Profile D, whose `selections.loading` is the same raw ID but which defines no such player series. Launch with Test Mod still installed. At the main menu and on loading appearance, expect `effective=fixture.player-loading-pair usable=False active=False displayed=<none> original=False`: the remembered stable ID is not rewritten, no substitute series is chosen, no player fixture image is shown, and ordinary native loading visuals remain. The loading available list omits that player entry while still showing code-owned registered and eligible built-ins. Press Ctrl+6 to explicitly recover: accepted succeeds, next/current loading directly shows the native original with `original=True`; quit normally and relaunch with C to confirm this newer API choice survives the still-unchanged raw configured value by showing the API original, not auto-taking over the removed player entry. Dynamic loss/return of eligibility within one live process is covered deterministically by xUnit; do not claim those transitions from this two-launch fallback observation alone.

Real-game UI appearance, immediate cleanup, native layer suppression/restoration, authored config non-modification and cross-process persistence are acceptance evidence only when the operator actually observes them. Test Mod markers support, but do not replace, those observations.
