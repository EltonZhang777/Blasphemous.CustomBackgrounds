# Blasphemous.CustomBackgrounds

Custom Backgrounds is a nested `net35` Blasphemous Mod with self-contained packaging, explicit opt-in game deployment, a companion in-game Test Mod, a `net48` xUnit runtime-test host, and GitHub Actions for validation, tag-driven draft releases, optional NuGet trusted publishing, and Discord release notifications that require a configured `WEBHOOK_URL`.

The repository retains its nested product layout and identity. Its CI and editor settings align with the reviewed [Blasphemous.LevelFrameworkExtended PR #135](https://github.com/EltonZhang777/Blasphemous.LevelFrameworkExtended/pull/135/changes), except that Discord publication follows `Blasphemous.EditorMode` as described below. This README describes the current behavior in this repository. For the original migration boundaries and CI revision history, see [ADR-0001](docs/adr/0001-template-baseline-migration-boundaries.md). For the companion Test Mod, the move to Modding API 3.0.1, and its persistence consequences, see [ADR-0002](docs/adr/0002-test-mod-and-modding-api-3-persistence.md). For local commands, exact snapshots, and unexecuted operations, see the [verification evidence](docs/verification/2026-12-23-test-mod-modding-api-3.md) and the historical [acceptance matrix](docs/verification/acceptance-matrix.md).

## Prerequisites

- Windows with the .NET 10 SDK (`10.0.x`; local verification used SDK `10.0.401`). Both the main Mod and the in-game Test Mod target `net35`; the adjacent xUnit host targets `net48`. The installed SDK drives restore, build, test, format, and pack.
- PowerShell 7 (`pwsh`) for local scripts and the Windows GitHub runners. The commands below run from a repository-root PowerShell prompt.
- Git for source status, CRLF discovery, and release ancestry checks.
- No game installation is needed to restore, build, test, or package. The test project supplies its `net48` reference assemblies through a pinned NuGet package.
- No local `jq` or `curl` installation is needed. Discord delivery is delegated to a version-tagged third-party Action on GitHub's hosted `ubuntu-latest` runner.

## Retained layout and identity

```text
Blasphemous.CustomBackgrounds.sln
Blasphemous.CustomBackgrounds/                  nested net35 Mod project
  Blasphemous.CustomBackgrounds.csproj
  Packaging.targets                              packaging and opt-in deployment
  NuGet.Config                                  BepInEx package source
Blasphemous.CustomBackgrounds.TestMod/          sibling net35 in-game Test Mod
  Blasphemous.CustomBackgrounds.TestMod.csproj
  Main.cs                                        BepInEx entry point and startup marker
  TestMod.cs                                     main-mod fixture registration and per-frame observation hookup
  SeriesApiControls.cs                           operator-only Ctrl/Shift/Alt/function-key calls into the public selection API
  SeriesScenarioControls.cs                      operator-only real death/victory triggers and ordinary test flags
  MainMenuSeriesFixtures.cs                      real menu/loading/death/victory backgrounds and four code-owned fixtures
  MainMenuSeriesObserver.cs                      read-only public-state and availability markers
  ModInfo.cs                                     Test Mod identity constants
  TargetProjectReference.props                   reference to the main Mod project
Blasphemous.CustomBackgrounds.Tests/            adjacent net48 xUnit host (deterministic tests, not the in-game Test Mod)
resources/
  data/Custom Backgrounds/                       tracked runtime resources
  localization/Custom Backgrounds.txt
scripts/check-crlf.ps1                           read-only CRLF check
.github/workflows/
  build.yml                                      Build
  validate-pr.yml                                Validate PR
  release.yml                                    Release
  discord.yml                                    EditorMode-based Discord release notification
NuGet.Config                                     repository-level BepInEx source
.editorconfig                                   full upstream template editor policy
docs/adr/
  0001-template-baseline-migration-boundaries.md
  0002-test-mod-and-modding-api-3-persistence.md
docs/verification/acceptance-matrix.md
docs/verification/2026-12-23-test-mod-modding-api-3.md
```

The main Mod remains `Blasphemous.CustomBackgrounds`, with title/product `Custom Backgrounds`, author/company `NewbieElton`, plugin/assembly output `CustomBackgrounds.dll`, generated Mod ID `Blasphemous.CustomBackgrounds`, and checked-in project version `1.1.0`. Its tracked runtime resources and `net35` target are preserved. Its ordinary package still contains only the main plugin and those resources. The new Test Mod is a separate sibling project and is not included in the main package or its xUnit host.

This revision intentionally changes the main Mod's runtime dependencies and persistence-facing public surface. The baseline decision in ADR-0001 to preserve the then-existing dependencies and public surface remains historical context; ADR-0002 records the user-approved change. The main Mod now references `Blasphemous.ModdingAPI` 3.0.1 and `Blasphemous.CheatConsole` 1.1.0, keeps `Blasphemous.GameLibs` at 4.0.67, and implements `ISlotPersistentMod<SlotSaveData>` in place of the removed `IPersistentMod` interface. Its BepInEx dependency attributes match those runtime versions.

## Companion in-game Test Mod

`Blasphemous.CustomBackgrounds.TestMod` is a separate operator-controlled real-game verification plugin built alongside the main Mod. Its identity is:

| Field | Value |
| --- | --- |
| Project, assembly, namespace, and Mod ID | `Blasphemous.CustomBackgrounds.TestMod` |
| Display name | `Custom Backgrounds Test Mod` |
| Author | `NewbieElton` |
| Version | `0.1.0` |

Its `Main` class is a BepInEx `BaseUnityPlugin` with `[BepInPlugin(ModInfo.ModId, ModInfo.ModName, ModInfo.ModVersion)]` and `[BepInDependency("Blasphemous.ModdingAPI", "3.0.1")]`. `Start` constructs `TestMod : BlasMod` and emits `[STARTUP_READY]`. During service registration the plugin registers two real main-menu fixtures, two real loading fixtures, two real death fixtures, four real victory fixtures, four code-owned series, and read-only observers plus operator-only keyboard controls for the public API and native screen triggers. The plugin supplies no product selection, presentation, persistence, clock, or random rules. The negative-fade victory trigger only invokes the real native entry point and later hides the native root in the external-caller role. It is not loaded by xUnit.

The Test Mod references the main project through `TargetProjectReference.props`, so building the solution builds both plugins. Its own `PackageVerificationMod` target stages both built assemblies and writes `Blasphemous.CustomBackgrounds.TestMod/publish/Blasphemous.CustomBackgrounds.TestMod.zip`. The archive contains exactly `plugins/Blasphemous.CustomBackgrounds.TestMod.dll`, `plugins/CustomBackgrounds.dll`, ten fixture JSON files, and eight PNG assets under `data/Custom Backgrounds Test Mod/` (twenty entries). It excludes the main Mod's resources, localization, config, player fixture profiles, and xUnit host. Staging uses a unique per-build directory under the Test Mod's `obj/package/` build intermediates, and `publish/` receives only the ZIP; there is no expanded Test Mod publish directory.

The [Test Mod operator runbook](Blasphemous.CustomBackgrounds.TestMod/README.md) documents the fixture profiles, main/loading/death/victory API controls, native screen triggers, observation markers, and real-game steps for all four integrated positions. Its markers are supporting observations only; the operator must record actual screens, immediate cleanup, config bytes, persistence across real restarts, and any missed visual check.

## Background series configuration and public API

Authored player configuration can define immutable series and select a non-menu series by stable ID. Built-in IDs are `builtin.random-vanilla`, `builtin.random-mod`, and `builtin.random-all`. Mods can register code-owned definitions into `<BackgroundRegister>` during service registration through the `RegisterBackgroundSeries` extension on their `ModServiceProvider`; such definitions never belong to the player configuration. Each of Loading, Death, and Victory has one native original candidate (`vanilla.loading`, `vanilla.death`, `vanilla.victory`): it is the real candidate for Vanilla Only and the first member of All, while Explicit lists contain only mod background IDs.

```json
{
  "fadeDuration": 0.5,
  "series": [
    {
      "id": "my.loading-pair",
      "name": "My Loading Pair",
      "candidates": "Explicit",
      "explicitCandidates": [ "my_loading_a", "my_loading_b" ],
      "selection": "Random",
      "presentation": "OncePerDisplay"
    }
  ],
  "selections": {
    "loading": "my.loading-pair"
  }
}
```

Series definitions support `Explicit`, `ModOnly`, `VanillaOnly`, and `All` candidate sources plus Random/sequential and Once Per Display/timed fields as implemented by the parser. `selections` recognizes the configurable non-menu positions `loading`, `death`, `victory`, `arcadeIntro`, `arcadeLoading`, and `arcadeDeath`; MainMenu, Loading, Death, and Victory presentation adapters are integrated, while the arcade positions remain pending. Main-menu selection is driven by UI or API and persisted separately from legacy ordinary background choices. For a non-menu position, configuration and API update one newest persisted choice: unchanged raw configuration on restart does not override a newer API set or clear, while a changed or removed configured value replaces the saved choice. API calls never rewrite the authored configuration document.

Callers use the running `CustomBackgrounds` instance (for example `Main.CustomBackgrounds`) and the public types in `Blasphemous.CustomBackgrounds.Series`:

```csharp
using Blasphemous.CustomBackgrounds.Series;

CustomBackgrounds product = Main.CustomBackgrounds;
BackgroundSeriesState before = product.GetBackgroundSeriesState(DisplayPosition.Loading);
bool accepted = product.TrySetBackgroundSeries(DisplayPosition.Loading, "my.loading-pair");
BackgroundSeriesState after = product.GetBackgroundSeriesState(DisplayPosition.Loading);
bool cleared = product.ClearBackgroundSeries(DisplayPosition.Loading);
```

- `GetAvailableBackgroundSeriesEntries(position)` and the main-menu convenience query return only series with a currently nonempty eligible pool, in fixed built-in, registered, then player order. Queries never draw, select, or persist.
- `GetBackgroundSeriesState(position)` reports the effective stable ID or ordinary mode, usability, current activity, the displayed managed candidate ID, and whether that displayed candidate is a native original.
- `TrySetBackgroundSeries(position, seriesId)` accepts only a defined, currently usable series. Success updates the single persisted/displayed choice; asserting the same active series again is idempotent and does not redraw. Rejection (including persistence failure) leaves the effective and persisted choice unchanged.
- `ClearBackgroundSeries(position)` is always accepted unless persistence fails, restores ordinary visuals immediately when visible, and persists ordinary as the newest choice even when already ordinary.

The MainMenu, Loading, Death, and Victory adapters present resolved candidates directly, keep per-position progress independent, and restore ordinary behavior on clear, concealment, teardown, or loss of availability. A usable series owns its display position and suppresses ordinary conditional/automatic backgrounds for that appearance; without a usable series, the legacy active-flag, victory-type, warning, timing, and restore behavior stays in charge. Death layers are inserted into the native death-screen hierarchy and cleaned when the native death coroutine concludes or its widget is disabled/destroyed. Victory layers follow the native full-message root lifetime, including messages whose fade-out is deferred to the caller. Candidate draw progress is runtime-only and resets after a real restart; the stable remembered choice is persisted in the Mod's global save's `backgroundSeries` data alongside the unchanged legacy ordinary fields.

## Ordinary build, package outputs, and tests

From the repository root:

```powershell
dotnet restore .\Blasphemous.CustomBackgrounds.sln
dotnet build .\Blasphemous.CustomBackgrounds.sln -c Release --no-restore -p:DeployToGame=false
dotnet test .\Blasphemous.CustomBackgrounds.sln -c Release --no-build
```

An ordinary Release build of the solution produces both the main Mod package and the companion verification archive:

| Output | Location | Notes |
| --- | --- | --- |
| Expanded Mod package | `publish/CustomBackgrounds/` | The plugin and tracked runtime resources at package-relative paths. |
| Mod archive | `publish/CustomBackgrounds.zip` | ZIP of those relative paths; one archive. |
| Built plugin | `Blasphemous.CustomBackgrounds/bin/Release/CustomBackgrounds.dll` | Also copied into the package as `plugins/CustomBackgrounds.dll`. |
| Built in-game Test Mod plugin | `Blasphemous.CustomBackgrounds.TestMod/bin/Release/Blasphemous.CustomBackgrounds.TestMod.dll` | The independent `net35` verification plugin. It is not part of the main package or the xUnit host. |
| In-game verification archive | `Blasphemous.CustomBackgrounds.TestMod/publish/Blasphemous.CustomBackgrounds.TestMod.zip` | Twenty entries: both plugin DLLs plus ten fixture JSON files and eight PNG assets in `data/Custom Backgrounds Test Mod/`. |
| Ordinary NuGet side output | `Blasphemous.CustomBackgrounds/bin/Release/Blasphemous.CustomBackgrounds.1.1.0.nupkg` | `GeneratePackageOnBuild` remains enabled for ordinary local builds. This is not a GitHub release asset. |

The main expanded package and ZIP each contain exactly 18 files: `plugins/CustomBackgrounds.dll`, `localization/Custom Backgrounds.txt`, and 16 tracked resources under `data/Custom Backgrounds/` (nine JSON files and seven PNG files). Neither includes examples, intermediates, XML documentation side files, the in-game Test Mod or its ZIP, tests, test assemblies, runners, or test-only dependencies. `Blasphemous.CustomBackgrounds/Packaging.targets` lists the runtime resources explicitly; adding a resource requires updating that manifest as well as tracking the file under `resources/`. Packaging restages the expanded output and rebuilds the ZIP, so stale files seeded there do not survive a rebuild.

The ordinary NuGet package is the main library package: the Mod DLL and XML documentation under `lib/net35/`, plus NuGet metadata. It does not include the runtime resources or tests. The Test Mod disables package generation and is marked non-packable, so it contributes no NuGet artifact.

`Blasphemous.CustomBackgrounds.Tests` targets `net48`, uses xUnit, references the real nested Mod project, and is explicitly non-packable. `dotnet test` starts the .NET Framework 4.8 host and runs deterministic tests through the series runtime seam (148 cases after #26). They cover definition/registration validation, selection and availability, exact presentation instructions, ordinary precedence and fallback, global/last-choice reconciliation, legacy save compatibility, failures, per-position state, death/victory original-versus-mod candidate scoping and independent anti-repeat, clearing and dynamic eligibility loss, loading-container hierarchy resolution, native-show deferral and fallback without automatic retry, and immediate cleanup without Unity or Test Mod. Building the solution also compiles and packages the separate in-game Test Mod, but `dotnet test` never launches the game or exercises real native presentation; only an operator-run real game can accept those claims.

## Slot persistence under Modding API 3.0.1

Modding API 3.0.1 no longer contains the `IPersistentMod` contract used by the previous 2.4.1 dependency. The main Mod therefore implements the newer `ISlotPersistentMod<SlotSaveData>`:

- `SaveSlot()` returns a new project-owned `SlotSaveData`, populated with the current Mod map marks from `ModMapManager.GetCurrentMapMarksSaveData()`.
- `LoadSlot(SlotSaveData slotData)` copies `slotData.modMapMarks` into a new list and passes it to `ModMapManager.LoadMapMarksSaveData(...)`. `ResetSlot()` calls `ModMapManager.ClearAllMapMarks()`.
- `Blasphemous.CustomBackgrounds.Persistence.SlotSaveData` now derives from the framework's abstract `Blasphemous.ModdingAPI.Persistence.SlotSaveData` and carries the public `List<ModMapMarkSaveData> modMapMarks`, initialized to an empty list. The old custom `SaveData` base, constructor, and `PersistentID` member are gone.

This is a storage-contract change, not merely a rename. The 2.4.1 interface invoked a Mod's `SaveGame`, `LoadGame`, and `ResetGame` methods around data handed to the game's native persistence. In 3.0.1 the framework serializes the payload returned through `SaveSlot` itself in its dedicated modded slot save. No conversion bridge from the earlier native payload layout to that storage was added in this revision. Compatibility with slots written through the old API is therefore unverified and not promised; retain or back up existing saves before testing a migration. The real-game check in this revision proved startup loading only, not a save/load/reset round trip.

The main Mod's existing manual global data is separate and was not moved to `IGlobalPersistentMod`. `Blasphemous.CustomBackgrounds.Persistence.GlobalSaveData` is still the Mod's own class, and `BackgroundSaveData.json` is still read and written by the Mod under `content/Custom Backgrounds/` with the legacy `currentModMainMenuBg` and `unlockedBackgrounds` fields plus the added `backgroundSeries` managed-choice data. The `GlobalSaveData` and `SlotSaveData` aliases in `CustomBackgrounds.cs` only resolve the name collision with the framework types. Legacy saves without `backgroundSeries` load as ordinary series mode while preserving legacy fields. Earlier verification observed main-Mod behavior rewriting unknown names to an empty selection and no unlocks; that is why profile backups remain material and is not evidence of slot-save migration.

## Formatting and read-only checks

Restore, then run the same verification commands used by the validation workflows:

```powershell
dotnet restore .\Blasphemous.CustomBackgrounds.sln
.\scripts\check-crlf.ps1
dotnet format .\Blasphemous.CustomBackgrounds.sln whitespace --verify-no-changes
dotnet format .\Blasphemous.CustomBackgrounds.sln style --severity warn --verify-no-changes
```

- `.editorconfig` is the complete upstream template dev-branch file, retained byte-for-byte. It enables the root policy, four-space indentation and other whitespace conventions, CRLF line endings for C# with a final newline, and the upstream .NET formatting, style, and naming rules. The original alignment required no C# source edits; the later Test Mod and persistence code also passes both format gates without changing that policy. The exact upstream bytes include some trailing spaces in naming-rule entries; they were deliberately not trimmed.
- `.gitattributes` is unchanged. It retains `* text=auto` and `*.cs text eol=crlf`.
- `scripts/check-crlf.ps1` is also the upstream file byte-for-byte. It reads every tracked `*.cs` file returned by `git ls-files`, detects either bare LF or bare CR, prints offending paths under `Non-CRLF tracked C# files:` and exits 1 on a violation, and exits 0 with `All tracked C# files use CRLF.` on success. It never writes files.
- Both `dotnet format` commands use `--verify-no-changes`. They fail if formatting or warning-level style changes are needed instead of rewriting the checkout. The validation workflows do not pass `--no-restore` to these commands; each formatting job restores in its own preceding step.

The root `NuGet.Config` and the nested Mod `NuGet.Config` register the same HTTPS BepInEx package source, so a clean Windows runner can restore both Mod projects, the xUnit host, and their transitive dependencies.

## Explicit deployment to a game directory

Deployment is opt-in. `DeployToGame` is disabled when unset or `false`; in that state `DevFolder` is neither validated nor touched, even when supplied. Packaging still creates the local `publish/` outputs. No hard-coded game path is present.

To deploy, explicitly enable it and supply an existing destination directory. Use a disposable directory for experiments, and back up a real game directory before using this command:

```powershell
# Example only: replace the path with the directory that should receive the files.
dotnet build .\Blasphemous.CustomBackgrounds.sln -c Release --no-restore `
  -p:DeployToGame=true -p:DevFolder=C:\path\to\existing\destination
```

- With `DeployToGame=true`, `DevFolder` must be nonblank and name an existing directory. A blank, missing, or regular-file destination fails the build with `DeployToGame is enabled, but DevFolder must name an existing directory. No deployment was attempted.` and writes nothing to that destination.
- Packaging runs before deployment. An invalid deployment request can therefore fail after `publish/CustomBackgrounds/` and `publish/CustomBackgrounds.zip` have been generated or overwritten, while the overall command still fails.
- For a valid destination, every package file is copied to its matching relative path. Existing matching files are overwritten with package content; missing package files are added.
- Deployment is additive, not a mirror. Unrelated files, unrelated directories, and stale package-like files are preserved. Stale files are not removed automatically and may still affect the game.
- A write failure fails the overall build, but copying is in place and not transactional. Files copied before the failure are not rolled back, so a failed command can leave a partially deployed directory. There is no automatic cleanup.

`DeployToGame` belongs only to the main Mod's `Packaging.targets`. It deploys that main package and does not install the in-game Test Mod or extract its archive. The Test Mod is still built and archived by the solution build, but it has no separate `DeployToGame` target. Use the two-DLL Test Mod archive with a managed game-profile workflow that can back up existing target-owned files, track the new plugins it installs, stop the process, remove only those new files, and report any remaining runtime changes. Neither a successful build nor a copied ZIP is evidence that the game loaded the probe; the observed run and its cleanup are recorded in the [verification evidence](docs/verification/2026-12-23-test-mod-modding-api-3.md).

## Validation and release workflows

`build.yml`, `validate-pr.yml`, and `release.yml` follow the reviewed template structure and names, with repository paths adapted to the nested `Blasphemous.CustomBackgrounds` project. `discord.yml` instead follows the [EditorMode dev Discord workflow at `e3c10ca`](https://github.com/EltonZhang777/Blasphemous.EditorMode/blob/e3c10ca591ee58c5cb8332a2efc2b69c2d26369c/.github/workflows/discord.yml) byte-for-byte. The superseded `validate-push.yml`, `discord-release.yml`, `scripts/ci-release/`, and `scripts/ci-notify/` implementations are no longer present.

| Workflow file | Workflow name | Trigger | Jobs and purpose |
| --- | --- | --- | --- |
| `build.yml` | `Build` | `push` to `main` only | One read-only `validate` job on `windows-latest`. |
| `validate-pr.yml` | `Validate PR` | `pull_request` types `opened`, `synchronize`, `reopened` only | Two independent read-only jobs on `windows-latest`: `build-and-test` and `formatting`. No branch, path, or draft filter. |
| `release.yml` | `Release` | Tag `push` matching `v[0-9]*` or `[0-9]*` only | One `release` job on `windows-latest` that builds, prepares a draft GitHub release, and optionally publishes NuGet. |
| `discord.yml` | Not declared | `release` activity of type `published` only | One conditional `discord` job on `ubuntu-latest` that fails when the webhook secret is empty and otherwise delegates to `step-security/github-releases-to-discord@v1.20.0`. |

### Build and pull-request validation

`Build` and `Validate PR` declare workflow-level `permissions: contents: read`, no secrets, and no write access. They use official `actions/checkout@v7`, `actions/setup-dotnet@v6` with `dotnet-version: 10.0.x`, and `pwsh` as the default shell for `run` steps. Their `Resolve Projects` step requires exactly one root `*.sln` file and exactly one `*.csproj` under `Blasphemous.CustomBackgrounds/`, then exports the solution path.

- **`Build`:** the single `validate` job runs, in order: checkout, setup .NET, resolve projects, check CRLF, `dotnet restore $env:SOLUTION`, Release build with `--no-restore -p:DeployToGame=false`, `dotnet test $env:SOLUTION -c Release --no-build`, `dotnet format $env:SOLUTION whitespace --verify-no-changes`, and `dotnet format $env:SOLUTION style --severity warn --verify-no-changes`. It has no secrets or publishing steps. The `push` trigger names only `main`; it is a push-to-main validation workflow, not a replacement release workflow.
- **`Validate PR` — `build-and-test`:** checkout, setup .NET, resolve projects, restore, build Release with `-p:DeployToGame=false`, and test Release with `--no-build`. The test step intentionally does not pass `--no-restore`; the preceding restore provides assets on the same runner.
- **`Validate PR` — `formatting`:** checkout, setup .NET, resolve projects, check CRLF, restore, then verify whitespace and warning-level style. The format steps do not pass `--no-restore`; restore is an explicit earlier step in this independent job. No step rewrites source files.

The two `Validate PR` jobs have no `needs` relationship. Each runs on its own fresh `windows-latest` runner, and either failing is reported as a failing check. The workflow uses `pull_request`, not `pull_request_target`. Because it has no branch, path, or draft filters, it is triggered for pull requests targeting any branch, including drafts, for the three listed activity types. It does not add triggers for edited bodies or ready-for-review transitions.

### Tag validation, ancestry, and version-derived build

`.github/workflows/release.yml` replaces the former PowerShell release helpers with the upstream inline steps. Its workflow-level permissions are read-only `contents`; the `release` job alone has `contents: write` and `id-token: write`. It uses `actions/checkout@v7` with `fetch-depth: 0`, `actions/setup-dotnet@v6` with `10.0.x`, and `NuGet/login@v1`. There is no concurrency group, custom action, external helper module, preflight NuGet HTTP availability query, or cleanup/rollback step.

1. **Trigger and tag format.** The workflow is triggered only by a pushed tag matching `v[0-9]*` or `[0-9]*`. A triggered tag must match an inline SemVer 2.0.0 expression accepting stable, prerelease, and build-metadata forms with an optional single lowercase leading `v`. Failure throws `Tag '<tag>' is not valid SemVer 2.0.0.` Tags outside the workflow's patterns do not start a run. The derived version removes only one leading lowercase `v`; prerelease presence is recorded from the SemVer expression. Both values are exported to later steps as `VERSION` and `PRERELEASE`.
2. **Ancestry.** The inline step runs `git fetch --no-tags origin main`, requires that command to succeed, then runs `git merge-base --is-ancestor $env:GITHUB_SHA origin/main`. A tagged commit that is not reachable from `origin/main` fails. It need not be the current tip of `main`. This checks ancestry of `main`, not `dev`.
3. **Project resolution and restore.** Exactly one root solution and one project directly under `Blasphemous.CustomBackgrounds/` must be found. The solution is restored with `dotnet restore $env:SOLUTION`.
4. **Release build, test, and pack.** The steps run `dotnet build $env:SOLUTION -c Release --no-restore -p:Version=$env:VERSION -p:GeneratePackageOnBuild=false -p:DeployToGame=false`, then `dotnet test $env:SOLUTION -c Release --no-build`, then `dotnet pack $env:MOD_PROJECT -c Release --no-build --output publish/nuget -p:PackageVersion=$env:VERSION`. The build's `Version` and the pack's `PackageVersion` are tag-derived; the checked-in project version stays `1.1.0`. Prerelease tags follow this same build and pack path.

The tag-derived version is supplied to the tools as written above. The SDK performs its normal SemVer normalization for assembly/package identity, so build metadata and prerelease labels need not appear identically on every surface. The workflow does not perform an additional normalization or collision check.

### Draft release preparation

`Read Mod Identity` reads `Title` and `TargetName` from the Mod project XML, requires both to be nonblank, and exports them as `MOD_TITLE` and `MOD_TARGET_NAME`. For this repository they are `Custom Backgrounds` and `CustomBackgrounds`. `Require Release Artifacts` requires `publish/CustomBackgrounds.zip` to exist and exactly one `*.nupkg` under `publish/nuget`; it exports their paths. It checks presence and the single-package count, not package contents, hashes, or a feed against the version.

`Create Or Update Draft Release` is inline `gh` automation with `GH_TOKEN` supplied only to that step from `github.token`:

- The release title is `$MOD_TITLE $VERSION`, for example `Custom Backgrounds 2.1.0+build.005`; no leading `v` is included in that displayed version.
- It queries `gh release view $GITHUB_REF_NAME --json isDraft --jq '.isDraft' 2>$null`. If the command exits 0 and the trimmed result is not `true`, the workflow throws `Release <tag> is already published; refusing to modify it.` and does not edit the release or reach NuGet publishing.
- If the view exits 0 and the result is `true`, the workflow runs `gh release edit <tag> --draft --title <title> --notes 'Draft release for tag.'`. If the view exits nonzero, it treats that as no existing release and runs `gh release create <tag> --draft --title <title> --notes 'Draft release for tag.'`. The view command's exit status is the only distinction used; its stderr is suppressed and view errors are not separately classified.
- When `PRERELEASE` is `true`, either command also receives `--prerelease`. The workflow never invokes a publish operation, passes no explicit flag to clear an existing draft's prerelease marking, and leaves final publication to a maintainer. A nonzero create/edit command fails the step with `Could not create or update the draft release.`
- It uploads only the Mod ZIP with `gh release upload $GITHUB_REF_NAME $env:ZIP_PATH --clobber` and fails with `Could not upload the release zip.` on a nonzero exit. The CLI's `--clobber` requests replacement of an existing asset with that name. The workflow adds no atomic replacement, backup, or rollback around it; a failed upload is not restored by this workflow. Existing assets other than the uploaded name are not enumerated, reported, or deleted. The `.nupkg` is built for NuGet distribution only and is never attached to the GitHub release.
- The draft is not read back after writing. There is no cleanup on a later failure. A created or updated draft remains for manual inspection and may be incomplete; it is not automatically safe to publish. The workflow never deletes a draft and never creates a backup copy.

### Optional NuGet trusted publishing

NuGet publication uses OIDC rather than a stored API-key secret. To enable it, configure the nuget.org trusted-publishing policy for package `Blasphemous.CustomBackgrounds`, this repository, and workflow `release.yml`, then configure the repository secret `NUGET_USERNAME` with the nuget.org account username. `NUGET_USERNAME` is exposed as workflow-level environment from `secrets.NUGET_USERNAME`; a missing secret resolves to an empty string.

After the draft upload step has succeeded, the release workflow runs the NuGet steps in order:

- **Username empty:** `Warn Missing NuGet Username` runs when `env.NUGET_USERNAME == ''` and emits `NUGET_USERNAME is not set; skipping NuGet login and push.` as a warning. Login and push are both skipped by their `if` conditions. The draft preparation result stands and the job succeeds; the packed `.nupkg` is left only in the workspace, not published and not attached to GitHub. Only the empty string is treated as absent; a whitespace-only value is nonempty.
- **Username configured:** the `NuGet Login` step (`NuGet/login@v1`, id `nuget-login`) runs with the username and the job's `id-token: write` permission. The next step receives the login output in `NUGET_API_KEY` and runs `dotnet nuget push $env:NUPKG_PATH --api-key $env:NUGET_API_KEY --source https://api.nuget.org/v3/index.json --skip-duplicate`.
- **Duplicates and failures:** there is no workflow-level query of nuget.org before login. The workflow relies on the .NET CLI's `--skip-duplicate` behavior for an already-occupied package version and adds no custom warning, identity normalization check, occupied-version classifier, or content comparison. It also has no custom output redaction. A login or push failure is not converted into a success by this workflow. Because NuGet publication follows draft preparation, a configured successful push makes the package public immediately even though the GitHub release remains a draft. A later failure leaves the already-created or updated draft in place without rollback or cleanup.

### Discord notification for published stable releases

`.github/workflows/discord.yml` follows the [EditorMode dev workflow](https://github.com/EltonZhang777/Blasphemous.EditorMode/blob/e3c10ca591ee58c5cb8332a2efc2b69c2d26369c/.github/workflows/discord.yml) byte-for-byte. It is independent of the release workflow, declares no workflow `name` or workflow-level `permissions`, has no checkout step, and contains one job named `discord` on `ubuntu-latest` with job-scoped `permissions: contents: read`. It is triggered only by `release` activity of type `published`. The job condition is `${{ !github.event.release.draft && !github.event.release.prerelease }}`; draft and prerelease activity skips the job entirely. Every stable release is eligible, including `0.x`; there is no major-version threshold.

The job has two steps:

- **Missing or empty webhook:** `Require Discord webhook URL` exposes `secrets.WEBHOOK_URL` as the step environment variable `WEBHOOK_URL`. Its Bash guard tests `[[ -z "$WEBHOOK_URL" ]]`, emits `::error::WEBHOOK_URL is not configured.`, and exits 1. An eligible release with a missing or empty secret therefore fails before the notification Action runs. Only the empty string takes this failure branch; whitespace is nonempty. Ineligible releases skip the whole job, including this guard.
- **Configured webhook:** `Notify Discord` uses `step-security/github-releases-to-discord@v1.20.0` with `webhook_url: ${{ secrets.WEBHOOK_URL }}` and `footer_timestamp: true`. The workflow contains no inline `jq`, `curl`, release-name, or release-URL delivery step. The Action formats the published release as a Discord embed and sends it to the supplied webhook; footer timestamp display is enabled. Any retry, mention, link-processing, or error behavior belongs to that Action rather than a policy implemented in this workflow.

At review on 2026-12-23, the requested `v1.20.0` release tag resolved to Action commit `b8f516f4513a75062eab69d0a27b0924dddd7139`. Its `action.yml` declares `webhook_url` as required, `footer_timestamp` as optional, and a Node 24 runtime executing `dist/index.js`. The workflow references the release tag as requested rather than pinning the commit SHA. The third-party Action executes on the runner and receives the webhook secret as an input; use only a trusted Action source and never commit a real webhook value to the repository.

## Verification snapshot and limits

The [acceptance matrix](docs/verification/acceptance-matrix.md) records the exact snapshots and observed local and hosted results for the earlier CI-alignment revision. The initial CI-alignment commit `f5559efdfbe34a2c496b85508c6e1ea04313091d` passed the raw-upstream comparison and YAML/PowerShell static checks, the CRLF gate, restore, Release build with 60 warnings and 0 errors, the intentionally empty test host, and both format verification commands. The later Discord revision `9d3bb7f1f4b36174193d21511bb21a068b6b44fe` changes only `discord.yml` and matches the referenced EditorMode file byte-for-byte.

Those historical local results apply only to their stated snapshots. They do not claim a hosted pass for an unobserved commit/event and do not claim any real tag push, GitHub release creation/edit/upload, NuGet OIDC authentication or publication, Discord HTTP delivery, missing-webhook behavior in a hosted release job, or `Build` run on `main`. Hosted pull-request evidence is recorded only from an actual run at its exact head and proves only that event; a `pull_request` run does not execute the `release`-triggered Discord workflow.

### Test Mod revision evidence

The [Test Mod and Modding API 3.0.1 verification record](docs/verification/2026-12-23-test-mod-modding-api-3.md) covers the current change on its uncommitted `feat/custom-backgrounds-test-mod` worktree, based on `c73ed13cb0390832a6e9a013ed09dc8a55458401`. Restore was already up to date; a full Release rebuild exited 0 with 58 warnings and 0 errors. The xUnit host exited 0 with zero discovered tests, and both format verification commands and the tracked-file CRLF check exited 0. The final artifacts were the main ZIP with 18 entries and the Test Mod ZIP with exactly the two built plugin assemblies described above. Exact sizes and SHA-256 hashes are in the verification record.

One real-game profile launch was performed through the modding-helper workflow after backing up 19 existing target-owned files and recording a 569-file profile baseline. The helper reported both plugins deployed, the game launched, and startup state `mod_loaded`. The BepInEx log records `Loading [Custom Backgrounds Test Mod 0.1.0]`, registration of `Blasphemous.CustomBackgrounds.TestMod (0.1.0)`, and the probe's single `STARTUP_READY` line; it also records the main `CustomBackgrounds` Mod registering. The logs contain unrelated warnings and errors from other installed components, so this is not a claim that every log line is clean.

After the process exited, the helper removed exactly the two newly created plugin DLLs. The main Mod had rewritten the backed-up `BackgroundSaveData.json` to an empty selection and empty unlock list; restoring that target-owned file brought all 19 backed-up files back to matching SHA-256 hashes. The post-run profile comparison had the same 569 files, with zero additions or deletions and three changed BepInEx runtime artifacts: `cache/chainloader_typeloader.dat`, `cache/harmony_interop_cache.dat`, and `LogOutput.log`. Those runtime changes and the overwritten external Unity player log were left in place and are documented, not rolled back. This was a startup-loading check only: it did not exercise background selection, gameplay, commands, slot-save round trips, or migration of old persistence data. No commit, push, hosted workflow run for this revision, release, NuGet publication, or Discord delivery was performed.
