# Blasphemous.CustomBackgrounds

Custom Backgrounds is a nested `net35` Blasphemous Mod with self-contained packaging, explicit opt-in game deployment, an intentionally empty `net48` xUnit host, and GitHub Actions for validation, tag-driven draft releases, optional NuGet trusted publishing, and Discord release notifications that require a configured `WEBHOOK_URL`.

The repository retains its nested product layout and identity. Its CI and editor settings align with the reviewed [Blasphemous.LevelFrameworkExtended PR #135](https://github.com/EltonZhang777/Blasphemous.LevelFrameworkExtended/pull/135/changes), except that Discord publication follows `Blasphemous.EditorMode` as described below. This README describes the behavior in this repository. For the migration boundaries and CI revision history, see the [ADR](docs/adr/0001-template-baseline-migration-boundaries.md). For local commands, exact snapshots, and unexecuted operations, see the [verification matrix](docs/verification/acceptance-matrix.md).

## Prerequisites

- Windows with the .NET 10 SDK (`10.0.x`; local verification used SDK `10.0.401`). The Mod still targets `net35`, the adjacent test host targets `net48`, and the installed SDK drives restore, build, test, format, and pack.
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
Blasphemous.CustomBackgrounds.Tests/            adjacent net48 xUnit host (intentionally empty)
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
docs/adr/0001-template-baseline-migration-boundaries.md
docs/verification/acceptance-matrix.md
```

The Mod remains `Blasphemous.CustomBackgrounds`, with title/product `Custom Backgrounds`, author/company `NewbieElton`, plugin/assembly output `CustomBackgrounds.dll`, generated Mod ID `Blasphemous.CustomBackgrounds`, and checked-in project version `1.1.0`. Its dependencies, public surface, runtime resources, and `net35` target are preserved. The test project remains a sibling of the Mod directory.

## Ordinary build, package outputs, and tests

From the repository root:

```powershell
dotnet restore .\Blasphemous.CustomBackgrounds.sln
dotnet build .\Blasphemous.CustomBackgrounds.sln -c Release --no-restore -p:DeployToGame=false
dotnet test .\Blasphemous.CustomBackgrounds.sln -c Release --no-build
```

The ordinary build still produces:

| Output | Location | Notes |
| --- | --- | --- |
| Expanded Mod package | `publish/CustomBackgrounds/` | The plugin and tracked runtime resources at package-relative paths. |
| Mod archive | `publish/CustomBackgrounds.zip` | ZIP of those relative paths; one archive. |
| Built plugin | `Blasphemous.CustomBackgrounds/bin/Release/CustomBackgrounds.dll` | Also copied into the package as `plugins/CustomBackgrounds.dll`. |
| Ordinary NuGet side output | `Blasphemous.CustomBackgrounds/bin/Release/Blasphemous.CustomBackgrounds.1.1.0.nupkg` | `GeneratePackageOnBuild` remains enabled for ordinary local builds. This is not a GitHub release asset. |

The expanded package and ZIP each contain exactly 18 files: `plugins/CustomBackgrounds.dll`, `localization/Custom Backgrounds.txt`, and 16 tracked resources under `data/Custom Backgrounds/` (nine JSON files and seven PNG files). The package does not contain examples, intermediates, XML documentation side files, tests, test assemblies, runners, or test-only dependencies. `Blasphemous.CustomBackgrounds/Packaging.targets` lists the runtime resources explicitly; adding a resource requires updating that manifest as well as tracking the file under `resources/`. Packaging restages the expanded output and rebuilds the ZIP, so stale files seeded there do not survive a rebuild.

The ordinary NuGet package is the library package: the Mod DLL and XML documentation under `lib/net35/`, plus NuGet metadata. It does not include the runtime resources or tests.

`Blasphemous.CustomBackgrounds.Tests` targets `net48`, uses xUnit, references the real nested Mod project, and is explicitly non-packable. `dotnet test` starts the .NET Framework 4.8 host and exits successfully with **zero discovered product tests**. `No test is available` is the expected output. The empty suite checks that restore, build, project reference, and host startup work; it claims no product behavior coverage.

## Formatting and read-only checks

Restore, then run the same verification commands used by the validation workflows:

```powershell
dotnet restore .\Blasphemous.CustomBackgrounds.sln
.\scripts\check-crlf.ps1
dotnet format .\Blasphemous.CustomBackgrounds.sln whitespace --verify-no-changes
dotnet format .\Blasphemous.CustomBackgrounds.sln style --severity warn --verify-no-changes
```

- `.editorconfig` is the complete upstream template dev-branch file, retained byte-for-byte. It enables the root policy, four-space indentation and other whitespace conventions, CRLF line endings for C# with a final newline, and the upstream .NET formatting, style, and naming rules. Applying it required no C# source edits: both format gates pass on the existing code. The exact upstream bytes include some trailing spaces in naming-rule entries; they were deliberately not trimmed.
- `.gitattributes` is unchanged. It retains `* text=auto` and `*.cs text eol=crlf`.
- `scripts/check-crlf.ps1` is also the upstream file byte-for-byte. It reads every tracked `*.cs` file returned by `git ls-files`, detects either bare LF or bare CR, prints offending paths under `Non-CRLF tracked C# files:` and exits 1 on a violation, and exits 0 with `All tracked C# files use CRLF.` on success. It never writes files.
- Both `dotnet format` commands use `--verify-no-changes`. They fail if formatting or warning-level style changes are needed instead of rewriting the checkout. The validation workflows do not pass `--no-restore` to these commands; each formatting job restores in its own preceding step.

The root `NuGet.Config` and the nested Mod `NuGet.Config` register the same HTTPS BepInEx package source, so a clean Windows runner can restore both the empty test host and its transitive Mod dependencies.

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

The [acceptance matrix](docs/verification/acceptance-matrix.md) records the exact snapshots and observed local and hosted results. The initial CI-alignment commit `f5559efdfbe34a2c496b85508c6e1ea04313091d` passed the raw-upstream comparison and YAML/PowerShell static checks, the CRLF gate, restore, Release build with 60 warnings and 0 errors, the intentionally empty test host, and both format verification commands. The later Discord revision `9d3bb7f1f4b36174193d21511bb21a068b6b44fe` changes only `discord.yml` and matches the referenced EditorMode file byte-for-byte.

Those are local results on their stated snapshots. They do not claim a hosted pass for an unobserved commit/event and do not claim any real tag push, GitHub release creation/edit/upload, NuGet OIDC authentication or publication, Discord HTTP delivery, missing-webhook behavior in a hosted release job, deployment to a real game directory, or `Build` run on `main`. Those external operations were not run and remain `NOT RUN`. Hosted pull-request evidence is recorded only from an actual run at its exact head and proves only that event; a `pull_request` run does not execute the `release`-triggered Discord workflow.
