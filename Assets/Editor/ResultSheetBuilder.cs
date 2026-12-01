using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// リザルト画面の見開きのバインダー（Binder）と、その左ページの「指示書」・右ページの「処分通知」を、
/// ゲームシーンの Hierarchy（ResultUI の子）に作って保存し、ResultUIController に割り当てる。前の形は取り除く。
/// シーンに無いとき、スクリプト再読込のあとに自動で一度行う。作り直すときは メニュー JackDead/Game/指示書と処分通知をシーンに作成。
/// </summary>
[InitializeOnLoad]
public static class ResultSheetBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string CirclePath = "Assets/Textures/ResultSheetCircle.png";
    private const string RoundPath = "Assets/Textures/ResultSheetRound.png";
    private const string FoldPath = "Assets/Textures/ResultSheetFold.png";
    private const int RowCount = 6; // 部屋の最大人数
    private const float PageWidth = 820f;
    private const float PageHeight = 860f;
    private const float Gutter = 8f;       // 左右のページのすき間（中央の折り目）
    private const float PageCenter = (PageWidth + Gutter) * 0.5f; // 画面の中央から、ページの中央まで

    private static readonly Color CoverEdge = new Color32(26, 24, 26, 255);
    private static readonly Color Cover = new Color32(46, 42, 44, 255);
    private static readonly Color Paper = new Color32(232, 222, 196, 255);
    private static readonly Color PaperStack = new Color32(205, 194, 168, 255);
    private static readonly Color Ink = new Color32(36, 28, 22, 255);
    private static readonly Color Label = new Color32(60, 48, 38, 255);
    private static readonly Color Sub = new Color32(90, 74, 60, 255);
    private static readonly Color Rule = new Color32(150, 132, 108, 255);
    private static readonly Color Red = new Color32(190, 30, 24, 255);
    private static readonly Color NoticeRed = new Color32(150, 24, 18, 255);
    private static readonly Color Green = new Color32(24, 120, 50, 255);

    static ResultSheetBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/指示書と処分通知をシーンに作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[ResultSheetBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/指示書と処分通知をシーンに作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            if (!Build(scene, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[ResultSheetBuilder] {scene.name} に、指示書と処分通知を作成しました。");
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
        SerializedProperty sheetProperty = serialized.FindProperty("instructionSheet");
        SerializedProperty noticeProperty = serialized.FindProperty("penaltySlot");
        InstructionSheetUI oldSheet = (InstructionSheetUI)sheetProperty.objectReferenceValue;
        PenaltySlotUI oldNotice = (PenaltySlotUI)noticeProperty.objectReferenceValue;
        GameObject current = (GameObject)serialized.FindProperty("resultPanelObj").objectReferenceValue;
        bool hasBinder = current != null && current.transform.Find("Binder") != null;
        if (!force && oldSheet != null && oldNotice != null && hasBinder) return false;

        GameObject panelRoot = (GameObject)serialized.FindProperty("resultPanelObj").objectReferenceValue;
        if (panelRoot == null)
        {
            Debug.LogWarning("[ResultSheetBuilder] ResultUIController のリザルト画面が設定されていません。");
            return false;
        }
        Sprite circle = LoadCircle();
        Sprite round = LoadRound();
        Sprite fold = LoadFold();
        if (circle == null || round == null || fold == null) return false;

        // 前の部品（金額の文字、罰スロット、作り直す前の紙）を取り除く
        string[] textFields = { "stageClearTitleText", "totalCollectedText", "quotaAmountText", "surplusMoneyText" };
        foreach (string field in textFields)
        {
            TextMeshProUGUI old = (TextMeshProUGUI)serialized.FindProperty(field).objectReferenceValue;
            if (old != null && (oldSheet == null || !old.transform.IsChildOf(oldSheet.transform))) Object.DestroyImmediate(old.gameObject);
        }
        if (oldSheet != null) Object.DestroyImmediate(oldSheet.gameObject);
        if (oldNotice != null) Object.DestroyImmediate(oldNotice.gameObject);
        Transform oldBinder = panelRoot.transform.Find("Binder");
        if (oldBinder != null) Object.DestroyImmediate(oldBinder.gameObject);

        RectTransform binder = BuildBinder(panelRoot.transform, round, fold);
        InstructionSheetUI sheet = BuildSheet(panelRoot.transform, circle, out TextMeshProUGUI[] values);
        PenaltySlotUI notice = BuildNotice(panelRoot.transform, circle);
        // 背景（Panel）の上、称号カード（一番手前）の下に置く
        binder.SetSiblingIndex(1);
        sheet.transform.SetSiblingIndex(2);
        notice.transform.SetSiblingIndex(3);

        sheetProperty.objectReferenceValue = sheet;
        noticeProperty.objectReferenceValue = notice;
        for (int i = 0; i < textFields.Length; i++) serialized.FindProperty(textFields[i]).objectReferenceValue = values[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(result);
        EditorUtility.SetDirty(sheet);
        EditorUtility.SetDirty(notice);
        return true;
    }

    // ───────── 見開きのバインダー（表紙と、左右の白紙のページ） ─────────

    private static RectTransform BuildBinder(Transform parent, Sprite round, Sprite fold)
    {
        Vector2 size = new Vector2(PageWidth * 2f + Gutter + 88f, PageHeight + 80f);
        RectTransform binder = Container(parent, "Binder", Vector2.zero, size);
        Rounded(binder, "CoverEdge", round, CoverEdge, size);
        Rounded(binder, "Cover", round, Cover, size - new Vector2(24f, 24f));

        for (int side = -1; side <= 1; side += 2)
        {
            string name = side < 0 ? "Left" : "Right";
            Vector2 center = new Vector2(PageCenter * side, 0f);
            Vector2 page = new Vector2(PageWidth, PageHeight);
            Part(binder, name + "Shadow", new Color(0f, 0f, 0f, 0.35f), center + new Vector2(8f, -10f), page);
            Part(binder, name + "Stack", PaperStack, center + new Vector2(6f * side, -5f), page); // 下に重なる紙の厚み
            Image paper = Part(binder, name + "Paper", Paper, center, page);

            // 中央の折り目の影（内側の端ほど濃い）
            Image shade = Part(paper.transform, "Fold", new Color32(60, 40, 20, 120), new Vector2(-side * (PageWidth * 0.5f - 26f), 0f), new Vector2(52f, PageHeight));
            shade.sprite = fold;
            if (side > 0) shade.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
        }
        Part(binder, "Spine", new Color32(60, 46, 34, 255), Vector2.zero, new Vector2(Gutter, PageHeight));

        LobbyUIBuilder.SetLayerRecursive(binder.gameObject, 5);
        return binder;
    }

    // ───────── 指示書（左ページ） ─────────

    /// <param name="values">見出し・回収額・ノルマ・手元に残る金（ResultUIController が書き換える文字）</param>
    private static InstructionSheetUI BuildSheet(Transform parent, Sprite circle, out TextMeshProUGUI[] values)
    {
        const float W = PageWidth;
        RectTransform paper = Container(parent, "InstructionSheet", new Vector2(-PageCenter, 0f), new Vector2(PageWidth, PageHeight));
        InstructionSheetUI ui = paper.gameObject.AddComponent<InstructionSheetUI>();

        // シーンの上で見た目を確かめて直せるよう、見本の文字を入れておく（ゲーム中は書き換える）
        ui.sheetTitleText = Text(paper, "SheetTitle", "指　示　書", 66f, Ink, 0f, 34f, W, 80f, TextAlignmentOptions.Center);
        ui.numberText = Text(paper, "Number", "No.001", 26f, Sub, 30f, 22f, 200f, 34f, TextAlignmentOptions.MidlineLeft);
        ui.addressText = Text(paper, "Address", "依頼主 → 回収員各位", 28f, Sub, 36f, 126f, 480f, 36f, TextAlignmentOptions.MidlineLeft);
        Bar(paper, "Rule", Ink, 30f, 168f, W - 60f, 4f);
        TextMeshProUGUI heading = Text(paper, "Heading", "STAGE 1 CLEAR", 60f, Ink, 30f, 184f, W - 60f, 86f, TextAlignmentOptions.Center);

        string[] names = { "Collected", "Quota", "Surplus", "Debt" };
        string[] labels = { "回収額", "本日のノルマ", "手元に残る金", "借金の残り" };
        string[] samples = { "$650", "$500", "$150", "$999,500" };
        TextMeshProUGUI[] labelTexts = new TextMeshProUGUI[4];
        TextMeshProUGUI[] valueTexts = new TextMeshProUGUI[4];
        for (int i = 0; i < 4; i++)
        {
            float y = 290f + 88f * i;
            labelTexts[i] = Text(paper, names[i] + "Label", labels[i], 38f, Label, 40f, y, 320f, 70f, TextAlignmentOptions.MidlineLeft);
            valueTexts[i] = Text(paper, names[i] + "Value", samples[i], 52f, Ink, 350f, y, W - 390f, 70f, TextAlignmentOptions.MidlineRight);
            // 金額は右の端をそろえたまま、膨らむ
            Pivot(valueTexts[i].rectTransform, new Vector2(1f, 0.5f));
            Bar(paper, names[i] + "Line", Rule, 30f, y + 76f, W - 60f, 2f);
        }
        ui.collectedLabel = labelTexts[0];
        ui.quotaLabel = labelTexts[1];
        ui.surplusLabel = labelTexts[2];
        ui.debtLabel = labelTexts[3];
        ui.debtText = valueTexts[3];

        ui.orderLabel = Text(paper, "OrderLabel", "指示", 26f, Sub, 40f, 652f, 200f, 34f, TextAlignmentOptions.MidlineLeft);
        ui.orderText = Text(paper, "Order", "次の現場へ向かえ。", 46f, Ink, 40f, 692f, W - 80f, 66f, TextAlignmentOptions.MidlineLeft);
        ui.signatureText = Text(paper, "Signature", "依頼主", 26f, Sub, 340f, 778f, 200f, 36f, TextAlignmentOptions.MidlineRight);
        Bar(paper, "SignatureBlack", Sub, 560f, 782f, 150f, 28f); // 名前は塗りつぶし

        // 丸いハンコ（右上）
        RectTransform stamp = Node(paper, "Stamp", W - 104f, 100f, new Vector2(170f, 170f));
        Circle(stamp, "Outer", circle, Red, 170f);
        Circle(stamp, "Gap", circle, Paper, 154f);
        Circle(stamp, "Inner", circle, Red, 142f);
        Circle(stamp, "Center", circle, Paper, 136f);
        ui.stampText = CenterText(stamp, "Text", "完了", 54f, Red, new Vector2(124f, 80f));
        stamp.localEulerAngles = new Vector3(0f, 0f, 15f);
        ui.stamp = stamp;

        values = new[] { heading, valueTexts[0], valueTexts[1], valueTexts[2] };
        LobbyUIBuilder.SetLayerRecursive(paper.gameObject, 5);
        return ui;
    }

    // ───────── 処分通知（右ページ） ─────────

    private static PenaltySlotUI BuildNotice(Transform parent, Sprite circle)
    {
        const float W = PageWidth;
        RectTransform paper = Container(parent, "PenaltyNotice", new Vector2(PageCenter, 0f), new Vector2(PageWidth, PageHeight));
        PenaltySlotUI ui = paper.gameObject.AddComponent<PenaltySlotUI>();

        ui.titleText = Text(paper, "Title", "処 分 通 知", 62f, NoticeRed, 0f, 34f, W, 80f, TextAlignmentOptions.Center);
        Bar(paper, "Rule", NoticeRed, 36f, 126f, W - 72f, 4f);

        ui.rows = new PenaltySlotUI.Row[RowCount];
        float[] angles = { 5f, -4f, 3f, -5f, 4f, -3f };
        string[] samples = { "体力 -20", "正気度 -30", "セーフ" }; // 押した跡の見本
        for (int i = 0; i < RowCount; i++)
        {
            RectTransform row = Node(paper, $"Row_{i + 1}", W * 0.5f, 150f + 100f * i + 50f, new Vector2(W, 100f));
            PenaltySlotUI.Row r = new PenaltySlotUI.Row { root = row.gameObject };

            r.nameText = Text(row, "Name", $"Player{i + 1}", 44f, Ink, 44f, 10f, 330f, 80f, TextAlignmentOptions.MidlineLeft);
            r.strike = Bar(row, "Strike", new Color32(120, 112, 104, 255), 40f, 49f, 260f, 4f).gameObject;

            const float BoxX = 404f, BoxY = 8f, BoxW = 396f, BoxH = 84f;
            Vector2 center = new Vector2(BoxX + BoxW * 0.5f, BoxY + BoxH * 0.5f);
            RectTransform box = Node(row, "Box", center.x, center.y, new Vector2(BoxW, BoxH));
            Frame(box, "Edge", Rule, 2f, 0f);

            // 押した跡
            RectTransform seal = Node(row, "Seal", center.x - 6f, center.y, new Vector2(350f, 76f));
            Image fill = Box(seal, "Fill", new Color(Red.r, Red.g, Red.b, 0.13f));
            LobbyUIBuilder.Stretch(fill.rectTransform);
            Graphic[] outer = Frame(seal, "Outer", Red, 6f, 0f);
            Graphic[] inner = Frame(seal, "Inner", Red, 2f, 10f);
            r.sealText = CenterText(seal, "Text", samples[i % 3], 44f, Red, new Vector2(320f, 66f));
            seal.localEulerAngles = new Vector3(0f, 0f, angles[i]);
            seal.gameObject.SetActive(false);
            r.seal = seal;
            r.sealFill = fill;
            r.sealInk = new Graphic[outer.Length + inner.Length];
            outer.CopyTo(r.sealInk, 0);
            inner.CopyTo(r.sealInk, outer.Length);

            // 倒れた人の欄の塗りつぶし
            RectTransform cover = Node(row, "DownCover", center.x, center.y, new Vector2(BoxW, BoxH));
            Image dark = Box(cover, "Fill", new Color32(90, 82, 74, 165));
            LobbyUIBuilder.Stretch(dark.rectTransform);
            r.downText = CenterText(cover, "Text", "倒れた", 36f, new Color32(235, 228, 210, 255), new Vector2(BoxW - 20f, BoxH));
            cover.gameObject.SetActive(false);
            r.downCover = cover.gameObject;
            r.strike.SetActive(false);

            // 振り下ろす前のハンコ（欄の右寄り）
            RectTransform tool = Node(row, "Tool", BoxX + BoxW - 62f, center.y - 6f, new Vector2(110f, 120f));
            Part(tool, "Shadow", new Color(0f, 0f, 0f, 0.27f), new Vector2(4f, -30f), new Vector2(100f, 12f));
            Part(tool, "Rubber", new Color32(150, 30, 22, 255), new Vector2(0f, -20f), new Vector2(104f, 10f));
            Part(tool, "Base", new Color32(66, 40, 22, 255), new Vector2(0f, -3f), new Vector2(104f, 24f));
            Part(tool, "Neck", new Color32(96, 60, 32, 255), new Vector2(0f, 22f), new Vector2(32f, 30f));
            Image knob = Part(tool, "Knob", new Color32(120, 78, 42, 255), new Vector2(0f, 48f), new Vector2(64f, 50f));
            knob.sprite = circle;
            tool.localEulerAngles = new Vector3(0f, 0f, -14f);
            tool.localScale = Vector3.one * 0.8f;
            r.tool = tool;

            ui.rows[i] = r;
        }

        ui.footerText = Text(paper, "Footer", "[F] で押す　5", 36f, Ink, 0f, 766f, W, 50f, TextAlignmentOptions.Center);

        // 「処分無し」の大きなハンコ（行の上に重ねる）
        RectTransform none = Node(paper, "NoneSeal", W * 0.5f, 430f, new Vector2(660f, 240f));
        Image noneFill = Box(none, "Fill", new Color(Paper.r, Paper.g, Paper.b, 0.82f));
        LobbyUIBuilder.Stretch(noneFill.rectTransform);
        Frame(none, "Outer", Green, 14f, 0f);
        Frame(none, "Inner", Green, 5f, 24f);
        ui.noneSealText = CenterText(none, "Text", "処分無し", 124f, Green, new Vector2(590f, 190f));
        none.localEulerAngles = new Vector3(0f, 0f, 12f);
        ui.noneSealGroup = none.gameObject.AddComponent<CanvasGroup>();
        none.gameObject.SetActive(false);
        ui.noneSeal = none;

        LobbyUIBuilder.SetLayerRecursive(paper.gameObject, 5);
        return ui;
    }

    // ───────── 部品 ─────────

    /// <summary>画面の中央を基準にした、空の入れ物</summary>
    private static RectTransform Container(Transform parent, string name, Vector2 position, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        return rt;
    }

    /// <summary>角の丸い四角（中央）</summary>
    private static void Rounded(Transform parent, string name, Sprite sprite, Color color, Vector2 size)
    {
        Image image = Part(parent, name, color, Vector2.zero, size);
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
    }

    private static Image Box(Transform parent, string name, Color color)
    {
        Image image = LobbyUIBuilder.NewImage(parent, name, color);
        image.raycastTarget = false;
        return image;
    }

    /// <summary>親の中央を基準にした四角</summary>
    private static Image Part(Transform parent, string name, Color color, Vector2 position, Vector2 size)
    {
        Image image = Box(parent, name, color);
        RectTransform rt = image.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
        return image;
    }

    private static void Circle(Transform parent, string name, Sprite sprite, Color color, float size)
    {
        Part(parent, name, color, Vector2.zero, new Vector2(size, size)).sprite = sprite;
    }

    /// <summary>親の左上から (x, y) の位置に中心を置く、空の入れ物</summary>
    private static RectTransform Node(Transform parent, string name, float x, float y, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = size;
        return rt;
    }

    /// <summary>親の左上から (x, y) に置く、横長の線や帯</summary>
    private static Image Bar(Transform parent, string name, Color color, float x, float y, float width, float height)
    {
        Image image = Box(parent, name, color);
        TopLeft(image.rectTransform, x, y, width, height);
        return image;
    }

    private static void TopLeft(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(width, height);
        rt.anchoredPosition = new Vector2(x + width * 0.5f, -(y + height * 0.5f));
    }

    /// <summary>見た目の位置を変えずに、基準点（拡大の中心）を移す</summary>
    private static void Pivot(RectTransform rt, Vector2 pivot)
    {
        Vector2 delta = pivot - rt.pivot;
        rt.pivot = pivot;
        rt.anchoredPosition += Vector2.Scale(delta, rt.sizeDelta);
    }

    /// <summary>親いっぱいの四角い枠（4本の線）。inset は内側への寄せ</summary>
    private static Graphic[] Frame(RectTransform parent, string name, Color color, float thickness, float inset)
    {
        Graphic[] lines = new Graphic[4];
        for (int i = 0; i < 4; i++)
        {
            bool horizontal = i < 2;
            bool first = i % 2 == 0; // 上・左
            Image line = Box(parent, $"{name}_{i}", color);
            RectTransform rt = line.rectTransform;
            if (horizontal)
            {
                rt.anchorMin = new Vector2(0f, first ? 1f : 0f);
                rt.anchorMax = new Vector2(1f, first ? 1f : 0f);
                rt.pivot = new Vector2(0.5f, first ? 1f : 0f);
                rt.offsetMin = new Vector2(inset, first ? -inset - thickness : inset);
                rt.offsetMax = new Vector2(-inset, first ? -inset : inset + thickness);
            }
            else
            {
                rt.anchorMin = new Vector2(first ? 0f : 1f, 0f);
                rt.anchorMax = new Vector2(first ? 0f : 1f, 1f);
                rt.pivot = new Vector2(first ? 0f : 1f, 0.5f);
                rt.offsetMin = new Vector2(first ? inset : -inset - thickness, inset);
                rt.offsetMax = new Vector2(first ? inset + thickness : -inset, -inset);
            }
            lines[i] = line;
        }
        return lines;
    }

    private static TextMeshProUGUI Text(Transform parent, string name, string value, float size, Color color,
        float x, float y, float width, float height, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = NewText(parent, name, value, size, color, align);
        TopLeft(t.rectTransform, x, y, width, height);
        return t;
    }

    private static TextMeshProUGUI CenterText(Transform parent, string name, string value, float size, Color color, Vector2 box)
    {
        TextMeshProUGUI t = NewText(parent, name, value, size, color, TextAlignmentOptions.Center);
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = box;
        return t;
    }

    private static TextMeshProUGUI NewText(Transform parent, string name, string value, float size, Color color, TextAlignmentOptions align)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        t.text = value;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.enableAutoSizing = true; // 長い名前・大きな金額・英語の文でも欄に収める
        t.fontSizeMax = size;
        t.fontSizeMin = size * 0.45f;
        t.raycastTarget = false;
        return t;
    }

    /// <summary>ハンコに使う、白い丸の画像</summary>
    private static Sprite LoadCircle()
    {
        const float Half = 128f;
        return LoadSprite(CirclePath, 256, 256, Vector4.zero,
            (x, y) => Mathf.Clamp01(Half - 1f - Vector2.Distance(new Vector2(x, y), new Vector2(Half, Half)) + 0.5f));
    }

    /// <summary>表紙に使う、角の丸い白い四角の画像（9分割で伸ばす）</summary>
    private static Sprite LoadRound()
    {
        const float Size = 96f, Radius = 30f;
        return LoadSprite(RoundPath, 96, 96, new Vector4(40f, 40f, 40f, 40f), (x, y) =>
        {
            float dx = Mathf.Max(Radius - x, x - (Size - Radius), 0f);
            float dy = Mathf.Max(Radius - y, y - (Size - Radius), 0f);
            return Mathf.Clamp01(Radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
        });
    }

    /// <summary>折り目の影に使う、右へ向かって濃くなる画像</summary>
    private static Sprite LoadFold()
    {
        return LoadSprite(FoldPath, 64, 8, Vector4.zero, (x, y) => Mathf.Pow(x / 64f, 2f));
    }

    /// <summary>白い画像（濃さは alpha で決める）を、無ければ作って読み込む</summary>
    private static Sprite LoadSprite(string path, int width, int height, Vector4 border, System.Func<float, float, float> alpha)
    {
        if (AssetDatabase.LoadAssetAtPath<Sprite>(path) == null)
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha(x + 0.5f, y + 0.5f) * 255f));
            }
            texture.SetPixels32(pixels);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null) Debug.LogWarning("[ResultSheetBuilder] 画像を作れませんでした: " + path);
        return sprite;
    }
}
