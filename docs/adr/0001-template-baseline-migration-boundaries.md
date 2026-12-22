# Template-baseline migration boundaries

The repository is moving to the template baseline while retaining its nested Mod project, identity, public surface, resources, and existing artifact locations. The repository owner confirmed the following decisions as boundaries for that migration.

## Validation triggers

Pull-request validation runs only when a pull request is opened, synchronized, or reopened. It applies to every target branch and includes draft pull requests without branch, path, or ignore filters. It does not add validation runs for draft-status transitions or text edits.

## Packaging and deployment

- A clean build continues to publish the expanded package at `publish/CustomBackgrounds/` and the archive at `publish/CustomBackgrounds.zip`, relative to the solution root. The package keeps the Mod plugin and existing runtime resources, with no test output.
- Deployment is disabled unless `DeployToGame=true` is explicitly supplied. If deployment is requested but `DevFolder` is blank, missing, or not an existing directory, the build fails clearly without writing to a deployment path. A write failure against a valid directory also fails the build. Packaging may run before the failure, but the overall build does not succeed.
- Deployment is additive. It overwrites files in the package that already exist under `DevFolder`, but leaves unrelated and stale files in place. Maintaining an exact mirror or an ownership manifest is not part of this migration.

## Release and notification

- A tag-driven GitHub draft carries only the Mod ZIP. A NuGet package is built separately for distribution and is not attached to the GitHub release.
- When `NUGET_USERNAME` is configured, a qualifying tag run publishes the NuGet package immediately after preparing the GitHub draft, using OIDC trusted publishing. The GitHub release can therefore remain a draft after the NuGet version becomes public. A configured authentication or push failure fails that publishing job rather than being treated as a skip.
- When `NUGET_USERNAME` is absent, NuGet authentication and publication are skipped with a warning, while the GitHub draft still succeeds.
- A tag whose version contains a SemVer prerelease identifier follows the same configured NuGet publication path. Its prerelease package is public and persistent even if the GitHub release remains a draft; normal stable restore does not select it, but prerelease-aware consumers can. Authentication or push failures are handled the same way as for stable versions.
- If the normalized NuGet package version already exists, the workflow skips that push and the publishing job succeeds with a visible warning naming the package ID and version. The warning states that the existing package was not replaced and that its contents were not verified against the current build. This rule applies uniformly to same-tag reruns and to different tags that resolve to the same occupied version, including collisions caused by tooling normalization that must be verified before implementation.
- Tag workflows never set the GitHub prerelease flag automatically. Maintainers decide separately whether to mark a release as a prerelease.
- A release name uses `<Title> <Version>`, for example `Custom Backgrounds 1.2.3`; `Version` is the tag-derived release version and the leading `v` is not included in the displayed name.
- Accepted tags use SemVer 2.0.0 with an optional lowercase `v`, including prerelease and build-metadata forms. Uppercase `V` and malformed versions are rejected.
- A qualifying tag commit must be an ancestor of a freshly fetched `origin/main`. It need not be the current tip of `main`.
- Discord notifies only for published, non-draft, non-prerelease releases. Every stable release, including `0.x`, is eligible without a major-version threshold. When `WEBHOOK_URL` is absent, the workflow warns and successfully skips notification.

## GitHub draft lifecycle

- If the literal tag already has a published GitHub release, the workflow fails before modifying that release or publishing NuGet. Workflows never publish a draft automatically.
- When a rerun finds an existing draft for the same literal tag, it reuses that draft and replaces the expected Mod ZIP with the current build. Manually edited release metadata, including the prerelease flag, and other existing assets remain untouched. The workflow attaches only the Mod ZIP and visibly reports unexpected existing assets rather than deleting them. The implementation must verify the actual `gh` behavior and must not assume asset replacement is atomic.
- If a run creates or updates a draft and a later step genuinely fails, the draft is retained for inspection or retry and the overall workflow run is reported as failed. Documentation must warn that the retained draft may be incomplete and is not automatically safe to publish. The workflow does not automatically delete the draft on failure.

## Version provenance

The accepted tag is authoritative for the version of that release. For a qualifying tag, the optional leading lowercase `v` is removed and a release-only version override is applied to the build and package artifacts. The released plugin's generated Mod metadata, package identity, and release title use that tag-derived version, subject to the actual behavior of the build and packaging tools for SemVer build metadata.

The checked-in project `Version` is not modified by the release or migration. For example, `v1.2.3` produces release artifacts and a title for `1.2.3` while the project file remains at `1.1.0`; an ordinary build without the release override reports the checked-in `1.1.0`. This deliberate release-time substitution keeps the source version and the tag-derived release version as separate authorities.

## Documentation scope

Maintainer-facing migration documentation is added in English as a root `README.md` and ADRs under `docs/adr/`. This ADR records confirmed decisions as they are made; the README is delivered with the migration and must describe the actual commands and boundaries. The existing root `AGENTS.md` and `GLOSSARY.md` remain unchanged.
