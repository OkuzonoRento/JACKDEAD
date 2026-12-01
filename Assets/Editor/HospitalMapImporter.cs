using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 病院の部屋を取り込む。
/// Assets/Models/Map/Hospital の FBX・テクスチャ・hospital.json（作るのは Docs/MapPrototype/Hospital/build_hospital.py）から、
/// 部屋のプレハブ（当たり判定・明かり・看板・手術モニターつき）と MapChipData を作り、
/// SampleScene の MapGenerator に病院の部屋と HospitalRules を用意する。
/// まだ作っていなければ、スクリプトの読み込み時に自動で一度だけ実行する。作り直すときはメニューから。
/// 使う案は MapGenerator の「病院の部屋」で差し替える。
/// </summary>
[InitializeOnLoad]
public static class HospitalMapImporter
{
    private const string Root = "Assets/Models/Map/Hospital";
    private const string FbxDir = Root + "/fbx";
    private const string TextureDir = Root + "/textures";
    private const string MaterialDir = Root + "/Materials";
    private const string RyokanMaterialDir = "Assets/Models/Map/Ryokan/Materials";
    private const string JsonPath = Root + "/hospital.json";
    private const string PrefabDir = "Assets/Prefabs/Map/Hospital";
    private const string DataDir = "Assets/Data/Map/Hospital";
    private const string ArtFolder = "Assets/Effects/Hospital";
    private const string PanelArt = "Assets/Effects/BodyBet";
    private const string FontPath = "Assets/Fonts/DotGothic16 Dynamic SDF.asset";
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string DefaultRoom = "Hospital_C"; // 地下の闇手術室（ユーザーが選んだ案）
    private const string Tag = "[HospitalMapImporter] ";

    private const float ScreenWidth = 1300f, ScreenHeight = 880f; // モニターの画面の画素数
    private const float ScreenWorldWidth = 1.58f;                 // 画面の横幅（m）
    private const float Cell = 8f;

    private static readonly Color Green = new Color(0.27f, 0.94f, 0.63f, 1f);
    private static readonly Color DarkGreen = new Color(0.05f, 0.28f, 0.22f, 1f);
    private static readonly Color Amber = new Color(1f, 0.84f, 0.27f, 1f);
    private static readonly Color Red = new Color(1f, 0.28f, 0.24f, 1f);
    private static readonly Color ScreenColor = new Color(0.022f, 0.075f, 0.062f, 1f);

    private static readonly string[] TexturedNames = { "OrFloor", "OrWall", "OrCeiling", "DenFloor", "DenWall", "DenCeiling" };
    private static readonly string[] RyokanNames =
    {
        "Ryokan_Tatami", "Ryokan_Plank", "Ryokan_Tile", "Ryokan_Soil",
        "Ryokan_Plaster", "Ryokan_WoodWall", "Ryokan_TileWall", "Ryokan_Ceiling", "Ryokan_Props",
    };

    [System.Serializable] private class RoomList { public RoomInfo[] rooms; }

    [System.Serializable]
    private class RoomInfo
    {
        public string name;
        public string title;
        public LightInfo[] lights;
        public Point[] monitors;
        public SignInfo[] signs;
    }

    // 位置は Blender のもの（m）。Z が上
    [System.Serializable] private class Point { public float x, y, z; }
    [System.Serializable] private class LightInfo { public float x, y, z, r, g, b, power; }
    [System.Serializable] private class SignInfo { public string text; public float x, y, z, size, r, g, b; }

    private static Vector3 ToUnity(float x, float y, float z) => new Vector3(-x, z, -y);

    static HospitalMapImporter()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Map/病院を取り込む（作り直す）")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(JsonPath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Run(force);
            return;
        }

        RoomList list = JsonUtility.FromJson<RoomList>(File.ReadAllText(JsonPath));
        if (list == null || list.rooms == null || list.rooms.Length == 0)
        {
            Debug.LogError(Tag + "hospital.json を読めませんでした。");
            return;
        }

        // 作成済みなら、自動では何もしない（手で変えた内容を上書きしない）
        string lastData = $"{DataDir}/{list.rooms[list.rooms.Length - 1].name}.asset";
        if (!force && AssetDatabase.LoadAssetAtPath<MapChipData>(lastData) != null) return;

        AssetDatabase.Refresh();
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        Dictionary<string, Material> materials = BuildMaterials();
        if (materials == null || font == null) return;
        if (AssetDatabase.LoadAssetAtPath<Sprite>(PanelArt + "/head.png") == null)
        {
            Debug.LogWarning(Tag + "人体賭博のパネルの絵がありません。メニュー JackDead/Slot/人体賭博のパネルを作り直す を先に実行してください。");
            return;
        }

        EnsureFolder(PrefabDir);
        EnsureFolder(DataDir);
        Dictionary<string, MapChipData> chips = new Dictionary<string, MapChipData>();
        foreach (RoomInfo room in list.rooms)
        {
            GameObject prefab = BuildPrefab(room, materials, font);
            if (prefab == null) return;

            string dataPath = $"{DataDir}/{room.name}.asset";
            MapChipData data = AssetDatabase.LoadAssetAtPath<MapChipData>(dataPath);
            bool isNew = data == null;
            if (isNew) data = ScriptableObject.CreateInstance<MapChipData>();
            data.chipName = room.title;
            data.chipPrefab = prefab;
            data.hasTopDoor = true; // 出入口は、トラックの1つだけ
            data.hasBottomDoor = data.hasLeftDoor = data.hasRightDoor = false;
            data.allowRotation = false;
            if (isNew) AssetDatabase.CreateAsset(data, dataPath);
            else EditorUtility.SetDirty(data);
            chips[room.name] = data;
        }

        AssetDatabase.SaveAssets();
        RegisterToScene(chips);
        Debug.Log(Tag + $"完了：病院の部屋を {chips.Count} つ取り込みました。");
    }

    // ───────── マテリアル ─────────

    private static Dictionary<string, Material> BuildMaterials()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (lit == null || unlit == null) return null;

        EnsureFolder(MaterialDir);
        Dictionary<string, Material> result = new Dictionary<string, Material>();
        foreach (string name in RyokanNames)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>($"{RyokanMaterialDir}/{name}.mat");
            if (material != null) result[name] = material;
        }
        foreach (string name in TexturedNames)
        {
            string texturePath = $"{TextureDir}/{name}.png";
            if (AssetImporter.GetAtPath(texturePath) is TextureImporter textureImporter && textureImporter.filterMode != FilterMode.Point)
            {
                textureImporter.filterMode = FilterMode.Point;
                textureImporter.SaveAndReimport();
            }
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (texture == null)
            {
                Debug.LogError(Tag + $"テクスチャがありません: {name}.png");
                return null;
            }
            Material material = Make($"{MaterialDir}/{name}.mat", lit);
            material.SetTexture("_BaseMap", texture);
            material.SetColor("_BaseColor", Color.white); // 床の判定は、この色の明るさを見る
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_Metallic", 0f);
            result[name] = material;
        }
        // 光る面
        foreach ((string name, Color color) in new[]
                 {
                     ("LampGlow", new Color(1f, 0.93f, 0.76f)), ("ColdGlow", new Color(0.75f, 0.95f, 1f)), ("RedGlow", new Color(1f, 0.1f, 0.05f)),
                 })
        {
            Material material = Make($"{MaterialDir}/{name}.mat", unlit);
            material.SetColor("_BaseColor", color * 1.6f);
            result[name] = material;
        }
        return result;
    }

    private static Material Make(string path, Shader shader)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        EditorUtility.SetDirty(material);
        return material;
    }

    // ───────── プレハブ ─────────

    private static GameObject BuildPrefab(RoomInfo room, Dictionary<string, Material> materials, TMP_FontAsset font)
    {
        string fbxPath = $"{FbxDir}/{room.name}.fbx";
        ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError(Tag + $"FBX がありません: {fbxPath}");
            return null;
        }

        importer.globalScale = 1f;
        importer.useFileScale = true;
        importer.bakeAxisConversion = false;
        importer.isReadable = true;
        importer.addCollider = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        foreach (KeyValuePair<string, Material> pair in materials)
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
        importer.SaveAndReimport();

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        try
        {
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
            instance.transform.localScale = Vector3.one * 10f;

            MeshFilter body = null;
            foreach (MeshFilter filter in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.name.EndsWith("_Deco")) { body = filter; break; }
            }
            if (body == null)
            {
                Debug.LogError(Tag + $"本体のメッシュがありません: {room.name}");
                return null;
            }
            MeshCollider collider = body.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = body.sharedMesh;

            Bounds bounds = body.GetComponent<Renderer>().bounds;
            if (bounds.min.x < -10.05f || bounds.max.x > 10.05f || bounds.min.z < -10.05f || bounds.max.z > 10.05f ||
                bounds.min.y < -0.05f || Mathf.Abs(bounds.max.y - 6f) > 0.05f)
                Debug.LogError(Tag + $"大きさが想定と違います: {room.name} min={bounds.min} max={bounds.max}");

            AddLights(room, instance.transform);
            foreach (SignInfo sign in room.signs) AddSign(sign, instance.transform, font);
            for (int i = 0; i < room.monitors.Length; i++) AddMonitor(room.monitors[i], i, instance.transform, font);

            return PrefabUtility.SaveAsPrefabAsset(instance, $"{PrefabDir}/{room.name}.prefab");
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    private static void AddLights(RoomInfo room, Transform root)
    {
        for (int i = 0; i < room.lights.Length; i++)
        {
            LightInfo info = room.lights[i];
            GameObject obj = new GameObject($"Light_{i + 1}");
            obj.transform.SetParent(root, false);
            obj.transform.position = ToUnity(info.x, info.y, info.z);

            Light light = obj.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.color = new Color(info.r, info.g, info.b);
            bool small = info.power < 30f; // モニターの光
            light.intensity = small ? 1.6f : Mathf.Clamp(info.power * 0.055f, 2.5f, 11f);
            light.range = small ? 3.5f : 10f;
        }
    }

    private static void AddSign(SignInfo sign, Transform root, TMP_FontAsset font)
    {
        GameObject obj = new GameObject("Sign", typeof(RectTransform));
        obj.transform.SetParent(root, false);
        TextMeshPro text = obj.AddComponent<TextMeshPro>();
        text.font = font;
        text.text = sign.text;
        text.fontSize = sign.size * 10f;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = new Color(sign.r, sign.g, sign.b);
        text.rectTransform.sizeDelta = new Vector2(10f, 2.5f);
        // 部屋の入口（+Z）から読める向きに置く
        obj.transform.SetPositionAndRotation(ToUnity(sign.x, sign.y, sign.z) + Vector3.forward * 0.03f, Quaternion.Euler(0f, 180f, 0f));
        obj.transform.localScale = Vector3.one / root.lossyScale.x;
    }

    // ───────── 手術モニター ─────────

    private static void AddMonitor(Point at, int index, Transform root, TMP_FontAsset font)
    {
        GameObject monitor = new GameObject($"Monitor_{index + 1}", typeof(RectTransform));
        monitor.transform.SetParent(root, false);
        Canvas canvas = monitor.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform rect = (RectTransform)monitor.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(ScreenWidth, ScreenHeight);
        // 画面は入口（+Z）を向く。Canvas の表は、前（+Z の向き）の反対
        rect.position = ToUnity(at.x, at.y, at.z) + Vector3.forward * 0.006f;
        rect.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
        float scale = ScreenWorldWidth / ScreenWidth / root.lossyScale.x;
        rect.localScale = new Vector3(scale, scale, scale);

        BoxCollider collider = monitor.AddComponent<BoxCollider>();
        collider.size = new Vector3(ScreenWidth, ScreenHeight, 4f);

        Sprite Panel(string name) => AssetDatabase.LoadAssetAtPath<Sprite>($"{PanelArt}/{name}.png");
        Sprite white = Panel("white");

        Image back = LobbyUIBuilder.NewImage(rect, "Back", ScreenColor);
        LobbyUIBuilder.Stretch(back.rectTransform);

        RectTransform screen = BodyBetBuilder.Child(rect, "Screen");
        LobbyUIBuilder.Stretch(screen);
        CanvasGroup group = screen.gameObject.AddComponent<CanvasGroup>();
        screen.gameObject.AddComponent<RectMask2D>();

        RawImage grid = BodyBetBuilder.Tiled(screen, "Grid", BodyBetBuilder.Art("grid", 40, 40, FilterMode.Point, TextureWrapMode.Repeat,
            (x, y) => x == 0 || y == 0 ? Color.white : Color.clear, ArtFolder), new Color(Green.r, Green.g, Green.b, 0.05f));
        grid.uvRect = new Rect(0f, 0f, ScreenWidth / 40f, ScreenHeight / 40f);

        Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            Image image = LobbyUIBuilder.NewImage(parent, name, color);
            BodyBetBuilder.Place(image.rectTransform, x, y, w, h);
            return image;
        }
        // ふち（frame）と、その内側の面（back）
        (Image frame, Image inner) Framed(Transform parent, string name, float x, float y, float w, float h, float edge)
        {
            Image frame = Box(parent, name, x, y, w, h, Green);
            Image inner = LobbyUIBuilder.NewImage(frame.transform, "Back", DarkGreen);
            LobbyUIBuilder.Stretch(inner.rectTransform);
            inner.rectTransform.offsetMin = new Vector2(edge, edge);
            inner.rectTransform.offsetMax = new Vector2(-edge, -edge);
            return (frame, inner);
        }
        Image Fill(Transform parent, string name, Color color)
        {
            Image fill = LobbyUIBuilder.NewImage(parent, name, color);
            LobbyUIBuilder.Stretch(fill.rectTransform);
            fill.sprite = white;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = 0f;
            return fill;
        }
        TextMeshProUGUI Label(Transform parent, string name, float x, float y, float w, float h, float size, Color color, string sample,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            TextMeshProUGUI text = BodyBetBuilder.Text(parent, name, font, x, y, w, h, size, color, sample);
            text.alignment = alignment;
            return text;
        }

        TextMeshProUGUI title = Label(screen, "Title", 190f, 70f, 280f, 90f, 70f, Green, "病院", TextAlignmentOptions.Left);
        TextMeshProUGUI money = Label(screen, "Money", 990f, 70f, 500f, 90f, 66f, Amber, "$12,400", TextAlignmentOptions.Right);
        Box(screen, "TitleLine", 650f, 125f, 1220f, 5f, Green);

        // ───── 体の図（画面に向かって左が「右」） ─────
        RectTransform figure = BodyBetBuilder.Child(screen, "Figure");
        LobbyUIBuilder.Stretch(figure);
        Image Piece(string name, Sprite sprite, float cellX, float cellY)
        {
            float w = sprite.rect.width * Cell, h = sprite.rect.height * Cell;
            Image image = Box(figure, name, 330f + (cellX - 24f) * Cell + w * 0.5f, 160f + cellY * Cell + h * 0.5f, w, h, Green);
            image.sprite = sprite;
            return image;
        }
        List<Graphic> bodyBase = new List<Graphic> { Piece("Head", Panel("head"), 13f, 0f), Piece("Torso", Panel("torso"), 12f, 23f) };

        List<(BodyPart part, Image image, RectTransform hit, GameObject cross)> parts =
            new List<(BodyPart, Image, RectTransform, GameObject)>();
        void Part(BodyPart part, string sprite, float cellX, float cellY, float padX, float padY)
        {
            Image image = Piece(part.ToString(), Panel(sprite), cellX, cellY);
            RectTransform hit = BodyBetBuilder.Child(image.rectTransform, "Hit");
            LobbyUIBuilder.Stretch(hit);
            hit.offsetMin = new Vector2(-padX, -padY);
            hit.offsetMax = new Vector2(padX, padY);
            Image mark = LobbyUIBuilder.NewImage(image.rectTransform, "Cross", Red);
            mark.sprite = Panel("cross");
            Vector2 size = image.rectTransform.sizeDelta;
            float side = Mathf.Clamp(Mathf.Min(size.x, size.y) * 0.9f, 36f, 64f);
            mark.rectTransform.sizeDelta = new Vector2(side, side);
            mark.gameObject.SetActive(false);
            parts.Add((part, image, hit, mark.gameObject));
        }
        Part(BodyPart.RightEar, "ear", 8f, 7f, 14f, 10f);
        Part(BodyPart.LeftEar, "ear", 35f, 7f, 14f, 10f);
        Part(BodyPart.RightEye, "eye", 16f, 8f, 8f, 14f);
        Part(BodyPart.LeftEye, "eye", 25f, 8f, 8f, 14f);
        Part(BodyPart.RightArm, "arm", 4f, 24f, 6f, 4f);
        Part(BodyPart.LeftArm, "arm", 37f, 24f, 6f, 4f);
        Part(BodyPart.RightLeg, "leg", 13f, 56f, 6f, 4f);
        Part(BodyPart.LeftLeg, "leg", 25f, 56f, 6f, 4f);

        // ───── 心電図 ─────
        float[] wave = { 0f, 0f, 0f, -8f, 0f, 0f, 36f, -70f, 28f, 0f, 0f, -16f, 0f, 0f };
        RawImage heartbeat = BodyBetBuilder.Tiled(screen, "Heartbeat", BodyBetBuilder.Art("heartbeat", 112, 64, FilterMode.Point,
            TextureWrapMode.Repeat, (x, y) =>
            {
                // この列と次の列の高さの間を塗る
                float Height(float column)
                {
                    float k = column / 8f;
                    int i = Mathf.FloorToInt(k);
                    return 30f - Mathf.Lerp(wave[i % wave.Length], wave[(i + 1) % wave.Length], k - i) * 0.42f;
                }
                float a = Height(x), b = Height((x + 1) % 112);
                return y >= Mathf.Min(a, b) - 1f && y <= Mathf.Max(a, b) + 1f ? Color.white : Color.clear;
            }, ArtFolder), Green);
        heartbeat.rectTransform.anchorMin = heartbeat.rectTransform.anchorMax = new Vector2(0f, 1f);
        BodyBetBuilder.Place(heartbeat.rectTransform, 930f, 205f, 620f, 128f);
        heartbeat.uvRect = new Rect(0f, 0f, 620f / 224f, 1f);

        // ───── 体力の治療・正気度 ─────
        TextMeshProUGUI healthLabel = Label(screen, "HealthLabel", 680f, 322f, 130f, 70f, 48f, Green, "体力", TextAlignmentOptions.Left);
        (Image barFrame, Image barBack) = Framed(screen, "HealthBar", 890f, 322f, 290f, 46f, 4f);
        barBack.color = ScreenColor;
        Image preview = Fill(barBack.transform, "Preview", new Color(Green.r, Green.g, Green.b, 0.35f));
        Image healthFill = Fill(barBack.transform, "Fill", Green);
        (Image healthFrame, Image healthBack) = Framed(screen, "HealthButton", 1150f, 322f, 190f, 68f, 4f);
        TextMeshProUGUI healthPrice = Label(healthFrame.transform, "Price", 95f, 34f, 180f, 60f, 40f, Amber, "$1,100");
        TextMeshProUGUI sanity = Label(screen, "Sanity", 810f, 398f, 390f, 60f, 46f, Green, "正気 +30", TextAlignmentOptions.Left);

        // ───── 失った部位の一覧（2列×4段） ─────
        List<(GameObject root, RectTransform hit, Image frame, Image back, TMP_Text name, TMP_Text price)> rows =
            new List<(GameObject, RectTransform, Image, Image, TMP_Text, TMP_Text)>();
        for (int i = 0; i < BodyCode.PartCount; i++)
        {
            float x = i % 2 == 0 ? 768f : 1092f, y = 480f + (i / 2) * 78f;
            (Image frame, Image inner) = Framed(screen, "Row" + (i + 1), x, y, 306f, 70f, 4f);
            TextMeshProUGUI name = Label(frame.transform, "Name", 74f, 35f, 120f, 60f, 38f, Red, "右腕", TextAlignmentOptions.Left);
            TextMeshProUGUI price = Label(frame.transform, "Price", 210f, 35f, 168f, 60f, 36f, Amber, "$6,000", TextAlignmentOptions.Right);
            price.enableAutoSizing = true;
            price.fontSizeMin = 20f;
            price.fontSizeMax = 36f;
            rows.Add((frame.gameObject, frame.rectTransform, frame, inner, name, price));
        }

        // ───── 手術・帰る ─────
        RectTransform buttons = BodyBetBuilder.Child(screen, "Buttons");
        LobbyUIBuilder.Stretch(buttons);
        (Image surgeryFrame, Image surgeryBack) = Framed(buttons, "Surgery", 780f, 814f, 330f, 90f, 5f);
        Image surgeryFill = Fill(surgeryBack.transform, "Fill", new Color(1f, 0.2f, 0.14f, 1f));
        TextMeshProUGUI surgeryText = Label(surgeryFrame.transform, "Label", 165f, 45f, 310f, 80f, 40f, Color.white, "手術  $9,100");
        surgeryText.enableAutoSizing = true;
        surgeryText.fontSizeMin = 22f;
        surgeryText.fontSizeMax = 42f;
        (Image leaveFrame, Image leaveBack) = Framed(buttons, "Leave", 1105f, 814f, 280f, 90f, 5f);
        leaveBack.color = ScreenColor;
        TextMeshProUGUI leaveText = Label(leaveFrame.transform, "Label", 140f, 45f, 260f, 80f, 46f, Green, "帰る");
        TextMeshProUGUI touch = Label(screen, "Touch", 930f, 814f, 500f, 90f, 72f, Color.white, "TOUCH");
        touch.characterSpacing = 12f;

        // ───── 走査線と枠 ─────
        RawImage scan = BodyBetBuilder.Tiled(screen, "Scanlines", BodyBetBuilder.Art("scanlines", 1, 7, FilterMode.Point, TextureWrapMode.Repeat,
            (x, y) => y < 3 ? Color.white : Color.clear, ArtFolder), new Color(0f, 0f, 0f, 0.2f));
        scan.uvRect = new Rect(0f, 0f, 1f, ScreenHeight / 7f);
        Box(screen, "FrameTop", 650f, 4f, ScreenWidth, 8f, Green);
        Box(screen, "FrameBottom", 650f, ScreenHeight - 4f, ScreenWidth, 8f, Green);
        Box(screen, "FrameLeft", 4f, ScreenHeight * 0.5f, 8f, ScreenHeight, Green);
        Box(screen, "FrameRight", ScreenWidth - 4f, ScreenHeight * 0.5f, 8f, ScreenHeight, Green);

        foreach (Graphic graphic in monitor.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        LobbyUIBuilder.SetLayerRecursive(monitor, 8); // 調べられる物のレイヤー
        buttons.gameObject.SetActive(false);
        foreach (var row in rows) row.root.SetActive(false);

        // ───── 割り当て ─────
        HospitalMonitor component = monitor.AddComponent<HospitalMonitor>();
        SerializedObject serialized = new SerializedObject(component);
        serialized.FindProperty("monitorIndex").intValue = index;
        BodyBetBuilder.Set(serialized, "screen", group);
        BodyBetBuilder.Set(serialized, "titleText", title);
        BodyBetBuilder.Set(serialized, "moneyText", money);
        BodyBetBuilder.Set(serialized, "heartbeat", heartbeat);
        BodyBetBuilder.Set(serialized, "healthLabel", healthLabel);
        BodyBetBuilder.Set(serialized, "healthFill", healthFill);
        BodyBetBuilder.Set(serialized, "healthPreview", preview);
        BodyBetBuilder.Set(serialized, "healthButton", healthFrame.rectTransform);
        BodyBetBuilder.Set(serialized, "healthButtonBack", healthBack);
        BodyBetBuilder.Set(serialized, "healthButtonFrame", healthFrame);
        BodyBetBuilder.Set(serialized, "healthPriceText", healthPrice);
        BodyBetBuilder.Set(serialized, "sanityText", sanity);
        BodyBetBuilder.Set(serialized, "buttonGroup", buttons.gameObject);
        BodyBetBuilder.Set(serialized, "surgeryButton", surgeryFrame.rectTransform);
        BodyBetBuilder.Set(serialized, "surgeryBack", surgeryBack);
        BodyBetBuilder.Set(serialized, "surgeryFill", surgeryFill);
        BodyBetBuilder.Set(serialized, "surgeryText", surgeryText);
        BodyBetBuilder.Set(serialized, "leaveButton", leaveFrame.rectTransform);
        BodyBetBuilder.Set(serialized, "leaveFrame", leaveFrame);
        BodyBetBuilder.Set(serialized, "leaveText", leaveText);
        BodyBetBuilder.Set(serialized, "touchText", touch);

        SerializedProperty partList = serialized.FindProperty("parts");
        partList.arraySize = parts.Count;
        for (int i = 0; i < parts.Count; i++)
        {
            SerializedProperty element = partList.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("part").enumValueIndex = (int)parts[i].part;
            element.FindPropertyRelative("image").objectReferenceValue = parts[i].image;
            element.FindPropertyRelative("hitArea").objectReferenceValue = parts[i].hit;
            element.FindPropertyRelative("cross").objectReferenceValue = parts[i].cross;
        }
        SerializedProperty bases = serialized.FindProperty("bodyBase");
        bases.arraySize = bodyBase.Count;
        for (int i = 0; i < bodyBase.Count; i++) bases.GetArrayElementAtIndex(i).objectReferenceValue = bodyBase[i];
        SerializedProperty rowList = serialized.FindProperty("rows");
        rowList.arraySize = rows.Count;
        for (int i = 0; i < rows.Count; i++)
        {
            SerializedProperty element = rowList.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("root").objectReferenceValue = rows[i].root;
            element.FindPropertyRelative("hitArea").objectReferenceValue = rows[i].hit;
            element.FindPropertyRelative("frame").objectReferenceValue = rows[i].frame;
            element.FindPropertyRelative("back").objectReferenceValue = rows[i].back;
            element.FindPropertyRelative("nameText").objectReferenceValue = rows[i].name;
            element.FindPropertyRelative("priceText").objectReferenceValue = rows[i].price;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    // ───────── シーン ─────────

    private static void RegisterToScene(Dictionary<string, MapChipData> chips)
    {
        Scene scene = EditorSceneManager.GetSceneByPath(ScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        bool wasDirty = scene.isDirty;

        try
        {
            MapGenerator generator = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                generator = root.GetComponentInChildren<MapGenerator>(true);
                if (generator != null) break;
            }
            if (generator == null)
            {
                Debug.LogError(Tag + "SampleScene に MapGenerator が見つかりません。");
                return;
            }

            bool changed = false;
            if (generator.GetComponent<HospitalRules>() == null)
            {
                generator.gameObject.AddComponent<HospitalRules>();
                changed = true;
            }
            SerializedObject serialized = new SerializedObject(generator);
            SerializedProperty chip = serialized.FindProperty("hospitalChip");
            // 選んである部屋は残す（差し替えは Inspector で）
            if (chip.objectReferenceValue == null && chips.TryGetValue(DefaultRoom, out MapChipData standard))
            {
                chip.objectReferenceValue = standard;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
            if (!changed) return;

            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty)
                Debug.LogWarning(Tag + "SampleScene に未保存の変更があったため、保存していません。Ctrl+S で保存してください。");
            else
                EditorSceneManager.SaveScene(scene);
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
