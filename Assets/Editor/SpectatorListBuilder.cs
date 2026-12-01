using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 観戦者の一覧を、ゲームシーンの Hierarchy（PlayerStatusUI の Canvas の子「SpectatorList」）に作って保存する。
/// シーンに無いとき（見出し付きの前の形のときも）、スクリプト再読込のあとに自動で一度行う。
/// 作り直すときは メニュー JackDead/Game/観戦者の一覧をシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class SpectatorListBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string OutlinePath = "Assets/Effects/HudTextOutline.mat"; // 黒い縁取り（SceneDisplayBuilder が作る）
    private const float LineHeight = 54f;
    private const int MaxLines = 6; // 部屋の最大人数

    static SpectatorListBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/観戦者の一覧をシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[SpectatorListBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/観戦者の一覧をシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            if (!Build(scene, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[SpectatorListBuilder] {scene.name} に、観戦者の一覧を作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static bool Build(Scene scene, bool force)
    {
        SpectatorListUI existing = null;
        Canvas hud = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (existing == null) existing = root.GetComponentInChildren<SpectatorListUI>(true);
            if (hud == null)
                foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                    if (c.name == "PlayerStatusUI") { hud = c; break; }
        }
        bool oldShape = existing != null && existing.transform.Find("Header") != null;
        if (existing != null && !oldShape && !force) return false;
        if (hud == null)
        {
            Debug.LogWarning("[SpectatorListBuilder] PlayerStatusUI の Canvas が見つかりません。");
            return false;
        }
        if (existing != null) Object.DestroyImmediate(existing.gameObject);

        // 画面の左下。名前は下の端にそろえて、人数の分だけ上へ伸びる
        GameObject panel = new GameObject("SpectatorList", typeof(RectTransform));
        SceneManager.MoveGameObjectToScene(panel, scene);
        panel.transform.SetParent(hud.transform, false);
        RectTransform rt = (RectTransform)panel.transform;
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(48f, 36f);
        rt.sizeDelta = new Vector2(520f, LineHeight * MaxLines);

        CanvasGroup group = panel.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;

        TextMeshProUGUI names = new GameObject("Names", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        names.transform.SetParent(rt, false);
        RectTransform nameRect = names.rectTransform;
        nameRect.anchorMin = Vector2.zero;
        nameRect.anchorMax = Vector2.one;
        nameRect.offsetMin = nameRect.offsetMax = Vector2.zero;
        names.fontSize = 34f;
        names.color = Color.white;
        names.alignment = TextAlignmentOptions.BottomLeft;
        names.textWrappingMode = TextWrappingModes.NoWrap;
        names.overflowMode = TextOverflowModes.Overflow;
        names.lineSpacing = 30f;
        names.raycastTarget = false;
        Material outline = AssetDatabase.LoadAssetAtPath<Material>(OutlinePath);
        if (outline != null) names.fontSharedMaterial = outline;
        // シーンの上で見た目を確かめて直せるよう、見本の名前を入れておく（ゲーム開始時に隠れる）
        names.text = "Player1（あなた）\nPlayer2\nPlayer3";

        SpectatorListUI ui = panel.AddComponent<SpectatorListUI>();
        ui.group = group;
        ui.namesText = names;

        LobbyUIBuilder.SetLayerRecursive(panel, 5);
        EditorUtility.SetDirty(ui);
        return true;
    }
}
