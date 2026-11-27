using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Bridge to the existing configuration capture, replay and histories.</summary>
public static class DecorScene
{
    public static Vector3 FromMetres(float x, float y, float z) => new Vector3(x, y, z) * NeospaceUnits.Mm(1000f);
    public static Vector3 ToMetres(Vector3 value) => value / NeospaceUnits.Mm(1000f);

    public static List<DecorRecord> Capture()
    {
        var records = new List<DecorRecord>();
        foreach (DecorInstance instance in UnityEngine.Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!instance.IsPreview && instance.Record != null) records.Add(instance.Capture());
        records.Sort((a, b) => string.CompareOrdinal(a.InstanceId, b.InstanceId));
        return records;
    }

    public static DecorInstance Create(DecorRecord record)
    {
        var instance = new GameObject("Decor").AddComponent<DecorInstance>();
        instance.Initialize(record);
        return instance;
    }

    public static void Restore(IEnumerable<DecorRecord> records)
    {
        Clear();
        var instances = new List<DecorInstance>();
        if (records != null)
            foreach (DecorRecord record in records) instances.Add(Create(record));
        ResolveAttachments(instances);
        DecorController.NotifyUI();
    }

    /// <summary>Bind every reference before settling child poses, regardless of save order.</summary>
    public static void ResolveAttachments(List<DecorInstance> instances)
    {
        foreach (DecorInstance instance in instances) instance.ResolveAttachment(deferPose: true);
        foreach (DecorInstance instance in instances) instance.SettleLoadedPose();
    }

    public static void Clear()
    {
        if (DecorController.Instance != null)
        { DecorController.Instance.CancelPlacement(); DecorController.Instance.Select(null); }
        foreach (DecorInstance instance in UnityEngine.Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
        {
            if (instance.IsPreview) continue;
            instance.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(instance.gameObject);
        }
        DecorController.NotifyUI();
    }

    public static void NotifyChanged()
    {
        if (SpaceModeController.Active) SpaceModeController.RecordDecorChange();
        else BuildHistory.NotifyChanged();
        DecorController.NotifyUI();
    }

    // ------------------------------------------------------------------
    // Decor that belongs to a set of supports
    // ------------------------------------------------------------------

    /// <summary>
    /// The one membership rule for "the decor that belongs to these supports":
    /// every record whose SurfaceId is one of <paramref name="surfaceIds"/> or
    /// whose ParentInstanceId is one of <paramref name="parentIds"/>, and then
    /// everything parented to those items, walking the whole parent chain (a
    /// book on a mattress on a frame goes with the frame). Copying a selection,
    /// saving a design and deleting a support all use this so they can never
    /// disagree about what travels with a frame, a panel or a placed piece.
    /// </summary>
    public static HashSet<string> AttachedIds(IEnumerable<DecorRecord> records,
        ICollection<string> surfaceIds, ICollection<string> parentIds)
    {
        var included = new HashSet<string>(StringComparer.Ordinal);
        var list = records as IList<DecorRecord> ?? new List<DecorRecord>(records ?? Array.Empty<DecorRecord>());
        foreach (DecorRecord record in list)
        {
            if (record == null || string.IsNullOrEmpty(record.InstanceId)) continue;
            bool onSurface = surfaceIds != null && !string.IsNullOrEmpty(record.SurfaceId) && surfaceIds.Contains(record.SurfaceId);
            bool onParent = parentIds != null && !string.IsNullOrEmpty(record.ParentInstanceId) && parentIds.Contains(record.ParentInstanceId);
            if (onSurface || onParent) included.Add(record.InstanceId);
        }
        for (int pass = 0; pass < list.Count; pass++)
        {
            bool changed = false;
            foreach (DecorRecord record in list)
                if (record != null && !string.IsNullOrEmpty(record.ParentInstanceId) && included.Contains(record.ParentInstanceId))
                    changed |= included.Add(record.InstanceId);
            if (!changed) break;
        }
        return included;
    }

    /// <summary>
    /// Surface identities of live supports (beam roots, panel objects, Space
    /// pieces). Identity reads components on active objects only, so take it
    /// BEFORE a support is deactivated or destroyed.
    /// </summary>
    public static HashSet<string> SurfaceIds(IEnumerable<Transform> supports)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (supports == null) return ids;
        foreach (Transform support in supports)
        {
            if (support == null) continue;
            string id = DecorSurface.Identity(support);
            if (!string.IsNullOrEmpty(id)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>
    /// Live, non-preview decor that belongs to <paramref name="supports"/> (by
    /// surface identity) or to <paramref name="parentIds"/> (Space piece ids or
    /// decor ids), including everything parented to it.
    /// </summary>
    public static List<DecorInstance> CollectAttached(IEnumerable<Transform> supports, IEnumerable<string> parentIds)
    {
        HashSet<string> surfaces = SurfaceIds(supports);
        HashSet<string> parents = null;
        if (parentIds != null)
        {
            parents = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in parentIds)
                if (!string.IsNullOrEmpty(id)) parents.Add(id);
        }
        var result = new List<DecorInstance>();
        if (surfaces.Count == 0 && (parents == null || parents.Count == 0)) return result;

        var instances = new List<DecorInstance>();
        var records = new List<DecorRecord>();
        foreach (DecorInstance instance in UnityEngine.Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
        {
            if (instance.IsPreview || instance.Record == null) continue;
            instances.Add(instance);
            records.Add(instance.Capture());
        }
        HashSet<string> ids = AttachedIds(records, surfaces, parents);
        foreach (DecorInstance instance in instances)
            if (ids.Contains(instance.InstanceId)) result.Add(instance);
        return result;
    }

    /// <summary>
    /// Delete the decor that belongs to supports about to disappear. Call it
    /// before the supports are deactivated and before the caller records its
    /// own history step (BuildHistory.NotifyChanged or SpaceHistory.Record), so
    /// the snapshot omits the decor and undo brings it back with its support.
    /// Makes no history call of its own.
    /// </summary>
    public static int RemoveAttached(IEnumerable<Transform> supports, IEnumerable<string> parentIds)
        => Remove(CollectAttached(supports, parentIds));

    /// <summary>Destroy these decor items now. No history call: the caller's own change record follows.</summary>
    public static int Remove(IEnumerable<DecorInstance> instances)
    {
        int removed = 0;
        if (instances == null) return 0;
        foreach (DecorInstance instance in instances)
        {
            if (instance == null) continue;
            Drop(instance);
            instance.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(instance.gameObject);
            removed++;
        }
        if (removed > 0) DecorController.NotifyUI();
        return removed;
    }

    /// <summary>
    /// Take decor out of the scene together with a support that a batch may
    /// still abort: deactivated now and handed to the caller's journal, which
    /// destroys the objects on commit or reactivates them on abort. Without a
    /// journal the decor is destroyed immediately.
    /// </summary>
    public static void Retire(List<DecorInstance> instances, List<GameObject> journal)
    {
        if (instances == null || instances.Count == 0) return;
        if (journal == null) { Remove(instances); return; }
        foreach (DecorInstance instance in instances)
        {
            if (instance == null) continue;
            Drop(instance);
            instance.gameObject.SetActive(false);
            journal.Add(instance.gameObject);
        }
        DecorController.NotifyUI();
    }

    static void Drop(DecorInstance instance)
    {
        if (DecorController.Instance != null && DecorController.Instance.Selected == instance)
            DecorController.Instance.Select(null);
    }
}
