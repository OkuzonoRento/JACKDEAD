using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 携帯端末の地図（MapScreen）の部品を作る：
///   ・部屋ごとの詳しい見取り図（部屋のプレハブの形から作る画像。MapChipData の plan に入れる）
///   ・ゲームシーンの PlayerStatusUI の子「MapUI」（端末の絵・画面・部屋と印の置き場）
/// まだ無ければ、スクリプトの読み込み時に自動で一度だけ実行する。部屋の形を変えたとき・見た目を作り直すときはメニューから。
/// </summary>
[InitializeOnLoad]
public static class MapScreenBuilder
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string ArtFolder = "Assets/Effects/Map";
    private const string PlanFolder = "Assets/Textures/MapPlans";
    private const string FontPath = "Assets/Fonts/DotGothic16 Dynamic SDF.asset";
    private const string Tag = "[MapScreenBuilder] ";

    private const int RoomSlots = 64, PlayerSlots = 8, TrailSlots = 90, LootSlots = 120, SlotSlots = 24;
    private const int PlanSize = 256;          // 見取り図の画素数（1辺）
    private const float RoomHalf = 10f;        // 部屋の半分の大きさ（m）
    private const float CutHeight = 1.0f;      // この高さで切った形を、壁の線にする
    private const float ObjectHeight = 1.7f;   // この高さより低い上の面は、家具として塗る

    private static readonly Color Green = new Color(0.27f, 0.94f, 0.63f, 1f);
    private static readonly Color ScreenColor = new Color(0.025f, 0.1f, 0.075f, 1f);
    private static readonly Color Amber = new Color(1f, 0.84f, 0.27f, 1f);

    static MapScreenBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Map/地図の端末と見取り図を作る（作り直す）")]
    private static void RunFromMenu() { Run(true); }

    public static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Run(force);
            return;
        }

        Scene scene = EditorSceneManager.GetSceneByPath(ScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        bool wasDirty = scene.isDirty;

        try
        {
            MapGenerator generator = Find<MapGenerator>(scene);
            PlayerUIController ui = Find<PlayerUIController>(scene);
            if (generator == null || generator.allMapChips == null || ui == null)
            {
                Debug.LogWarning(Tag + "MapGenerator か PlayerUIController がありません。");
                return;
            }

            BuildPlans(generator.allMapChips, force);

            MapScreen existing = Find<MapScreen>(scene);
            // 古い作りの端末（スロットの印やトラックの図がない・「車」の札がある）は、作り直す
            if (existing != null && !force && new SerializedObject(existing).FindProperty("slotMarks").arraySize > 0 &&
                new SerializedObject(existing).FindProperty("truckPlan").objectReferenceValue != null &&
                existing.GetComponentsInChildren<Transform>(true).All(t => t.name != "Badge")) return;
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            GameObject bus = new SerializedObject(generator).FindProperty("busPrefab").objectReferenceValue as GameObject;
            if (bus == null)
            {
                Debug.LogWarning(Tag + "MapGenerator にトラックのプレハブがありません。");
                return;
            }
            // トラックと玄関前の通路の見取り図（プレハブの向きのまま。画面では、置いた向きに回す）
            Directory.CreateDirectory(PlanFolder);
            Texture2D truckPicture = SavePlan($"{PlanFolder}/truck.png", DrawPlan(bus, Quaternion.identity, false));
            if (!BuildScreen(scene, ui, truckPicture)) return;

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty)
                Debug.LogWarning(Tag + "SampleScene に未保存の変更があったため、保存していません。Ctrl+S で保存してください。");
            else
                EditorSceneManager.SaveScene(scene);
            Debug.Log(Tag + "地図の端末を SampleScene に置きました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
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

    // ───────── 見取り図 ─────────

    private static void BuildPlans(List<MapChipData> chips, bool force)
    {
        Directory.CreateDirectory(PlanFolder);
        int made = 0;
        foreach (MapChipData chip in chips)
        {
            if (chip == null || chip.chipPrefab == null || (!force && chip.plan != null)) continue;

            string path = $"{PlanFolder}/{chip.name}.png";
            // 部屋は、マップを作るときと同じ向き（回転 0 度）で置く
            Texture2D picture = DrawPlan(chip.chipPrefab, Quaternion.Euler(-90f, 0f, 0f), chip.name.EndsWith("_pit"));
            chip.plan = SavePlan(path, picture);
            EditorUtility.SetDirty(chip);
            made++;
        }
        if (made == 0) return;
        AssetDatabase.SaveAssets();
        Debug.Log(Tag + $"部屋の見取り図を {made} 枚作りました。");
    }

    private static Texture2D SavePlan(string path, Texture2D picture)
    {
        File.WriteAllBytes(path, picture.EncodeToPNG());
        Object.DestroyImmediate(picture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // 部屋（やトラック）のプレハブを置いて、上から見た図にする（白一色で、濃さで見分ける。色は画面の側で付ける）
    /// <param name="hasPits">落とし穴のある部屋（床に囲まれた、床の無い所を、斜めの線にする）</param>
    private static Texture2D DrawPlan(GameObject prefab, Quaternion rotation, bool hasPits)
    {
        const byte None = 0, Floor = 1, Thing = 2, Wall = 3;
        byte[] cells = new byte[PlanSize * PlanSize];

        void Put(int x, int y, byte kind)
        {
            if (x < 0 || y < 0 || x >= PlanSize || y >= PlanSize) return;
            if (cells[y * PlanSize + x] < kind) cells[y * PlanSize + x] = kind;
        }
        // 世界の位置（x, z）→ 画素
        Vector2 Pixel(Vector3 p) => new Vector2((p.x + RoomHalf) / (RoomHalf * 2f), (p.z + RoomHalf) / (RoomHalf * 2f)) * PlanSize;

        void Fill(Vector2 a, Vector2 b, Vector2 c, byte kind)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 0.0001f) return;
            int x0 = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), x1 = Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
            int y0 = Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), y1 = Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)));
            for (int y = Mathf.Max(0, y0); y <= Mathf.Min(PlanSize - 1, y1); y++)
            {
                for (int x = Mathf.Max(0, x0); x <= Mathf.Min(PlanSize - 1, x1); x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float u = ((b.x - p.x) * (c.y - p.y) - (b.y - p.y) * (c.x - p.x)) / area;
                    float v = ((c.x - p.x) * (a.y - p.y) - (c.y - p.y) * (a.x - p.x)) / area;
                    if (u >= -0.01f && v >= -0.01f && u + v <= 1.01f) Put(x, y, kind);
                }
            }
        }

        void Line(Vector2 a, Vector2 b)
        {
            int steps = Mathf.CeilToInt(Vector2.Distance(a, b) * 2f) + 1;
            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = Vector2.Lerp(a, b, i / (float)steps);
                int x = Mathf.RoundToInt(p.x - 0.5f), y = Mathf.RoundToInt(p.y - 0.5f);
                for (int dy = 0; dy <= 1; dy++)
                    for (int dx = 0; dx <= 1; dx++) Put(x + dx, y + dy, Wall);
            }
        }

        Scene stage = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject room = Object.Instantiate(prefab, Vector3.zero, rotation);
            SceneManager.MoveGameObjectToScene(room, stage);

            foreach (MeshFilter filter in room.GetComponentsInChildren<MeshFilter>(false))
            {
                Mesh mesh = filter.sharedMesh;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (mesh == null || renderer == null || !renderer.enabled) continue;

                Vector3[] vertices = mesh.vertices;
                Matrix4x4 world = filter.transform.localToWorldMatrix;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = world.MultiplyPoint3x4(vertices[i]);

                int[] triangles = mesh.triangles;
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    float low = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), high = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    float flat = Mathf.Abs(Vector3.Cross(b - a, c - a).normalized.y);

                    if (flat > 0.6f && low > -0.25f && high < 0.25f) Fill(Pixel(a), Pixel(b), Pixel(c), Floor);
                    else if (flat > 0.35f && high >= 0.25f && high <= ObjectHeight) Fill(Pixel(a), Pixel(b), Pixel(c), Thing);

                    // 高さ CutHeight で切った線（壁・柱・背の高い家具）
                    if (low >= CutHeight || high <= CutHeight) continue;
                    List<Vector2> cut = new List<Vector2>(2);
                    void Edge(Vector3 p, Vector3 q)
                    {
                        if ((p.y - CutHeight) * (q.y - CutHeight) >= 0f) return;
                        cut.Add(Pixel(Vector3.Lerp(p, q, (CutHeight - p.y) / (q.y - p.y))));
                    }
                    Edge(a, b); Edge(b, c); Edge(c, a);
                    if (cut.Count == 2) Line(cut[0], cut[1]);
                }
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(stage);
        }

        // 図の端からつながる、何も無い所は、部屋の外
        bool[] outside = new bool[PlanSize * PlanSize];
        Queue<int> open = new Queue<int>();
        void Reach(int x, int y)
        {
            if (x < 0 || y < 0 || x >= PlanSize || y >= PlanSize) return;
            int at = y * PlanSize + x;
            if (outside[at] || cells[at] != None) return;
            outside[at] = true;
            open.Enqueue(at);
        }
        for (int i = 0; i < PlanSize; i++)
        {
            Reach(i, 0); Reach(i, PlanSize - 1); Reach(0, i); Reach(PlanSize - 1, i);
        }
        while (open.Count > 0)
        {
            int at = open.Dequeue();
            int x = at % PlanSize, y = at / PlanSize;
            Reach(x + 1, y); Reach(x - 1, y); Reach(x, y + 1); Reach(x, y - 1);
        }

        Color32[] pixels = new Color32[PlanSize * PlanSize];
        for (int y = 0; y < PlanSize; y++)
        {
            for (int x = 0; x < PlanSize; x++)
            {
                byte kind = cells[y * PlanSize + x];
                float alpha = 0f;
                if (kind == Wall) alpha = 1f;
                else if (kind == Thing)
                {
                    // 家具は、ふちを少し明るく
                    bool edge = false;
                    for (int d = 0; d < 4 && !edge; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        edge = nx >= 0 && ny >= 0 && nx < PlanSize && ny < PlanSize && cells[ny * PlanSize + nx] < Thing;
                    }
                    alpha = edge ? 0.8f : 0.45f;
                }
                else if (kind == Floor) alpha = 0.24f;
                else if (hasPits && !outside[y * PlanSize + x])
                    alpha = (x + y) % 9 < 3 ? 0.7f : 0f; // 落とし穴は、斜めの線
                pixels[y * PlanSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        Texture2D picture = new Texture2D(PlanSize, PlanSize, TextureFormat.RGBA32, false);
        picture.SetPixels32(pixels);
        picture.Apply();
        return picture;
    }

    // ───────── 端末 ─────────

    private static bool BuildScreen(Scene scene, PlayerUIController ui, Texture2D truckPicture)
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        BodyVisionUI vision = Find<BodyVisionUI>(scene);
        if (font == null || vision == null)
        {
            Debug.LogWarning(Tag + "文字（DotGothic16）か、目を失ったときの視界（BodyVision）がありません。");
            return false;
        }

        Sprite Art(string name, int w, int h, System.Func<int, int, Color> pixel, TextureWrapMode wrap = TextureWrapMode.Clamp,
            FilterMode filter = FilterMode.Bilinear) => BodyBetBuilder.Art(name, w, h, filter, wrap, pixel, ArtFolder);

        // 角の丸い四角の中かどうか（x, y は左下から）
        float Rounded(float x, float y, float w, float h, float r)
        {
            float dx = Mathf.Max(r - x, 0f, x - (w - r)), dy = Mathf.Max(r - y, 0f, y - (h - r));
            return r - Mathf.Sqrt(dx * dx + dy * dy); // 正なら中
        }
        Sprite body = Art("device", 500, 380, (x, y) =>
        {
            float inside = Rounded(x + 0.5f, y + 0.5f, 500f, 380f, 30f);
            if (inside <= 0f) return Color.clear;
            Color color = inside < 3f ? new Color(0.41f, 0.43f, 0.4f) : new Color(0.225f, 0.235f, 0.225f);
            color.a = Mathf.Clamp01(inside);
            return color;
        });
        Sprite circle = Art("circle", 32, 32, (x, y) =>
            new Color(1f, 1f, 1f, Mathf.Clamp01(15.5f - new Vector2(x - 15.5f, y - 15.5f).magnitude)));
        Sprite person = Art("player", 48, 48, (x, y) =>
        {
            // 人の印：白い丸に、暗いふち（色は表示のときに掛ける）
            float r = new Vector2(x - 23.5f, y - 23.5f).magnitude;
            Color color = Color.Lerp(Color.white, new Color(0.02f, 0.05f, 0.08f), Mathf.Clamp01(r - 17f));
            color.a = Mathf.Clamp01(23.5f - r);
            return color;
        });
        Sprite chip = Art("chip", 64, 64, (x, y) =>
        {
            int edge = Mathf.Min(x, y, 63 - x, 63 - y);
            if (edge < 1) return Color.clear;
            return edge < 3 ? new Color(0.07f, 0.28f, 0.2f) : new Color(0f, 0.005f, 0.004f);
        }, TextureWrapMode.Clamp, FilterMode.Point);
        Sprite grid = Art("grid", 40, 40, (x, y) => x == 0 || y == 0 ? Color.white : Color.clear, TextureWrapMode.Repeat, FilterMode.Point);
        Sprite lines = Art("scanlines", 1, 6, (x, y) => y < 2 ? Color.white : Color.clear, TextureWrapMode.Repeat, FilterMode.Point);

        // 目を失ったときの黒い板より後ろに置く
        Transform hud = vision.transform.parent;
        RectTransform root = BodyBetBuilder.Child(hud, "MapUI");
        LobbyUIBuilder.Stretch(root);
        root.SetSiblingIndex(vision.transform.GetSiblingIndex());

        RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            RectTransform rt = BodyBetBuilder.Child(parent, name);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
            return rt;
        }
        Image Picture(Transform parent, string name, float x, float y, float w, float h, Sprite sprite, Color color)
        {
            Image image = Box(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            return image;
        }
        TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, float size, Color color, string sample,
            TextAlignmentOptions alignment)
        {
            TextMeshProUGUI text = Box(parent, name, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = sample;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            return text;
        }

        RectTransform device = Box(root, "Device", 50f, -75f, 1000f, 760f);
        device.localRotation = Quaternion.Euler(0f, 0f, 3f);
        Picture(device, "Shadow", 18f, -20f, 1000f, 760f, body, new Color(0f, 0f, 0f, 0.45f));
        Picture(device, "Antenna", 350f, 430f, 24f, 140f, null, new Color(0.1f, 0.11f, 0.12f));
        Picture(device, "AntennaTip", 350f, 505f, 42f, 42f, circle, new Color(0.8f, 0.14f, 0.1f));
        Picture(device, "Body", 0f, 0f, 1000f, 760f, body, Color.white);
        foreach (float sx in new[] { -470f, 470f })
            foreach (float sy in new[] { -350f, 350f }) Picture(device, "Screw", sx, sy, 18f, 18f, circle, new Color(0.51f, 0.52f, 0.49f));
        for (int i = 0; i < 3; i++) Picture(device, "Button", -70f + i * 70f, -347f, 40f, 40f, circle, new Color(0.14f, 0.15f, 0.15f));
        Picture(device, "Lamp", 390f, -347f, 22f, 22f, circle, new Color(0.35f, 1f, 0.55f));

        Image screen = Picture(device, "Screen", 0f, 18f, 900f, 650f, null, ScreenColor);
        screen.gameObject.AddComponent<Mask>().showMaskGraphic = true;

        RawImage gridImage = BodyBetBuilder.Tiled(screen.transform, "Grid", grid, new Color(Green.r, Green.g, Green.b, 0.07f));
        gridImage.uvRect = new Rect(0f, 0f, 900f / 40f, 650f / 40f);

        RectTransform content = Box(screen.transform, "Content", 0f, 0f, 10f, 10f);

        MapScreen.RoomView[] rooms = new MapScreen.RoomView[RoomSlots];
        RectTransform roomList = Box(content, "Rooms", 0f, 0f, 10f, 10f);
        for (int i = 0; i < RoomSlots; i++)
        {
            MapScreen.RoomView view = new MapScreen.RoomView();
            view.root = Box(roomList, "Room" + (i + 1), 0f, 0f, 150f, 150f);
            Image unknown = Picture(view.root, "Unknown", 0f, 0f, 10f, 10f, chip, Color.white);
            LobbyUIBuilder.Stretch(unknown.rectTransform);
            view.unknown = unknown.gameObject;
            RectTransform known = Box(view.root, "Known", 0f, 0f, 10f, 10f);
            LobbyUIBuilder.Stretch(known);
            view.known = known.gameObject;
            Image back = Picture(known, "Back", 0f, 0f, 10f, 10f, null, new Color(0.012f, 0.055f, 0.04f));
            LobbyUIBuilder.Stretch(back.rectTransform);
            view.plan = Box(known, "Plan", 0f, 0f, 10f, 10f).gameObject.AddComponent<RawImage>();
            LobbyUIBuilder.Stretch(view.plan.rectTransform);
            view.plan.color = Green;
            view.blocks = new RectTransform[4];
            for (int d = 0; d < 4; d++) view.blocks[d] = Picture(known, "Block" + d, 0f, 0f, 10f, 10f, null, Green).rectTransform;
            known.gameObject.SetActive(false);
            view.root.gameObject.SetActive(false);
            rooms[i] = view;
        }

        RectTransform trailList = Box(content, "Trail", 0f, 0f, 10f, 10f);
        RectTransform[] trail = new RectTransform[TrailSlots];
        for (int i = 0; i < TrailSlots; i++)
        {
            trail[i] = Picture(trailList, "Step" + (i + 1), 0f, 0f, 7f, 7f, circle, new Color(0.92f, 1f, 0.95f, 0.9f)).rectTransform;
            trail[i].gameObject.SetActive(false);
        }
        RectTransform lootList = Box(content, "Loot", 0f, 0f, 10f, 10f);
        RectTransform[] loot = new RectTransform[LootSlots];
        for (int i = 0; i < LootSlots; i++)
        {
            Image dot = Picture(lootList, "Loot" + (i + 1), 0f, 0f, 15f, 15f, circle, Amber);
            loot[i] = dot.rectTransform;
            dot.gameObject.SetActive(false);
        }

        // スロット：赤い台に「7」
        RectTransform slotList = Box(content, "Slots", 0f, 0f, 10f, 10f);
        RectTransform[] slotMarks = new RectTransform[SlotSlots];
        for (int i = 0; i < SlotSlots; i++)
        {
            Image mark = Picture(slotList, "Slot" + (i + 1), 0f, 0f, 34f, 34f, null, new Color(0.88f, 0.16f, 0.14f));
            Picture(mark.transform, "Face", 0f, 0f, 26f, 26f, null, new Color(1f, 0.96f, 0.9f));
            Label(mark.transform, "Seven", 0f, 0f, 34f, 34f, 28f, new Color(0.75f, 0.06f, 0.05f), "7", TextAlignmentOptions.Center);
            slotMarks[i] = mark.rectTransform;
            mark.gameObject.SetActive(false);
        }

        // トラックと玄関前の通路（1マス分の見取り図）。部屋と同じ重なりの順（点線や印より下）
        RectTransform truck = Box(content, "Truck", 0f, 0f, 170f, 170f);
        truck.SetSiblingIndex(roomList.GetSiblingIndex() + 1);
        RawImage truckPlan = Box(truck, "Plan", 0f, 0f, 10f, 10f).gameObject.AddComponent<RawImage>();
        LobbyUIBuilder.Stretch(truckPlan.rectTransform);
        truckPlan.texture = truckPicture;
        truckPlan.color = Green;

        RectTransform playerList = Box(content, "Players", 0f, 0f, 10f, 10f);
        Image[] players = new Image[PlayerSlots];
        for (int i = 0; i < PlayerSlots; i++)
        {
            players[i] = Picture(playerList, "Player" + (i + 1), 0f, 0f, 32f, 32f, person, Color.white);
            players[i].gameObject.SetActive(false);
        }

        Picture(screen.transform, "StageBack", -345f, 288f, 210f, 54f, null, new Color(ScreenColor.r, ScreenColor.g, ScreenColor.b, 0.92f));
        TextMeshProUGUI stageText = Label(screen.transform, "Stage", -285f, 285f, 300f, 50f, 38f, Green, "1日目", TextAlignmentOptions.Left);
        RawImage scan = BodyBetBuilder.Tiled(screen.transform, "Scanlines", lines, new Color(0f, 0f, 0f, 0.18f));
        scan.uvRect = new Rect(0f, 0f, 1f, 650f / 6f);

        foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        LobbyUIBuilder.SetLayerRecursive(root.gameObject, 5);

        MapScreen component = root.gameObject.AddComponent<MapScreen>();
        SerializedObject serialized = new SerializedObject(component);
        BodyBetBuilder.Set(serialized, "device", device);
        BodyBetBuilder.Set(serialized, "view", screen.rectTransform);
        BodyBetBuilder.Set(serialized, "content", content);
        BodyBetBuilder.Set(serialized, "stageText", stageText);
        BodyBetBuilder.Set(serialized, "truck", truck);
        BodyBetBuilder.Set(serialized, "truckPlan", truckPlan);
        SerializedProperty slotProperty = serialized.FindProperty("slotMarks");
        slotProperty.arraySize = slotMarks.Length;
        for (int i = 0; i < slotMarks.Length; i++) slotProperty.GetArrayElementAtIndex(i).objectReferenceValue = slotMarks[i];
        SerializedProperty roomProperty = serialized.FindProperty("rooms");
        roomProperty.arraySize = rooms.Length;
        for (int i = 0; i < rooms.Length; i++)
        {
            SerializedProperty element = roomProperty.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("root").objectReferenceValue = rooms[i].root;
            element.FindPropertyRelative("unknown").objectReferenceValue = rooms[i].unknown;
            element.FindPropertyRelative("known").objectReferenceValue = rooms[i].known;
            element.FindPropertyRelative("plan").objectReferenceValue = rooms[i].plan;
            SerializedProperty blocks = element.FindPropertyRelative("blocks");
            blocks.arraySize = 4;
            for (int d = 0; d < 4; d++) blocks.GetArrayElementAtIndex(d).objectReferenceValue = rooms[i].blocks[d];
        }
        void List(string name, Object[] values)
        {
            SerializedProperty list = serialized.FindProperty(name);
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        List("players", players);
        List("trail", trail);
        List("loot", loot);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        device.gameObject.SetActive(false);
        return true;
    }
}
