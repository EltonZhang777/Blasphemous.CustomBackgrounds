# Test Mod and Modding API 3.0.1 verification

Date: 2026-12-23 (local Windows session). This record covers the uncommitted change on branch `feat/custom-backgrounds-test-mod` in its isolated worktree. `HEAD` remained `c73ed13cb0390832a6e9a013ed09dc8a55458401`; there is no new commit or full object ID for the changed tree. The approved implementation and verification decisions are recorded in [ADR-0002](../adr/0002-test-mod-and-modding-api-3-persistence.md). The [earlier acceptance matrix](acceptance-matrix.md) is not evidence for this revision.

## Local build, test host, formatting, and packages

Toolchain: .NET SDK 10.0.401, PowerShell 7, Windows. Restore used the existing configured sources and reported all projects up to date. No `DeployToGame` deployment was enabled.

| Check | Result |
| --- | --- |
| `dotnet restore Blasphemous.CustomBackgrounds.sln` | Exit 0; all projects up to date. |
| `dotnet build Blasphemous.CustomBackgrounds.sln -c Release --no-restore -t:Rebuild -p:DeployToGame=false` | Exit 0; full rebuild; 58 warnings, 0 errors. Most warnings are missing XML documentation comments on existing public members. |
| `dotnet test Blasphemous.CustomBackgrounds.sln -c Release --no-build --no-restore` | Exit 0. The `net48` xUnit host reported `No test is available`; its discovered product test count is zero. It did not load the game or probe. |
| `dotnet format Blasphemous.CustomBackgrounds.sln whitespace --verify-no-changes --no-restore` | Exit 0. |
| `dotnet format Blasphemous.CustomBackgrounds.sln style --severity warn --verify-no-changes --no-restore` | Exit 0. |
| `pwsh scripts/check-crlf.ps1` | Exit 0; `All tracked C# files use CRLF.` The script reads tracked files only. The new Test Mod C# source was checked separately and also uses CRLF with no bare LF. |

Final artifacts after the full rebuild:

| Artifact | Size (bytes) | SHA-256 | Entries or notes |
| --- | ---: | --- | --- |
| `Blasphemous.CustomBackgrounds/bin/Release/CustomBackgrounds.dll` | 67072 | `FB624645A966882BE5AEC66F261D939CA9653EA4B79E3E08B8CC7F3C2B62B8A7` | Main plugin, version 1.1.0. |
| `Blasphemous.CustomBackgrounds.TestMod/bin/Release/Blasphemous.CustomBackgrounds.TestMod.dll` | 6144 | `53DDAA629D6BC57A482740D9F18A666F5EC7849BF13EAB6570B0D611BAEF3D3E` | Probe plugin, version 0.1.0. |
| `publish/CustomBackgrounds.zip` | 6077339 | `5687AB153BE70FEFCA70D8D8EEBF7DD89EABF0EEB5DD835462ED4A4A0EB12D7B` | 18 entries: 1 under `plugins/`, 1 under `localization/`, 16 under `data/`. Its only plugin is the main DLL above. |
| `Blasphemous.CustomBackgrounds.TestMod/publish/Blasphemous.CustomBackgrounds.TestMod.zip` | 30745 | `C119377FB51DE135F025B99B08B7235A6F0D5ACEB18EFA673792A1F09DF6A0E9` | Exactly 2 entries, listed below. |

The two entries read directly from the final Test Mod archive were `plugins/Blasphemous.CustomBackgrounds.TestMod.dll` (6144 bytes, SHA-256 `53DDAA629D6BC57A482740D9F18A666F5EC7849BF13EAB6570B0D611BAEF3D3E`) and `plugins/CustomBackgrounds.dll` (67072 bytes, SHA-256 `FB624645A966882BE5AEC66F261D939CA9653EA4B79E3E08B8CC7F3C2B62B8A7`). Both equal the final built DLLs. The actual profile run used an earlier Release archive from this same source revision, with archive SHA-256 `CC5B9D5CEAF139D6F6B9BF6995FF2321A189D1F99678E3602A4A09BFC92212ED`. A later rebuild regenerated ZIP container metadata, changing the archive hash while the deployed DLL hashes and the final member hashes remained identical.

## Real game profile: preparation and single launch

The selected profile was the user-configured `渎神_mod测试_开发中mod` development profile. It already contained Modding API 3.0.1, Cheat Console 1.1.0, and other installed Mods, but neither `CustomBackgrounds.dll` nor the Test Mod DLL was installed. The run used the modding-helper CLI with the TestMod project, the TestMod Release archive, the selected profile, Release configuration, and a 120-second startup timeout. A dry run first exited 0 and planned exactly the two plugin files. An actual `--force` stop was never used.

Before deployment, the helper backup directory was created under `%TEMP%` with the unique name `blasphemous-custombackgrounds-pre-verify-20261223T1904`. It is retained for audit and was not deleted after restoration.

- `target-owned-backup-manifest.json` records 19 existing target-owned files with byte counts and SHA-256 hashes; their copies are under `files/`. These are the main Mod's existing config, the global `BackgroundSaveData.json`, its localization file, and 16 files under its data directory. The existing global JSON contained `currentModMainMenuBg: "smeel"` and eight names in `unlockedBackgrounds`; it was not created by this test.
- `profile-baseline-manifest.json` records 569 files with sizes and SHA-256 hashes, covering the selected profile's `Modding/`, `BepInEx/`, and top-level files. The pre-run Unity player log was copied as `pre-run-output_log.txt`. The earlier BepInEx log was not separately copied; its hash was included in the baseline before the run overwrote it.

The single real launch returned exit 0. The helper reported deployment of two plugins, launch state launched, process ID `29812`, startup state `mod_loaded`, and evidence consisting of the exact registration and marker. Its deployment session was `1792314387f24477a8c4064db1ff19d2`. Two older unrelated helper sessions (`040e896650894124953e48cb240ac0b4` and `ea88e4bf5e164b4aa46d6d115e6ccac8`) already existed in archived/cleanup-pending state; the helper archived the earlier active ones with a warning. None of those older sessions was cleaned or altered manually.

### Observed log evidence

The post-run logs were copied unchanged into the backup directory as `post-run-LogOutput.log` and `post-run-output_log.txt`. No second launch was performed.

| Saved log | Observed facts |
| --- | --- |
| `post-run-LogOutput.log` from `BepInEx/LogOutput.log` | 447 lines, 36354 bytes, SHA-256 `1C776361680F14A58698EE0D87B5CFEC1F5B98BFA624E59CBAC6855DE9FBC27E`. Line 13: `Chainloader ready`. Line 17: `Loading [Modding API 3.0.1]`. Line 18: `Loading [Cheat Console 1.1.0]`. Line 20: `Loading [Custom Backgrounds 1.1.0]`. Line 21: `Loading [Custom Backgrounds Test Mod 0.1.0]`. Line 31: `Chainloader startup complete`. Line 41: `Registering mod: Blasphemous.CustomBackgrounds (1.1.0)`. Line 42: `Registering mod: Blasphemous.CustomBackgrounds.TestMod (0.1.0)`. Line 43: `[Info   :Custom Backgrounds Test Mod] [Blasphemous.CustomBackgrounds.TestMod] STARTUP_READY`. |
| `post-run-output_log.txt` from the Unity player log under the local low game data directory | 651 lines, 43350 bytes, SHA-256 `712023CA6D2B597F9BF6FE7B8BEEE9066BEA1B795B5D3B0528D5B6D84852B15E`. Line 67 registers `Blasphemous.CustomBackgrounds (1.1.0)`, line 68 registers `Blasphemous.CustomBackgrounds.TestMod (0.1.0)`, and line 69 contains the probe's `STARTUP_READY` line. |

Each saved log contains exactly one `STARTUP_READY` line from `Blasphemous.CustomBackgrounds.TestMod`; the other installed `NewbieEltonLibs` test Mod has its own distinct marker. The evidence makes no assertion about frame timing or gameplay beyond the observed chainloader registration and marker.

The logs are not globally error-free. For example, the saved BepInEx log includes a HarmonyX warning that it could not find `UnityEngine.Application.isBatchMode`, Modding API warnings for missing `Rewired_Windows_Lib.resources` assemblies, Unity localization warnings for map terms, a warning that input is blocked until the main menu is fully shown, and a `Level Framework Extended` error loading its `Editor Mode\D03Z01S02.json` because the JSON ended unexpectedly. These are emitted by other installed components during a multi-Mod load; no line naming Custom Backgrounds or the Test Mod as the failing source appeared in the inspected diagnostics. The observed evidence is registration and loading on this profile, not universal compatibility with every installed Mod or every log being clean.

## Stop, cleanup, restoration, and residual changes

After the probe had started, the ordinary helper `stop` command was issued for the tracked session. Its first call exited 70 with `Could not stop tracked process tree` and reported process `29812` still running after the stop attempt, suggesting a retry with `--force`. No forced stop was sent. On the next observation the process was gone; helper status reported the process exited, so no force approval or additional termination was needed.

During the launch, the main Mod's existing load logic rewrote `Modding/content/Custom Backgrounds/BackgroundSaveData.json`. The earlier selection and unlocks were not recognized in the current registry, so the file became an empty current selection and empty unlocked list. This was a change to one of the 19 target-owned files, not a desired reset. The post-cleanup restore recovered the user's original file and content.

Cleanup was then performed with the helper's `clean <our-session> --profile <selected-profile> --remove-new-files`:

- Result: `Clean state cleaned`, `Restored files 0`, `Removed new files 2`, `Retained 0`.
- The helper removed only the new `Modding/plugins/Blasphemous.CustomBackgrounds.TestMod.dll` and `Modding/plugins/CustomBackgrounds.dll`. It did not remove pre-existing plugins.
- The changed `Modding/content/Custom Backgrounds/BackgroundSaveData.json` was restored from the verified backup made before the run. A final SHA-256 comparison confirmed all 19 target-owned files match their original manifest values. Both newly deployed DLL paths are absent.

The final comparison against the 569-file profile baseline found 569 current files: **0 added, 0 deleted, and 3 changed**. The three changed files, all under `BepInEx/`, were left in place because they were runtime logs/caches rather than target-owned Mod files approved for restoration:

1. `BepInEx/cache/chainloader_typeloader.dat`
2. `BepInEx/cache/harmony_interop_cache.dat`
3. `BepInEx/LogOutput.log`

The external Unity player `output_log.txt` was also overwritten by the launch and left in place; its pre-run and post-run copies are both retained in the backup directory. The helper's archived old session manifests are outside the profile. The comparison made no whole-machine claim: it covered the selected profile's `Modding/`, `BepInEx/`, and top-level files plus the explicitly saved Unity player log. Apart from those items, no other difference was observed in that scope, and no unapproved cleanup of caches, logs, helper history, or backup files was performed.

## Limits and not-run operations

This verifies that the Release build packages both plugins, the selected real game profile accepted their deployment, the chainloader loaded both, the main Mod registered, and the empty Test Mod emitted its startup marker. It does not verify background rendering, selection, unlocks, commands, UI, gameplay, dedicated-slot persistence, reset behavior, or backward compatibility of old slot saves. The xUnit host still discovers zero tests. The unrelated warnings above were recorded, not repaired.

No `git commit`, push, GitHub hosted workflow for this revision, tag, GitHub release, NuGet publication, Discord notification, or second game launch was performed. Existing historical CI results in the acceptance matrix were not rerun or claimed for this working tree.
