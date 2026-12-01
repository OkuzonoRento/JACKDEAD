using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 出発のカウントダウンの表示を、ゲームシーンの Hierarchy（PlayerStatusUI の Canvas の子「DepartureCountdownUI」）に作って保存する。
/// シーンに無いとき、スクリプト再読込のあとに自動で一度行う。作り直すときは メニュー JackDead/Game/出発カウントダウンをシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class DepartureCountdownBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";

    static DepartureCountdownBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/出発カウントダウンをシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[DepartureCountdownBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/出発カウントダウンをシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            if (!Build(scene, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[DepartureCountdownBuilder] {scene.name} に、出発カウントダウンの表示を作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static bool Build(Scene scene, bool force)
    {
        DepartureCountdownUI existing = null;
        Canvas hud = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (existing == null) existing = root.GetComponentInChildren<DepartureCountdownUI>(true);
            if (hud == null)
                foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                    if (c.name == "PlayerStatusUI") { hud = c; break; }
        }
        if (existing != null && !force) return false;
        if (hud == null)
        {
            Debug.LogWarning("[DepartureCountdownBuilder] PlayerStatusUI の Canvas が見つかりません。");
            return false;
        }
        if (existing != null) Object.DestroyImmediate(existing.gameObject);

        // 画面の上の中央。左上のゲージと右上の所持金に掛からない幅
        Image panel = LobbyUIBuilder.NewImage(hud.transform, "DepartureCountdownUI", new Color(0.03f, 0.03f, 0.05f, 0.82f));
        panel.raycastTarget = false;
        RectTransform rt = panel.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -40f);
        rt.sizeDelta = new Vector2(680f, 270f);

        CanvasGroup group = panel.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        DepartureCountdownUI ui = panel.gameObject.AddComponent<DepartureCountdownUI>();
        ui.group = group;
        // シーンの上で見た目を確かめて直せるよう、文字を入れて表示しておく（ゲーム開始時に隠れる）
        ui.titleText = Text(rt, "Title", "まもなく出発", 40f, new Color(1f, 0.83f, 0.3f, 1f), 12f, 52f);
        ui.secondsText = Text(rt, "Seconds", "10", 130f, Color.white, 62f, 140f);
        ui.statusText = Text(rt, "Status", "トラックへ急いで戻れ！", 36f, new Color(1f, 0.32f, 0.25f, 1f), 208f, 50f);

        LobbyUIBuilder.SetLayerRecursive(panel.gameObject, 5);
        EditorUtility.SetDirty(ui);
        return true;
    }

    /// <summary>枠の横幅いっぱいの中央そろえの文字。top は枠の上からの位置</summary>
    private static TextMeshProUGUI Text(Transform parent, string name, string value, float size, Color color, float top, float height)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.offsetMin = new Vector2(20f, -top - height);
        rt.offsetMax = new Vector2(-20f, -top);

        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        t.text = value;
        t.fontSize = size;
        t.fontStyle = FontStyles.Bold;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true; // 英語の長い文でも枠に収める
        t.fontSizeMax = size;
        t.fontSizeMin = size * 0.6f;
        t.raycastTarget = false;
        return t;
    }
}
