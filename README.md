# Blasphemous.CustomBackgrounds

Custom Backgrounds is a nested `net35` Blasphemous Mod project with a small, tag-driven maintenance baseline: self-contained packaging, explicit opt-in game deployment, an empty `net48` xUnit test host, read-only validation workflows, draft GitHub releases, optional NuGet trusted publishing, and optional Discord release notifications.

This README describes the implemented behavior in this repository. For the decisions behind it, see the [migration ADR](docs/adr/0001-template-baseline-migration-boundaries.md). For the criteria-to-evidence map and the exact tested commit, see the [acceptance matrix](docs/verification/acceptance-matrix.md).

## Prerequisites

- Windows with the .NET 10 SDK (`10.0.x`; local verification used SDK `10.0.401`). The existing Mod still targets `net35`, and the adjacent test host targets `net48`; the installed SDK drives restore, build, test, format, and pack.
- PowerShell for the repository scripts. Use PowerShell 7 (`pwsh`) as on the Windows GitHub runners; the commands below work from a repository-root prompt.
- Git for status checks, CRLF discovery, archive copies, and the release ancestry check.
- No game installation is required to build, test, or package. The `net48` reference assemblies are supplied by the pinned NuGet package in the test project.

## Retained layout and identity

The migration keeps the existing nested Mod project in place rather than flattening the repository:

```text
Blasphemous.CustomBackgrounds.sln
Blasphemous.CustomBackgrounds/                  nested net35 Mod project
  Blasphemous.CustomBackgrounds.csproj
  Packaging.targets                              shared packaging and opt-in deployment
Blasphemous.CustomBackgrounds.Tests/            adjacent net48 xUnit host (intentionally empty)
resources/
  data/Custom Backgrounds/                       tracked runtime resources
  localization/Custom Backgrounds.txt
scripts/check-crlf.ps1
scripts/ci-release/                              release validation, build, draft, and NuGet helpers
scripts/ci-notify/Notify-DiscordRelease.ps1
.github/workflows/                               validation, release, and Discord workflows
docs/adr/0001-template-baseline-migration-boundaries.md
docs/verification/acceptance-matrix.md
```

The Mod remains `Blasphemous.CustomBackgrounds`, with title/product `Custom Backgrounds`, author/company `NewbieElton`, plugin/assembly output `CustomBackgrounds.dll`, generated Mod ID `Blasphemous.CustomBackgrounds`, and checked-in project version `1.1.0`. Its existing package dependencies, public surface, runtime resources, and `net35` target are preserved. The test project is a sibling of the Mod directory, not a flattened replacement for it.

## Ordinary build, package outputs, and tests

From the repository root:

```powershell
dotnet restore .\Blasphemous.CustomBackgrounds.sln --force-evaluate
dotnet build .\Blasphemous.CustomBackgrounds.sln -c Release --no-restore -p:DeployToGame=false
dotnet test .\Blasphemous.CustomBackgrounds.sln -c Release --no-build --no-restore
```

The solution and project entry points both invoke the shared packaging target. A successful ordinary build produces:

| Output | Location | Notes |
| --- | --- | --- |
| Expanded Mod package | `publish/CustomBackgrounds/` | Directory containing the plugin and runtime resources at their package-relative paths. |
| Mod archive | `publish/CustomBackgrounds.zip` | ZIP of those same relative paths; exactly one archive. |
| Built plugin | `Blasphemous.CustomBackgrounds/bin/Release/CustomBackgrounds.dll` | Also copied into the package as `plugins/CustomBackgrounds.dll`. |
| Ordinary NuGet side output | `Blasphemous.CustomBackgrounds/bin/Release/Blasphemous.CustomBackgrounds.1.1.0.nupkg` | `GeneratePackageOnBuild` remains enabled for ordinary builds. This is not a GitHub release asset. |

The expanded package and ZIP each contain exactly **18 files**:

- `plugins/CustomBackgrounds.dll` (1 file).
- `localization/Custom Backgrounds.txt` (1 file).
- Under `data/Custom Backgrounds/` (16 tracked runtime resources): the JSON files `test_background_animated.json`, `test_background_static.json`, `test_death.json`, `test_death_demake.json`, `test_loading.json`, `test_minigame_intro.json`, `test_mod_map_mark.json`, `test_victory_final_boss.json`, and `test_victory_regular_boss.json`; and the PNG files `git_gud.png`, `test_animation.png`, `test_minigame_intro.png`, `test_mod_map_mark.png`, `test_static.png`, `test_victory_final_boss.png`, and `test_victory_regular_boss.png`.

The package does not include examples, build intermediates, XML documentation side files, tests, test assemblies, xUnit or other runner files, or test-only dependencies. Packaging starts from fresh staging and rebuilds `publish/CustomBackgrounds/` and the ZIP, so seeded stale files in those output locations do not survive a rebuild or enter the archive. Resources are listed explicitly by `_ModRuntimeResource` items in `Blasphemous.CustomBackgrounds/Packaging.targets`; adding a runtime resource requires updating that manifest as well as tracking the file under `resources/`.

The ordinary NuGet package is the Mod library package: it contains the DLL and XML documentation under `lib/net35/` plus NuGet package metadata. It does not contain the Mod runtime resources, test project, test assemblies, runners, or test dependencies.

The adjacent project `Blasphemous.CustomBackgrounds.Tests` targets `net48`, uses xUnit, directly references the real nested Mod project, and is explicitly non-packable. `dotnet test` starts the .NET Framework 4.8 test host and exits successfully with **zero discovered product tests**; the message `No test is available` is expected. The suite is intentionally empty and proves only that restore/build/reference/host startup works. It claims no behavioral coverage, and there are no product tests or template metadata assertions in this baseline.

## Formatting and read-only checks

Restore first, then run the same verification-only commands used by validation:

```powershell
.\scripts\check-crlf.ps1
dotnet format .\Blasphemous.CustomBackgrounds.sln whitespace --no-restore --verify-no-changes
dotnet format .\Blasphemous.CustomBackgrounds.sln style --no-restore --severity warn --verify-no-changes
```

- `check-crlf.ps1` examines every tracked `*.cs` file with `git ls-files`, rejects bare LF and bare CR, reports every invalid file, exits nonzero on any violation, and never edits files. A successful check reports the tracked file count and `All tracked C# files use CRLF.`
- The whitespace and warning-level style commands use `--verify-no-changes`; a proposed change fails the command instead of rewriting the checkout.
- `.gitattributes` keeps `* text=auto` and adds CRLF checkout for `*.cs`. `.editorconfig` contains only the minimal root/C# CRLF and final-newline settings needed for these gates, not a broad template style policy. Tracked C# migration edits are mechanical: line endings are normalized to CRLF as required by the gates, and nine files gain their previously missing final newline. There are no behavior or public API changes.

## Explicit deployment to a game directory

Deployment is opt-in. `DeployToGame` is disabled when unset or `false`; in that state `DevFolder` is neither validated nor touched, even when supplied. Packaging still creates the local `publish/` outputs. No hard-coded game path remains.

To deploy, explicitly enable it and supply an existing destination directory. Use a disposable directory for experiments, and back up a real game directory before using this command:

```powershell
# Example only: replace the path with the directory that should receive the files.
dotnet build .\Blasphemous.CustomBackgrounds.sln -c Release --no-restore `
  -p:DeployToGame=true -p:DevFolder=C:\path\to\existing\destination
```

- With `DeployToGame=true`, `DevFolder` must be nonblank and name an existing directory. A blank, missing, or regular-file destination fails the overall command with `DeployToGame is enabled, but DevFolder must name an existing directory. No deployment was attempted.` and no files are written to that destination.
- Packaging runs before the deployment target. An invalid deployment request can therefore fail **after** `publish/CustomBackgrounds/` and `publish/CustomBackgrounds.zip` have already been generated or overwritten. The command still exits unsuccessfully.
- For a valid destination, every package file is copied to its matching relative path. Existing matching files are overwritten with the package content, and missing package files are added.
- Deployment is additive, not a mirror. Unrelated files, unrelated directories, and stale package-like files are preserved. Stale files are not removed automatically and may still affect the game; clean a destination deliberately when stale content is unwanted.
- A real write failure fails the overall build, but copying is in place and is not transactional. Files copied before the failure are not rolled back; a failed command can leave a partially deployed destination. The same additive rule means no automatic cleanup or rollback is promised after any failure.

## Validation workflows

Two read-only GitHub Actions workflows cover repository validation:

| Workflow | Trigger | Scope |
| --- | --- | --- |
| `.github/workflows/validate-push.yml` | `push` | Branches: `main` only. |
| `.github/workflows/validate-pr.yml` | `pull_request` | Types: `opened`, `synchronize`, `reopened` only. No target-branch, path, or ignored-file filters, so pull requests for every target branch, including drafts, are covered. |

Neither workflow uses `pull_request_target`, secrets, write permissions, deployment, caches, artifacts, or publishing. Both use `windows-latest`, the official pinned checkout/setup actions, .NET `10.0.x`, and read-only `contents` permissions. Each contains two independent jobs with no `needs` edge:

- `build-and-test`: restores the solution, builds Release with `-p:DeployToGame=false`, then runs `dotnet test` Release with `--no-build`/`--no-restore`.
- `formatting`: runs `scripts/check-crlf.ps1`, restores, verifies whitespace with `dotnet format whitespace ... --verify-no-changes`, then verifies style with `dotnet format style ... --severity warn --verify-no-changes`. It does not rewrite files.

The repository-level `NuGet.Config` registers the BepInEx HTTPS package source for solution-level restore, so the adjacent test project also resolves its transitive Mod dependencies on a clean runner. The nested Mod keeps its existing `NuGet.Config` with the same source. Restore from either directory exits successfully with one enabled BepInEx source; an isolated restore with fresh package, HTTP, and plugin caches also restores both projects.

Hosted results are reported only from an actual run. PR [#15](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/pull/15) first triggered `Validate Pull Request` at `a66793f`: both jobs reached `Restore` and failed because `BepInEx.Core` was unavailable to the test project on the clean runner. Adding the root package-source configuration fixed that failure. Run [51073910210](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51073910210) at `aa0ffa826c5a2b9d3f2e6c28217ab34f9c8d82c1` completed successfully, with both independent jobs and all their steps succeeding. That observation covers `opened` and `synchronize` delivery for a non-draft pull request. `Validate Push` on `main`, draft pull requests, and `reopened` delivery were not exercised by that run.

## Tag-driven draft releases

`.github/workflows/release.yml` runs only on tag pushes. There is no branch or manual trigger. Its workflow-level permissions are read-only `contents`; its single `release` job on `windows-latest` has only the elevated permissions it needs: `contents: write` and `id-token: write`. It uses official `actions/checkout@v7` with full history, `actions/setup-dotnet@v6` with .NET 10, and `NuGet/login@v1`. Concurrency is grouped per literal tag with cancellation disabled, so two runs for the same tag do not cancel one another.

### Tag format, ancestry, and versioning

Before building artifacts or making GitHub release API or NuGet calls, `Resolve-ReleaseTag.ps1` validates the complete tag against SemVer 2.0.0 with an optional single lowercase leading `v`. Stable, prerelease, and build-metadata forms are accepted; uppercase `V` and malformed tags are rejected. After the workflow's initial repository checkout, the commit checked out for the tag is required to be an ancestor of a freshly fetched `origin/main` (`git fetch --no-tags origin main`). It need not be the current tip of `main`. A tag that is not on `main`, or whose ancestry cannot be established, fails before release creation or publishing.

For a valid tag, only one leading `v` is removed and the resulting version is passed to the release build through `Version`/`PackageVersion` parameters. It drives the generated Mod metadata, release-built assembly/package identities, and title; the checked-in project version remains `1.1.0`. The derived title is `Custom Backgrounds <tag-derived version>` (for example `Custom Backgrounds 2.1.0+build.005`), with no leading `v`. Ordinary local builds without that override continue to report `1.1.0`.

The observed SDK normalization is intentionally documented rather than assuming all surfaces preserve the same text. The table below was produced by real release builds and `dotnet pack` with SDK `10.0.401`:

| Tag | Tag-derived version and generated `ModInfo` version | Assembly/FileVersion core | Packed `.nupkg` filename | Normalized NuGet identity checked against the feed |
| --- | --- | --- | --- | --- |
| `v1.2.3` | `1.2.3` | `1.2.3.0` | `Blasphemous.CustomBackgrounds.1.2.3.nupkg` | `1.2.3` |
| `v2.2.0-rc.5` | `2.2.0-rc.5` | `2.2.0.0` | `Blasphemous.CustomBackgrounds.2.2.0-rc.5.nupkg` | `2.2.0-rc.5` |
| `v2.1.0+build.005` | `2.1.0+build.005` | `2.1.0.0` | `Blasphemous.CustomBackgrounds.2.1.0.nupkg` | `2.1.0` |
| `v2.0.0-RC.1+Exp.Sha` | `2.0.0-RC.1+Exp.Sha` | `2.0.0.0` | `Blasphemous.CustomBackgrounds.2.0.0-RC.1.nupkg` | `2.0.0-RC.1` |

Assembly/FileVersion retain only the numeric `major.minor.patch.0` core. Prerelease labels are retained in the normalized NuGet identity; `+build` metadata is retained in the generated `ModInfo` and raw `.nuspec` version, but is omitted from the NuGet package filename and normalized identity/core properties. When built in a Git checkout, the SDK may also append a source revision suffix to `FileVersionInfo.ProductVersion`/informational version (for example `2.1.0+build.005.<revision>`). This metadata collision is why duplicate detection uses the normalized package identity, not only the literal tag text.

### Build, draft inspection, and replacement behavior

After tag validation, the workflow restores, builds, tests, and explicitly packs Release with the tag-derived version, `-p:DeployToGame=false`, and `-p:GeneratePackageOnBuild=false`. It requires exactly one Mod ZIP at `publish/CustomBackgrounds.zip` and one matching NuGet package under `artifacts/release/nuget/`. The NuGet package is **never uploaded as a GitHub release asset**.

The draft step inspects existing GitHub releases for the literal tag, including drafts, before writing:

- If that literal tag already has a published release, the run fails before modifying it or pushing to NuGet.
- If a single draft exists for the literal tag, it is reused. Title, notes/body, manually selected prerelease state, and unrelated existing assets remain untouched. The expected ZIP is uploaded with `gh release upload --clobber`; any unexpected assets are visibly reported, never silently deleted.
- If no release exists, a draft is created for the tag with the derived title, a short draft-preparation note, and only the Mod ZIP. The workflow never publishes a draft automatically, never sets or clears its prerelease flag, and never removes assets it does not own.

The `--clobber` replacement path is **not atomic**: GitHub CLI deletes the existing expected asset and then uploads the replacement. A failed upload can leave that old ZIP missing rather than restored. After a write, the workflow re-reads releases and verifies the draft identity, retained manual fields, and final asset set. On any failure after a draft was created or updated, the run fails, performs no cleanup, deletion, rollback, or automatic retry, and leaves the draft for inspection. Such a retained draft may be incomplete or have a missing ZIP and is **not automatically safe to publish**; review it manually before retrying or publishing.

### Optional NuGet trusted publishing

NuGet publication is optional and uses OIDC trusted publishing rather than a stored NuGet API key:

1. Configure a trusted-publishing policy for package `Blasphemous.CustomBackgrounds` on nuget.org for this GitHub repository and the `.github/workflows/release.yml` workflow.
2. Add the repository secret `NUGET_USERNAME` containing the nuget.org account username used for that policy. Do not create a `NUGET_API_KEY` or password secret for this workflow.

After the draft has been prepared, the workflow always runs a read-only Check stage with the tag-derived version and `NUGET_USERNAME` scoped to that step:

- **Username absent, empty, or whitespace:** a visible warning says NuGet configuration is missing, the step recommends skipping publication, and the run succeeds after preparing the draft. No NuGet authentication or push is attempted; the locally packed `.nupkg` is not published or attached.
- **Configured and normalized version not listed:** the Check stage queries the official NuGet flat-container version index for `Blasphemous.CustomBackgrounds` and finds the normalized version available (HTTP 404 for a new package or a version index that does not list it). The workflow then logs in with `NuGet/login@v1` using `NUGET_USERNAME` and OIDC `id-token: write`, receives a short-lived key, and immediately attempts to push the freshly packed `.nupkg` with `dotnet nuget push --skip-duplicate`. A fresh upload succeeds only when the client reports the package was pushed.
- **Configured and normalized version already occupied:** a visible warning names the package ID and occupied normalized version. The workflow skips login and push, does not replace the existing package, and keeps the job successful. This rule applies uniformly to same-tag reruns, aliases such as `v1.2.3` and `1.2.3`, and metadata variants such as `v2.1.0+build.005` colliding with `2.1.0`. It does not guess which tag occupied the version and **does not verify the existing package contents against the current build**.
- **Version occupied between the check and push:** the read-only check cannot prevent two qualifying tags from racing, so the normalized version can become occupied before or during the upload. The push uses the maintained client's `--skip-duplicate` behavior. When that client exits successfully with its specific occupied-version result (`Conflict` followed by the `Package '<path>' already exists at feed '<feed>'.` result), the script emits a visible warning naming the package ID and normalized version, states that the existing package was not replaced and its contents were not verified against the current build, and succeeds as an occupied-version skip. It does not report a fresh push and does not guess which tag or publisher occupied the version.
- **Errors are failures, not skips:** unexpected feed responses, malformed index data, or transport errors in the availability check fail the run before login. Missing derived login output, authentication failure, or a nonzero `dotnet nuget push` fails the job and overall run; a nonzero result is not converted into a skip merely because its output mentions a duplicate. An exit-zero result is accepted only when the client reports exactly one of the reviewed fresh-push or occupied-version outcomes. An ambiguous or unrecognized exit-zero result fails closed and retains the draft rather than claiming success or a skip.

Stable and prerelease tags follow the same immediate-publication path when available. A prerelease NuGet package can therefore become public and persistent while its GitHub release is still an unpublished draft. If login or push fails after draft preparation, the draft remains and may be incomplete; inspect it before retrying or publishing. Occupied-version warnings, fresh-push confirmations, and failure diagnostics leave the existing package and GitHub draft unchanged. Secret and derived-key values are redacted before captured output or failure details are logged, including on the duplicate path; the derived key is supplied to the push process through its environment rather than command-line arguments.

### Discord notification for published stable releases

`.github/workflows/discord-release.yml` is separate from release preparation and NuGet publication. It triggers only on GitHub `release` activity of type `published`; its `notify` job runs only when `github.event.release.draft` and `github.event.release.prerelease` are both false. GitHub draft activity and releases marked prerelease do not send a request and are not failures. There is no major-version threshold: stable published releases including `0.x` are eligible.

The workflow has read-only `contents` permission and uses `windows-latest`. Its checkout explicitly selects `${{ github.event.repository.default_branch }}` with persisted credentials disabled, so the notification always runs the reviewed script from the repository's default branch instead of an older tag's code from the triggering release. A previously published eligible release can still enter this workflow, but it cannot make the job execute a missing or older notification script with access to the webhook. The webhook and release fields are exposed only to the notification step. To enable notifications, add the optional repository secret `WEBHOOK_URL` with a Discord webhook URL.

- If `WEBHOOK_URL` is missing, empty, or whitespace, the script emits a visible warning, skips the request, and succeeds with zero HTTP requests.
- If configured, it sends an HTTP `POST` with `application/json` and a concise `content` value of `<release name> was published: <release URL>` (falling back to the tag, then `GitHub release`, if the name is blank). `allowed_mentions.parse` is `[]` so release names cannot create mentions. It validates the webhook and release URL before posting.
- A non-2xx HTTP status or transport failure fails the notification job. Errors are generic and do not print the webhook URL, token, response headers, or response body. Never commit a real webhook value to the repository.

## Verification status and limits

The [acceptance matrix](docs/verification/acceptance-matrix.md) records the tested local commit, actual local commands and results, package/deployment probes, negative cases, documentation review, and the later hosted pull-request validation evidence. Local builds, packaging, tests (empty host), formatting, version-normalization checks, and local harness/static checks passed. The read-only `Validate Pull Request` workflow was observed passing at `aa0ffa826c5a2b9d3f2e6c28217ab34f9c8d82c1`, after the post-review Discord remediation at `366e85ac20378f9a0d37dc5b87df5be9988f7843` (run [51087946453](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51087946453)), and after the concurrent NuGet publication remediation at `62ce2c17367c8ae418119a65120d5f36e6158384` (run [51231285888](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51231285888)). Those runs validate repository CI, not a hosted release, NuGet publication, or Discord delivery. The duplicate-at-push remediation is backed by source inspection, fixtures, and a local probe of the real NuGet client against a loopback server; **`Validate Push` on `main` and the hosted release workflow, real GitHub draft/release API operations, real NuGet OIDC login/publication, and real Discord delivery were not run** and remain `NOT RUN`, not passed. Each requires separately authorized external integration and direct observation before it may be reported as working.
