using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Editor of the bone-gradient DR card (pose model, see <see cref="PoseRunner"/> and <see cref="Skeleton"/>):
///  - a front-view skeleton: click bones to select them (several at once). Bones are coloured by their DR, selected bones outlined.
///    The figure faces the viewer, so the person's left (L) is on the right.
///  - the opacity/blur graph and outline slider (<see cref="OpacityBlurGraph"/>) set the DR of all selected bones
///  - the fade: how much of each bone is used for the gradient into its neighbours (100% = from bone centre to bone centre)
/// Bones without DR take part in the blend with DR 0, e.g. head 0, belly 1, legs 0 fades in from the chest and out towards the thighs.
/// Built entirely in code (no prefab) into the class panel, like the opacity/blur graph. Values are applied with the usual apply/save action.
/// </summary>
public class BoneDrPanel : MonoBehaviour
{
    private const float FigureWidth = 96f;
    private const float FigureHeight = 132f;
    private const float LimbThickness = 6f;
    private static readonly Color NoDrColor = new Color(0.5f, 0.5f, 0.55f, 1f);
    private static readonly Color FullDrColor = new Color(1f, 0.45f, 0.1f, 1f);
    private static readonly Color SelectedColor = new Color(1f, 0.85f, 0f, 1f);

    // Front view, person facing the viewer (person's left on the right), normalised to the figure (0,0 = bottom left)
    private static readonly Vector2 HeadCentre = new Vector2(0.50f, 0.90f), Neck = new Vector2(0.50f, 0.79f);
    private static readonly Vector2 LeftShoulder = new Vector2(0.64f, 0.77f), RightShoulder = new Vector2(0.36f, 0.77f);
    private static readonly Vector2 LeftElbow = new Vector2(0.75f, 0.60f), RightElbow = new Vector2(0.25f, 0.60f);
    private static readonly Vector2 LeftWrist = new Vector2(0.82f, 0.44f), RightWrist = new Vector2(0.18f, 0.44f);
    private static readonly Vector2 LeftHip = new Vector2(0.59f, 0.47f), RightHip = new Vector2(0.41f, 0.47f);
    private static readonly Vector2 LeftKnee = new Vector2(0.61f, 0.26f), RightKnee = new Vector2(0.39f, 0.26f);
    private static readonly Vector2 LeftAnkle = new Vector2(0.62f, 0.05f), RightAnkle = new Vector2(0.38f, 0.05f);

    private ClassPanel panel;
    private RectTransform figure;
    private readonly Image[] bones = new Image[Skeleton.BoneCount];
    private readonly Outline[] highlights = new Outline[Skeleton.BoneCount];
    private readonly bool[] selected = new bool[Skeleton.BoneCount];
    /// <summary>Values shown in the graph; copied to all selected bones on every change</summary>
    private readonly RegionDr editor = new RegionDr();
    private OpacityBlurGraph graph;
    private TMP_Text selectionText, fadeText;
    private Slider fadeSlider;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Register()
    {
        ClassPanel.BoneControlFactory = Create;
    }

    private static void Create(ClassPanel owner)
    {
        if (owner == null || owner.container == null || owner.BoneDr == null) return;
        var root = new GameObject("BoneDrPanel", typeof(RectTransform));
        root.transform.SetParent(owner.container, false);
        root.AddComponent<BoneDrPanel>().Build(owner);
    }

    private BoneDrSet Set => panel != null ? panel.BoneDr : null;

    private bool HasSelection => Array.IndexOf(selected, true) >= 0;

    private void Build(ClassPanel owner)
    {
        panel = owner;
        // The class panel's layout does not control child heights: every block sets its own height
        var rect = GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(FigureWidth, FigureHeight + 4f);
        BuildFigure();

        selectionText = Block("Selection", 16f, 14f, out _);

        graph = OpacityBlurGraph.Create(owner.container, () => HasSelection ? editor : null, ApplyEditorToSelection);

        fadeText = Block("Fade", 26f, 12f, out RectTransform fadeBlock);
        fadeSlider = OpacityBlurGraph.CreateSlider(fadeBlock, "FadeSlider", new Vector2(0f, -14f), new Vector2(FigureWidth - 4f, 8f),
            Skeleton.MinFade, Skeleton.MaxFade, false);
        fadeSlider.onValueChanged.AddListener(value =>
        {
            Set?.SetFade(value);
            Refresh();
        });

        BuildButtons();

        panel.BoneDrRestored += OnRestored;
        Refresh();
    }

#region Skeleton figure
    private void BuildFigure()
    {
        var background = new GameObject("Figure", typeof(RectTransform), typeof(Image));
        figure = background.GetComponent<RectTransform>();
        figure.SetParent(transform, false);
        figure.anchorMin = figure.anchorMax = new Vector2(0.5f, 1f);
        figure.pivot = new Vector2(0.5f, 1f);
        figure.sizeDelta = new Vector2(FigureWidth, FigureHeight);
        figure.anchoredPosition = new Vector2(0f, -2f);
        background.GetComponent<Image>().color = new Color(0.12f, 0.12f, 0.14f, 0.9f);

        // Order: torso and head first, limbs on top (arms can overlap the torso)
        Box(Skeleton.Chest, new Vector2(0.37f, 0.62f), new Vector2(0.63f, 0.78f));
        Box(Skeleton.Belly, new Vector2(0.39f, 0.47f), new Vector2(0.61f, 0.62f));
        Box(Skeleton.Head, new Vector2(HeadCentre.x - 0.09f, Neck.y + 0.005f), new Vector2(HeadCentre.x + 0.09f, 0.99f));
        Limb(Skeleton.LeftUpperArm, LeftShoulder, LeftElbow);
        Limb(Skeleton.RightUpperArm, RightShoulder, RightElbow);
        Limb(Skeleton.LeftForearm, LeftElbow, LeftWrist);
        Limb(Skeleton.RightForearm, RightElbow, RightWrist);
        Limb(Skeleton.LeftThigh, LeftHip, LeftKnee);
        Limb(Skeleton.RightThigh, RightHip, RightKnee);
        Limb(Skeleton.LeftShin, LeftKnee, LeftAnkle);
        Limb(Skeleton.RightShin, RightKnee, RightAnkle);

        // Person's left / right (the figure faces the viewer)
        FigureLabel("R", new Vector2(0.1f, 0.06f));
        FigureLabel("L", new Vector2(0.9f, 0.06f));
    }

    private Image BoneImage(int bone)
    {
        var go = new GameObject(Skeleton.BoneNames[bone], typeof(RectTransform), typeof(Image));
        go.transform.SetParent(figure, false);
        var image = go.GetComponent<Image>();
        bones[bone] = image;
        var highlight = go.AddComponent<Outline>();
        highlight.effectColor = SelectedColor;
        highlight.effectDistance = new Vector2(1.5f, -1.5f);
        highlight.enabled = false;
        highlights[bone] = highlight;
        // A Button so bones can also be selected with keyboard / gamepad navigation
        var button = go.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.targetGraphic = image;
        int index = bone;
        button.onClick.AddListener(() => ToggleBone(index));
        return image;
    }

    private void Box(int bone, Vector2 min, Vector2 max)
    {
        var rect = BoneImage(bone).rectTransform;
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void Limb(int bone, Vector2 from, Vector2 to)
    {
        var rect = BoneImage(bone).rectTransform;
        var a = new Vector2(from.x * FigureWidth, from.y * FigureHeight);
        var b = new Vector2(to.x * FigureWidth, to.y * FigureHeight);
        var d = b - a;
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = (a + b) * 0.5f;
        rect.sizeDelta = new Vector2(d.magnitude + LimbThickness * 0.5f, LimbThickness);
        rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
    }

    private void FigureLabel(string text, Vector2 position)
    {
        var go = new GameObject("Label " + text, typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(figure, false);
        rect.anchorMin = rect.anchorMax = position;
        rect.sizeDelta = new Vector2(12f, 12f);
        var label = go.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 9f;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
    }
#endregion

#region Blocks below the figure
    /// <summary>A block of the given height in the panel's layout with a label of <paramref name="labelHeight"/> at its top</summary>
    private TMP_Text Block(string name, float height, float labelHeight, out RectTransform block)
    {
        var go = new GameObject(name, typeof(RectTransform));
        block = go.GetComponent<RectTransform>();
        block.SetParent(panel.container, false);
        block.sizeDelta = new Vector2(FigureWidth, height);
        var labelObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = labelObject.GetComponent<RectTransform>();
        rect.SetParent(block, false);
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(0f, labelHeight);
        rect.anchoredPosition = Vector2.zero;
        var text = labelObject.GetComponent<TextMeshProUGUI>();
        text.fontSize = 9f;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        return text;
    }

    private void BuildButtons()
    {
        var go = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(panel.container, false);
        rect.sizeDelta = new Vector2(FigureWidth, 16f);
        var layout = go.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 2f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;

        TextButton(rect, "All", () => SetSelection(true));
        TextButton(rect, "None", () => SetSelection(false));
        TextButton(rect, "Reset", ResetSelection);
    }

    /// <summary>A flat text button built in code (also used by <see cref="ResolutionPanel"/>); returns its background</summary>
    internal static Image TextButton(Transform parent, string label, Action onClick)
    {
        var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = new Color(0.2f, 0.2f, 0.24f, 1f);
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => onClick());
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(go.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var text = textObject.GetComponent<TextMeshProUGUI>();
        text.text = label;
        text.fontSize = 8.5f;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        return image;
    }
#endregion

#region Selection and editing
    private void ToggleBone(int bone)
    {
        selected[bone] = !selected[bone];
        LoadEditorFromSelection();
        Refresh();
    }

    private void SetSelection(bool value)
    {
        for (int b = 0; b < selected.Length; b++) selected[b] = value;
        LoadEditorFromSelection();
        Refresh();
    }

    private void ResetSelection()
    {
        editor.Set(0f, 0f);
        editor.SetOutline(0f);
        ApplyEditorToSelection();
        Refresh();
    }

    /// <summary>The graph shows the first selected bone; editing sets all selected bones to the shown values</summary>
    private void LoadEditorFromSelection()
    {
        int first = Array.IndexOf(selected, true);
        var source = first >= 0 && Set != null ? Set.Bones[first] : null;
        editor.Set(source != null ? source.Opacity : 0f, source != null ? source.Blur : 0f);
        editor.SetOutline(source != null ? source.OutlinePx : 0f);
    }

    private void ApplyEditorToSelection()
    {
        if (Set == null) return;
        for (int b = 0; b < selected.Length; b++)
        {
            if (!selected[b]) continue;
            Set.Bones[b].Set(editor.Opacity, editor.Blur);
            Set.Bones[b].SetOutline(editor.OutlinePx);
        }
        RefreshFigure();
    }

    private void OnRestored()
    {
        LoadEditorFromSelection();
        Refresh();
    }

    private void Refresh()
    {
        RefreshFigure();
        if (graph != null) graph.Refresh();
        if (Set != null && fadeSlider != null) fadeSlider.SetValueWithoutNotify(Set.Fade);
        if (fadeText != null && Set != null) fadeText.text = "Fade " + Mathf.RoundToInt(Set.Fade * 100f) + "% of each bone";
        if (selectionText != null)
        {
            int count = 0, first = -1;
            for (int b = 0; b < selected.Length; b++)
                if (selected[b]) { if (first < 0) first = b; count++; }
            selectionText.text = count == 0 ? "Click bones to select"
                : count == 1 ? Skeleton.BoneNames[first]
                : count == selected.Length ? "All bones" : Skeleton.BoneNames[first] + " +" + (count - 1);
        }
    }

    private void RefreshFigure()
    {
        if (Set == null) return;
        for (int b = 0; b < bones.Length; b++)
        {
            if (bones[b] == null) continue;
            var dr = Set.Bones[b];
            float strength = Mathf.Max(Mathf.Max(dr.Opacity, dr.Blur), dr.OutlinePx / (float)RegionDr.MaxOutlinePx);
            bones[b].color = Color.Lerp(NoDrColor, FullDrColor, strength);
            highlights[b].enabled = selected[b];
        }
    }
#endregion

    private void OnDestroy()
    {
        if (panel != null) panel.BoneDrRestored -= OnRestored;
    }
}
