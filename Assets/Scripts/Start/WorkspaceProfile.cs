using System;
using UnityEngine;

/// <summary>
/// How much of the software a person sees, decided by what they are here to
/// do rather than by who they are.
///
///   Furnish     fitting out a space with designs. Space workspace.
///   Customise   making a product; lands on quick tools, with single parts
///               one click away on the Parts row.
///   Design      making a product; lands on the Parts row.
///   Engineering Design, plus the Precise camera and the design code in the
///               Build Kit for hand-off.
///
/// A profile never takes a control away. Every row and tab stays on offer;
/// the profile only picks where the Add column lands, the camera, and the
/// hand-off extras in the Build Kit. (Hiding the Parts row for the simple
/// profiles read as "the Parts button no longer exists".)
///
/// The start screen sets it from the goal; the Controls selector in View
/// changes it any time ("Simple", "Full", "Engineering"). It is a device
/// preference, not design state: two people opening the same design may see
/// different controls, and the design does not care. Accounts will set the
/// default later; until then it is local.
/// </summary>
public enum WorkspaceProfileKind
{
    Furnish,
    Customise,
    Design,
    Engineering
}

public static class WorkspaceProfile
{
    const string PrefKey = "neospace.profile.v1";

    static WorkspaceProfileKind? _current;

    /// <summary>Raised after the profile changes.</summary>
    public static event Action Changed;

    public static WorkspaceProfileKind Current
    {
        get
        {
            // Batch validation shares this machine's preferences with the
            // editor; a person's "Simple" choice must not land a regression
            // that expects the parts palette on quick tools.
            if (Application.isBatchMode)
                return WorkspaceProfileKind.Design;
            if (_current == null)
                _current = (WorkspaceProfileKind)PlayerPrefs.GetInt(PrefKey, (int)WorkspaceProfileKind.Design);
            return _current.Value;
        }
    }

    public static void Set(WorkspaceProfileKind kind)
    {
        if (_current == kind)
            return;
        _current = kind;
        PlayerPrefs.SetInt(PrefKey, (int)kind);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// Where the Add column lands: Full and Engineering on the Parts row, the
    /// simple profiles on Quick tools. Both rows stay on offer either way.
    /// </summary>
    public static bool StartsOnParts =>
        Current == WorkspaceProfileKind.Design || Current == WorkspaceProfileKind.Engineering;

    public static bool IsEngineering => Current == WorkspaceProfileKind.Engineering;

    /// <summary>Which of the three Controls positions a profile sits on.</summary>
    public static string ControlsLabel(WorkspaceProfileKind kind)
    {
        switch (kind)
        {
            case WorkspaceProfileKind.Design: return "Full";
            case WorkspaceProfileKind.Engineering: return "Engineering";
            default: return "Simple";
        }
    }
}
