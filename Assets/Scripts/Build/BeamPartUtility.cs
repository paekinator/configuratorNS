using System;
using UnityEngine;

/// <summary>
/// Centralizes the V/H/T/L part-id convention and twist peg identity
/// (Peg A attaches to H / Peg B attaches to V).
///
/// L* is the Load Bearing Bar (catalogue "Load Bearing Bar H{n}", see
/// <see cref="Naming"/>). It is "horizontal-like" for placement — it plugs
/// a peg into a free hole and spans between frames exactly like an H — but
/// it is deliberately NOT "horizontal": only H roots define panel bays, so a
/// bar never creates, splits or removes a panel slot, and it may live inside
/// a bay that already holds a panel.
/// </summary>
internal static class BeamPartUtility
{
    public static bool IsVertical(string partId)
    {
        return StartsWith(partId, 'V');
    }

    public static bool IsHorizontal(string partId)
    {
        return StartsWith(partId, 'H');
    }

    public static bool IsTwist(string partId)
    {
        return StartsWith(partId, 'T');
    }

    public static bool IsLoadBearingBar(string partId)
    {
        return StartsWith(partId, 'L');
    }

    /// <summary>Parts that place through the H pipeline: H, T (twist) and L (load bearing bar).</summary>
    public static bool IsHorizontalLike(string partId)
    {
        return IsHorizontal(partId) || IsTwist(partId) || IsLoadBearingBar(partId);
    }

    public static bool IsBeam(string partId)
    {
        return IsVertical(partId) || IsHorizontalLike(partId);
    }

    public static BeamKind GetKind(string partId)
    {
        if (IsVertical(partId)) return BeamKind.V;
        if (IsHorizontal(partId)) return BeamKind.H;
        if (IsTwist(partId)) return BeamKind.TwistH;
        if (IsLoadBearingBar(partId)) return BeamKind.LoadBearing;
        return BeamKind.Unknown;
    }

    public static bool IsLoadBearingRoot(Transform root)
    {
        if (root == null)
            return false;
        return IsLoadBearingBar(root.name);
    }

    /// <summary>
    /// Peg A always attaches to a horizontal frame (H).
    /// Peg B always attaches to a vertical post (V).
    /// </summary>
    public static bool IsTwistPegB(AttachmentPoint peg)
    {
        if (peg == null)
            return false;
        if (peg.twistEndId == 1)
            return true;
        if (peg.twistEndId == 0)
            return false;
        string n = peg.name;
        return !string.IsNullOrEmpty(n) &&
               n.IndexOf("Peg_B", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsTwistPegA(AttachmentPoint peg)
    {
        if (peg == null)
            return false;
        if (peg.twistEndId == 0)
            return true;
        if (peg.twistEndId == 1)
            return false;
        string n = peg.name;
        return !string.IsNullOrEmpty(n) &&
               n.IndexOf("Peg_A", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public static bool IsTwistRoot(Transform root)
    {
        if (root == null)
            return false;
        return IsTwist(root.name);
    }

    private static bool StartsWith(string value, char prefix)
    {
        return !string.IsNullOrEmpty(value) &&
               char.ToUpperInvariant(value[0]) == char.ToUpperInvariant(prefix);
    }
}
