# Companion Test Mod and Modding API 3.0.1 persistence

- Status: Accepted for the working-tree revision dated 2026-12-23
- Date: 2026-12-23
- Relation to ADR-0001: this decision supersedes its preservation of the main Mod's then-existing runtime dependencies and persistence-facing public surface. The main Mod's identity, version, nested project location, ordinary packaging boundary, and applicable editor policy are unchanged.

## Context

The repository owner asked for an intentionally empty in-game test Mod named `Blasphemous.CustomBackgrounds.TestMod`, modeled on the sibling `Blasphemous.NewbieEltonLibs.TestMod` project and the structure and conventions of `EltonZhang777/Blasphemous1_TemplateModRepo`. The existing `Blasphemous.CustomBackgrounds.Tests` project is an xUnit host with no product tests; it is not an in-game plugin. The new project therefore has to be distinguishable from that host and verifiable through an actual game load.

The main Mod target was `net35` and originally depended on Modding API 2.4.1 and Cheat Console 1.0.1. The game profile selected for verification already carries Modding API 3.0.1 and Cheat Console 1.1.0. Building the new probe and main Mod together exposed five compile errors in the main Mod: its old `IPersistentMod` implementation no longer exists in 3.0.1, and the framework now defines a `GlobalSaveData` type that collides with the Mod's own type name.

The repository owner approved this bounded revision: add the probe, align dependencies with the Modding API 3.0.1 generation, migrate the main Mod to the replacement persistence interface without redesigning its background behavior, verify one real launch, and restore the game profile's target-owned files afterward. Broader gameplay or product changes were not authorized.

## Decisions

### Companion project and package boundary

`Blasphemous.CustomBackgrounds.TestMod` is a sibling `net35` project in the existing solution, not a replacement for the xUnit project and not an addition to the main Mod package.

- Project, assembly, namespace, and generated Mod ID: `Blasphemous.CustomBackgrounds.TestMod`.
- Display name: `Custom Backgrounds Test Mod`.
- Author: `NewbieElton`.
- Version: `0.1.0`.
- Entry point: `Main : BaseUnityPlugin`, attributed with `[BepInPlugin(ModInfo.ModId, ModInfo.ModName, ModInfo.ModVersion)]` and `[BepInDependency("Blasphemous.ModdingAPI", "3.0.1")]`.
- Framework object: an empty `TestMod : BlasMod` subclass constructed in `Start`.
- Only probe output: one informational `STARTUP_READY` line prefixed by `[Blasphemous.CustomBackgrounds.TestMod]`. The project deliberately defines no commands, event handlers, configuration, resources, UI, patches, gameplay behavior, or calls into Custom Backgrounds' business APIs. Instantiating the empty subclass uses only the inherited Modding API base registration.

`TargetProjectReference.props` points at the main project. The Test Mod's `PackageVerificationMod` target builds through that reference and writes both built assemblies into `Blasphemous.CustomBackgrounds.TestMod/publish/Blasphemous.CustomBackgrounds.TestMod.zip`. The archive contains exactly `plugins/Blasphemous.CustomBackgrounds.TestMod.dll` and `plugins/CustomBackgrounds.dll`. It is a self-contained two-plugin verification input, not a second distributable copy of the main Mod's resources. The main package remains unchanged at 18 entries and does not absorb probe artifacts. The Test Mod is non-packable and generates no NuGet artifact. Packaging uses a unique staging folder under the ignored `obj/package/` build intermediates and publishes only the ZIP under this project's `publish/`.

No workflow file was changed. Existing hosted workflows are unobserved for this working-tree revision; a future commit would make their solution build include the new project.

### Dependency generation

The main Mod references Modding API 3.0.1 and Cheat Console 1.1.0, and its `BepInDependency` attributes declare those same versions. `Blasphemous.GameLibs` stays at the already-pinned 4.0.67 for the main Mod; the Test Mod also references GameLibs 4.0.67 and Modding API 3.0.1, with the `Microsoft.NETFramework.ReferenceAssemblies.net35` 1.0.3 build-time reference. The main Mod remains version 1.1.0 because this revision packages a compatibility update, not a new feature release. The user explicitly approved upgrading the main runtime dependencies to the Modding API 3.0.1 generation after the incompatibility was demonstrated.

### Slot persistence migration

The main `CustomBackgrounds` class now implements `ISlotPersistentMod<SlotSaveData>` instead of `IPersistentMod`.

- `SaveSlot()` returns a project-owned `SlotSaveData` whose `modMapMarks` list comes from `ModMapManager.GetCurrentMapMarksSaveData()`.
- `LoadSlot(SlotSaveData slotData)` copies the incoming `modMapMarks` into a new list and gives it to `ModMapManager.LoadMapMarksSaveData(...)`, preserving the copy-before-load behavior used by the old `LoadGame` body.
- `ResetSlot()` clears Mod map marks through `ModMapManager.ClearAllMapMarks()`, as the old `ResetGame` body did.
- `Persistence/SlotSaveData.cs` now derives from `Blasphemous.ModdingAPI.Persistence.SlotSaveData`, keeps `public List<ModMapMarkSaveData> modMapMarks = new();`, and drops the obsolete custom base constructor and payload ID. Type aliases in `CustomBackgrounds.cs` distinguish the project's `GlobalSaveData` and `SlotSaveData` from identically named framework types.

The old callback model (`SaveGame` returning data to the native persistence integration, plus `LoadGame` and `ResetGame`) is not present in 3.0.1. The new framework contract is data-oriented: it serializes a Mod's slot payload through its own dedicated modded-slot persistence. The public persistence members therefore change intentionally; retaining their old signatures was not possible while moving to the approved framework generation.

### Global data remains project-managed

The main Mod's existing `GlobalSaveData` was not converted to the framework's `IGlobalPersistentMod`. It remains the project's own class with `currentModMainMenuBg` and `unlockedBackgrounds`, serialized by its existing `FileHandler` code to `BackgroundSaveData.json` under `content/Custom Backgrounds/`. This revision neither relocates that file nor redesigns its schema or registry behavior. During the real launch an older selection and unlock names were not recognized by the existing background registry, so the Mod rewrote the file with an empty selection and empty unlocks. That was observed existing behavior, not a successful migration, and the file was restored from the approved backup.

### Save compatibility boundary

No bridge was added between the pre-3.0.1 native persistence payload and the newer framework slot storage. A compile and startup check cannot establish that old slots will deserialize into the new payload or round-trip. Compatibility with previously persisted slot data is unverified and not promised by this revision. Retaining or backing up existing saves before trying the updated Mod is required. The only save-related behavior verified in-game here was that a launch did not prevent both plugins from loading; slot save, load, and reset were not exercised.

## Consequences and verification

The build stays offline-capable after restore and needs no game installation. Both plugin projects target `net35`; the intentionally empty xUnit host remains `net48` and separate from the real-game probe. Building for verification does not enable game deployment: `DeployToGame` still belongs only to the main Mod's packaging targets. The approved run used the two-DLL probe archive with a managed profile workflow, not that switch.

The full verification record is [Test Mod and Modding API 3.0.1 verification](../verification/2026-12-23-test-mod-modding-api-3.md). It distinguishes local build/package results, one observed game start, exact log evidence, restored target-owned files, retained runtime changes, and operations that were not run. [ADR-0001](0001-template-baseline-migration-boundaries.md) and the existing [acceptance matrix](../verification/acceptance-matrix.md) remain historical records for earlier revisions rather than evidence for this uncommitted change.
