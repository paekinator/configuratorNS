using System;
using UnityEngine;

/// <summary>
/// Space's "Decor on / Decor off" view toggle for the furnishings that arrive
/// with placed designs. It is a view state only: every DecorInstance keeps its
/// object, record and attachment, so saves, codes, captures and history are
/// untouched while decor is hidden, and decor placed while the toggle is off
/// arrives hidden until it is turned on. The choice is remembered for the
/// session, so leaving Space and coming back respects it. Design mode is not
/// affected: its decor is inactive while Space is open and is never reached.
/// </summary>
public static class SpaceDecorVisibility
{
    public static bool Visible { get; private set; } = true;

    /// <summary>Fired after the toggle changes (not on Apply).</summary>
    public static event Action Changed;

    /// <summary>True while Space is open and the toggle is off.</summary>
    public static bool HidesDecor => SpaceModeController.Active && !Visible;

    /// <summary>Button caption showing the current state.</summary>
    public static string Label => Visible ? "Decor on" : "Decor off";

    public static void Set(bool visible)
    {
        bool changed = Visible != visible;
        Visible = visible;
        Apply();
        if (changed) Changed?.Invoke();
    }

    public static void Toggle() => Set(!Visible);

    /// <summary>
    /// Bring every live decor item in line with the toggle. Only Space decor is
    /// active while Space is open, so Design decor is never touched; outside
    /// Space nothing is hidden.
    /// </summary>
    public static void Apply()
    {
        bool hide = HidesDecor;
        foreach (DecorInstance instance in UnityEngine.Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!instance.IsPreview) instance.SetHidden(hide);
    }
}
