using System.Collections.Generic;
using UnityEngine;

public class SelectableBeam : MonoBehaviour
{
    [Header("Visuals")]
    public Material selectionMaterial;

    private bool _selected;
    private Renderer[] _renderers;
    private readonly Dictionary<Renderer, Material[]> _originalMats = new Dictionary<Renderer, Material[]>();

    public List<GameObject> veneerStrips = new List<GameObject>(); // populated by PanelSlotManager pairing rebuild (runtime)
    void Awake()
    {
        _renderers = GetComponentsInChildren<Renderer>(true);

        _originalMats.Clear();
        foreach (var r in _renderers)
        {
            if (r == null) continue;
            _originalMats[r] = r.sharedMaterials;
        }
    }

    public void SetSelected(bool selected)
    {
        if (_selected == selected) return;
        _selected = selected;

        if (_renderers == null) return;

        foreach (var r in _renderers)
        {
            if (r == null) continue;

            if (_selected)
            {
                if (selectionMaterial == null) continue;

                // Replace ALL sub-materials with selection material
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    mats[i] = selectionMaterial;

                r.sharedMaterials = mats;
            }
            else
            {
                if (_originalMats.TryGetValue(r, out var orig))
                    r.sharedMaterials = orig;
            }
        }

        // A colour can change while the selection highlight is showing.
        // Resolve the current panel colour now instead of displaying its old
        // snapshot until the finish controller's next retry poll.
        if (!selected)
        {
            PanelInstance panel = GetComponentInParent<PanelInstance>();
            if (panel != null)
                FinishStyleController.RestylePanelNow(panel.gameObject);
        }
    }

    public bool IsSelected() => _selected;

    /// <summary>
    /// Re-capture the current materials as the ones deselection restores.
    /// The finish palette restyles panels at runtime; without this, a
    /// selected-then-deselected panel would flash back to its pre-palette
    /// materials.
    /// </summary>
    public void RefreshOriginalMaterials()
    {
        if (_selected)
            return;
        _renderers = GetComponentsInChildren<Renderer>(true);
        _originalMats.Clear();
        foreach (var r in _renderers)
        {
            if (r == null) continue;
            _originalMats[r] = r.sharedMaterials;
        }
    }
}
