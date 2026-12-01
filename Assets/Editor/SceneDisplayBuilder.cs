using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 以前は実行中にコードで作っていた表示の部品を、あらかじめシーンとプレハブに置いて保存し、使う側に割り当てる。
///   ・ゲームシーン：暗転とタイトルカード、選択中アイテム名と重量、観戦中の名前と配置、マイクの状態、
///     他のプレイヤーの姿、金額が減ったときの数字、爆発、敵に当たったときの破片
///   ・敵のプレハブ：当たった手応えと倒れ方の部品
///   ・タイトルシーン：マイクの状態
///   ・スロット台のプレハブ：台の上の倍率表示、当たりの演出の部品
/// 足りないときだけ、スクリプト再読込のあとに自動で作る（置いてある物は、そのまま残すので、直した見た目は消えない）。
/// 全部作り直すときは メニュー JackDead/Game/表示の部品をシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class SceneDisplayBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string TitleScenePath = "Assets/Scenes/TitleScene.unity";
    private const string SlotPrefabPath = "Assets/Prefabs/Slots/SlotMachine-DEMO.prefab";
    private const string AssetFolder = "Assets/Effects";
    private const string EnemyPrefabPath = "Assets/Prefabs/Enemy/Enemy_01.prefab";

    private const int RemoteAvatarCount = 5; // 部屋の最大人数（6）から、自分を除いた数
    private const int ValuePopupCount = 8;
    private const int ExplosionCount = 4;

    private const float CoinRadius = 0.045f;

    static SceneDisplayBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/表示の部品をシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        BuildSlotPrefab(force);
        BuildEnemyPrefab();
        EditScene(GameScenePath, scene => BuildGameScene(scene, force));
        EditScene(TitleScenePath, scene => BuildVoiceStatus(scene, force));
    }

    /// <summary>シーンを開いて（開いていなければ裏で）作業し、変えたときだけ保存する</summary>
    private static void EditScene(string path, System.Func<Scene, bool> build)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(path);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[SceneDisplayBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/表示の部品をシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

        try
        {
            if (!build(scene)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[SceneDisplayBuilder] {scene.name} に、表示の部品を作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    // ───────────────── ゲームシーン ─────────────────

    private static bool BuildGameScene(Scene scene, bool force)
    {
        bool changed = BuildFader(scene, force);
        changed |= BuildHudTexts(scene, force);
        changed |= BuildSpectatorHud(scene, force);
        changed |= BuildVoiceStatus(scene, force);
        changed |= BuildRemotePlayers(scene, force);
        changed |= BuildWorldEffects(scene, force);
        changed |= BuildHitBursts(scene, force);
        return changed;
    }

    /// <summary>暗転の黒い板と、タイトルカードの文字</summary>
    private static bool BuildFader(Scene scene, bool force)
    {
        ResultUIController result = Find<ResultUIController>(scene);
        if (result == null) return false;

        SerializedObject serialized = new SerializedObject(result);
        SerializedProperty image = serialized.FindProperty("fadeImage");
        SerializedProperty text = serialized.FindProperty("cardText");
        if (!force && image.objectReferenceValue != null && text.objectReferenceValue != null) return false;

        RemoveRoot(scene, "TransitionFaderCanvas");
        // ほかの画面の影響を受けないよう、シーンのルートに置く
        GameObject canvasObj = NewRoot(scene, "TransitionFaderCanvas", typeof(RectTransform));
        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;

        Image fade = NewChild(canvasObj.transform, "FadeImage").AddComponent<Image>();
        fade.color = new Color(0f, 0f, 0f, 0f);
        fade.raycastTarget = false;
        Stretch(fade.rectTransform);

        TextMeshProUGUI card = NewChild(canvasObj.transform, "CardText").AddComponent<TextMeshProUGUI>();
        card.alignment = TextAlignmentOptions.Center;
        card.fontSize = 110f;
        card.color = new Color(0.85f, 0.05f, 0.05f, 1f);
        card.raycastTarget = false;
        card.text = "STAGE 1\n<size=40%><color=#CCCCCC>QUOTA  $500</color></size>";
        Stretch(card.rectTransform);
        card.gameObject.SetActive(false);

        SetLayer(canvasObj, 5);
        image.objectReferenceValue = fade;
        text.objectReferenceValue = card;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    /// <summary>持ち物の上の「アイテム名」と、右の「重量」</summary>
    private static bool BuildHudTexts(Scene scene, bool force)
    {
        PlayerUIController ui = Find<PlayerUIController>(scene);
        if (ui == null) return false;

        SerializedObject serialized = new SerializedObject(ui);
        SerializedProperty name = serialized.FindProperty("selectedNameText");
        SerializedProperty weight = serialized.FindProperty("weightText");
        if (!force && name.objectReferenceValue != null && weight.objectReferenceValue != null) return false;

        SerializedProperty slots = serialized.FindProperty("inventorySlots");
        if (slots.arraySize == 0) return false;
        RectTransform first = (RectTransform)slots.GetArrayElementAtIndex(0).FindPropertyRelative("slotRectTransform").objectReferenceValue;
        RectTransform last = (RectTransform)slots.GetArrayElementAtIndex(slots.arraySize - 1).FindPropertyRelative("slotRectTransform").objectReferenceValue;
        if (first == null || last == null) return false;
        RectTransform row = (RectTransform)first.parent; // 持ち物の枠が並んでいる所（画面の下の中央に固定）
        RectTransform root = (RectTransform)row.parent;

        // 枠は自動で並ぶので、並べ直してから位置を読む
        LayoutRebuilder.ForceRebuildLayoutImmediate(row);
        Vector2 firstPos = SlotCenter(row, first);
        Vector2 lastPos = SlotCenter(row, last);

        DestroyIfAssigned(name);
        DestroyIfAssigned(weight);
        Material outline = OutlineMaterial();

        // 名前：枠の列の中央の、上端から 90 上。重量：右端の枠の、右端から 120 右
        float top = Mathf.Max(firstPos.y, lastPos.y) + first.rect.height * 0.5f;
        TextMeshProUGUI nameText = HudText(root, "SelectedItemName", new Vector2(700f, 44f), 30f, outline,
            new Vector2((firstPos.x + lastPos.x) * 0.5f, top + 90f), "アイテム名");
        TextMeshProUGUI weightText = HudText(root, "InventoryWeight", new Vector2(240f, 44f), 32f, outline,
            new Vector2(lastPos.x + last.rect.width * 0.5f + 120f, lastPos.y), "0 kg");
        nameText.transform.SetSiblingIndex(row.GetSiblingIndex() + 1);
        weightText.transform.SetSiblingIndex(row.GetSiblingIndex() + 2);

        name.objectReferenceValue = nameText;
        weight.objectReferenceValue = weightText;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    /// <summary>画面の下の中央を原点にした、持ち物の枠の中心</summary>
    private static Vector2 SlotCenter(RectTransform row, RectTransform slot)
    {
        Vector3 local = slot.localPosition; // row の中心点（下の中央）からの位置
        Vector2 center = (Vector2)local + new Vector2((0.5f - slot.pivot.x) * slot.rect.width, (0.5f - slot.pivot.y) * slot.rect.height);
        return row.anchoredPosition + center;
    }

    private static TextMeshProUGUI HudText(Transform parent, string name, Vector2 size, float fontSize, Material material, Vector2 position, string sample)
    {
        TextMeshProUGUI t = NewChild(parent, name).AddComponent<TextMeshProUGUI>();
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f); // 持ち物の枠と同じく、画面の下の中央が基準
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = position;
        t.raycastTarget = false;
        t.fontSize = fontSize;
        t.alignment = TextAlignmentOptions.Center;
        t.color = Color.white;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        if (material != null) t.fontSharedMaterial = material;
        t.text = sample;
        SetLayer(t.gameObject, 5);
        return t;
    }

    /// <summary>黒い縁取りの文字の材質（標準のフォントから作る）</summary>
    private static Material OutlineMaterial()
    {
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font == null || font.material == null) return null;

        return LoadOrCreate($"{AssetFolder}/HudTextOutline.mat", () =>
        {
            Material m = new Material(font.material) { name = "HudTextOutline" };
            m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.25f);
            m.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            return m;
        });
    }

    /// <summary>観戦中の画面：下の中央の「◀ 名前 ▶」と、ゲージ・持ち物の観戦用の配置</summary>
    private static bool BuildSpectatorHud(Scene scene, bool force)
    {
        PlayerUIController ui = Find<PlayerUIController>(scene);
        Canvas hud = null;
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Canvas c in root.GetComponentsInChildren<Canvas>(true))
                if (c.name == "PlayerStatusUI") hud = c;
        if (ui == null || hud == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] PlayerStatusUI の Canvas か PlayerUIController が見つかりません。");
            return false;
        }

        bool changed = false;
        SpectatorTargetUI target = Find<SpectatorTargetUI>(scene);
        if (target == null || force)
        {
            if (target != null) Object.DestroyImmediate(target.gameObject);
            Transform old = hud.transform.Find("SpectatorHint"); // 前の形（3行の案内）
            if (old != null) Object.DestroyImmediate(old.gameObject);
            BuildSpectatorTarget(hud.transform);
            changed = true;
        }

        SpectatorLayout layout = Find<SpectatorLayout>(scene);
        bool broken = layout == null || layout.items == null || layout.items.Length == 0
            || System.Array.Exists(layout.items, item => item == null || item.target == null);
        if (broken || force) changed |= BuildSpectatorLayout(hud, layout, new SerializedObject(ui));
        return changed;
    }

    private static void BuildSpectatorTarget(Transform hud)
    {
        Sprite arrow = LoadSprite("Assets/Textures/SpectatorArrow.png", 64, 64, ArrowPixel);
        Sprite leftButton = LoadSprite("Assets/Textures/SpectatorMouseLeft.png", 56, 80, (x, y) => MousePixel(x, y, true));
        Sprite rightButton = LoadSprite("Assets/Textures/SpectatorMouseRight.png", 56, 80, (x, y) => MousePixel(x, y, false));
        Material outline = OutlineMaterial();

        GameObject root = NewChild(hud, "SpectatorTarget");
        RectTransform rt = (RectTransform)root.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, 296f); // スタミナのゲージの上（スタミナは、生きているときと同じ位置のまま）
        rt.sizeDelta = new Vector2(1200f, 80f);

        // 中身は横一列：[前の人の印 ◀] 名前 [▶ 次の人の印]。名前の長さに合わせて、自動で中央に並ぶ
        GameObject content = NewChild(rt, "Content");
        Stretch((RectTransform)content.transform);
        Row(content, 28f);

        GameObject previous = NewChild(content.transform, "Previous");
        Row(previous, 24f);
        GameObject prevMouse = Picture(previous.transform, "Mouse", rightButton, new Vector2(30f, 42f));
        GameObject prevPad = PadMark(previous.transform, "LB", outline);
        Picture(previous.transform, "Arrow", arrow, new Vector2(36f, 40f)).transform.localScale = new Vector3(-1f, 1f, 1f);

        TextMeshProUGUI name = NewChild(content.transform, "Name").AddComponent<TextMeshProUGUI>();
        name.fontSize = 62f;
        name.alignment = TextAlignmentOptions.Center;
        name.color = Color.white;
        name.textWrappingMode = TextWrappingModes.NoWrap;
        name.raycastTarget = false;
        if (outline != null) name.fontSharedMaterial = outline;
        name.text = "Player2";

        GameObject next = NewChild(content.transform, "Next");
        Row(next, 24f);
        Picture(next.transform, "Arrow", arrow, new Vector2(36f, 40f));
        GameObject nextMouse = Picture(next.transform, "Mouse", leftButton, new Vector2(30f, 42f));
        GameObject nextPad = PadMark(next.transform, "RB", outline);

        SpectatorTargetUI view = root.AddComponent<SpectatorTargetUI>();
        view.content = content;
        view.nameText = name;
        view.previous = previous;
        view.next = next;
        view.mouseMarks = new[] { prevMouse, nextMouse };
        view.padMarks = new[] { prevPad, nextPad };
        SetLayer(root, 5);
    }

    /// <summary>子を横一列に、中央そろえで並べる</summary>
    private static void Row(GameObject go, float spacing)
    {
        HorizontalLayoutGroup row = go.AddComponent<HorizontalLayoutGroup>();
        row.childAlignment = TextAnchor.MiddleCenter;
        row.spacing = spacing;
        row.childControlWidth = true;
        row.childControlHeight = true;
        row.childForceExpandWidth = false;
        row.childForceExpandHeight = false;
    }

    private static GameObject Picture(Transform parent, string name, Sprite sprite, Vector2 size)
    {
        GameObject go = NewChild(parent, name);
        Image image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        LayoutElement element = go.AddComponent<LayoutElement>();
        element.preferredWidth = size.x;
        element.preferredHeight = size.y;
        return go;
    }

    private static GameObject PadMark(Transform parent, string label, Material outline)
    {
        TextMeshProUGUI t = NewChild(parent, "Pad").AddComponent<TextMeshProUGUI>();
        t.fontSize = 36f;
        t.alignment = TextAlignmentOptions.Center;
        t.color = new Color(1f, 0.83f, 0.3f, 1f);
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        if (outline != null) t.fontSharedMaterial = outline;
        t.text = label;
        t.gameObject.SetActive(false);
        return t.gameObject;
    }

    private static bool BuildSpectatorLayout(Canvas hud, SpectatorLayout layout, SerializedObject ui)
    {
        RectTransform Slider(string field)
        {
            Component c = ui.FindProperty(field).objectReferenceValue as Component;
            return c != null ? (RectTransform)c.transform : null;
        }

        SerializedProperty slots = ui.FindProperty("inventorySlots");
        RectTransform slot = slots.arraySize > 0
            ? (RectTransform)slots.GetArrayElementAtIndex(0).FindPropertyRelative("slotRectTransform").objectReferenceValue
            : null;
        RectTransform health = Slider("healthSlider"), sanity = Slider("sanitySlider"), dopamine = Slider("dopamineSlider");
        RectTransform itemName = Slider("selectedNameText"), weight = Slider("weightText");
        if (slot == null || health == null || sanity == null || dopamine == null || itemName == null || weight == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] PlayerUIController の画面の部品が足りないので、観戦の配置は作れません。");
            return false;
        }
        RectTransform inventory = (RectTransform)slot.parent;

        if (layout == null) layout = hud.gameObject.AddComponent<SpectatorLayout>();

        const float Small = 0.78f; // ゲージの縮小
        Vector2 topLeft = new Vector2(0f, 1f);
        Vector2 bottom = new Vector2(0.5f, 0f);
        SpectatorLayout.Item Place(RectTransform t, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, float scale)
        {
            return new SpectatorLayout.Item { target = t, anchor = anchor, pivot = pivot, position = position, size = size, scale = scale };
        }

        // 左上：小さいゲージ（体力・正気度・ドーパミン）。下の中央：小さい持ち物。左右に、アイテム名と重量。
        // スタミナは、分かりにくくならないよう動かさない
        SpectatorLayout.Item nameItem = Place(itemName, bottom, new Vector2(1f, 0.5f), new Vector2(-216f, 98f), new Vector2(500f, 44f), 0.875f);
        nameItem.changeAlignment = true;
        nameItem.alignment = TextAlignmentOptions.Right;
        layout.items = new[]
        {
            Place(health, topLeft, topLeft, new Vector2(43f, -29f), health.sizeDelta, Small),
            Place(sanity, topLeft, topLeft, new Vector2(43f, -65f), sanity.sizeDelta, Small),
            Place(dopamine, topLeft, topLeft, new Vector2(43f, -91f), dopamine.sizeDelta, Small),
            Place(inventory, bottom, inventory.pivot, new Vector2(0f, 8f), inventory.sizeDelta, 0.72f),
            Place(weight, bottom, new Vector2(0.5f, 0.5f), new Vector2(262f, 98f), weight.sizeDelta, 0.875f),
            nameItem,
        };
        EditorUtility.SetDirty(layout);
        return true;
    }

    /// <summary>右向きの三角（黄色、黒い縁取り）</summary>
    private static Color ArrowPixel(float x, float y)
    {
        float Inside(float margin)
        {
            // 左の辺・上の斜辺・下の斜辺の内側にあれば正
            float left = x - (8f + margin);
            float top = (-(x - 58f) * 0.52f - (y - 32f)) - margin * 1.13f;
            float low = (-(x - 58f) * 0.52f + (y - 32f)) - margin * 1.13f;
            return Mathf.Min(left, Mathf.Min(top, low));
        }
        float outer = Mathf.Clamp01(Inside(0f) + 0.5f);
        float inner = Mathf.Clamp01(Inside(5f) + 0.5f);
        Color c = Color.Lerp(Color.black, new Color(1f, 0.83f, 0.3f), inner);
        c.a = outer;
        return c;
    }

    /// <summary>マウスの絵。押すほうのボタンを黄色にする</summary>
    private static Color MousePixel(float x, float y, bool left)
    {
        // 角の丸い箱までの距離（内側が負）
        float RoundBox(float margin)
        {
            Vector2 half = new Vector2(24f - margin, 36f - margin);
            float radius = 22f - margin;
            Vector2 q = new Vector2(Mathf.Abs(x - 28f), Mathf.Abs(y - 40f)) - half + new Vector2(radius, radius);
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }
        float outer = Mathf.Clamp01(0.5f - RoundBox(-3f));
        float ring = Mathf.Clamp01(0.5f - RoundBox(0f));
        float inner = Mathf.Clamp01(0.5f - RoundBox(4f));

        bool upper = y > 42f; // 画像は下が 0
        bool lit = upper && (left ? x < 26f : x > 30f);
        Color fill = lit ? new Color(1f, 0.83f, 0.3f) : new Color(0.08f, 0.08f, 0.08f);
        if (Mathf.Abs(y - 41f) < 2f || (upper && Mathf.Abs(x - 28f) < 2f)) fill = new Color(0.94f, 0.94f, 0.94f);

        Color c = Color.Lerp(Color.black, new Color(0.94f, 0.94f, 0.94f), ring);
        c = Color.Lerp(c, fill, inner);
        c.a = outer;
        return c;
    }

    /// <summary>絵を作って PNG に保存し、画面で使える形で読み込む（あれば、それを使う）</summary>
    private static Sprite LoadSprite(string path, int width, int height, System.Func<float, float, Color> pixel)
    {
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite != null) return sprite;

        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                texture.SetPixel(x, y, pixel(x + 0.5f, y + 0.5f));
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>ボイスチャットのマイクの状態（画面の右下。ゲームとタイトルの両方）</summary>
    private static bool BuildVoiceStatus(Scene scene, bool force)
    {
        VoiceStatusUI existing = Find<VoiceStatusUI>(scene);
        if (existing != null && !force) return false;

        RemoveRoot(scene, "VoiceStatusCanvas");
        GameObject canvasObj = NewRoot(scene, "VoiceStatusCanvas", typeof(RectTransform));
        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 6000; // 暗転やポーズの上にも出す
        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        TextMeshProUGUI t = NewChild(canvasObj.transform, "VoiceStatus").AddComponent<TextMeshProUGUI>();
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-20f, 10f);
        rt.sizeDelta = new Vector2(540f, 30f);
        t.alignment = TextAlignmentOptions.BottomRight;
        t.fontSize = 20f;
        t.color = new Color(0.7f, 1f, 0.7f, 1f);
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        t.text = "マイク: オン [Vでミュート]";
        t.gameObject.AddComponent<VoiceStatusUI>().text = t;
        SetLayer(canvasObj, 5);
        return true;
    }

    /// <summary>他のプレイヤーの姿（人数ぶん）</summary>
    private static bool BuildRemotePlayers(Scene scene, bool force)
    {
        if (Find<RemoteAvatarView>(scene) != null && !force) return false;

        Material bodyMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/RuntimeLit.mat");
        if (bodyMaterial == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] Resources/Materials/RuntimeLit がありません。");
            return false;
        }
        Material noseMaterial = LoadOrCreate($"{AssetFolder}/RemotePlayerNose.mat", () =>
            new Material(bodyMaterial) { name = "RemotePlayerNose", color = new Color(0.85f, 0.85f, 0.85f) });

        RemoveRoot(scene, "RemotePlayers");
        GameObject parent = NewRoot(scene, "RemotePlayers");
        for (int i = 0; i < RemoteAvatarCount; i++)
        {
            GameObject slot = NewChild3D(parent.transform, $"RemotePlayer{i + 1}");
            RemoteAvatarView view = slot.AddComponent<RemoteAvatarView>();

            // 投げた物が当たり、プレイヤー同士が重ならないよう、カプセルの当たり判定は残す。
            // Ignore Raycast レイヤーにして、視線（インタラクト用のレイキャスト）や床判定の邪魔にならないようにする
            GameObject body = Primitive(PrimitiveType.Capsule, slot.transform, "Body", bodyMaterial);
            body.layer = 2;
            body.AddComponent<FootstepAudio>(); // 仲間の足音

            // 向きが分かるよう、前方に小さな目印を付ける。本人の懐中電灯をさえぎらないよう、影は落とさない
            GameObject nose = Primitive(PrimitiveType.Cube, body.transform, "Nose", noseMaterial);
            Object.DestroyImmediate(nose.GetComponent<Collider>());
            nose.transform.localPosition = new Vector3(0f, 0.55f, 0.45f);
            nose.transform.localScale = new Vector3(0.25f, 0.15f, 0.25f);
            nose.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // 手に持つアイテムを飾る位置（体の右前）
            GameObject hand = NewChild3D(body.transform, "HandAnchor");
            hand.transform.localPosition = new Vector3(0.45f, 0.15f, 0.5f);

            TextMeshPro label = NewChild3D(body.transform, "NameLabel").AddComponent<TextMeshPro>();
            label.rectTransform.anchoredPosition3D = new Vector3(0f, 1.4f, 0f); // 頭の上（文字は RectTransform の位置で保存される）
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 3f;
            label.color = Color.white;
            label.text = "Player";

            Light flashlight = NewChild3D(slot.transform, "Flashlight").AddComponent<Light>();
            flashlight.gameObject.SetActive(false);
            body.SetActive(false);

            view.body = body;
            view.bodyRenderer = body.GetComponent<Renderer>();
            view.nameLabel = label;
            view.handAnchor = hand.transform;
            view.flashlight = flashlight;
        }
        return true;
    }

    /// <summary>金額が減ったときの数字と、爆発</summary>
    private static bool BuildWorldEffects(Scene scene, bool force)
    {
        if (Find<ItemValuePopup>(scene) != null && Find<ExplosionEffect>(scene) != null && !force) return false;

        Material unlit = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/RuntimeUnlit.mat");
        if (unlit == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] Resources/Materials/RuntimeUnlit がありません。");
            return false;
        }
        Material fire = LoadOrCreate($"{AssetFolder}/ExplosionFx.mat", () =>
            new Material(unlit) { name = "ExplosionFx", color = new Color(1f, 0.55f, 0.1f) });

        RemoveRoot(scene, "WorldEffects");
        GameObject parent = NewRoot(scene, "WorldEffects");

        GameObject popups = NewChild3D(parent.transform, "ValuePopups");
        for (int i = 0; i < ValuePopupCount; i++)
        {
            GameObject obj = NewChild3D(popups.transform, $"ValuePopup{i + 1}");
            TextMeshPro label = obj.AddComponent<TextMeshPro>();
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 3f;
            label.color = new Color(1f, 0.25f, 0.2f, 1f);
            label.text = "-$100";
            label.rectTransform.sizeDelta = new Vector2(4f, 1f);
            obj.AddComponent<ItemValuePopup>().label = label;
            obj.SetActive(false);
        }

        GameObject explosions = NewChild3D(parent.transform, "Explosions");
        for (int i = 0; i < ExplosionCount; i++)
        {
            GameObject ball = Primitive(PrimitiveType.Sphere, explosions.transform, $"Explosion{i + 1}", fire);
            Object.DestroyImmediate(ball.GetComponent<Collider>());
            ball.transform.localScale = Vector3.one * 0.5f;
            Light light = ball.AddComponent<Light>();
            light.color = new Color(1f, 0.6f, 0.2f);
            light.range = 6f;
            light.intensity = 8f;
            ball.AddComponent<ExplosionEffect>().flash = light;
            ball.SetActive(false);
        }
        return true;
    }

    private const int HitBurstCount = 4;

    /// <summary>敵に当たったとき・敵が弾けたときの破片と閃光（WorldEffects の中）</summary>
    private static bool BuildHitBursts(Scene scene, bool force)
    {
        if (Find<HitBurstEffect>(scene) != null && !force) return false;

        Transform world = null;
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == "WorldEffects") world = root.transform;
        Shader shader = Resources.Load<Shader>("Shaders/HitParticle");
        if (world == null || shader == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] WorldEffects か、破片のシェーダーがありません。");
            return false;
        }
        Mesh triangle = LoadOrCreate($"{AssetFolder}/HitShard.asset", BuildShardMesh);
        Material shardMaterial = LoadOrCreate($"{AssetFolder}/HitShard.mat", () => new Material(shader) { name = "HitShard" });
        Sprite star = LoadSprite("Assets/Textures/EnemyHitStar.png", 128, 128, StarPixel);
        Material sparkMaterial = LoadOrCreate($"{AssetFolder}/HitSpark.mat", () =>
            new Material(shader) { name = "HitSpark", mainTexture = star.texture });

        Transform old = world.Find("HitBursts");
        if (old != null) Object.DestroyImmediate(old.gameObject);
        GameObject parent = NewChild3D(world, "HitBursts");

        for (int i = 0; i < HitBurstCount; i++)
        {
            GameObject obj = NewChild3D(parent.transform, $"HitBurst{i + 1}");
            HitBurstEffect effect = obj.AddComponent<HitBurstEffect>();
            effect.shards = Shards(obj.transform, triangle, shardMaterial);
            effect.spark = Spark(obj.transform, sparkMaterial);
            Light light = NewChild3D(obj.transform, "Flash").AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.62f, 0.42f);
            light.range = 6f;
            light.intensity = 0f;
            light.shadows = LightShadows.None;
            light.transform.localPosition = new Vector3(0f, 0f, 0.35f);
            effect.flash = light;
            obj.SetActive(false);
        }
        return true;
    }

    /// <summary>飛び散る三角の破片（黄白・赤の粒）</summary>
    private static ParticleSystem Shards(Transform parent, Mesh mesh, Material material)
    {
        ParticleSystem ps = NewChild3D(parent, "Shards").AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.15f);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        Gradient colors = new Gradient { mode = GradientMode.Fixed };
        colors.SetKeys(new[]
        {
            new GradientColorKey(new Color(1f, 0.92f, 0.67f), 0.3f),
            new GradientColorKey(new Color(1f, 0.47f, 0.31f), 0.5f),
            new GradientColorKey(new Color(0.9f, 0.1f, 0.1f), 0.85f),
            new GradientColorKey(new Color(0.98f, 0.98f, 0.98f), 1f),
        }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(colors) { mode = ParticleSystemGradientMode.RandomColor };
        main.gravityModifier = 1.3f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 200;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 55f;
        shape.radius = 0.08f;

        ParticleSystem.RotationOverLifetimeModule spin = ps.rotationOverLifetime;
        spin.enabled = true;
        spin.separateAxes = true;
        spin.x = new ParticleSystem.MinMaxCurve(-8f, 8f);
        spin.y = new ParticleSystem.MinMaxCurve(-8f, 8f);
        spin.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

        ParticleSystem.SizeOverLifetimeModule shrink = ps.sizeOverLifetime;
        shrink.enabled = true;
        shrink.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.85f), new Keyframe(1f, 0f)));

        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = mesh;
        renderer.sharedMaterial = material;
        renderer.enableGPUInstancing = false; // 粒の色を、頂点の色として受け取る
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    /// <summary>当たった瞬間の星形の閃光</summary>
    private static ParticleSystem Spark(Transform parent, Material material)
    {
        ParticleSystem ps = NewChild3D(parent, "Spark").AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = 0.13f;
        main.startSpeed = 0f;
        main.startSize = 0.85f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(1f, 0.96f, 0.82f, 0.95f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 4;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = false;

        ParticleSystem.SizeOverLifetimeModule grow = ps.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.35f, 1f), new Keyframe(1f, 0.2f)));

        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return ps;
    }

    private static Mesh BuildShardMesh()
    {
        Mesh mesh = new Mesh { name = "HitShard" };
        mesh.vertices = new[] { new Vector3(0f, 0.6f, 0f), new Vector3(0.5f, -0.35f, 0f), new Vector3(-0.4f, -0.25f, 0f) };
        mesh.uv = new[] { new Vector2(0.5f, 1f), new Vector2(1f, 0f), new Vector2(0f, 0f) };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>10 本の光の筋が出た星（中心が白い）</summary>
    private static Color StarPixel(float x, float y)
    {
        float dx = x - 64f, dy = y - 64f;
        float distance = Mathf.Sqrt(dx * dx + dy * dy);
        float angle = Mathf.Atan2(dy, dx);
        float ray = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 5f)), 6f); // 筋の中心で 1
        float edge = Mathf.Lerp(16f, 62f, ray);
        float alpha = Mathf.Clamp01(edge - distance + 0.5f);
        return new Color(1f, 1f, 1f, alpha);
    }

    /// <summary>敵のプレハブに、当たった手応えと倒れ方の部品を付ける（Inspector で直せるように）</summary>
    private static void BuildEnemyPrefab()
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabPath);
        if (asset == null || asset.GetComponent<EnemyHitReaction>() != null) return;

        GameObject prefab = PrefabUtility.LoadPrefabContents(EnemyPrefabPath);
        try
        {
            prefab.AddComponent<EnemyHitReaction>();
            PrefabUtility.SaveAsPrefabAsset(prefab, EnemyPrefabPath);
            Debug.Log("[SceneDisplayBuilder] 敵のプレハブに、手応えの部品を付けました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefab);
        }
    }

    // ───────────────── スロット台のプレハブ ─────────────────

    private static void BuildSlotPrefab(bool force)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(SlotPrefabPath);
        if (asset == null) return;
        SlotMachineController current = asset.GetComponentInChildren<SlotMachineController>(true);
        if (current == null) return;
        SerializedObject check = new SerializedObject(current);
        if (!force && check.FindProperty("rarityLabel").objectReferenceValue != null
            && check.FindProperty("winEffects").objectReferenceValue != null) return;

        Shader pixel = Resources.Load<Shader>("Shaders/SlotPixel");
        Shader coinShader = Resources.Load<Shader>("Shaders/SlotCoin");
        if (pixel == null || coinShader == null)
        {
            Debug.LogWarning("[SceneDisplayBuilder] スロットの演出のシェーダーがありません。");
            return;
        }
        Mesh quad = LoadOrCreate($"{AssetFolder}/SlotPixelQuad.asset", BuildQuadMesh);
        Mesh coin = LoadOrCreate($"{AssetFolder}/SlotCoin.asset", () => BuildCoinMesh(8, 0.16f));
        Material pixelMaterial = LoadOrCreate($"{AssetFolder}/SlotPixel.mat", () => new Material(pixel) { name = "SlotPixel" });
        Material coinMaterial = LoadOrCreate($"{AssetFolder}/SlotCoin.mat", () => new Material(coinShader) { name = "SlotCoin" });

        GameObject prefab = PrefabUtility.LoadPrefabContents(SlotPrefabPath);
        try
        {
            SlotMachineController machine = prefab.GetComponentInChildren<SlotMachineController>(true);
            Transform root = machine.transform;
            foreach (string old in new[] { "RarityLabel", "WinEffects" })
            {
                Transform t = root.Find(old);
                if (t != null) Object.DestroyImmediate(t.gameObject);
            }

            SlotAnchors anchors = machine.MeasureAnchors(); // 部品を足す前に測る

            // 台の上の倍率表示。台の見た目のいちばん上から 0.45 上（下に当たりの掲示板が出る分）
            Renderer[] renderers = machine.GetComponentsInChildren<Renderer>();
            Bounds bounds = new Bounds(root.position, Vector3.zero);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (i == 0) bounds = renderers[i].bounds;
                else bounds.Encapsulate(renderers[i].bounds);
            }
            TextMeshPro label = NewChild3D(root, "RarityLabel").AddComponent<TextMeshPro>();
            label.transform.position = new Vector3(bounds.center.x, bounds.max.y + 0.45f, bounds.center.z);
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 4f;
            label.fontStyle = FontStyles.Bold;
            label.text = "×1.5";
            label.gameObject.SetActive(false);

            // 当たりの演出。x = 正面から見て右、y = 上、z = 台の奥（位置と大きさは、再生中に台を測って決め直す）
            GameObject effectsObj = NewChild3D(root, "WinEffects");
            effectsObj.transform.SetPositionAndRotation(anchors.center, Quaternion.LookRotation(-anchors.front, Vector3.up));
            Vector3 scale = root.lossyScale;
            effectsObj.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            SlotWinEffects effects = effectsObj.AddComponent<SlotWinEffects>();
            Transform parent = effectsObj.transform;

            Light light = NewChild3D(parent, "WinLight").AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.range = 4.5f;
            light.enabled = false;
            light.transform.localPosition = new Vector3(0f, 0.35f, -(anchors.face + 0.55f));

            float front = anchors.face + machine.CelebrationFrameDepth;
            List<MeshRenderer> frames = new List<MeshRenderer>();
            for (int i = 0; i < anchors.reelOffsets.Length; i++)
            {
                frames.Add(Panel(parent, $"WinFrame{i + 1}", quad, pixelMaterial,
                    new Vector3(anchors.reelOffsets[i], anchors.symbolY, -(anchors.face + 0.015f)),
                    new Vector2(anchors.frameWidth, anchors.frameHeight)));
            }
            MeshRenderer glow = Panel(parent, "WindowGlow", quad, pixelMaterial, new Vector3(0f, 0f, -(front + 0.012f)),
                new Vector2(anchors.windowWidth + 0.09f, anchors.windowHeight + 0.09f));
            MeshRenderer amount = Panel(parent, "WinAmount", quad, pixelMaterial, new Vector3(0f, anchors.symbolY, -(front + 0.06f)),
                new Vector2(anchors.windowWidth * 0.7f, anchors.windowHeight * 0.21f));
            MeshRenderer title = Panel(parent, "WinTitle", quad, pixelMaterial, new Vector3(0f, 0f, -(front + 0.04f)),
                new Vector2(anchors.windowWidth * 0.9f, anchors.windowHeight * 0.35f));
            MeshRenderer board = Panel(parent, "WinBoard", quad, pixelMaterial,
                new Vector3(0f, anchors.topY - anchors.center.y + 0.1f, -(anchors.face + 0.03f)),
                new Vector2(anchors.windowWidth * 0.96f, anchors.windowWidth * 0.2f));

            MeshRenderer coinTemplate = Panel(parent, "CoinTemplate", coin, coinMaterial,
                new Vector3(0f, -anchors.windowHeight * 0.55f, -(anchors.face + 0.12f)), Vector2.one);
            coinTemplate.transform.localScale = Vector3.one * CoinRadius;
            coinTemplate.receiveShadows = true;
            MeshRenderer starTemplate = Panel(parent, "StarTemplate", quad, pixelMaterial,
                new Vector3(anchors.windowWidth * 0.4f, 0f, -(front + 0.06f)), new Vector2(0.08f, 0.08f));

            SerializedObject effectsData = new SerializedObject(effects);
            effectsData.FindProperty("flashLight").objectReferenceValue = light;
            SerializedProperty frameArray = effectsData.FindProperty("framePanels");
            frameArray.arraySize = frames.Count;
            for (int i = 0; i < frames.Count; i++) frameArray.GetArrayElementAtIndex(i).objectReferenceValue = frames[i];
            effectsData.FindProperty("glowPanel").objectReferenceValue = glow;
            effectsData.FindProperty("amountPanel").objectReferenceValue = amount;
            effectsData.FindProperty("titlePanel").objectReferenceValue = title;
            effectsData.FindProperty("boardPanel").objectReferenceValue = board;
            effectsData.FindProperty("coinTemplate").objectReferenceValue = coinTemplate;
            effectsData.FindProperty("starTemplate").objectReferenceValue = starTemplate;
            effectsData.ApplyModifiedPropertiesWithoutUndo();
            effectsObj.SetActive(false);

            SerializedObject machineData = new SerializedObject(machine);
            machineData.FindProperty("rarityLabel").objectReferenceValue = label;
            machineData.FindProperty("winEffects").objectReferenceValue = effects;
            machineData.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(prefab, SlotPrefabPath);
            Debug.Log("[SceneDisplayBuilder] スロット台のプレハブに、倍率表示と当たりの演出の部品を作成しました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(prefab);
        }
    }

    /// <summary>板1枚（隠した状態）。影は落とさない</summary>
    private static MeshRenderer Panel(Transform parent, string name, Mesh mesh, Material material, Vector3 position, Vector2 size)
    {
        GameObject obj = NewChild3D(parent, name);
        obj.transform.localPosition = position;
        obj.transform.localScale = new Vector3(size.x, size.y, 1f);
        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = obj.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        obj.SetActive(false);
        return renderer;
    }

    private static Mesh BuildQuadMesh()
    {
        Mesh mesh = new Mesh { name = "SlotPixelQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f)
        };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>半径 1 の薄い円柱（コイン）</summary>
    private static Mesh BuildCoinMesh(int segments, float halfThickness)
    {
        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<int> triangles = new List<int>();

        void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
        {
            int start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(na); normals.Add(nb); normals.Add(nc);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        }

        for (int i = 0; i < segments; i++)
        {
            float a0 = Mathf.PI * 2f * i / segments;
            float a1 = Mathf.PI * 2f * (i + 1) / segments;
            Vector3 p0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
            Vector3 p1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            Vector3 up = Vector3.up * halfThickness;

            // 上の面・下の面
            Triangle(up, p1 + up, p0 + up, Vector3.up, Vector3.up, Vector3.up);
            Triangle(-up, p0 - up, p1 - up, Vector3.down, Vector3.down, Vector3.down);
            // 側面
            Triangle(p0 - up, p0 + up, p1 + up, p0, p0, p1);
            Triangle(p0 - up, p1 + up, p1 - up, p0, p1, p1);
        }

        Mesh mesh = new Mesh { name = "SlotCoin" };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // ───────────────── 共通 ─────────────────

    private static T LoadOrCreate<T>(string path, System.Func<T> create) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null) return asset;
        if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "Effects");
        asset = create();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    private static T Find<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found != null) return found;
        }
        return null;
    }

    private static void RemoveRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == name) Object.DestroyImmediate(root);
    }

    private static void DestroyIfAssigned(SerializedProperty property)
    {
        Component old = property.objectReferenceValue as Component;
        if (old != null) Object.DestroyImmediate(old.gameObject);
    }

    private static GameObject NewRoot(Scene scene, string name, params System.Type[] components)
    {
        GameObject go = new GameObject(name, components);
        SceneManager.MoveGameObjectToScene(go, scene);
        return go;
    }

    /// <summary>画面（Canvas）の子</summary>
    private static GameObject NewChild(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
        go.transform.SetParent(parent, false);
        return go;
    }

    /// <summary>空間に置く物の子</summary>
    private static GameObject NewChild3D(Transform parent, string name)
    {
        GameObject go = new GameObject(name);
        SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static GameObject Primitive(PrimitiveType type, Transform parent, string name, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        SceneManager.MoveGameObjectToScene(go, parent.gameObject.scene);
        go.transform.SetParent(parent, false);
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void SetLayer(GameObject go, int layer)
    {
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
    }
}
