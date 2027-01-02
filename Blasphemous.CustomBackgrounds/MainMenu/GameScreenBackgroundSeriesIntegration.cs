using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Production presentation port for the main-game death and victory positions. The runtime owns
/// selection and progress; this type only starts/ends one visible appearance, presents the emitted
/// candidate, and restores the native and ordinary background paths when managed ownership ends.
/// </summary>
internal sealed class GameScreenBackgroundSeriesIntegration
{
    private static readonly FieldInfo VictoryMessageMapField = typeof(UIController).GetField(
        "fullMessagesConfig",
        BindingFlags.Instance | BindingFlags.NonPublic);

    private sealed class ScreenSlot
    {
        internal readonly DisplayPosition Position;
        internal bool Visible;
        internal GameObject Root;
        internal UIController Controller;
        internal ScreenSeriesLifetimeWatcher Watcher;
        internal bool ManagedPresented;
        internal bool OrdinaryPresented;
        internal bool OrdinaryModsPresented;
        internal UIController.FullMensages? Message;
        internal long Generation;

        internal ScreenSlot(DisplayPosition position)
        {
            Position = position;
        }
    }

    private readonly BackgroundSeriesRuntime _runtime;
    private readonly MainMenuSeriesDiagnostics _diagnostics;
    private readonly ScreenSlot _death = new(DisplayPosition.Death);
    private readonly ScreenSlot _victory = new(DisplayPosition.Victory);
    private long _nextGeneration;
    private bool _shutDown;

    internal GameScreenBackgroundSeriesIntegration(
        BackgroundSeriesRuntime runtime,
        MainMenuSeriesDiagnostics diagnostics)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    internal long BeginDeath(UIController ui)
    {
        return Begin(_death, ui, null);
    }

    internal void CompleteDeath(long generation)
    {
        if (!IsCurrent(_death, generation))
        {
            return;
        }

        Conclude(_death);
    }

    internal void AbortDeath(long generation)
    {
        if (!IsCurrent(_death, generation))
        {
            return;
        }

        Conclude(_death);
    }

    internal long BeginVictory(UIController ui, UIController.FullMensages message)
    {
        return Begin(_victory, ui, message);
    }

    internal void CompleteVictory(long generation)
    {
        ScreenSlot slot = _victory;
        if (_shutDown || !IsCurrent(slot, generation))
        {
            return;
        }

        bool rootVisible = slot.Root != null && slot.Root.activeInHierarchy;
        if (rootVisible && slot.ManagedPresented)
        {
            // A full-message caller may finish its coroutine while keeping the root visible
            // (fadeOutTime < 0 or an externally driven hide). The managed candidate remains owned
            // for that appearance until the root is actually hidden or destroyed.
            return;
        }

        if (!rootVisible)
        {
            Conclude(slot);
            return;
        }

        // This is the legacy post-coroutine cleanup instant for an ordinary (or no-candidate)
        // appearance. Keep the runtime's appearance open until the still-visible root hides, but
        // hand the visible UI back exactly as the ordinary path does now.
        try
        {
            bool restoreOrdinaryCounterparts = slot.OrdinaryModsPresented;
            HideAllModBackgrounds(slot.Position);
            if (restoreOrdinaryCounterparts)
            {
                SetVictoryNativeAll(slot, true);
            }
            else
            {
                SetVictoryNativeForMessage(slot, slot.Message);
            }

            slot.ManagedPresented = false;
            slot.OrdinaryPresented = false;
            slot.OrdinaryModsPresented = false;
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not clean up the completed victory presentation: {exception.Message}");
        }
    }

    internal void AbortVictory(long generation)
    {
        if (!IsCurrent(_victory, generation))
        {
            return;
        }

        Conclude(_victory);
    }

    internal void OnScreenWatcherDisabled(DisplayPosition position, ScreenSeriesLifetimeWatcher watcher)
    {
        ScreenSlot slot = GetSlot(position);
        if (ReferenceEquals(slot.Watcher, watcher))
        {
            Conclude(slot);
        }
    }

    internal void OnScreenWatcherDestroyed(DisplayPosition position, ScreenSeriesLifetimeWatcher watcher)
    {
        ScreenSlot slot = GetSlot(position);
        if (ReferenceEquals(slot.Watcher, watcher))
        {
            Conclude(slot);
        }
    }

    public void Apply(BackgroundSeriesDisplayInstruction instruction)
    {
        if (instruction == null)
        {
            throw new ArgumentNullException(nameof(instruction));
        }

        ScreenSlot slot = instruction.Position == DisplayPosition.Death
            ? _death
            : instruction.Position == DisplayPosition.Victory
                ? _victory
                : null;
        if (slot == null)
        {
            throw new NotSupportedException($"No game-screen presentation adapter exists for {instruction.Position}.");
        }

        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            slot.ManagedPresented = false;
            if (!_shutDown && slot.Visible)
            {
                ShowOrdinary(slot);
            }

            return;
        }

        if (instruction.Action != BackgroundSeriesDisplayAction.ShowDirect
            || _shutDown
            || !slot.Visible)
        {
            throw new InvalidOperationException($"A direct series presentation requires an active {instruction.Position} screen.");
        }

        ShowManaged(slot, instruction);
    }

    internal void Shutdown()
    {
        if (_shutDown)
        {
            return;
        }

        _shutDown = true;
        ShutdownSlot(_death, null);
        ShutdownSlot(_victory, _victory.Message);
    }

    private long Begin(
        ScreenSlot slot,
        UIController ui,
        UIController.FullMensages? message)
    {
        if (_shutDown)
        {
            return 0;
        }

        long generation = 0;
        try
        {
            if (slot.Visible)
            {
                // A still-visible root means the previous native appearance was superseded before
                // its wrapper ended. Close that appearance before drawing the next one.
                Conclude(slot);
            }

            slot.Message = message;
            slot.Controller = ui;
            slot.Root = FindScreenRoot(slot.Position, ui);
            slot.Generation = ++_nextGeneration;
            generation = slot.Generation;
            slot.ManagedPresented = false;
            slot.OrdinaryPresented = false;
            slot.OrdinaryModsPresented = false;
            slot.Visible = true;
            try
            {
                AttachWatcher(slot);
            }
            catch (Exception exception)
            {
                // Wrapper completion remains the primary cleanup path. A missing watcher only
                // loses the additional root-disable/destroy observation for this appearance.
                _diagnostics.Error($"Background series could not watch the native {slot.Position} screen: {exception.Message}");
            }

            bool managed = false;
            try
            {
                managed = _runtime.OnPositionShown(slot.Position);
            }
            catch (Exception exception)
            {
                _diagnostics.Error($"Background series could not begin {slot.Position} presentation: {exception.Message}");
            }

            if (!managed && slot.Visible && !slot.OrdinaryPresented)
            {
                try
                {
                    ShowOrdinary(slot);
                }
                catch (Exception exception)
                {
                    _diagnostics.Error($"Background series could not install ordinary {slot.Position} presentation: {exception.Message}");
                }
            }

            return slot.Visible && slot.Generation == generation ? generation : 0;
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not establish {slot.Position} presentation: {exception.Message}");
            if (generation > 0 && IsCurrent(slot, generation))
            {
                try
                {
                    Conclude(slot);
                }
                catch (Exception cleanupException)
                {
                    _diagnostics.Error($"Background series could not roll back {slot.Position} presentation: {cleanupException.Message}");
                }
            }

            return 0;
        }
    }

    private void Conclude(ScreenSlot slot)
    {
        if (!slot.Visible)
        {
            return;
        }

        slot.Visible = false;
        ReleaseWatcher(slot);
        Exception firstFailure = null;
        try
        {
            CleanupAtEnd(slot);
        }
        catch (Exception exception)
        {
            firstFailure = exception;
        }

        try
        {
            _runtime.OnPositionHidden(slot.Position);
        }
        catch (Exception exception)
        {
            if (firstFailure == null)
            {
                firstFailure = exception;
            }

            _diagnostics.Error($"Background series could not end {slot.Position} presentation: {exception.Message}");
        }

        slot.Message = null;
        if (firstFailure != null)
        {
            _diagnostics.Error($"Background series could not release {slot.Position} visuals: {firstFailure.Message}");
        }
    }

    private void ShutdownSlot(ScreenSlot slot, UIController.FullMensages? message)
    {
        if (!slot.Visible)
        {
            return;
        }

        slot.Visible = false;
        ReleaseWatcher(slot);
        try
        {
            HideAllModBackgrounds(slot.Position);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not hide {slot.Position} backgrounds during teardown: {exception.Message}");
        }

        try
        {
            if (slot.Root != null)
            {
                if (slot.Position == DisplayPosition.Death)
                {
                    SetDeathNativeLayers(slot, true);
                }
                else
                {
                    SetVictoryNativeAll(slot, true);
                }
            }
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not restore native {slot.Position} layers during teardown: {exception.Message}");
        }

        slot.Root = null;
        slot.Controller = null;
        slot.Message = null;
        slot.ManagedPresented = false;
        slot.OrdinaryPresented = false;
        slot.OrdinaryModsPresented = false;
        slot.Generation = 0;
    }

    private void AttachWatcher(ScreenSlot slot)
    {
        if (slot.Root == null)
        {
            return;
        }

        ScreenSeriesLifetimeWatcher watcher = slot.Root.GetComponent<ScreenSeriesLifetimeWatcher>();
        if (watcher == null)
        {
            watcher = slot.Root.AddComponent<ScreenSeriesLifetimeWatcher>();
        }

        slot.Watcher = watcher;
        watcher.Owner = this;
        watcher.Position = slot.Position;
    }

    private static void ReleaseWatcher(ScreenSlot slot)
    {
        ScreenSeriesLifetimeWatcher watcher = slot.Watcher;
        slot.Watcher = null;
        if (watcher != null)
        {
            watcher.Owner = null;
        }
    }

    private void CleanupAtEnd(ScreenSlot slot)
    {
        Exception firstFailure = null;
        try
        {
            HideAllModBackgrounds(slot.Position);
        }
        catch (Exception exception)
        {
            firstFailure = exception;
        }

        try
        {
            if (slot.Root != null)
            {
                if (slot.Position == DisplayPosition.Death)
                {
                    SetDeathNativeLayers(slot, true);
                }
                else if (slot.Root.activeInHierarchy)
                {
                    SetVictoryNativeForMessage(slot, slot.Message);
                }
                else
                {
                    // The native full-message root hides itself at the end of a fade-out. Restore
                    // the same all-layers baseline as the ordinary victory wrapper for the next show.
                    SetVictoryNativeAll(slot, true);
                }
            }
        }
        catch (Exception exception)
        {
            if (firstFailure == null)
            {
                firstFailure = exception;
            }
        }

        slot.Root = null;
        slot.Controller = null;
        slot.ManagedPresented = false;
        slot.OrdinaryPresented = false;
        slot.OrdinaryModsPresented = false;
        if (firstFailure != null)
        {
            throw firstFailure;
        }
    }

    private void ShowManaged(ScreenSlot slot, BackgroundSeriesDisplayInstruction instruction)
    {
        BaseBackground target = null;
        if (instruction.IsOriginal)
        {
            string expected = slot.Position == DisplayPosition.Death
                ? BackgroundCandidateIds.VanillaDeath
                : BackgroundCandidateIds.VanillaVictory;
            if (!string.Equals(instruction.CandidateId, expected, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"'{instruction.CandidateId}' is not the {slot.Position} original.");
            }
        }
        else
        {
            target = FindEligibleMod(slot.Position, instruction.CandidateId);
            if (target == null)
            {
                throw new InvalidOperationException(
                    $"Candidate '{instruction.CandidateId}' is not a registered, unlocked, loaded {slot.Position} background.");
            }
        }

        if (slot.Root == null)
        {
            throw new InvalidOperationException($"The native {slot.Position} root is unavailable for direct presentation.");
        }

        // Invalidate the visible ownership flags before mutating the hierarchy. If activation or
        // layering throws, the runtime's RestoreOrdinary call cannot mistake a partial transition
        // for a previously completed presentation.
        slot.ManagedPresented = false;
        slot.OrdinaryPresented = false;
        slot.OrdinaryModsPresented = false;
        HideAllModBackgrounds(slot.Position);

        if (instruction.IsOriginal)
        {
            RestoreNativeBaseline(slot);
        }
        else
        {
            if (target.info.disablesVanillaCounterpart)
            {
                SuppressNativeLayers(slot);
            }
            else
            {
                RestoreNativeBaseline(slot);
            }

            target.SetActive(true);
        }

        slot.ManagedPresented = true;
    }

    private void ShowOrdinary(ScreenSlot slot)
    {
        if (slot.Root == null)
        {
            throw new InvalidOperationException($"The native {slot.Position} root is unavailable for ordinary presentation.");
        }

        slot.ManagedPresented = false;
        slot.OrdinaryPresented = false;
        slot.OrdinaryModsPresented = false;
        HideAllModBackgrounds(slot.Position);
        RestoreNativeBaseline(slot);

        if (slot.Position == DisplayPosition.Death)
        {
            List<DeathBackground> activeBackgrounds = BackgroundRegister.DeathBackgrounds
                .SelectUnlocked(true)
                .Where(x => Core.Events.GetFlag(x.info.activeFlag))
                .ToList();
            if (activeBackgrounds.Count > 1)
            {
                _diagnostics.Warn("More than one DeathBackgrounds are active simultaneously!");
            }

            if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart))
            {
                SetDeathNativeLayers(slot, false);
            }

            activeBackgrounds.ForEach(x => x.SetActive(true));
            slot.OrdinaryModsPresented = activeBackgrounds.Count > 0;
        }
        else
        {
            UIController.FullMensages? message = slot.Message;
            List<VictoryBackground> activeBackgrounds = BackgroundRegister.VictoryBackgrounds
                .SelectUnlocked(true)
                .Where(x => Core.Events.GetFlag(x.info.activeFlag)
                    && message.HasValue
                    && x.victoryType == message.Value)
                .ToList();
            if (activeBackgrounds.Count > 1)
            {
                _diagnostics.Warn("More than one VictoryBackgrounds are active simultaneously!");
            }

            if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart))
            {
                SetVictoryNativeAll(slot, false);
            }

            activeBackgrounds.ForEach(x => x.SetActive(true));
            slot.OrdinaryModsPresented = activeBackgrounds.Count > 0;
        }

        slot.OrdinaryPresented = true;
    }

    private static BaseBackground FindEligibleMod(DisplayPosition position, string candidateId)
    {
        IEnumerable<BaseBackground> candidates = position == DisplayPosition.Death
            ? BackgroundRegister.DeathBackgrounds.Cast<BaseBackground>()
            : BackgroundRegister.VictoryBackgrounds.Cast<BaseBackground>();
        return candidates.FirstOrDefault(x =>
            string.Equals(x.info.name, candidateId, StringComparison.Ordinal)
            && x.isUnlocked
            && x.HasValidLoadedAsset);
    }

    private static void HideAllModBackgrounds(DisplayPosition position)
    {
        IEnumerable<BaseBackground> backgrounds = position == DisplayPosition.Death
            ? BackgroundRegister.DeathBackgrounds.Cast<BaseBackground>()
            : BackgroundRegister.VictoryBackgrounds.Cast<BaseBackground>();
        // Materialize first so an unusual failure in one layer cannot change the enumeration.
        List<BaseBackground> list = backgrounds.ToList();
        foreach (BaseBackground background in list)
        {
            background.SetActive(false);
        }
    }

    private static void RestoreNativeBaseline(ScreenSlot slot)
    {
        if (slot.Position == DisplayPosition.Death)
        {
            SetDeathNativeLayers(slot, true);
        }
        else
        {
            SetVictoryNativeForMessage(slot, slot.Message);
        }
    }

    private static void SuppressNativeLayers(ScreenSlot slot)
    {
        if (slot.Position == DisplayPosition.Death)
        {
            SetDeathNativeLayers(slot, false);
        }
        else
        {
            SetVictoryNativeAll(slot, false);
        }
    }

    private static void SetDeathNativeLayers(ScreenSlot slot, bool active)
    {
        GameObject root = RequireRoot(slot);
        Transform main = RequireChild(root.transform, "Main Interface");
        FindRequired(main, "DeathMessage").gameObject.SetActive(active);
        FindRequired(main, "Background").gameObject.SetActive(active);
    }

    private static void SetVictoryNativeForMessage(ScreenSlot slot, UIController.FullMensages? message)
    {
        Dictionary<UIController.FullMensages, GameObject> config = RequireVictoryMessageMap(slot);
        foreach (KeyValuePair<UIController.FullMensages, GameObject> pair in config)
        {
            if (pair.Value != null)
            {
                pair.Value.SetActive(message.HasValue && pair.Key == message.Value);
            }
        }
    }

    private static void SetVictoryNativeAll(ScreenSlot slot, bool active)
    {
        Dictionary<UIController.FullMensages, GameObject> config = RequireVictoryMessageMap(slot);
        foreach (KeyValuePair<UIController.FullMensages, GameObject> pair in config)
        {
            if (pair.Value != null)
            {
                pair.Value.SetActive(active);
            }
        }
    }

    private static Dictionary<UIController.FullMensages, GameObject> RequireVictoryMessageMap(ScreenSlot slot)
    {
        if (slot.Controller == null || VictoryMessageMapField == null)
        {
            throw new InvalidOperationException("The native victory-message mapping is unavailable.");
        }

        Dictionary<UIController.FullMensages, GameObject> config =
            VictoryMessageMapField.GetValue(slot.Controller) as Dictionary<UIController.FullMensages, GameObject>;
        if (config == null || config.Count == 0)
        {
            throw new InvalidOperationException("The native victory-message mapping is empty.");
        }

        return config;
    }

    private static GameObject RequireRoot(ScreenSlot slot)
    {
        if (slot.Root == null)
        {
            throw new InvalidOperationException($"The native {slot.Position} root is unavailable.");
        }

        return slot.Root;
    }

    private static Transform RequireChild(Transform parent, string path)
    {
        Transform child = parent.Find(path);
        if (child == null)
        {
            throw new InvalidOperationException($"The native screen hierarchy is missing '{path}'.");
        }

        return child;
    }

    private static Transform FindRequired(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        if (child == null)
        {
            throw new InvalidOperationException($"The native screen hierarchy is missing '{name}'.");
        }

        return child;
    }

    private static GameObject FindScreenRoot(DisplayPosition position, UIController ui)
    {
        string relative = position == DisplayPosition.Death ? "Content/UI_DEAD_SCREEN" : "Content/UI_FULLMESSAGES";
        string scenePath = "Game UI/" + relative;
        Transform fromController = ui != null ? ui.transform.Find(relative) : null;
        if (fromController != null)
        {
            return fromController.gameObject;
        }

        GameObject fromScene = GameObject.Find(scenePath);
        if (fromScene == null)
        {
            ModLog.Warn($"Background series could not locate the native {position} screen root.");
        }

        return fromScene;
    }

    private ScreenSlot GetSlot(DisplayPosition position)
    {
        return position == DisplayPosition.Death ? _death : _victory;
    }

    private static bool IsCurrent(ScreenSlot slot, long generation)
    {
        return generation > 0 && slot.Visible && slot.Generation == generation;
    }
}

/// <summary>Watches the native screen root's active lifetime for one managed appearance.</summary>
internal sealed class ScreenSeriesLifetimeWatcher : MonoBehaviour
{
    internal GameScreenBackgroundSeriesIntegration Owner;
    internal DisplayPosition Position;

    private void OnDisable()
    {
        Owner?.OnScreenWatcherDisabled(Position, this);
    }

    private void OnDestroy()
    {
        Owner?.OnScreenWatcherDestroyed(Position, this);
    }
}
