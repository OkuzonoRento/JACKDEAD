using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// ゲーム画面のゲージ（体力・正気度・ドーパミン・スタミナ・長押し）の見た目を、シーンの部品に反映して保存する。
/// 金色の縁と黒い溝、色の付いた中身、10分割の目盛り、名前と数字。ゲージの Slider はそのまま使うので、参照は変わらない。
/// 未反映のゲージがあれば、スクリプト再読込のあとに自動で一度行う（反映済みなら、手で直した内容は変えない）。
/// 作り直すときは メニュー JackDead/Game/ゲージのデザインをシーンに反映。
/// </summary>
[InitializeOnLoad]
public static class GaugeStyleBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string FrameName = "GaugeFrame";

    private static readonly Color Gold = new Color(0.72f, 0.55f, 0.24f, 1f);
    private static readonly Color Groove = new Color(0.05f, 0.035f, 0.025f, 0.94f);

    private struct Style
    {
        public string name, japanese, english;
        public Color color;
        public Vector2 anchor, pivot, position, size;
    }

    private static readonly Style[] Styles =
    {
        new Style { name = "HealthSlider", japanese = "体力", english = "HEALTH", color = new Color(0.82f, 0.16f, 0.2f),
            anchor = new Vector2(0f, 1f), pivot = new Vector2(0f, 1f), position = new Vector2(44f, -30f), size = new Vector2(520f, 38f) },
        new Style { name = "SanitySlider", japanese = "正気度", english = "SANITY", color = new Color(0.16f, 0.54f, 0.78f),
            anchor = new Vector2(0f, 1f), pivot = new Vector2(0f, 1f), position = new Vector2(44f, -77f), size = new Vector2(430f, 24f) },
        new Style { name = "DopamineSlider", japanese = "ドーパミン", english = "DOPAMINE", color = new Color(0.82f, 0.2f, 0.56f),
            anchor = new Vector2(0f, 1f), pivot = new Vector2(0f, 1f), position = new Vector2(44f, -110f), size = new Vector2(430f, 24f) },
        new Style { name = "StaminaSlider", japanese = "スタミナ", english = "STAMINA", color = new Color(0.82f, 0.58f, 0.12f),
            anchor = new Vector2(0.5f, 0.5f), pivot = new Vector2(0.5f, 0.5f), position = new Vector2(0f, -300f), size = new Vector2(520f, 22f) },
    };

    static GaugeStyleBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/ゲージのデザインをシーンに反映")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            if (force) Debug.LogWarning("[GaugeStyleBuilder] SampleScene に未保存の変更があります。保存してから、もう一度実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            Canvas hud = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                    if (c.name == "PlayerStatusUI") { hud = c; break; }
            if (hud == null) return;

            bool changed = false;
            foreach (Style style in Styles)
            {
                Transform found = hud.transform.Find(style.name);
                Slider slider = found != null ? found.GetComponent<Slider>() : null;
                if (slider == null || slider.fillRect == null) continue;
                if (!force && found.Find(FrameName) != null) continue;
                Apply(slider, style);
                changed = true;
            }
            changed |= StyleHold(hud.transform, force);
            if (!changed) return;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[GaugeStyleBuilder] ゲージのデザインをゲームシーンに反映しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static void Apply(Slider slider, Style style)
    {
        RectTransform root = (RectTransform)slider.transform;
        root.anchorMin = root.anchorMax = style.anchor;
        root.pivot = style.pivot;
        root.anchoredPosition = style.position;
        root.sizeDelta = style.size;
        root.localScale = Vector3.one;

        // 作り直すときは、前に足した部品を消す
        foreach (string added in new[] { FrameName, "GaugeTicks", "GaugeLabel", "GaugeValue" })
        {
            Transform old = root.Find(added);
            if (old != null) Object.DestroyImmediate(old.gameObject);
        }
        Transform handle = root.Find("Handle Slide Area");
        if (handle != null) handle.gameObject.SetActive(false);

        // 縁：金色の外枠の内側に、黒い細い線
        Image frame = LobbyUIBuilder.NewImage(root, FrameName, Gold);
        Stretch(frame.rectTransform, -4f);
        frame.transform.SetAsFirstSibling();
        Image line = LobbyUIBuilder.NewImage(frame.transform, "Line", Color.black);
        Stretch(line.rectTransform, 2f);

        // 溝
        Transform background = root.Find("Background");
        if (background != null)
        {
            Stretch((RectTransform)background, 0f);
            Image image = background.GetComponent<Image>();
            if (image != null) { image.sprite = null; image.color = Groove; }
        }

        // 中身
        RectTransform fillArea = (RectTransform)slider.fillRect.parent;
        Stretch(fillArea, 2f);
        RectTransform fill = slider.fillRect;
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        Image fillImage = fill.GetComponent<Image>();
        if (fillImage != null) { fillImage.sprite = null; fillImage.type = Image.Type.Simple; fillImage.color = style.color; }
        for (int i = fill.childCount - 1; i >= 0; i--) Object.DestroyImmediate(fill.GetChild(i).gameObject);
        Band(fill, "Shine", 0.62f, 1f, new Color(1f, 1f, 1f, 0.22f));   // 上の明るい帯
        Band(fill, "Shade", 0f, 0.24f, new Color(0f, 0f, 0f, 0.28f));   // 下の暗い帯

        // 10分割の目盛り
        GameObject ticks = new GameObject("GaugeTicks", typeof(RectTransform));
        ticks.transform.SetParent(root, false);
        Stretch((RectTransform)ticks.transform, 2f);
        for (int i = 1; i < 10; i++)
        {
            Image tick = LobbyUIBuilder.NewImage(ticks.transform, "Tick" + i, new Color(0f, 0f, 0f, 0.42f));
            tick.raycastTarget = false;
            RectTransform rt = tick.rectTransform;
            rt.anchorMin = new Vector2(i / 10f, 0f);
            rt.anchorMax = new Vector2(i / 10f, 1f);
            rt.sizeDelta = new Vector2(2f, 0f);
            rt.anchoredPosition = Vector2.zero;
        }

        float size = Mathf.Max(21f, style.size.y * 0.72f);
        TextMeshProUGUI[] label = ShadowedText(root, "GaugeLabel", size, TextAlignmentOptions.MidlineLeft, style.japanese);
        foreach (TextMeshProUGUI t in label)
        {
            LocalizedText localized = t.gameObject.AddComponent<LocalizedText>();
            localized.japanese = style.japanese;
            localized.english = style.english;
        }
        TextMeshProUGUI[] value = ShadowedText(root, "GaugeValue", size, TextAlignmentOptions.MidlineRight, "100");
        GaugeValueLabel number = slider.GetComponent<GaugeValueLabel>();
        if (number == null) number = slider.gameObject.AddComponent<GaugeValueLabel>();
        number.slider = slider;
        number.texts = value;

        foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
        LobbyUIBuilder.SetLayerRecursive(root.gameObject, 5);
        EditorUtility.SetDirty(slider);
        EditorUtility.SetDirty(number);
    }

    /// <summary>長押しの輪のゲージも、同じ金色にする</summary>
    private static bool StyleHold(Transform hud, bool force)
    {
        Transform gauge = hud.Find("InteractionUI/HoldUI/HoldGauge");
        Image image = gauge != null ? gauge.GetComponent<Image>() : null;
        if (image == null) return false;
        Color wanted = new Color(0.98f, 0.76f, 0.28f, 1f);
        if (!force && image.color == wanted) return false;
        if (!force && image.color != Color.white) return false; // 手で色を変えてあれば、そのまま
        image.color = wanted;
        EditorUtility.SetDirty(image);
        return true;
    }

    private static void Stretch(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    private static void Band(RectTransform parent, string name, float from, float to, Color color)
    {
        Image band = LobbyUIBuilder.NewImage(parent, name, color);
        RectTransform rt = band.rectTransform;
        rt.anchorMin = new Vector2(0f, from);
        rt.anchorMax = new Vector2(1f, to);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    /// <summary>影（右下にずらした黒）と本体の、2枚重ねの文字</summary>
    private static TextMeshProUGUI[] ShadowedText(Transform parent, string name, float size, TextAlignmentOptions align, string text)
    {
        GameObject group = new GameObject(name, typeof(RectTransform));
        group.transform.SetParent(parent, false);
        Stretch((RectTransform)group.transform, 0f);

        TextMeshProUGUI[] result = new TextMeshProUGUI[2];
        for (int i = 0; i < 2; i++)
        {
            GameObject go = new GameObject(i == 0 ? "Shadow" : "Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(group.transform, false);
            RectTransform rt = (RectTransform)go.transform;
            Vector2 shift = i == 0 ? new Vector2(2f, -2f) : Vector2.zero;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(12f, 0f) + shift;
            rt.offsetMax = new Vector2(-10f, 0f) + shift;

            TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = i == 0 ? new Color(0f, 0f, 0f, 0.9f) : new Color(1f, 0.97f, 0.9f, 1f);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            result[i] = t;
        }
        return result;
    }
}
