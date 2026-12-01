using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 人体賭博の部品を、あらかじめプレハブとシーンに置いて保存する。
///   ・スロット台のプレハブ：左のパネル（Bet-Body）の面に重ねる電子画面「BodyBetPanel」
///   ・ゲームシーン：Player の体の状態（PlayerBody）、目を失ったときの視界「BodyVision」、使えない持ち物の枠の印
/// 足りないときだけ、スクリプト再読込のあとに自動で作る（置いてある物は残すので、直した見た目は消えない）。
/// 作り直すときは メニュー JackDead/Slot/人体賭博のパネルを作り直す。
/// </summary>
[InitializeOnLoad]
public static class BodyBetBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string SlotPrefabPath = "Assets/Prefabs/Slots/SlotMachine-DEMO.prefab";
    private const string ArtFolder = "Assets/Effects/BodyBet";
    private const string FontPath = "Assets/Fonts/DotGothic16 Dynamic SDF.asset";
    private const string PanelName = "BodyBetPanel";

    private const float CanvasWidth = 672f; // 画面の横の画素数。1 画素の「ドット」は 8
    private const float Cell = 8f;

    private static readonly Color ScreenColor = new Color(0.055f, 0.025f, 0.08f, 1f);
    private static readonly Color Neon = new Color(1f, 0.24f, 0.7f, 1f);
    private static readonly Color Cyan = new Color(0.25f, 0.9f, 0.95f, 1f);

    static BodyBetBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Slot/人体賭博のパネルを作り直す")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        BuildSlotPrefab(force);
        BuildGameScene(force);
    }

    // ───────────────── スロット台のプレハブ ─────────────────

    private static void BuildSlotPrefab(bool force)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(SlotPrefabPath);
        if (asset == null) return;
        if (!force && asset.GetComponentInChildren<BodyBetPanel>(true) != null) return;

        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null)
        {
            Debug.LogWarning($"[BodyBetBuilder] 文字（{FontPath}）がありません。");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(SlotPrefabPath);
        try
        {
            foreach (BodyBetPanel old in root.GetComponentsInChildren<BodyBetPanel>(true)) Object.DestroyImmediate(old.gameObject);
            if (!BuildPanel(root, font)) return;
            PrefabUtility.SaveAsPrefabAsset(root, SlotPrefabPath);
            Debug.Log("[BodyBetBuilder] スロット台に、人体賭博のパネルを作成しました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>パネルの面（正面を向いた、いちばん広い平らな面）の中心・向き・大きさを測る</summary>
    private static bool MeasureFace(Transform body, out Vector3 center, out Vector3 normal, out Vector2 size)
    {
        center = normal = Vector3.zero;
        size = Vector2.zero;
        MeshFilter filter = body.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) return false;

        Mesh mesh = filter.sharedMesh;
        Vector3[] vertices = mesh.vertices;
        int[] triangles = mesh.triangles;

        // 向きと奥行きが同じ三角形をまとめる
        Dictionary<string, float> areas = new Dictionary<string, float>();
        Dictionary<string, List<Vector3>> points = new Dictionary<string, List<Vector3>>();
        Dictionary<string, Vector3> normals = new Dictionary<string, Vector3>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = body.TransformPoint(vertices[triangles[i]]);
            Vector3 b = body.TransformPoint(vertices[triangles[i + 1]]);
            Vector3 c = body.TransformPoint(vertices[triangles[i + 2]]);
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float area = cross.magnitude * 0.5f;
            if (area < 0.00001f) continue;
            Vector3 n = cross.normalized;
            if (n.x > -0.5f) continue; // 台の正面は、プレハブの -X の向き

            string key = $"{n.x:0.00},{n.y:0.00},{n.z:0.00},{Vector3.Dot(a, n):0.000}";
            if (!areas.ContainsKey(key))
            {
                areas[key] = 0f;
                points[key] = new List<Vector3>();
                normals[key] = n;
            }
            areas[key] += area;
            points[key].AddRange(new[] { a, b, c });
        }

        string best = null;
        foreach (KeyValuePair<string, float> pair in areas)
            if (best == null || pair.Value > areas[best]) best = pair.Key;
        if (best == null) return false;

        normal = normals[best];
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
        Vector3 right = Vector3.Cross(up, -normal);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = -min;
        float depth = Vector3.Dot(points[best][0], normal);
        foreach (Vector3 p in points[best])
        {
            Vector2 q = new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, up));
            min = Vector2.Min(min, q);
            max = Vector2.Max(max, q);
        }
        Vector2 mid = (min + max) * 0.5f;
        center = right * mid.x + up * mid.y + normal * depth;
        size = max - min;
        return size.x > 0.05f && size.y > 0.05f;
    }

    private static bool BuildPanel(GameObject root, TMP_FontAsset font)
    {
        Transform body = FindDeep(root.transform, "Bet-Body");
        SlotMachineController machine = root.GetComponentInChildren<SlotMachineController>(true);
        if (body == null || machine == null || !MeasureFace(body, out Vector3 center, out Vector3 normal, out Vector2 size))
        {
            Debug.LogWarning("[BodyBetBuilder] スロット台に、パネル（Bet-Body）が見つかりません。");
            return false;
        }

        float height = Mathf.Round(CanvasWidth * size.y / size.x);
        Transform parent = new SerializedObject(machine).FindProperty("machineBodyTransform").objectReferenceValue as Transform;
        if (parent == null) parent = machine.transform;

        GameObject panel = new GameObject(PanelName, typeof(RectTransform));
        panel.transform.SetParent(parent, false);
        Canvas canvas = panel.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform rect = (RectTransform)panel.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(CanvasWidth, height);
        // 面のわずかに手前に重ねる。画面の表は、面の向き
        rect.position = center + normal * 0.004f;
        rect.rotation = Quaternion.LookRotation(-normal, Vector3.ProjectOnPlane(Vector3.up, normal).normalized);
        float scale = size.x / CanvasWidth / parent.lossyScale.x;
        rect.localScale = new Vector3(scale, scale, scale);

        BoxCollider collider = panel.AddComponent<BoxCollider>();
        collider.size = new Vector3(CanvasWidth, height, 4f);

        // ───── 画面 ─────
        // 地の色は、ちらつきに含めない（少しでも透けると、明るい台の色が混ざって白っぽくなる）
        Image back = LobbyUIBuilder.NewImage(rect, "Back", ScreenColor);
        LobbyUIBuilder.Stretch(back.rectTransform);

        RectTransform screen = Child(rect, "Screen");
        LobbyUIBuilder.Stretch(screen);
        CanvasGroup group = screen.gameObject.AddComponent<CanvasGroup>();
        screen.gameObject.AddComponent<RectMask2D>();

        Image glow = LobbyUIBuilder.NewImage(screen, "Glow", new Color(0.55f, 0.15f, 0.6f, 0.2f));
        glow.sprite = Art("glow", 64, 64, FilterMode.Bilinear, TextureWrapMode.Clamp, (x, y) =>
        {
            float d = new Vector2((x - 31.5f) / 32f, (y - 31.5f) / 32f).magnitude;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d));
        });
        LobbyUIBuilder.Stretch(glow.rectTransform);

        RawImage dots = Tiled(screen, "Dots", Art("dots", 8, 8, FilterMode.Point, TextureWrapMode.Repeat,
            (x, y) => x >= 3 && x <= 4 && y >= 3 && y <= 4 ? Color.white : Color.clear), new Color(0.6f, 0.4f, 0.9f, 0.07f));
        dots.uvRect = new Rect(0f, 0f, CanvasWidth / Cell, height / Cell);

        TextMeshProUGUI title = Text(screen, "Title", font, 336f, 58f, 520f, 70f, 56f, Neon, "人体賭博");
        Image line = LobbyUIBuilder.NewImage(screen, "TitleLine", Neon);
        Place(line.rectTransform, 336f, 104f, 560f, 4f);

        // ───── 体の絵 ─────
        RectTransform figure = Child(screen, "Figure");
        LobbyUIBuilder.Stretch(figure);

        Sprite head = Shape("head", 22, 22, Ellipse);
        Sprite eye = Shape("eye", 7, 5, Ellipse);
        Sprite ear = Shape("ear", 5, 8, Ellipse);
        Sprite torso = Shape("torso", 24, 32, (u, v, w, h) => Rounded(u, v, w, h, 5f));
        Sprite arm = Shape("arm", 7, 34, (u, v, w, h) => Rounded(u, v, w, h, 3f));
        Sprite leg = Shape("leg", 10, 28, (u, v, w, h) => Rounded(u, v, w, h, 3f));
        Sprite cross = Art("cross", 9, 9, FilterMode.Point, TextureWrapMode.Clamp,
            (x, y) => Mathf.Abs(x - y) <= 1 || Mathf.Abs(x - (8 - y)) <= 1 ? Color.white : Color.clear);

        List<Graphic> bodyBase = new List<Graphic>
        {
            Piece(figure, "Head", head, 13f, 0f),
            Piece(figure, "Torso", torso, 12f, 23f),
        };

        List<(BodyPart part, Image image, RectTransform hit, GameObject cross)> parts =
            new List<(BodyPart, Image, RectTransform, GameObject)>();
        void Part(BodyPart part, Sprite sprite, float cellX, float cellY, float hitPadX, float hitPadY)
        {
            Image image = Piece(figure, part.ToString(), sprite, cellX, cellY);
            image.color = Cyan;
            float w = sprite.rect.width * Cell, h = sprite.rect.height * Cell;
            RectTransform hit = Child(image.rectTransform, "Hit");
            LobbyUIBuilder.Stretch(hit);
            hit.offsetMin = new Vector2(-hitPadX, -hitPadY);
            hit.offsetMax = new Vector2(hitPadX, hitPadY);

            Image mark = LobbyUIBuilder.NewImage(image.rectTransform, "Cross", new Color(1f, 0.2f, 0.15f, 1f));
            mark.sprite = cross;
            mark.raycastTarget = false;
            float side = Mathf.Clamp(Mathf.Min(w, h) * 0.9f, 36f, 64f);
            mark.rectTransform.sizeDelta = new Vector2(side, side);
            mark.gameObject.SetActive(false);
            parts.Add((part, image, hit, mark.gameObject));
        }
        // 画面に向かって左が、自分の「右」
        Part(BodyPart.RightEar, ear, 8f, 7f, 14f, 10f);
        Part(BodyPart.LeftEar, ear, 35f, 7f, 14f, 10f);
        Part(BodyPart.RightEye, eye, 16f, 8f, 8f, 14f);
        Part(BodyPart.LeftEye, eye, 25f, 8f, 8f, 14f);
        Part(BodyPart.RightArm, arm, 4f, 24f, 6f, 4f);
        Part(BodyPart.LeftArm, arm, 37f, 24f, 6f, 4f);
        Part(BodyPart.RightLeg, leg, 13f, 56f, 6f, 4f);
        Part(BodyPart.LeftLeg, leg, 25f, 56f, 6f, 4f);

        // ───── 待ち受け ─────
        RectTransform idle = Child(screen, "Idle");
        LobbyUIBuilder.Stretch(idle);
        TextMeshProUGUI touch = Text(idle, "Touch", font, 336f, height - 62f, 520f, 90f, 74f, Color.white, "TOUCH");
        touch.characterSpacing = 12f;

        // ───── 選ぶ ─────
        RectTransform select = Child(screen, "Select");
        LobbyUIBuilder.Stretch(select);
        TextMeshProUGUI nameText = Text(select, "PartName", font, 510f, 300f, 260f, 70f, 54f, Neon, "右腕");
        nameText.enableAutoSizing = true;
        nameText.fontSizeMin = 28f;
        nameText.fontSizeMax = 54f;
        TextMeshProUGUI price = Text(select, "Price", font, 510f, 390f, 260f, 80f, 62f, new Color(1f, 0.9f, 0.24f), "$3,000");
        price.enableAutoSizing = true;
        price.fontSizeMin = 30f;
        price.fontSizeMax = 62f;

        Sprite white = Art("white", 4, 4, FilterMode.Point, TextureWrapMode.Clamp, (x, y) => Color.white);
        Image betFrame = LobbyUIBuilder.NewImage(select, "BetButton", Neon);
        Place(betFrame.rectTransform, 510f, height - 150f, 252f, 128f);
        Image betBack = LobbyUIBuilder.NewImage(betFrame.transform, "Back", Neon * 0.55f);
        LobbyUIBuilder.Stretch(betBack.rectTransform);
        betBack.rectTransform.offsetMin = new Vector2(6f, 6f);
        betBack.rectTransform.offsetMax = new Vector2(-6f, -6f);
        Image betFill = LobbyUIBuilder.NewImage(betBack.transform, "Fill", new Color(1f, 0.16f, 0.12f, 1f));
        LobbyUIBuilder.Stretch(betFill.rectTransform);
        betFill.sprite = white;
        betFill.type = Image.Type.Filled;
        betFill.fillMethod = Image.FillMethod.Horizontal;
        betFill.fillOrigin = 0;
        betFill.fillAmount = 0f;
        TextMeshProUGUI betText = Text(betFrame.transform, "Label", font, 126f, 64f, 240f, 90f, 56f, Color.white, "賭ける");

        RectTransform close = Child(screen, "Close");
        Place(close, CanvasWidth - 56f, 56f, 76f, 76f);
        TextMeshProUGUI closeMark = Text(close, "Mark", font, 38f, 38f, 76f, 76f, 72f, Neon, "×");

        // ───── 電子画面らしさ：流れる走査線と、下りる明るい帯、枠 ─────
        RawImage scan = Tiled(screen, "Scanlines", Art("scanlines", 1, 8, FilterMode.Point, TextureWrapMode.Repeat,
            (x, y) => y < 3 ? Color.white : Color.clear), new Color(0f, 0f, 0f, 0.28f));
        scan.uvRect = new Rect(0f, 0f, 1f, height / Cell);

        Image bar = LobbyUIBuilder.NewImage(screen, "RefreshBar", new Color(0.8f, 0.7f, 1f, 0.025f));
        bar.sprite = Art("bar", 1, 32, FilterMode.Bilinear, TextureWrapMode.Clamp,
            (x, y) => new Color(1f, 1f, 1f, 1f - Mathf.Abs(y - 15.5f) / 16f));
        bar.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        bar.rectTransform.anchorMax = new Vector2(1f, 0.5f);
        bar.rectTransform.sizeDelta = new Vector2(0f, 150f);

        Frame(screen, "FrameTop", 336f, 5f, CanvasWidth, 10f);
        Frame(screen, "FrameBottom", 336f, height - 5f, CanvasWidth, 10f);
        Frame(screen, "FrameLeft", 5f, height * 0.5f, 10f, height);
        Frame(screen, "FrameRight", CanvasWidth - 5f, height * 0.5f, 10f, height);

        foreach (Graphic graphic in panel.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        LobbyUIBuilder.SetLayerRecursive(panel, 8); // スロットのボタンと同じ、調べられる物のレイヤー
        select.gameObject.SetActive(false);

        // ───── 割り当て ─────
        BodyBetPanel component = panel.AddComponent<BodyBetPanel>();
        SerializedObject serialized = new SerializedObject(component);
        Set(serialized, "machine", machine);
        Set(serialized, "screen", group);
        Set(serialized, "titleText", title);
        Set(serialized, "idleGroup", idle.gameObject);
        Set(serialized, "touchText", touch);
        Set(serialized, "selectGroup", select.gameObject);
        Set(serialized, "nameText", nameText);
        Set(serialized, "priceText", price);
        Set(serialized, "betButton", betFrame.rectTransform);
        Set(serialized, "betBack", betBack);
        Set(serialized, "betFill", betFill);
        Set(serialized, "betText", betText);
        Set(serialized, "closeButton", close);
        Set(serialized, "closeMark", closeMark);
        Set(serialized, "figure", figure);
        Set(serialized, "scanlines", scan);
        Set(serialized, "refreshBar", bar.rectTransform);

        SerializedProperty list = serialized.FindProperty("parts");
        list.arraySize = parts.Count;
        for (int i = 0; i < parts.Count; i++)
        {
            SerializedProperty element = list.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("part").enumValueIndex = (int)parts[i].part;
            element.FindPropertyRelative("image").objectReferenceValue = parts[i].image;
            element.FindPropertyRelative("hitArea").objectReferenceValue = parts[i].hit;
            element.FindPropertyRelative("cross").objectReferenceValue = parts[i].cross;
        }
        SerializedProperty bases = serialized.FindProperty("bodyBase");
        bases.arraySize = bodyBase.Count;
        for (int i = 0; i < bodyBase.Count; i++) bases.GetArrayElementAtIndex(i).objectReferenceValue = bodyBase[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    // ───────────────── ゲームシーン ─────────────────

    private static void BuildGameScene(bool force)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[BodyBetBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Slot/人体賭博のパネルを作り直す を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            PlayerController player = Find<PlayerController>(scene);
            PlayerUIController ui = Find<PlayerUIController>(scene);
            bool changed = false;

            if (player != null && player.GetComponent<PlayerBody>() == null)
            {
                player.gameObject.AddComponent<PlayerBody>();
                changed = true;
            }
            if (ui != null)
            {
                changed |= BuildInventoryMarks(ui, force);
                changed |= BuildVision(scene, ui, force);
            }

            if (!changed) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[BodyBetBuilder] {scene.name} に、人体賭博の部品を作成しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>腕を失って使えない持ち物の枠に出す、暗い面と×</summary>
    private static bool BuildInventoryMarks(PlayerUIController ui, bool force)
    {
        SerializedObject serialized = new SerializedObject(ui);
        SerializedProperty slots = serialized.FindProperty("inventorySlots");
        bool changed = false;
        for (int i = 0; i < slots.arraySize; i++)
        {
            SerializedProperty element = slots.GetArrayElementAtIndex(i);
            SerializedProperty mark = element.FindPropertyRelative("disabledMark");
            RectTransform slot = element.FindPropertyRelative("slotRectTransform").objectReferenceValue as RectTransform;
            if (slot == null || (!force && mark.objectReferenceValue != null)) continue;
            if (mark.objectReferenceValue is GameObject old) Object.DestroyImmediate(old);

            Image shade = LobbyUIBuilder.NewImage(slot, "DisabledMark", new Color(0f, 0f, 0f, 0.78f));
            LobbyUIBuilder.Stretch(shade.rectTransform);
            shade.raycastTarget = false;
            for (int k = 0; k < 2; k++)
            {
                Image barImage = LobbyUIBuilder.NewImage(shade.transform, "Bar" + (k + 1), new Color(0.85f, 0.1f, 0.08f, 1f));
                barImage.raycastTarget = false;
                barImage.rectTransform.sizeDelta = new Vector2(slot.rect.width * 0.95f, Mathf.Max(6f, slot.rect.width * 0.08f));
                barImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f, k == 0 ? 45f : -45f);
            }
            LobbyUIBuilder.SetLayerRecursive(shade.gameObject, 5);
            shade.gameObject.SetActive(false);
            mark.objectReferenceValue = shade.gameObject;
            changed = true;
        }
        if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
        return changed;
    }

    /// <summary>目を失ったときに、画面の半分（両目なら全部）を黒くする板。画面の表示より後ろに置く</summary>
    private static bool BuildVision(Scene scene, PlayerUIController ui, bool force)
    {
        BodyVisionUI existing = Find<BodyVisionUI>(scene);
        if (!force && existing != null)
        {
            if (existing.group != null) return false;
            AddVisionGroup(existing); // 前に作った物には、濃さを変える部品だけを足す
            return true;
        }
        if (existing != null) Object.DestroyImmediate(existing.gameObject);

        SerializedProperty slots = new SerializedObject(ui).FindProperty("inventorySlots");
        if (slots.arraySize == 0) return false;
        RectTransform first = slots.GetArrayElementAtIndex(0).FindPropertyRelative("slotRectTransform").objectReferenceValue as RectTransform;
        if (first == null) return false;
        Transform hud = first.parent.parent; // PlayerStatusUI

        RectTransform vision = Child(hud, "BodyVision");
        LobbyUIBuilder.Stretch(vision);
        Transform aura = hud.Find("HighAura");
        vision.SetSiblingIndex(aura != null ? aura.GetSiblingIndex() + 1 : 0);

        // 半分の板は、境目をぼかす
        Sprite fade = Art("fade", 32, 1, FilterMode.Bilinear, TextureWrapMode.Clamp,
            (x, y) => new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, x / 31f)));
        GameObject Cover(string name, float minX, float maxX, int edge)
        {
            Image cover = LobbyUIBuilder.NewImage(vision, name, Color.black);
            cover.raycastTarget = false;
            RectTransform rt = cover.rectTransform;
            rt.anchorMin = new Vector2(minX, 0f);
            rt.anchorMax = new Vector2(maxX, 1f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            if (edge != 0)
            {
                Image soft = LobbyUIBuilder.NewImage(rt, "Edge", Color.black);
                soft.sprite = fade;
                soft.raycastTarget = false;
                RectTransform e = soft.rectTransform;
                float side = edge < 0 ? 0f : 1f;
                e.anchorMin = new Vector2(side, 0f);
                e.anchorMax = new Vector2(side, 1f);
                e.pivot = new Vector2(1f, 0.5f); // 絵は右へいくほど濃い。右の端を、板の端に合わせる
                e.sizeDelta = new Vector2(160f, 0f);
                e.anchoredPosition = Vector2.zero;
                if (edge > 0) e.localScale = new Vector3(-1f, 1f, 1f);
            }
            cover.gameObject.SetActive(false);
            return cover.gameObject;
        }

        GameObject right = Cover("RightCover", 0.5f, 1f, -1);
        GameObject left = Cover("LeftCover", 0f, 0.5f, 1);
        GameObject full = Cover("FullCover", 0f, 1f, 0);
        LobbyUIBuilder.SetLayerRecursive(vision.gameObject, 5);

        BodyVisionUI component = vision.gameObject.AddComponent<BodyVisionUI>();
        component.rightCover = right;
        component.leftCover = left;
        component.fullCover = full;
        AddVisionGroup(component);
        return true;
    }

    private static void AddVisionGroup(BodyVisionUI vision)
    {
        CanvasGroup group = vision.GetComponent<CanvasGroup>();
        if (group == null) group = vision.gameObject.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        vision.group = group;
        EditorUtility.SetDirty(vision);
    }

    // ───────────────── 部品 ─────────────────

    private static T Find<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            T found = root.GetComponentInChildren<T>(true);
            if (found != null) return found;
        }
        return null;
    }

    private static Transform FindDeep(Transform parent, string name)
    {
        foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    internal static void Set(SerializedObject serialized, string property, Object value)
    {
        serialized.FindProperty(property).objectReferenceValue = value;
    }

    internal static RectTransform Child(Transform parent, string name)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    /// <summary>親の左上から (x, y) の位置に、中心を合わせて置く（下が +y）</summary>
    internal static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, -y);
    }

    internal static TextMeshProUGUI Text(Transform parent, string name, TMP_FontAsset font, float x, float y, float w, float h,
        float fontSize, Color color, string sample)
    {
        TextMeshProUGUI text = Child(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
        Place(text.rectTransform, x, y, w, h);
        text.font = font;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.text = sample;
        return text;
    }

    /// <summary>体の絵の1つ。cell は、体の絵の左上を原点にしたドットの位置（横の中心は 24）</summary>
    private static Image Piece(RectTransform figure, string name, Sprite sprite, float cellX, float cellY)
    {
        const float Top = 124f;
        float w = sprite.rect.width * Cell, h = sprite.rect.height * Cell;
        Image image = LobbyUIBuilder.NewImage(figure, name, Cyan);
        image.sprite = sprite;
        Place(image.rectTransform, CanvasWidth * 0.5f + (cellX - 24f) * Cell + w * 0.5f, Top + cellY * Cell + h * 0.5f, w, h);
        return image;
    }

    internal static RawImage Tiled(Transform parent, string name, Sprite sprite, Color color)
    {
        RawImage image = Child(parent, name).gameObject.AddComponent<RawImage>();
        image.texture = sprite.texture;
        image.color = color;
        LobbyUIBuilder.Stretch(image.rectTransform);
        return image;
    }

    private static void Frame(Transform parent, string name, float x, float y, float w, float h)
    {
        Image image = LobbyUIBuilder.NewImage(parent, name, Neon);
        Place(image.rectTransform, x, y, w, h);
    }

    private static bool Ellipse(float u, float v, int w, int h)
    {
        float dx = (u - w * 0.5f) / (w * 0.5f), dy = (v - h * 0.5f) / (h * 0.5f);
        return dx * dx + dy * dy <= 1.02f;
    }

    private static bool Rounded(float u, float v, int w, int h, float radius)
    {
        float dx = Mathf.Max(radius - u, u - (w - radius), 0f);
        float dy = Mathf.Max(radius - v, v - (h - radius), 0f);
        return dx * dx + dy * dy <= radius * radius;
    }

    /// <summary>ドット絵の形。ふちは明るく、中は暗く（色は表示するときに掛ける）</summary>
    private static Sprite Shape(string name, int width, int height, System.Func<float, float, int, int, bool> inside)
    {
        bool In(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && inside(x + 0.5f, y + 0.5f, width, height);
        return Art(name, width, height, FilterMode.Point, TextureWrapMode.Clamp, (x, y) =>
        {
            if (!In(x, y)) return Color.clear;
            bool edge = !In(x - 1, y) || !In(x + 1, y) || !In(x, y - 1) || !In(x, y + 1);
            float k = edge ? 1f : 0.42f;
            return new Color(k, k, k, 1f);
        });
    }

    /// <summary>絵を作って PNG に保存し、スプライトとして読み込む</summary>
    internal static Sprite Art(string name, int width, int height, FilterMode filter, TextureWrapMode wrap, System.Func<int, int, Color> pixel,
        string folder = ArtFolder)
    {
        Directory.CreateDirectory(folder);
        string path = $"{folder}/{name}.png";

        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) texture.SetPixel(x, y, pixel(x, y));
        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        TextureImporterSettings settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.textureType = TextureImporterType.Sprite;
        settings.spriteMode = (int)SpriteImportMode.Single;
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.filterMode = filter;
        settings.wrapMode = wrap;
        settings.mipmapEnabled = false;
        settings.alphaIsTransparency = true;
        settings.npotScale = TextureImporterNPOTScale.None;
        importer.SetTextureSettings(settings);
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}
