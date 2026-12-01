using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// チュートリアルの部品を、シーンの Hierarchy に実物として作って保存する。
/// ・タイトルシーン：メニューの「TUTORIAL」ボタン（SINGLE PLAY の下。SINGLE のボタンを複製する）
/// ・ゲームシーン：PlayerStatusUI の Canvas の子「TutorialUI」（案内の枠）と「TutorialCards」（開始・完了の文字）、
///   ルートの「Tutorial」（TutorialController）と「TutorialGuide」（スロットまでの道しるべ）
/// シーンに無いとき、スクリプト再読込のあとに自動で一度行う。作り直すときは メニュー JackDead/Game/チュートリアルをシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class TutorialBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string TitleScenePath = "Assets/Scenes/TitleScene.unity";
    private const string PracticeItemPath = "Assets/Data/Scrap/Scrap_Gear.asset";
    private const string GuideMaterialPath = "Assets/Resources/Materials/TutorialGuide.mat";
    private const int GuideFlyCount = 75; // 湧き口 15 × 5匹
    private static readonly Color GuideColor = new Color(0.63f, 1f, 0.27f, 1f); // 黄緑
    private const int CardSortingOrder = 5001;  // ResultUIController の暗転（5000）の上

    private static readonly Color Accent = new Color(1f, 0.83f, 0.3f, 1f);
    private static readonly Color PanelColor = new Color(0.03f, 0.03f, 0.05f, 0.82f);

    static TutorialBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/チュートリアルをシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        Edit(TitleScenePath, force, BuildTitleButton);
        Edit(GameScenePath, force, BuildGameUI);
    }

    /// <summary>シーンを開いて build を実行し、変えたときだけ保存する。未保存の変更があるシーンには触らない</summary>
    private static void Edit(string path, bool force, System.Func<Scene, bool, bool> build)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(path);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[TutorialBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/チュートリアルをシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

        try
        {
            if (!build(scene, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[TutorialBuilder] {scene.name} に、チュートリアルの部品を作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    // ───────── タイトル ─────────

    private static bool BuildTitleButton(Scene scene, bool force)
    {
        Title3DSystem system = null;
        CasinoButtonEffect single = null, tutorial = null;
        var all = new System.Collections.Generic.List<CasinoButtonEffect>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (system == null) system = root.GetComponentInChildren<Title3DSystem>(true);
            foreach (CasinoButtonEffect e in root.GetComponentsInChildren<CasinoButtonEffect>(true))
            {
                string name = e.name.ToUpperInvariant();
                if (name.Contains("TUTORIAL")) tutorial = e;
                else
                {
                    if (name.Contains("SINGLE")) single = e;
                    all.Add(e);
                }
            }
        }
        if (tutorial != null && !force) return false;
        if (system == null || single == null)
        {
            Debug.LogWarning("[TutorialBuilder] タイトルの SINGLE PLAY のボタンが見つかりません。");
            return false;
        }
        if (tutorial != null) Object.DestroyImmediate(tutorial.gameObject);

        GameObject go = Object.Instantiate(single.gameObject, single.transform.parent);
        go.name = "TUTORIAL";
        go.transform.SetSiblingIndex(single.transform.GetSiblingIndex() + 1);
        tutorial = go.GetComponent<CasinoButtonEffect>();

        if (tutorial.buttonText != null)
        {
            LocalizedText text = tutorial.buttonText.GetComponent<LocalizedText>();
            if (text == null) text = tutorial.buttonText.gameObject.AddComponent<LocalizedText>();
            text.japanese = "チュートリアル";
            text.english = "TUTORIAL";
            tutorial.buttonText.text = text.japanese;
            EditorUtility.SetDirty(text);
            EditorUtility.SetDirty(tutorial.buttonText);
        }

        Button button = go.GetComponent<Button>();
        while (button.onClick.GetPersistentEventCount() > 0)
            UnityEventTools.RemovePersistentListener(button.onClick, 0);
        UnityEventTools.AddPersistentListener(button.onClick, system.OnClickTutorial);
        EditorUtility.SetDirty(button);

        all.Add(tutorial);
        TitleMenuLayout.Arrange(all.ToArray());
        foreach (CasinoButtonEffect e in all) EditorUtility.SetDirty(e.transform);
        return true;
    }

    // ───────── ゲーム画面 ─────────

    private static bool BuildGameUI(Scene scene, bool force)
    {
        TutorialController existing = null;
        Canvas hud = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (existing == null) existing = root.GetComponentInChildren<TutorialController>(true);
            if (hud == null)
                foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                    if (c.name == "PlayerStatusUI") { hud = c; break; }
        }
        if (existing != null && !force)
        {
            // 道しるべが無いか古い形（虫の数が違う）なら、道しるべだけを作り直す。手で直した画面の部品は、そのまま残す
            if (existing.pathGuide != null && existing.pathGuide.flies != null && existing.pathGuide.flies.Length == GuideFlyCount) return false;
            return RebuildGuideOnly(scene, existing);
        }
        if (hud == null)
        {
            Debug.LogWarning("[TutorialBuilder] PlayerStatusUI の Canvas が見つかりません。");
            return false;
        }
        Material guideMaterial = LoadGuideMaterial();
        if (guideMaterial == null) return false;

        if (existing != null)
        {
            if (existing.ui != null) Object.DestroyImmediate(existing.ui);
            if (existing.startCard != null) Object.DestroyImmediate(existing.startCard.transform.parent.gameObject);
            if (existing.pathGuide != null) Object.DestroyImmediate(existing.pathGuide.gameObject);
            Object.DestroyImmediate(existing.gameObject);
        }

        GameObject ui = new GameObject("TutorialUI", typeof(RectTransform));
        ui.transform.SetParent(hud.transform, false);
        LobbyUIBuilder.Stretch((RectTransform)ui.transform);

        // 案内の枠（画面の左上。ゲージの下。照準を合わせたときの名前の表示（中央）と重ならないよう、左に寄せる）
        RectTransform step = Panel(ui.transform, "StepPanel", new Vector2(0f, 1f), new Vector2(30f, -140f), new Vector2(630f, 350f)); // スロットの台に掛からない幅
        TextMeshProUGUI progress = Text(step, "Progress", 26f, new Color(0.65f, 0.65f, 0.7f, 1f), 16f, 34f, TextAlignmentOptions.TopRight);
        TextMeshProUGUI title = Text(step, "Title", 40f, Accent, 14f, 52f, TextAlignmentOptions.TopLeft);
        title.fontStyle = FontStyles.Bold;
        TextMeshProUGUI body = Text(step, "Body", 30f, Color.white, 76f, 224f, TextAlignmentOptions.TopLeft);
        TextMeshProUGUI footer = Text(step, "Footer", 22f, new Color(0.65f, 0.65f, 0.7f, 1f), 308f, 30f, TextAlignmentOptions.TopRight);

        // シーンの上で見た目を確かめて直せるよう、最初の案内の文字を入れて表示しておく
        // （ゲーム開始時に TutorialController がいったん隠し、チュートリアルのときだけ出して、文章を入れ替える）
        progress.text = "1 / 11";
        title.text = "まわりを見る";
        body.text = "<color=#FFD34D>[マウス]</color> を動かして、まわりを見回してみよう。";
        footer.text = "<color=#FFD34D>[Esc]</color> メニュー（タイトルへ戻れます）";
        LobbyUIBuilder.SetLayerRecursive(ui, 5);

        // 開始と完了の黒い画面に出す文字（暗転の上に重ねる。画面全体を覆うので、シーンの上では非表示にしておく）
        GameObject cards = new GameObject("TutorialCards", typeof(RectTransform), typeof(Canvas));
        cards.transform.SetParent(hud.transform, false);
        LobbyUIBuilder.Stretch((RectTransform)cards.transform);
        Canvas cardCanvas = cards.GetComponent<Canvas>();
        cardCanvas.overrideSorting = true;
        cardCanvas.sortingOrder = CardSortingOrder;
        CanvasGroup startCard = Card(cards.transform, "StartCard",
            "チュートリアル\n<size=40%><color=#CCCCCC>操作を順番に試します</color></size>",
            "TUTORIAL\n<size=40%><color=#CCCCCC>TRY THE CONTROLS ONE BY ONE</color></size>");
        CanvasGroup clearCard = Card(cards.transform, "ClearCard", "チュートリアル完了", "TUTORIAL COMPLETE");
        LobbyUIBuilder.SetLayerRecursive(cards, 5);

        TutorialPathGuide guide = BuildGuide(scene, guideMaterial);

        GameObject go = new GameObject("Tutorial");
        SceneManager.MoveGameObjectToScene(go, scene);
        TutorialController controller = go.AddComponent<TutorialController>();
        controller.ui = ui;
        controller.stepPanel = step.gameObject;
        controller.progressText = progress;
        controller.titleText = title;
        controller.bodyText = body;
        controller.footerText = footer;
        controller.startCard = startCard;
        controller.clearCard = clearCard;
        controller.pathGuide = guide;
        controller.practiceItem = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(PracticeItemPath);
        if (controller.practiceItem == null) Debug.LogWarning("[TutorialBuilder] 練習用のアイテムが見つかりません: " + PracticeItemPath);
        EditorUtility.SetDirty(controller);
        return true;
    }

    private static CanvasGroup Card(Transform parent, string name, string japanese, string english)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(parent, false);
        LobbyUIBuilder.Stretch((RectTransform)go.transform);
        CanvasGroup group = go.GetComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        GameObject label = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        label.transform.SetParent(go.transform, false);
        LobbyUIBuilder.Stretch((RectTransform)label.transform);
        TextMeshProUGUI t = label.GetComponent<TextMeshProUGUI>();
        t.text = japanese;
        t.fontSize = 110f; // ステージ開始・ゲームオーバーのカードと同じ大きさ
        t.color = new Color(1f, 0.85f, 0.2f, 1f);
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
        LocalizedText localized = label.AddComponent<LocalizedText>();
        localized.japanese = japanese;
        localized.english = english;

        go.SetActive(false);
        return group;
    }

    private static bool RebuildGuideOnly(Scene scene, TutorialController controller)
    {
        Material material = LoadGuideMaterial();
        if (material == null) return false;
        if (controller.pathGuide != null) Object.DestroyImmediate(controller.pathGuide.gameObject);
        controller.pathGuide = BuildGuide(scene, material);
        EditorUtility.SetDirty(controller);
        return true;
    }

    /// <summary>道しるべ（床から湧く光る虫）の部品。虫は、非表示の状態でまとめて置いておく</summary>
    private static TutorialPathGuide BuildGuide(Scene scene, Material material)
    {
        GameObject root = new GameObject("TutorialGuide");
        SceneManager.MoveGameObjectToScene(root, scene);
        TutorialPathGuide guide = root.AddComponent<TutorialPathGuide>();
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");

        Renderer[] flies = new Renderer[GuideFlyCount];
        for (int i = 0; i < flies.Length; i++)
        {
            GameObject go = new GameObject($"Fly_{i + 1:000}", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(root.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            flies[i] = renderer;
        }
        guide.flies = flies;

        EditorUtility.SetDirty(guide);
        return guide;
    }

    /// <summary>道しるべの材質（光る虫）</summary>
    private static Material LoadGuideMaterial()
    {
        Shader shader = Shader.Find("JackDead/TutorialGuide");
        if (shader == null)
        {
            Debug.LogWarning("[TutorialBuilder] 道しるべのシェーダーが見つかりません。");
            return null;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(GuideMaterialPath);
        bool create = material == null;
        if (create) material = new Material(shader);
        material.shader = shader;
        material.SetColor("_Color", GuideColor);
        material.SetFloat("_Intensity", 1f);

        if (create) AssetDatabase.CreateAsset(material, GuideMaterialPath);
        else EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return material;
    }

    private static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 position, Vector2 size)
    {
        Image image = LobbyUIBuilder.NewImage(parent, name, PanelColor);
        image.raycastTarget = false;
        RectTransform rt = image.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = anchor;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        return rt;
    }

    /// <summary>枠の横幅いっぱい（左右に余白）の文字。top は枠の上からの位置</summary>
    private static TextMeshProUGUI Text(Transform parent, string name, float size, Color color, float top, float height, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(36f, -top - height);
        rt.offsetMax = new Vector2(-36f, -top);

        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        t.text = "";
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.enableAutoSizing = true; // 長い言語（英語・長いキー名）でも枠に収める
        t.fontSizeMax = size;
        t.fontSizeMin = size * 0.6f;
        t.raycastTarget = false;
        return t;
    }
}
