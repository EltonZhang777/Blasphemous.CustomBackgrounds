# CI alignment acceptance and verification matrix

This is the current evidence record for aligning this repository's CI and editor settings with the reviewed `Blasphemous.LevelFrameworkExtended` template and then revising Discord publication to follow `Blasphemous.EditorMode`. The migration matrix at `324780f8a28a2871e047075038d576919821bd2b` and the pre-revision CI matrix at `d754c2e7f38142ca08a5cc71bdccb44aa2aeb199` remain available in Git history. Hosted runs against earlier heads are not evidence that a later workflow revision executed.

## Snapshot and result vocabulary

- **Initial reference:** [Blasphemous.LevelFrameworkExtended PR #135](https://github.com/EltonZhang777/Blasphemous.LevelFrameworkExtended/pull/135/changes), reviewed at head `11754659e219810b474ceed2d86dc576036a2f56`. The baseline alignment in `f5559ef` remains current for `build.yml`, `validate-pr.yml`, `release.yml`, `scripts/check-crlf.ps1`, and `.editorconfig`. Raw upstream bytes were read-only under `%TEMP%\cb-issue5-pr135-align-20261223\raw-upstream\`.
- **Discord revision reference:** [Blasphemous.EditorMode dev discord.yml](https://github.com/EltonZhang777/Blasphemous.EditorMode/blob/e3c10ca591ee58c5cb8332a2efc2b69c2d26369c/.github/workflows/discord.yml), fetched read-only through the GitHub API at file commit `e3c10ca591ee58c5cb8332a2efc2b69c2d26369c`, blob `b052a1cd22c57488495f60564a36943664883128`. The 654-byte LF-only file has SHA-256 `b2d352bdcfbd3d824da4af152485cfe185e5cd4b64e491a4948c8a1d0f8b320b`. It contains no repository-specific path or product name to adapt.
- **Version-tagged Action metadata:** `step-security/github-releases-to-discord` at the requested release tag `v1.20.0`, resolved read-only to commit `b8f516f4513a75062eab69d0a27b0924dddd7139`. Its release and metadata were inspected under `%TEMP%\cb-issue5-discord-action-20261223\`; those temporary files are not deliverables.
- **Behavior commits:** baseline `f5559efdfbe34a2c496b85508c6e1ea04313091d` (`ci: align workflows and editor settings with template baseline`) changed 14 paths for the original alignment. Discord revision `9d3bb7f1f4b36174193d21511bb21a068b6b44fe` (`ci(discord): use maintained release notification action`) changes only `.github/workflows/discord.yml`; its committed Git blob is `b052a1cd22c57488495f60564a36943664883128`, byte-identical to the EditorMode reference blob. Both are on integration branch `issue-5-template-baseline-migration` for [PR #15](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/pull/15), base `dev`.
- **Documentation delta:** documentation-only updates to `README.md`, `docs/adr/0001-template-baseline-migration-boundaries.md`, and this matrix do not alter executable behavior. Any hosted result is recorded only at the exact observed head named below.
- **Local environment:** Windows, .NET SDK `10.0.401`, PowerShell `7.6.11`, Git `2.53.0.windows.1`, Git for Windows Bash, Anaconda Python `3.9.23` with PyYAML `6.0.2`. The earlier alignment logs remain under `%TEMP%\cb-issue5-ci-align-f5559ef\`; Discord revision checks are under `%TEMP%\cb-issue5-discord-action-20261223\`.
- **Vocabulary:** `PASS (local static)` means an observed local byte comparison, parser, or read-only inspection. `PASS (local)` means an observed local command. `PASS (hosted)` appears only in an addendum for an actual observed GitHub Actions run at its named head. `NOT RUN` is literal. No local or static result authorizes or claims a real release, tag, Discord delivery, NuGet publication, game deployment, or PR merge.

## Source under test

| Evidence | Inspected implementation |
| --- | --- |
| `SRC-UNCHANGED` | Baseline `build.yml`, `validate-pr.yml`, `release.yml`, `.editorconfig`, and `scripts/check-crlf.ps1` retain the exact bytes verified at `f5559ef`; `9d3bb7f` does not change them or any product/project/test/resource path. |
| `SRC-BUILD-PR-RELEASE` | `build.yml`: `Build`, push to `main`, read-only workflow, one Windows `validate` job. `validate-pr.yml`: `Validate PR`, `pull_request` opened/synchronize/reopened, read-only independent Windows `build-and-test` and formatting jobs. `release.yml`: `Release`, tag push globs, inline tag validation, main ancestry, build/test/pack, draft preparation, optional NuGet flow with `NuGet/login@v1`. Paths and behavior remain as recorded in the baseline verification and are not re-certified by the Discord revision. |
| `SRC-DISCORD` | [discord.yml](../../.github/workflows/discord.yml) lines 1-24: no workflow-level `name` or `permissions`; `on.release.types` exactly `[published]`; one `discord` job with job-scoped `contents: read`, `runs-on: ubuntu-latest`, and the draft/prerelease exclusion condition; `Require Discord webhook URL` reads the secret through step `env` and exits 1 on an empty value; `Notify Discord` alone uses `step-security/github-releases-to-discord@v1.20.0` with `webhook_url` and `footer_timestamp: true`. No checkout, helper script, release metadata env, inline `jq`, or inline `curl`. |
| `SRC-ACTION` | `step-security/github-releases-to-discord@v1.20.0` metadata: repository not archived or disabled; release `v1.20.0` is published, not draft or prerelease; tag commit `b8f516f4513a75062eab69d0a27b0924dddd7139`. `action.yml` declares `webhook_url` required, `footer_timestamp` optional, `color` default `2105893`, `max_description` default `4096`, explicit booleans default `'false'`, and `runs: using: node24, main: dist/index.js`; the tag contains `dist/index.js` blob `05fc55d4811ec165d507bc9a3075c684aee412c3`. Upstream documentation describes release-embed formatting and delivery; this metadata inspection did not execute that JavaScript. |
| `SRC-EDITOR-CHECKER` | `.editorconfig` remains the complete 10,171-byte upstream template content; `scripts/check-crlf.ps1` remains the exact read-only tracked-C# CRLF checker. The Discord revision does not touch them. |
| `SRC-RETAINED` | Both project files, solution, `Packaging.targets`, resources, `.gitattributes`, `AGENTS.md`, and `GLOSSARY.md` retain their baseline state. |

## Executed local evidence for Discord revision `9d3bb7f`

| ID | Commands or checks actually run | Observed result |
| --- | --- | --- |
| `D-STATIC-RAW` | `C:\Users\28090\anaconda3\python.exe %TEMP%\cb-issue5-discord-action-20261223\validate_discord.py .github\workflows\discord.yml %TEMP%\cb-issue5-discord-action-20261223\editor-discord.yml %TEMP%\cb-issue5-discord-action-20261223\action.yml` | **exit 0**, `PASS: 33 assertions; workflow sha256 b2d352bdcfbd3d824da4af152485cfe185e5cd4b64e491a4948c8a1d0f8b320b bytes 654`. Compared exact bytes with the fetched EditorMode reference and parsed the workflow and Action metadata with PyYAML. |
| `D-SHAPE` | Part of `D-STATIC-RAW` | Confirmed LF-only bytes, one final newline, 24 lines, top-level keys `on` and `jobs` only, published-release trigger only, one `discord` job, job-scoped read-only `contents`, stable-release condition, exactly two ordered steps, one `uses` reference, and the two expected Action inputs. Confirmed the only shell block is the webhook guard and no `jq`, `curl`, checkout, or alternate trigger is present. |
| `D-ACTION-CONTRACT` | Part of `D-STATIC-RAW`; GitHub read-only metadata for `v1.20.0` | **PASS (local static)** for the exact requested `uses:` value and both input spellings. Action metadata independently shows required `webhook_url` and optional `footer_timestamp`; the observed tag commit is `b8f516...` and the entrypoint exists. The workflow uses the release tag, not an immutable commit-SHA pin; the Action receives the secret as an input and is third-party code. |
| `D-GUARD` | Git for Windows Bash executed an isolated copy of the empty-webhook guard with `WEBHOOK_URL=""` | **exit 1**, output `::error::WEBHOOK_URL is not configured.` This synthetic local check exercised only the workflow's Bash guard, not GitHub expression evaluation, Action code, or HTTP delivery. An empty value guarantees no endpoint was contacted. |
| `D-SCOPE` | `git diff`, staged index inspection, `git diff --cached --check`, and commit `9d3bb7f` | **PASS**: exactly one changed path, `.github/workflows/discord.yml`; old blob `291e1ab`, new blob `b052a1cd22c57488495f60564a36943664883128`; 17 insertions and 25 deletions. Git staged whitespace check passed. No product C#, project, test, packaging, resource, secret, `.editorconfig`, checker, or other workflow changed. |
| `D-DOCS` | Read-only Python hygiene check over the rewritten README, ADR, and matrix working-tree documentation | **PASS**: UTF-8 English-only (no CJK characters), LF text, balanced Markdown fences, existing relative link targets, and no trailing whitespace. This is documentation hygiene only, not executable behavior evidence. |

## Baseline local evidence at `f5559ef`

These results were recorded for the earlier alignment snapshot. Their Discord described inline `jq`/`curl` behavior that `9d3bb7f` supersedes; the other workflow, checker, and editor evidence remains applicable because those paths are unchanged. Full command rows and their limits are available in the [matrix at `d754c2e`](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/blob/d754c2e7f38142ca08a5cc71bdccb44aa2aeb199/docs/verification/acceptance-matrix.md).

- `STATIC-RAW`/`STATIC-YAML`/`STATIC-HASH`: **exit 0**, 63 assertions on the baseline four workflows, `.editorconfig`, and checker; PyYAML parsed all four; exact upstream bytes were confirmed before repository-path adaptation.
- `CRLF-PASS`: `pwsh -NoProfile -File scripts/check-crlf.ps1`, **exit 0**, `All tracked C# files use CRLF.` No files written.
- `RESTORE`: warm local `dotnet restore`, **exit 0**; not a clean-cache claim.
- `BUILD`: Release `dotnet build ... -p:DeployToGame=false`, **exit 0**, **60 warnings and 0 errors**; warnings were existing XML-doc/source warnings. `TEST`: **exit 0**, net48 host reported `No test is available`; the contract test suite is intentionally empty and provides no product-behavior coverage.
- `FORMAT`: both `--verify-no-changes` whitespace and warning-level style commands **exit 0** under the complete upstream `.editorconfig`, with no C# edits or rewrites.
- `LOCAL-REVIEW` and `DOCS`: the baseline independent read-only review found no P0/P1/P2 implementation defect; documentation checks passed. Neither is evidence for the later Discord revision.

## Behavior-to-decision map

| Decision | Evidence |
| --- | --- |
| Keep the original LevelFramework alignment for validation, release, checker, and editor settings | `SRC-UNCHANGED`, `SRC-BUILD-PR-RELEASE`, `SRC-EDITOR-CHECKER`, baseline evidence above; Discord-only commit changes one path. |
| Follow the EditorMode dev Discord workflow and replace inline notification | `D-STATIC-RAW`, `D-SHAPE`, `D-SCOPE`: byte-identical to reference blob `b052a1cd...`; no inline `jq`/`curl`, checkout, or helper script. |
| Use `step-security/github-releases-to-discord@v1.20.0` with secret input and footer timestamp | `D-ACTION-CONTRACT`, `SRC-DISCORD`, `SRC-ACTION`: one `uses` at the requested tag, `webhook_url` from `secrets.WEBHOOK_URL`, `footer_timestamp: true`. |
| Fail eligible releases when the webhook secret is missing or empty | `D-GUARD`, `D-SHAPE`: Bash guard checks `-z`, emits an error command, exits 1 before the Action. This replaces the baseline warning-and-skip behavior. Only empty is rejected by this guard; whitespace is nonempty; ineligible releases skip the whole job. |
| Keep external actions and merge behind owner control | Only read-only GitHub API metadata was retrieved. No tag, release mutation, Discord request, real webhook value access, NuGet/OIDC call, merge, or force push was performed. `v1.20.0` is a release-tag reference as requested, not a SHA-pinned immutable reference. |

## Explicitly not run for the Discord revision

| Operation | Status | Boundary |
| --- | --- | --- |
| Current-revision hosted pull-request validation | `PENDING` before push; see dated hosted addendum after normal push | Only an actual observed run at the pushed head is recorded. `Validate PR` exercises validation jobs, not the release-triggered workflow. |
| Hosted `discord.yml` execution on a real or synthetic release event | `NOT RUN` | Static parsing and an isolated guard test do not prove GitHub expression evaluation, job skipping, Action startup, runner networking, or rate-limit behavior. |
| Real `step-security/github-releases-to-discord@v1.20.0` execution, release-embed formatting, or Discord HTTP delivery | `NOT RUN` | No Action JavaScript was executed and no real webhook was set, read, or contacted. Upstream documentation/metadata are not a hosted delivery result. |
| Hosted missing-webhook failure/success behavior | `NOT RUN` | The empty-secret guard was exercised only locally in isolation; no release event or GitHub-hosted error annotation was observed, and no successful webhook case was tested. |
| Real tag push, `Release`, draft creation/update/upload, NuGet OIDC or push | `NOT RUN` | No tag, GitHub release mutation, package publication, or OIDC exchange was performed. |
| Deployment to a game directory or real game writes | `NOT RUN` | Builds from the baseline used `-p:DeployToGame=false`; no game directory was touched. |
| PR merge, force push, branch/worktree deletion | `NOT RUN` | Integration updates use ordinary commits and normal pushes only; PR #15 remains open for owner review and approval. |

## Historical hosted evidence for the baseline alignment

These are actual hosted observations from earlier exact heads, retained for the unchanged validation workflow. They are not evidence for a future or later head.

- At `db4129b88845945d71bdd4a971c740f0f6269425`, [Validate PR run 51249492021](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51249492021) was a `pull_request` run named `Validate PR`, completed `success`. Both `build-and-test` and `formatting` jobs completed `success` with all steps successful; existing build warnings did not fail the job. PR #15 read back open, non-draft, `MERGEABLE`/`CLEAN`.
- At `d754c2e7f38142ca08a5cc71bdccb44aa2aeb199`, [Validate PR run 51249904465](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51249904465) was a `pull_request` run named `Validate PR`, completed `success`. Both independent jobs completed `success` with every step successful. That head still used the superseded inline Discord file; it never executed the `step-security` Action and cannot support a Discord runtime claim.

## Hosted validation for Discord revision

After the two commits were normally pushed to `origin/issue-5-template-baseline-migration`, [PR #15](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/pull/15) was read back at head `264d0e670dbcb6941485accbfff82be979bdf831`:

- **Run:** [Validate PR run 51260352272](https://github.com/EltonZhang777/Blasphemous.CustomBackgrounds/actions/runs/51260352272), workflow `Validate PR`, event `pull_request`, status `completed`, conclusion `success`; created `2026-12-23T05:53:13Z`, updated `2026-12-23T05:54:11Z`. Its head SHA and branch matched `264d0e670dbcb6941485accbfff82be979bdf831` and `issue-5-template-baseline-migration`.
- **`formatting` job:** `completed` / `success`. All steps succeeded in order: `Set up job`, `Checkout Repository`, `Setup .NET`, `Resolve Projects`, `Check CRLF`, `Restore`, `Format Whitespace`, `Format Style`, `Post Setup .NET`, `Post Checkout Repository`, `Complete job`.
- **`build-and-test` job:** `completed` / `success`. All steps succeeded in order: `Set up job`, `Checkout Repository`, `Setup .NET`, `Resolve Projects`, `Restore`, `Build`, `Test`, `Post Setup .NET`, `Post Checkout Repository`, `Complete job`. Existing source/XML-doc warnings did not fail the job.
- **PR readback:** open, not draft, base `dev` at `cddf7658563431c3dc0cf99aa2b0e69c2a8caf9f`, head `issue-5-template-baseline-migration` at `264d0e670dbcb6941485accbfff82be979bdf831`; `mergeable: MERGEABLE`, `mergeStateStatus: CLEAN`. Both check runs named `build-and-test` and `formatting` reported `COMPLETED` / `SUCCESS`.
- **Limit:** this is hosted pull-request validation at that exact head and event only. It does not execute the release-triggered `discord.yml`, run the third-party Action, test webhook delivery, publish anything, or approve a merge. A later documentation-only commit that records this observation is not retroactively covered by this run.
