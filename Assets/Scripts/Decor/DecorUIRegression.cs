#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Exercises the baked Decor controls after WorkflowUIRegression loads the real
/// scene. No project is written, production art is fabricated or user history kept.
/// </summary>
public static class DecorUIRegression
{
    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0;
        void Check(bool pass, string message)
        {
            checks++;
            if (!pass) failure("Decor UI: " + message);
        }

        DockTabs dock = Object.FindFirstObjectByType<DockTabs>();
        DecorPanelUI panel = Object.FindFirstObjectByType<DecorPanelUI>(FindObjectsInactive.Include);
        Check(dock != null && panel != null, "The real scene must contain its baked Decor tab and panel.");
        if (dock == null || panel == null) yield break;
        Check(panel.search != null && panel.category != null && panel.gallery != null && panel.missingButton != null,
            "Search, category, gallery and missing-item controls must be assigned.");
        if (panel.search == null || panel.category == null || panel.gallery == null || panel.missingButton == null) yield break;

        DecorController controller = DecorController.Ensure();
        DockTabs.Mode oldMode = dock.CurrentMode;
        DockTabs.Page oldPage = dock.CurrentPage;
        string oldSearch = panel.search.text;
        int oldCategory = panel.category.value;
        DecorInstance oldSelection = controller.Selected;
        GameObject oldFocus = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        var buildHistory = new HistoryState(Object.FindFirstObjectByType<BuildHistory>());
        var spaceHistory = new HistoryState(Object.FindFirstObjectByType<SpaceHistory>());
        bool oldSuspended = BuildHistory.Suspended;
        List<DecorRecord> before = DecorScene.Capture();
        string fixtureId = "decor-ui-regression-" + Guid.NewGuid().ToString("N");
        DecorInstance fixture = null;
        var sizeFixtures = new List<DecorInstance>();
        SpaceModeController spaceMode = Object.FindFirstObjectByType<SpaceModeController>();
        bool enteredSpace = false;
        Canvas canvas = Object.FindFirstObjectByType<Canvas>();
        RectTransform dockBody = canvas != null
            ? UIChrome.FindPanel(canvas.transform, UIChrome.DockBodyPath) as RectTransform : null;

        try
        {
            BuildHistory.Suspended = true;
            controller.Select(null);
            foreach (DockTabs.Mode mode in new[] { DockTabs.Mode.Design, DockTabs.Mode.Space })
            {
                dock.SetMode(mode);
                DockTabs.Tab tab = dock.tabs.Find(t => t.mode == mode && t.page == DockTabs.Page.Decor);
                Check(tab != null && tab.button != null && tab.label.text == "Decor", mode + " needs a labelled Decor tab.");
                if (tab == null || tab.button == null) continue;
                tab.button.onClick.Invoke();
                yield return null;
                Check(dock.CurrentPage == DockTabs.Page.Decor && panel.gameObject.activeInHierarchy,
                    mode + " Decor click must open the shared dock page.");
                Check(!dock.ShowingBuild && (dock.partsPage == null || !dock.partsPage.activeSelf) &&
                    (dock.guidedPage == null || !dock.guidedPage.activeSelf),
                    mode + " Decor must leave the structural tool pages hidden.");
            }
            // Only the dock's tab presentation is switched above; structural
            // workspace mode and scene contents remain untouched.
            dock.SetMode(SpaceModeController.Active ? DockTabs.Mode.Space : DockTabs.Mode.Design);
            dock.Show(DockTabs.Page.Decor);
            panel.category.value = 0;
            panel.search.text = string.Empty;
            panel.ShowLibrary();
            yield return null;
            Check(ActiveCards(panel).Count == DecorLibrary.RequiredInventoryCount,
                "Every required catalogue item must appear with no filters.");
            Check(panel.category.options.Count == DecorLibrary.Categories.Count + 1,
                "Category picker must contain every category and All categories.");
            yield return Capture("Logs/decor-library-ui.png", failure);

            panel.search.text = "notebook";
            yield return null;
            Check(HasNamedCard(panel, "Notebook"), "Name search must find Notebook.");
            panel.search.text = "hardcover";
            yield return null;
            Check(HasNamedCard(panel, "Book"), "Keyword search must find Book from hardcover.");
            panel.search.text = "lighting";
            yield return null;
            Check(ActiveCards(panel).Count > 0, "Category names must be searchable.");
            panel.search.text = string.Empty;
            int category = panel.category.options.FindIndex(option => option.text == "Lighting");
            Check(category > 0, "Lighting must be an available filter.");
            if (category > 0)
            {
                panel.category.value = category;
                yield return null;
                List<GameObject> cards = ActiveCards(panel);
                Check(cards.Count > 0, "Category selection must keep matching entries.");
                foreach (GameObject card in cards)
                    Check(card.transform.Find("Details").GetComponent<TMP_Text>().text == "Lighting",
                        "Lighting filter must exclude unrelated categories.");
            }
            panel.category.value = 0;
            panel.search.text = "zzzz-no-such-decor-zzzz";
            yield return null;
            Check(ActiveCards(panel).Count == 0 && panel.message != null && panel.message.gameObject.activeSelf &&
                panel.message.text.Contains("No decor matches"), "An empty search must show a clear no-results message.");

            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(panel.search.gameObject);
                panel.search.ActivateInputField();
                yield return null;
                MethodInfo typing = typeof(DecorController).GetMethod("Typing", BindingFlags.NonPublic | BindingFlags.Static);
                Check(typing != null && (bool)typing.Invoke(null, null),
                    "Decor keyboard commands must recognize search-field focus and leave typing alone.");
                Check(UIKeyboardFocus.IsTyping,
                    "Camera navigation must recognize text ownership even outside the search rectangle.");
                panel.search.DeactivateInputField();
                EventSystem.current.SetSelectedGameObject(null);
            }

            panel.search.text = string.Empty;
            yield return null;
            GameObject unavailable = ActiveCards(panel).Find(card =>
                card.GetComponent<DecorCardDrag>().Definition != null && !card.GetComponent<DecorCardDrag>().Definition.IsAvailable);
            if (unavailable != null && EventSystem.current != null)
            {
                var drag = unavailable.GetComponent<DecorCardDrag>();
                var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                drag.OnPointerClick(pointer);
                drag.OnBeginDrag(pointer);
                drag.OnEndDrag(pointer);
                Check(!controller.IsPlacing, "Unavailable cards must not place substitute geometry.");
                Check(unavailable.transform.Find("Availability").GetComponent<TMP_Text>().text == "Asset required",
                    "Unavailable inventory must explicitly identify the art requirement.");
            }

            fixture = DecorScene.Create(new DecorRecord
            {
                InstanceId = fixtureId,
                AssetId = "regression.unavailable.catalogue-item",
                X = 2.5f, Y = 0.6f, Z = -1.2f
            });
            DecorController.NotifyUI();
            yield return null;
            Check(panel.missingButton.gameObject.activeInHierarchy,
                "Unavailable saved items must have a visible route to review them.");
            panel.missingButton.onClick.Invoke();
            yield return null;
            Transform missingCard = panel.gallery.Find("MissingDecor_" + fixtureId);
            Check(missingCard != null && missingCard.gameObject.activeSelf,
                "The missing-item view must contain the preserved saved instance.");
            if (missingCard != null)
            {
                missingCard.GetComponent<Button>().onClick.Invoke();
                yield return null;
                Check(controller.Selected == fixture && panel.selectionPanel.activeSelf,
                    "Clicking a missing saved item must select its editable record.");
                Check(!panel.moveButton.interactable && !panel.rotateButton.interactable && panel.deleteButton.interactable,
                    "Missing art must retain deletion while unavailable geometric operations are disabled.");
                Check(panel.tint != null && !panel.tint.gameObject.activeSelf,
                    "Tint must remain hidden for unavailable or unsupported assets.");
                yield return Capture("Logs/decor-missing-ui.png", failure);
                panel.deleteButton.onClick.Invoke();
                yield return null;
                Check(!DecorScene.Capture().Exists(record => record.InstanceId == fixtureId),
                    "The actual Delete control must remove the missing record from subsequent saves.");
            }
            // --- size control: all mattress sizes, with the existing bed linen choices ---
            // The picker used to live inside the strip's masked, scrolling
            // Content, where narrower layouts clipped it and its option list
            // opened inside the mask. Drive the real baked control and read
            // the geometry back through the instance.
            if (SpaceModeController.Active && spaceMode != null)
            {
                spaceMode.ExitSpaceMode();
                yield return Frames(2);
                BuildHistory.Suspended = true;
            }
            foreach (string assetId in new[] { "neospace.decor.mattress", "neospace.decor.bed-linen" })
            {
                DecorAssetDefinition family = DecorLibrary.Find(assetId);
                if (family == null || !family.IsAvailable)
                {
                    Debug.Log("Decor UI: " + assetId + " is not available in this checkout; its size-control checks were skipped.");
                    continue;
                }
                DecorInstance item = DecorScene.Create(new DecorRecord
                {
                    InstanceId = fixtureId + "-" + family.Id,
                    AssetId = assetId,
                    X = 3.5f, Y = 0f, Z = -2.5f
                });
                sizeFixtures.Add(item);
                yield return Until(() => item == null || !item.IsLoading, 300);
                if (item == null || item.IsMissing)
                {
                    Debug.Log("Decor UI: the " + assetId + " model did not load here; its size-control checks were skipped.");
                    continue;
                }
                controller.Select(item);
                yield return null;
                Check(controller.Selected == item && panel.selectionPanel.activeSelf,
                    family.Name + ": selecting a placed item must open the selection strip.");
                Check(panel.variants != null && panel.variants.gameObject.activeSelf,
                    family.Name + ": a family with size variants must show the size control.");
                Check(panel.variantsLabel != null && panel.variantsLabel.gameObject.activeSelf && panel.variantsLabel.text == "Size",
                    family.Name + ": the size control must be captioned Size.");
                if (panel.variants == null) continue;
                List<string> options = OptionTexts(panel.variants);
                if (assetId == DecorMattressSizeRegression.AssetId)
                {
                    Check(options.Count == DecorMattressSizeRegression.Sizes.Length,
                        "Mattress: the size control must offer all seven Australian sizes; found " + string.Join(", ", options) + ".");
                    foreach (var size in DecorMattressSizeRegression.Sizes)
                        Check(options.Contains(size.Name), "Mattress: the size control must offer " + size.Name + ".");
                }
                else
                    Check(options.Count == 3 && options.Contains("Queen") && options.Contains("King") && options.Contains("Single"),
                        family.Name + ": the size control must retain Queen, King and Single; found " + string.Join(", ", options) + ".");
                Canvas.ForceUpdateCanvases();
                var pickerRt = (RectTransform)panel.variants.transform;
                var stripRt = (RectTransform)panel.selectionPanel.transform;
                Check(Inside(stripRt, pickerRt), family.Name + ": the size control must lie inside the selection strip.");
                Check(dockBody != null && Inside(dockBody, pickerRt), family.Name + ": the size control must lie inside the dock body.");
                Check(panel.variantsLabel == null || Inside(stripRt, (RectTransform)panel.variantsLabel.transform),
                    family.Name + ": the Size caption must lie inside the selection strip.");
                Check(!UnderMask(pickerRt), family.Name + ": the size control must not sit under a RectMask2D that could clip it.");
                if (assetId != "neospace.decor.mattress") continue;
                foreach (var size in DecorMattressSizeRegression.Sizes)
                    yield return PickSize(item, size);
                yield return Capture("Logs/decor-size-ui.png", failure);
                yield return PickSize(item, DecorMattressSizeRegression.Sizes[4]);
            }
            controller.Select(null);
            foreach (DecorInstance item in sizeFixtures)
                if (item != null) { item.gameObject.SetActive(false); Object.Destroy(item.gameObject); }
            sizeFixtures.Clear();
            yield return null;

            // --- Space: the shared Decor page is view-only, with a Decor on/off toggle ---
            if (spaceMode != null && spaceMode.interaction != null && spaceMode.history != null && !SpaceModeController.Active)
            {
                try
                {
                    enteredSpace = true;
                    spaceMode.EnterSpaceMode();
                    yield return Until(() => SpaceModeController.Active, 30);
                    Check(SpaceModeController.Active, "Space must open for the view-only Decor page checks.");
                    if (SpaceModeController.Active)
                    {
                        dock.Show(DockTabs.Page.Decor);
                        yield return null;
                        Check(dock.CurrentMode == DockTabs.Mode.Space && dock.CurrentPage == DockTabs.Page.Decor &&
                            panel.gameObject.activeInHierarchy, "Space's Decor tab must open the shared page.");
                        Check(panel.spaceDecorToggle != null && panel.spaceDecorToggle.gameObject.activeSelf && ToggleLabel(panel) == "Decor on",
                            "Space must show the Decor on/off toggle reading Decor on.");
                        Check(panel.spaceNote != null && panel.spaceNote.gameObject.activeSelf,
                            "Space must explain that decor comes with each placed design.");
                        Check(panel.galleryScroll != null && !panel.galleryScroll.gameObject.activeSelf,
                            "Space must not offer the decor library.");
                        Check(!panel.search.gameObject.activeSelf && !panel.category.gameObject.activeSelf,
                            "Space must hide the library search and category controls.");
                        Check(panel.message == null || !panel.message.gameObject.activeSelf,
                            "Space must not show the library's no-results message.");
                        yield return Capture("Logs/decor-space-ui.png", failure);
                        if (panel.spaceDecorToggle != null)
                        {
                            panel.spaceDecorToggle.onClick.Invoke();
                            yield return null;
                            Check(!SpaceDecorVisibility.Visible && ToggleLabel(panel) == "Decor off",
                                "The toggle must turn decor off and read Decor off.");
                            panel.spaceDecorToggle.onClick.Invoke();
                            yield return null;
                            Check(SpaceDecorVisibility.Visible && ToggleLabel(panel) == "Decor on",
                                "The toggle must turn decor back on and read Decor on.");
                        }
                    }
                }
                finally
                {
                    SpaceDecorVisibility.Set(true);
                    if (SpaceModeController.Active) spaceMode.ExitSpaceMode();
                    // Leaving Space lifts the suspension this suite relies on.
                    BuildHistory.Suspended = true;
                }
                yield return Frames(2);
                dock.SetMode(DockTabs.Mode.Design);
                dock.Show(DockTabs.Page.Decor);
                panel.ShowLibrary();
                yield return null;
                Check(!SpaceModeController.Active && panel.galleryScroll.gameObject.activeSelf && panel.search.gameObject.activeSelf &&
                    panel.category.gameObject.activeSelf &&
                    (panel.spaceDecorToggle == null || !panel.spaceDecorToggle.gameObject.activeSelf) &&
                    (panel.spaceNote == null || !panel.spaceNote.gameObject.activeSelf),
                    "Leaving Space must restore the Design layout: library shown, toggle and note hidden.");
            }
            else Debug.Log("Decor UI: Space could not be opened here; the view-only Decor page checks were skipped.");

            Check(DecorScene.Capture().Count == before.Count,
                "Library browsing and temporary missing-item deletion must preserve original decor.");
        }
        finally
        {
            controller.CancelPlacement();
            if (fixture != null)
            {
                fixture.gameObject.SetActive(false);
                Object.Destroy(fixture.gameObject);
            }
            foreach (DecorInstance item in sizeFixtures)
                if (item != null) { item.gameObject.SetActive(false); Object.Destroy(item.gameObject); }
            SpaceDecorVisibility.Set(true);
            if (enteredSpace && SpaceModeController.Active && spaceMode != null) spaceMode.ExitSpaceMode();
            controller.Select(oldSelection);
            panel.category.SetValueWithoutNotify(oldCategory);
            panel.search.SetTextWithoutNotify(oldSearch);
            panel.ShowLibrary();
            dock.SetMode(oldMode);
            dock.Show(oldPage);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(oldFocus);
            buildHistory.Restore();
            spaceHistory.Restore();
            BuildHistory.Suspended = oldSuspended;
        }
        yield return null;
        Debug.Log($"Decor UI smoke: {checks} checks executed; production-model drag rendering remains asset-gated.");

        // Pick one size through the real control path (value → onValueChanged →
        // SelectVariant → DecorController.SetVariant) and read the swap back:
        // the saved VariantId, active model, physical footprint and visible dimensions.
        IEnumerator PickSize(DecorInstance placed, DecorMattressSizeRegression.SizeCase size)
        {
            string option = size.Name, variantId = size.Id;
            string activeRoot = "Models/" + (string.IsNullOrEmpty(variantId) ? "default" : variantId);
            int pick = OptionTexts(panel.variants).IndexOf(option);
            Check(pick >= 0, "Mattress: the size control must offer " + option + ".");
            if (pick < 0) yield break;
            panel.variants.value = pick;
            yield return null;
            Check(placed.Record != null && placed.Record.VariantId == variantId,
                "Mattress: picking " + option + " must save VariantId \"" + variantId + "\"; found \""
                + (placed.Record != null ? placed.Record.VariantId : null) + "\".");
            Transform models = placed.Visual != null ? placed.Visual.transform.Find("Models") : null;
            Check(models != null, "Mattress: the model must keep its Models group through a size change.");
            if (models != null)
                foreach (Transform group in models)
                    Check(group.gameObject.activeSelf == ("Models/" + group.name == activeRoot),
                        "Mattress: picking " + option + " must show only " + activeRoot + " (" + group.name + " was "
                        + (group.gameObject.activeSelf ? "on" : "off") + ").");
            bool measured = placed.TryBounds(out Bounds bounds);
            float measuredWidth = NeospaceUnits.ToMm(bounds.size.x);
            float measuredLength = NeospaceUnits.ToMm(bounds.size.z);
            Check(measured && Mathf.Abs(measuredWidth - size.WidthMm) <= 1f && Mathf.Abs(measuredLength - size.LengthMm) <= 1f,
                "Mattress: picking " + option + " must render " + size.WidthMm + " × " + size.LengthMm
                + " mm; measured " + measuredWidth.ToString("F1") + " × " + measuredLength.ToString("F1") + " mm.");
            Check(panel.selectionDetails != null && panel.selectionDetails.text.Contains(option) &&
                panel.selectionDetails.text.Contains(size.WidthMm + " × " + size.LengthMm + " mm"),
                "Mattress: picking " + option + " must show its name and " + size.WidthMm + " × " + size.LengthMm + " mm in the selection summary.");
        }
    }

    static List<GameObject> ActiveCards(DecorPanelUI panel)
    {
        var result = new List<GameObject>();
        foreach (Transform child in panel.gallery)
            if (child.gameObject.activeSelf) result.Add(child.gameObject);
        return result;
    }

    static List<string> OptionTexts(TMP_Dropdown dropdown)
    {
        var result = new List<string>();
        if (dropdown != null)
            foreach (TMP_Dropdown.OptionData option in dropdown.options) result.Add(option.text);
        return result;
    }

    static string ToggleLabel(DecorPanelUI panel)
    {
        TMP_Text label = panel.spaceDecorToggle != null ? panel.spaceDecorToggle.GetComponentInChildren<TMP_Text>(true) : null;
        return label != null ? label.text : null;
    }

    /// <summary>
    /// World-corner containment with the same half-unit slack as UIWiringCheck.Contains,
    /// so a control that fails here fails the wiring check too.
    /// </summary>
    static bool Inside(RectTransform outer, RectTransform inner)
    {
        var co = new Vector3[4];
        var ci = new Vector3[4];
        outer.GetWorldCorners(co);
        inner.GetWorldCorners(ci);
        const float slack = 0.5f;
        return ci[0].x >= co[0].x - slack && ci[2].x <= co[2].x + slack &&
               ci[0].y >= co[0].y - slack && ci[2].y <= co[2].y + slack;
    }

    static bool UnderMask(Transform t)
    {
        for (Transform parent = t.parent; parent != null; parent = parent.parent)
            if (parent.GetComponent<RectMask2D>() != null || parent.GetComponent<Mask>() != null) return true;
        return false;
    }

    static IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }
    static IEnumerator Until(Func<bool> ready, int frames)
    { for (int i = 0; i < frames && !ready(); i++) yield return null; }

    static bool HasNamedCard(DecorPanelUI panel, string name) => ActiveCards(panel).Exists(card =>
        card.transform.Find("Name").GetComponent<TMP_Text>().text == name);

    static IEnumerator Capture(string path, Action<string> failure)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) yield break;
        Canvas.ForceUpdateCanvases();
        yield return null;
        yield return null;
        Canvas canvas = Object.FindFirstObjectByType<Canvas>();
        BuildController build = Object.FindFirstObjectByType<BuildController>();
        Camera camera = build != null && build.cam != null ? build.cam : Camera.main;
        if (canvas == null || camera == null)
        {
            failure("Decor evidence: a canvas and scene camera are required for " + path);
            yield break;
        }
        const int width = 1440, height = 900;
        var root = (RectTransform)canvas.transform;
        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        bool scalerEnabled = scaler != null && scaler.enabled;
        RenderMode mode = canvas.renderMode;
        Camera canvasCamera = canvas.worldCamera;
        float planeDistance = canvas.planeDistance, scaleFactor = canvas.scaleFactor;
        Vector3 rootPosition = root.localPosition, rootScale = root.localScale;
        Quaternion rootRotation = root.localRotation;
        Vector2 rootSize = root.sizeDelta, rootAnchorsMin = root.anchorMin, rootAnchorsMax = root.anchorMax, rootPivot = root.pivot;
        Rect cameraRect = camera.rect;
        float cameraAspect = camera.aspect;
        RenderTexture priorTarget = camera.targetTexture, priorActive = RenderTexture.active;
        RenderTexture target = null;
        Texture2D pixels = null;
        try
        {
            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            target.Create();
            camera.targetTexture = target;
            camera.rect = new Rect(0f, 0f, 1f, 1f);
            camera.aspect = width / (float)height;
            if (scaler != null) scaler.enabled = false;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = camera.nearClipPlane + 1f;
            if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
            {
                float x = width / scaler.referenceResolution.x, y = height / scaler.referenceResolution.y;
                canvas.scaleFactor = scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Expand ? Mathf.Min(x, y)
                    : scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.Shrink ? Mathf.Max(x, y)
                    : Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(x, 2f), Mathf.Log(y, 2f), scaler.matchWidthOrHeight));
            }
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            Canvas.ForceUpdateCanvases();
            // Use the real scene camera so its URP setup and backdrop remain
            // faithful. A camera-space canvas is included in this direct render;
            // overlay UI is otherwise absent from offscreen capture in batch.
            camera.Render();
            RenderTexture.active = target;
            pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            pixels.Apply();
            System.IO.Directory.CreateDirectory("Logs");
            System.IO.File.WriteAllBytes(path, pixels.EncodeToPNG());
            Debug.Log("Decor evidence: rendered " + path + " at 1440 × 900.");
        }
        catch (Exception exception)
        {
            failure("Decor evidence: " + path + " could not be rendered: " + exception.Message);
        }
        finally
        {
            camera.targetTexture = priorTarget;
            camera.rect = cameraRect;
            camera.aspect = cameraAspect;
            RenderTexture.active = priorActive;
            canvas.renderMode = mode;
            canvas.worldCamera = canvasCamera;
            canvas.planeDistance = planeDistance;
            canvas.scaleFactor = scaleFactor;
            root.anchorMin = rootAnchorsMin; root.anchorMax = rootAnchorsMax; root.pivot = rootPivot;
            root.sizeDelta = rootSize;
            root.localPosition = rootPosition; root.localRotation = rootRotation; root.localScale = rootScale;
            if (scaler != null) scaler.enabled = scalerEnabled;
            Canvas.ForceUpdateCanvases();
            if (target != null) { target.Release(); Object.Destroy(target); }
            if (pixels != null) Object.Destroy(pixels);
        }
        yield return null;
    }

    sealed class HistoryState
    {
        readonly object _owner;
        readonly FieldInfo _timeline, _index, _capture;
        readonly object[] _snapshots;
        readonly object _savedIndex, _savedCapture;

        public HistoryState(object owner)
        {
            _owner = owner;
            if (owner == null) return;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _timeline = owner.GetType().GetField("_timeline", flags);
            _index = owner.GetType().GetField("_index", flags);
            _capture = owner.GetType().GetField("_captureAtFrame", flags);
            if (_timeline?.GetValue(owner) is IList list)
            {
                _snapshots = new object[list.Count];
                list.CopyTo(_snapshots, 0);
            }
            _savedIndex = _index?.GetValue(owner);
            _savedCapture = _capture?.GetValue(owner);
        }

        public void Restore()
        {
            if (_owner == null) return;
            if (_snapshots != null && _timeline.GetValue(_owner) is IList list)
            {
                list.Clear();
                foreach (object snapshot in _snapshots) list.Add(snapshot);
            }
            if (_index != null) _index.SetValue(_owner, _savedIndex);
            if (_capture != null) _capture.SetValue(_owner, _savedCapture);
        }
    }
}
#endif
