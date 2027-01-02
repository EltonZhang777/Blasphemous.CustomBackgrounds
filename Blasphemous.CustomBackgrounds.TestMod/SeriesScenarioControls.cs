using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using System;
using System.Reflection;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Test-only operator triggers. They invoke existing native entry points or toggle the test
/// plugin's own ordinary-background flags. They never present, select, or clean up series visuals.
/// </summary>
internal sealed class SeriesScenarioControls
{
    internal const string DeathAFlag = "custom_backgrounds_series_death_fixture_a";
    internal const string DeathBFlag = "custom_backgrounds_series_death_fixture_b";
    internal const string VictoryBossFlag = "custom_backgrounds_series_victory_fixture_a";
    internal const string VictoryConfessorFlag = "custom_backgrounds_series_victory_fixture_b";
    internal const string VictoryEndBossFlag = "custom_backgrounds_series_victory_fixture_c";
    internal const string VictoryBossAltFlag = "custom_backgrounds_series_victory_fixture_d";
    private const float ExternalHideDelay = 5.75f;
    private GameObject? _externalHideRoot;
    private float _externalHideAt = -1f;

    internal void Poll()
    {
        PollDeferredExternalHide();
        bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (!control || !shift || alt)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Q))
        {
            ToggleFlag(DeathAFlag, "death-a");
        }
        else if (Input.GetKeyDown(KeyCode.Z))
        {
            ResetOrdinaryFlags();
        }
        else if (Input.GetKeyDown(KeyCode.W))
        {
            ToggleFlag(DeathBFlag, "death-b");
        }
        else if (Input.GetKeyDown(KeyCode.E))
        {
            ToggleFlag(VictoryBossFlag, "victory-boss");
        }
        else if (Input.GetKeyDown(KeyCode.R))
        {
            ToggleFlag(VictoryConfessorFlag, "victory-confessor");
        }
        else if (Input.GetKeyDown(KeyCode.T))
        {
            ToggleFlag(VictoryEndBossFlag, "victory-endboss");
        }
        else if (Input.GetKeyDown(KeyCode.Y))
        {
            ToggleFlag(VictoryBossAltFlag, "victory-boss-alt");
        }
        else if (Input.GetKeyDown(KeyCode.K))
        {
            TriggerRealDeath();
        }
        else if (Input.GetKeyDown(KeyCode.B))
        {
            TriggerVictory("boss-defeated", UIController.FullMensages.BossDefeated);
        }
        else if (Input.GetKeyDown(KeyCode.N))
        {
            TriggerVictory("confessor-area", UIController.FullMensages.ConfessorArea);
        }
        else if (Input.GetKeyDown(KeyCode.M))
        {
            TriggerVictory("endboss-defeated", UIController.FullMensages.EndBossDefeated);
        }
        else if (Input.GetKeyDown(KeyCode.V))
        {
            TriggerDeferredVictory();
        }
    }

    private static void ResetOrdinaryFlags()
    {
        string[] flags =
        {
            DeathAFlag,
            DeathBFlag,
            VictoryBossFlag,
            VictoryConfessorFlag,
            VictoryEndBossFlag,
            VictoryBossAltFlag
        };
        try
        {
            foreach (string flag in flags)
            {
                Core.Events.SetFlag(flag, false);
            }

            ModLog.Info("[SERIES_CONTROL] action=reset-ordinary flags=" + flags.Length + " after=False");
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CONTROL] action=reset-ordinary failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void ToggleFlag(string flag, string label)
    {
        try
        {
            bool before = Core.Events.GetFlag(flag);
            Core.Events.SetFlag(flag, !before);
            bool after = Core.Events.GetFlag(flag);
            ModLog.Info("[SERIES_CONTROL] action=toggle-ordinary label=" + label
                + " flag=" + flag + " before=" + before + " after=" + after);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CONTROL] action=toggle-ordinary label=" + label
                + " failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void TriggerRealDeath()
    {
        try
        {
            if (Core.Logic == null || Core.Logic.Penitent == null)
            {
                ModLog.Warn("[SERIES_CONTROL] action=trigger-death accepted=False reason=no-active-penitent");
                return;
            }

            if (Core.Logic.Penitent.Status.Dead)
            {
                ModLog.Warn("[SERIES_CONTROL] action=trigger-death accepted=False reason=penitent-already-dead");
                return;
            }

            ModLog.Info("[SERIES_CONTROL] action=trigger-death via=Penitent.Kill");
            Core.Logic.Penitent.Kill();
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CONTROL] action=trigger-death failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void TriggerVictory(string label, UIController.FullMensages message)
    {
        try
        {
            UIController ui = UIController.instance;
            if (ui == null)
            {
                ModLog.Warn("[SERIES_CONTROL] action=trigger-victory label=" + label + " accepted=False reason=no-ui-controller");
                return;
            }

            ModLog.Info("[SERIES_CONTROL] action=trigger-victory label=" + label
                + " via=UIController.ShowFullMessage message=" + message
                + " totalTime=5 fadeIn=0.5 fadeOut=0.75");
            ui.ShowFullMessage(message, 5f, 0.5f, 0.75f);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CONTROL] action=trigger-victory label=" + label
                + " failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private void TriggerDeferredVictory()
    {
        try
        {
            UIController ui = UIController.instance;
            if (ui == null)
            {
                ModLog.Warn("[SERIES_CONTROL] action=trigger-deferred-victory label=boss-defeated accepted=False reason=no-ui-controller");
                return;
            }

            FieldInfo? field = typeof(UIController).GetField("fullMessages", BindingFlags.Instance | BindingFlags.NonPublic);
            GameObject? root = field == null ? null : field.GetValue(ui) as GameObject;
            if (root == null)
            {
                ModLog.Warn("[SERIES_CONTROL] action=trigger-deferred-victory label=boss-defeated accepted=False reason=no-full-messages-root");
                return;
            }

            ModLog.Info("[SERIES_CONTROL] action=trigger-deferred-victory label=boss-defeated"
                + " via=UIController.ShowFullMessage message=BossDefeated totalTime=5 fadeIn=0.5 fadeOut=-1"
                + " externalHideDelay=5.75 realtime-seconds externalHideVia=SetActive(false)");
            ui.ShowFullMessage(UIController.FullMensages.BossDefeated, 5f, 0.5f, -1f);
            _externalHideRoot = root;
            _externalHideAt = Time.realtimeSinceStartup + ExternalHideDelay;
        }
        catch (Exception exception)
        {
            _externalHideRoot = null;
            _externalHideAt = -1f;
            ModLog.Error("[SERIES_CONTROL] action=trigger-deferred-victory failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private void PollDeferredExternalHide()
    {
        if (_externalHideAt < 0f || Time.realtimeSinceStartup < _externalHideAt)
        {
            return;
        }

        GameObject? root = _externalHideRoot;
        _externalHideRoot = null;
        _externalHideAt = -1f;
        if (root == null)
        {
            ModLog.Warn("[SERIES_CONTROL] action=external-hide-victory skipped=True reason=root-already-destroyed");
            return;
        }

        try
        {
            root.SetActive(false);
            ModLog.Info("[SERIES_CONTROL] action=external-hide-victory root=" + root.name + " via=SetActive(false)");
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CONTROL] action=external-hide-victory failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }
}
