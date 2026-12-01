using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 称号カードを、ゲームシーンの Hierarchy（リザルト画面 ResultUI の子「RecordCards」）に作って保存し、
/// ResultUIController に割り当てる。シーンに無いとき、スクリプト再読込のあとに自動で一度行う。
/// 作り直すときは メニュー JackDead/Game/称号カードをシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class StageRecordCardsBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const int CardCount = 6; // 部屋の最大人数
    private const float CardWidth = 280f;
    private const float CardHeight = 640f;
    private const float CardGap = 24f;

    static StageRecordCardsBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/称号カードをシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[StageRecordCardsBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/称号カードをシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            if (!Build(scene, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[StageRecordCardsBuilder] {scene.name} に、称号カードを作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static bool Build(Scene scene, bool force)
    {
        ResultUIController result = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            result = root.GetComponentInChildren<ResultUIController>(true);
            if (result != null) break;
        }
        if (result == null) return false;

        SerializedObject serialized = new SerializedObject(result);
        SerializedProperty property = serialized.FindProperty("recordCards");
        StageRecordCardsUI existing = (StageRecordCardsUI)property.objectReferenceValue;
        if (existing != null && !force) return false;

        GameObject panelRoot = (GameObject)serialized.FindProperty("resultPanelObj").objectReferenceValue;
        if (panelRoot == null)
        {
            Debug.LogWarning("[StageRecordCardsBuilder] ResultUIController のリザルト画面が設定されていません。");
            return false;
        }
        if (existing != null) Object.DestroyImmediate(existing.gameObject);

        // 金額の画面の上に、画面いっぱいの黒い1ページとして重ねる
        Image back = LobbyUIBuilder.NewImage(panelRoot.transform, "RecordCards", Color.black);
        back.raycastTarget = false;
        LobbyUIBuilder.Stretch(back.rectTransform);

        StageRecordCardsUI ui = back.gameObject.AddComponent<StageRecordCardsUI>();
        ui.cards = new StageRecordCardsUI.Card[CardCount];

        Color accent = new Color(1f, 0.83f, 0.3f, 1f);
        Color gray = new Color(0.55f, 0.52f, 0.52f, 1f);
        // シーンの上で見た目を確かめて直せるよう、見本の文字を入れておく（ゲーム中は書き換える）
        string[,] sample =
        {
            { "Player1", "稼ぎ頭", "稼いだ金額", "$1200" },
            { "Player2", "壊し屋", "壊した金額", "$340" },
            { "Player3", "サンドバッグ", "受けたダメージ", "85" },
            { "Player4", "勝負師", "スロットで得た金額", "$900" },
            { "Player5", "韋駄天", "走り回った距離", "420 m" },
            { "Player6", "バッタ", "ジャンプ回数", "31回" },
        };

        for (int i = 0; i < CardCount; i++)
        {
            Image panel = LobbyUIBuilder.NewImage(back.transform, $"Card_{i + 1}", new Color(0.1f, 0.03f, 0.04f, 1f));
            panel.raycastTarget = false;
            RectTransform card = panel.rectTransform;
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(CardWidth, CardHeight);
            card.anchoredPosition = new Vector2((i - (CardCount - 1) * 0.5f) * (CardWidth + CardGap), 0f);

            Image bar = LobbyUIBuilder.NewImage(card, "Bar", accent);
            bar.raycastTarget = false;
            Place(bar.rectTransform, 0f, 10f, 0f);

            ui.cards[i] = new StageRecordCardsUI.Card
            {
                root = card,
                bar = bar,
                nameText = Text(card, "Name", sample[i, 0], 40f, Color.white, 44f, 60f),
                downText = Text(card, "Down", "", 30f, new Color(1f, 0.32f, 0.25f, 1f), 108f, 44f),
                titleText = Text(card, "Title", sample[i, 1], 56f, accent, 220f, 90f),
                labelText = Text(card, "Label", sample[i, 2], 28f, gray, 410f, 44f),
                valueText = Text(card, "Value", sample[i, 3], 64f, Color.white, 476f, 90f),
            };

            Image line = LobbyUIBuilder.NewImage(card, "Line", new Color(0.3f, 0.18f, 0.18f, 1f));
            line.raycastTarget = false;
            Place(line.rectTransform, 372f, 3f, 30f);
        }

        LobbyUIBuilder.SetLayerRecursive(back.gameObject, 5);
        property.objectReferenceValue = ui;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(ui);
        EditorUtility.SetDirty(result);
        return true;
    }

    /// <summary>親の上から top の位置に、左右の余白 side を空けて横いっぱいに置く</summary>
    private static void Place(RectTransform rt, float top, float height, float side)
    {
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(side, -top - height);
        rt.offsetMax = new Vector2(-side, -top);
    }

    private static TextMeshProUGUI Text(Transform parent, string name, string value, float size, Color color, float top, float height)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, top, height, 12f);

        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        t.text = value;
        t.fontSize = size;
        t.fontStyle = FontStyles.Bold;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true; // 長い名前や英語の称号でもカードに収める
        t.fontSizeMax = size;
        t.fontSizeMin = size * 0.4f;
        t.raycastTarget = false;
        return t;
    }
}
