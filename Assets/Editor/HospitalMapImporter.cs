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
        public StationInfo[] stations;
        public Point[] machines; // 自販機の窓の面の位置（部屋の中央を向く）
    }

    // 位置は Blender のもの（m）。Z が上
    [System.Serializable] private class Point { public float x, y, z; }
    [System.Serializable] private class LightInfo { public float x, y, z, r, g, b, power; }
    [System.Serializable] private class SignInfo { public string text; public float x, y, z, size, turn, r, g, b; }
    [System.Serializable] private class StationInfo { public float x, y, radius; }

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

        EquipmentImporter.Run(false); // 自販機に並べる装備を、先に用意する
        foreach (string id in EquipmentImporter.Order)
        {
            if (AssetDatabase.LoadAssetAtPath<ItemDataAsset>(EquipmentImporter.DataPath(id)) != null) continue;
            Debug.LogWarning(Tag + "装備がまだありません。メニュー JackDead/Item/装備を取り込む を先に実行してください。");
            return;
        }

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
            List<HospitalMonitor> monitors = new List<HospitalMonitor>();
            for (int i = 0; i < room.monitors.Length; i++) monitors.Add(AddMonitor(room.monitors[i], i, instance.transform, font));
            for (int i = 0; room.stations != null && i < room.stations.Length && i < monitors.Count; i++)
                AddStation(room.stations[i], monitors[i], instance.transform);
            for (int i = 0; room.machines != null && i < room.machines.Length && i < EquipmentImporter.Order.Length; i++)
            {
                ItemDataAsset item = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(EquipmentImporter.DataPath(EquipmentImporter.Order[i]));
                AddMachine(room.machines[i], item, instance.transform, font);
            }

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
        // 向きの指定がなければ、部屋の入口（+Z）から読める向きに置く（turn は、読む人が向いている方向の回転）
        Quaternion rotation = Quaternion.Euler(0f, Mathf.Approximately(sign.turn, 0f) ? 180f : sign.turn, 0f);
        Vector3 position = ToUnity(sign.x, sign.y, sign.z) - rotation * Vector3.forward * 0.03f;
        TextMeshPro text = WorldText(root, "Sign", position, rotation, font, sign.size * 10f, new Color(sign.r, sign.g, sign.b), sign.text);
        text.rectTransform.sizeDelta = new Vector2(10f, 2.5f);
    }

    /// <summary>部屋に置く文字（大きさは m の単位）</summary>
    private static TextMeshPro WorldText(Transform root, string name, Vector3 position, Quaternion rotation, TMP_FontAsset font,
        float size, Color color, string sample)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(root, false);
        TextMeshPro text = obj.AddComponent<TextMeshPro>();
        text.font = font;
        text.text = sample;
        text.fontSize = size;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = color;
        obj.transform.SetPositionAndRotation(position, rotation);
        obj.transform.localScale = Vector3.one / root.lossyScale.x;
        return text;
    }

    // ───────── 自販機 ─────────

    private const float ShowWidth = 0.62f, ShowHeight = 0.72f; // 窓の中に飾る物の、最大の大きさ（m）

    private static void AddMachine(Point at, ItemDataAsset item, Transform root, TMP_FontAsset font)
    {
        // 窓の面は at。機械は部屋の中央（+X か -X）を向く
        Vector3 face = ToUnity(at.x, at.y, at.z);
        Vector3 front = new Vector3(face.x > 0f ? -1f : 1f, 0f, 0f);
        Vector3 Spot(float forward, float height, float side) =>
            new Vector3(face.x, height, face.z) + front * forward + Vector3.Cross(Vector3.up, front) * side;

        GameObject machine = new GameObject("Vending_" + item.name.Replace("Equip_", ""));
        machine.transform.SetParent(root, false);
        machine.transform.SetPositionAndRotation(Spot(0.07f, 1.65f, 0f), Quaternion.LookRotation(front));
        machine.transform.localScale = Vector3.one / root.lossyScale.x;
        BoxCollider area = machine.AddComponent<BoxCollider>();
        area.isTrigger = true; // 狙うためだけの面。落ちる品物には当たらない
        area.size = new Vector3(1.56f, 2.6f, 0.1f);

        // 飾る品物（見た目だけ）。台の上に、全体が窓に入る大きさで置く
        GameObject show = Object.Instantiate(item.ItemPrefab);
        show.name = "Show_" + item.name;
        foreach (MonoBehaviour behaviour in show.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(behaviour);
        foreach (Collider collider in show.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
        foreach (Rigidbody rigidbody in show.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rigidbody);
        Quaternion turn = Quaternion.LookRotation(front) * ShowPose(item.Kind);
        show.transform.SetPositionAndRotation(Vector3.zero, turn);
        Bounds bounds = RendererBounds(show);
        float scale = Mathf.Min(ShowWidth / Mathf.Max(0.01f, bounds.size.z), ShowHeight / Mathf.Max(0.01f, bounds.size.y), 3f);
        show.transform.localScale *= scale;
        bounds = RendererBounds(show);
        // 台の上面は高さ 1.28、台の中ほどは窓の面から 0.2 手前
        show.transform.position += Spot(0.2f, 1.28f, 0f) - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        show.transform.SetParent(machine.transform, true);
        foreach (Transform t in show.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;

        Quaternion facing = Quaternion.LookRotation(-front);
        TextMeshPro name = WorldText(root, "Name_" + item.name, Spot(0.045f, 2.83f, 0f), facing, font, 1.7f, new Color(0.92f, 0.95f, 0.9f), item.ItemName);
        TextMeshPro price = WorldText(root, "Price_" + item.name, Spot(0.045f, 2.64f, 0f), facing, font, 1.9f, Amber, "$" + item.Amount);
        foreach (TextMeshPro text in new[] { name, price })
        {
            text.rectTransform.sizeDelta = new Vector2(1.34f, 0.2f);
            text.enableAutoSizing = true;
            text.fontSizeMin = 0.8f;
            text.fontSizeMax = text.fontSize;
            text.transform.SetParent(machine.transform, true);
        }

        // 品物は、下の取り出し口の前に出る
        GameObject outlet = new GameObject("Outlet");
        outlet.transform.SetParent(machine.transform, false);
        outlet.transform.SetPositionAndRotation(Spot(0.38f, 0.55f, 0.38f * front.x), Quaternion.LookRotation(front));

        LobbyUIBuilder.SetLayerRecursive(machine, 0);
        machine.layer = 8; // 調べられる物のレイヤー

        VendingMachine component = machine.AddComponent<VendingMachine>();
        SerializedObject serialized = new SerializedObject(component);
        BodyBetBuilder.Set(serialized, "item", item);
        BodyBetBuilder.Set(serialized, "priceText", price);
        BodyBetBuilder.Set(serialized, "outlet", outlet.transform);
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    // 窓の中で見やすい向き（前は +Z）
    private static Quaternion ShowPose(ItemKind kind)
    {
        switch (kind)
        {
            case ItemKind.Medkit: return Quaternion.Euler(68f, 0f, 0f);   // 上の面の赤い十字を、手前へ起こす
            case ItemKind.Sedative: return Quaternion.Euler(0f, 90f, 0f); // 注射器は横向き
            case ItemKind.StunGun: return Quaternion.Euler(0f, 90f, 0f);
            case ItemKind.Shotgun: return Quaternion.AngleAxis(32f, Vector3.forward) * Quaternion.Euler(0f, 90f, 0f); // 横向きで、斜めに掛ける
            case ItemKind.Ammo: return Quaternion.Euler(0f, 18f, 0f);
            default: return Quaternion.Euler(0f, 12f, 0f);
        }
    }

    private static Bounds RendererBounds(GameObject obj)
    {
        Renderer[] renderers = obj.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : new Bounds(obj.transform.position, Vector3.one * 0.2f);
        foreach (Renderer renderer in renderers) bounds.Encapsulate(renderer.bounds);
        return bounds;
    }

    // ───────── 手術モニター ─────────

    private static HospitalMonitor AddMonitor(Point at, int index, Transform root, TMP_FontAsset font)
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
        TextMeshProUGUI touch = Label(screen, "Touch", 930f, 814f, 500f, 90f, 72f, Color.white, "SCAN");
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
        return component;
    }

    // ───────── 検査台 ─────────

    private const float PadTop = 0.24f;     // 台の上の面の高さ（m。部屋のモデルと同じ）
    private const float PersonBase = 0.26f; // 見本の体の足元

    private static void AddStation(StationInfo at, HospitalMonitor monitor, Transform root)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        Shader hologram = Shader.Find("JackDead/Hologram");
        if (lit == null || unlit == null || hologram == null)
        {
            Debug.LogError(Tag + "検査台に使うシェーダーが見つかりません。");
            return;
        }

        Material Plain(string name, Shader shader, Color color)
        {
            Material material = Make($"{MaterialDir}/{name}.mat", shader);
            material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.05f);
            return material;
        }
        Material torso = Plain("PatientTorso", lit, new Color(0.46f, 0.2f, 0.12f));
        Material legs = Plain("PatientLeg", lit, new Color(0.18f, 0.26f, 0.45f));
        Material skin = Plain("PatientSkin", lit, new Color(0.8f, 0.67f, 0.54f));
        Material sleeve = Plain("PatientSleeve", lit, new Color(0.3f, 0.12f, 0.08f)); // 胴と見分けられるよう、腕は濃くする
        Material socket = Plain("PatientSocket", lit, new Color(0.04f, 0.02f, 0.02f));
        Material eye = Plain("PatientEye", unlit, new Color(1.6f, 1.1f, 0.25f));
        Material ringMaterial = Plain("ScanRing", unlit, new Color(0.3f, 1.8f, 0.85f));
        Material spark = Plain("ScanSpark", unlit, new Color(0.9f, 2.4f, 1.4f));
        Material ghost = Plain("ScanGhost", hologram, new Color(0.3f, 1.5f, 0.75f, 0.85f));
        ghost.SetFloat("_EdgeWidth", 0.14f);
        ghost.SetFloat("_EdgeBoost", 4f);
        ghost.SetFloat("_LineDepth", 0.22f);
        Material beamMaterial = Plain("ScanBeam", hologram, new Color(0.15f, 1f, 0.45f, 0.1f));
        beamMaterial.SetFloat("_Rim", 0.5f);
        beamMaterial.SetFloat("_LineCount", 6f);

        GameObject station = new GameObject("ScanStation");
        station.transform.SetParent(root, false);
        station.transform.SetPositionAndRotation(ToUnity(at.x, at.y, 0f), Quaternion.identity);
        station.transform.localScale = Vector3.one / root.lossyScale.x;

        Transform Group(Transform parent, string name, Vector3 position)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = position;
            return t;
        }
        Renderer Box(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            Object.DestroyImmediate(cube.GetComponent<Collider>());
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = center;
            cube.transform.localScale = size;
            Renderer renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }
        Renderer Shape(Transform parent, string name, Mesh mesh, Vector3 position, Material material)
        {
            Transform t = Group(parent, name, position);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = t.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        // ───── 体の見本（前は +Z。右の部位は +X） ─────
        Transform patient = Group(station.transform, "Patient", Vector3.zero);
        Transform ghosts = Group(station.transform, "Ghosts", Vector3.zero);
        Vector3 At(float x, float y, float z = 0f) => new Vector3(x, PersonBase + y, z);
        Box(patient, "Torso", At(0f, 1.3f), new Vector3(0.78f, 0.8f, 0.42f), torso);
        Box(patient, "Head", At(0f, 1.98f), new Vector3(0.5f, 0.52f, 0.46f), skin);
        Box(patient, "SocketR", At(0.12f, 2.02f, 0.231f), new Vector3(0.11f, 0.09f, 0.006f), socket);
        Box(patient, "SocketL", At(-0.12f, 2.02f, 0.231f), new Vector3(0.11f, 0.09f, 0.006f), socket);

        List<(BodyPart part, GameObject solid, GameObject ghost)> parts = new List<(BodyPart, GameObject, GameObject)>();
        void Limb(BodyPart part, Vector3 center, Vector3 size, Material material)
        {
            Renderer solid = Box(patient, part.ToString(), center, size, material);
            Renderer light = Box(ghosts, part + "Ghost", center, size * 1.03f, ghost);
            light.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            light.gameObject.SetActive(false);
            parts.Add((part, solid.gameObject, light.gameObject));
        }
        foreach (float side in new[] { 1f, -1f })
        {
            bool right = side > 0f;
            Limb(right ? BodyPart.RightArm : BodyPart.LeftArm, At(0.57f * side, 1.32f), new Vector3(0.2f, 0.76f, 0.26f), sleeve);
            Limb(right ? BodyPart.RightLeg : BodyPart.LeftLeg, At(0.2f * side, 0.45f), new Vector3(0.28f, 0.9f, 0.3f), legs);
            Limb(right ? BodyPart.RightEye : BodyPart.LeftEye, At(0.12f * side, 2.02f, 0.242f), new Vector3(0.09f, 0.07f, 0.02f), eye);
            Limb(right ? BodyPart.RightEar : BodyPart.LeftEar, At(0.29f * side, 1.99f), new Vector3(0.08f, 0.18f, 0.13f), skin);
        }

        // ───── 光の輪・光の柱・光の粒 ─────
        Mesh padMesh = SaveMesh(Ring("ScanPadRing", 1.02f, 1.14f, 0.012f));
        Mesh ceilingMesh = SaveMesh(Ring("ScanCeilingRing", 0.95f, 1.12f, 0.03f));
        Mesh sweepMesh = SaveMesh(Ring("ScanSweepRing", 0.9f, 0.99f, 0.05f));
        Mesh thinMesh = SaveMesh(Ring("ScanThinRing", 0.9f, 0.95f, 0.018f));
        Mesh beamMesh = SaveMesh(Tube("ScanBeamTube", 0.93f));

        Renderer padRing = Shape(station.transform, "PadRing", padMesh, new Vector3(0f, PadTop + 0.014f, 0f), ringMaterial);
        Renderer ceilingRing = Shape(station.transform, "CeilingRing", ceilingMesh, new Vector3(0f, 4.33f, 0f), ringMaterial);
        Transform sweep = Group(station.transform, "SweepRing", Vector3.zero);
        Shape(sweep, "Main", sweepMesh, Vector3.zero, ringMaterial);
        Shape(sweep, "Under", thinMesh, new Vector3(0f, -0.2f, 0f), ringMaterial);
        Shape(sweep, "Over", thinMesh, new Vector3(0f, 0.2f, 0f), ringMaterial);
        Transform beam = Group(station.transform, "Beam", Vector3.zero);
        Shape(beam, "Tube", beamMesh, Vector3.zero, beamMaterial);

        Light Point(string name, Vector3 position, Color color, float intensity, float range)
        {
            Light light = Group(station.transform, name, position).gameObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.gameObject.SetActive(false);
            return light;
        }
        Light sweepLight = Point("SweepLight", new Vector3(0f, 1f, 0.9f), new Color(0.15f, 1f, 0.45f), 2.6f, 4f);
        Light flashLight = Point("FlashLight", new Vector3(0f, 1.5f, 1.2f), new Color(0.75f, 1f, 0.85f), 9f, 7f);

        Transform sparkGroup = Group(station.transform, "Sparks", Vector3.zero);
        List<Transform> sparks = new List<Transform>();
        for (int i = 0; i < 40; i++)
        {
            float size = 0.045f + (i % 4) * 0.022f;
            Renderer piece = Box(sparkGroup, "Spark" + (i + 1), Vector3.zero, new Vector3(size, size * 0.5f, size * 0.5f), spark);
            piece.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            piece.gameObject.SetActive(false);
            sparks.Add(piece.transform);
        }

        // 演出を見る視点：入口側の右手前から
        Vector3 eyePosition = new Vector3(1.9f, 2.35f, 4.2f), aim = new Vector3(-0.15f, 1.45f, 0f);
        Transform view = Group(station.transform, "ViewPoint", eyePosition);
        view.localRotation = Quaternion.LookRotation(aim - eyePosition, Vector3.up);
        patient.gameObject.SetActive(false);

        ScanStation component = station.AddComponent<ScanStation>();
        SerializedObject serialized = new SerializedObject(component);
        BodyBetBuilder.Set(serialized, "monitor", monitor);
        BodyBetBuilder.Set(serialized, "viewPoint", view);
        BodyBetBuilder.Set(serialized, "patient", patient.gameObject);
        BodyBetBuilder.Set(serialized, "sweepRing", sweep);
        BodyBetBuilder.Set(serialized, "beam", beam);
        BodyBetBuilder.Set(serialized, "sweepLight", sweepLight);
        BodyBetBuilder.Set(serialized, "flashLight", flashLight);
        serialized.FindProperty("bodyBottom").floatValue = PersonBase;
        serialized.FindProperty("bodyTop").floatValue = PersonBase + 2.24f;
        SerializedProperty list = serialized.FindProperty("parts");
        list.arraySize = parts.Count;
        for (int i = 0; i < parts.Count; i++)
        {
            SerializedProperty element = list.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("part").enumValueIndex = (int)parts[i].part;
            element.FindPropertyRelative("solid").objectReferenceValue = parts[i].solid;
            element.FindPropertyRelative("ghost").objectReferenceValue = parts[i].ghost;
        }
        SerializedProperty rings = serialized.FindProperty("padRings");
        rings.arraySize = 2;
        rings.GetArrayElementAtIndex(0).objectReferenceValue = padRing;
        rings.GetArrayElementAtIndex(1).objectReferenceValue = ceilingRing;
        SerializedProperty sparkList = serialized.FindProperty("sparks");
        sparkList.arraySize = sparks.Count;
        for (int i = 0; i < sparks.Count; i++) sparkList.GetArrayElementAtIndex(i).objectReferenceValue = sparks[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject monitorObject = new SerializedObject(monitor);
        BodyBetBuilder.Set(monitorObject, "station", component);
        monitorObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>平たい輪（上・下・外側の面）</summary>
    private static Mesh Ring(string name, float inner, float outer, float thickness)
    {
        const int Segments = 40;
        List<Vector3> vertices = new List<Vector3>();
        List<int> triangles = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int n = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            triangles.AddRange(new[] { n, n + 1, n + 2, n, n + 2, n + 3 });
        }
        for (int i = 0; i < Segments; i++)
        {
            float a = Mathf.PI * 2f * i / Segments, b = Mathf.PI * 2f * (i + 1) / Segments;
            Vector3 u = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), v = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b));
            Vector3 up = Vector3.up * (thickness * 0.5f);
            Quad(u * inner + up, v * inner + up, v * outer + up, u * outer + up);     // 上
            Quad(u * inner - up, u * outer - up, v * outer - up, v * inner - up);     // 下
            Quad(u * outer - up, u * outer + up, v * outer + up, v * outer - up);     // 外
            Quad(u * inner - up, v * inner - up, v * inner + up, u * inner + up);     // 内
        }
        Mesh mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>ふたの無い筒（高さ 1。下の面が y=0）</summary>
    private static Mesh Tube(string name, float radius)
    {
        const int Segments = 32;
        Vector3[] vertices = new Vector3[(Segments + 1) * 2];
        Vector3[] normals = new Vector3[vertices.Length];
        int[] triangles = new int[Segments * 6];
        for (int i = 0; i <= Segments; i++)
        {
            float a = Mathf.PI * 2f * i / Segments;
            Vector3 n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            vertices[i * 2] = n * radius;
            vertices[i * 2 + 1] = n * radius + Vector3.up;
            normals[i * 2] = normals[i * 2 + 1] = n;
            if (i == Segments) continue;
            int k = i * 2;
            int[] quad = { k, k + 1, k + 3, k, k + 3, k + 2 };
            quad.CopyTo(triangles, i * 6);
        }
        Mesh mesh = new Mesh { name = name, vertices = vertices, normals = normals, triangles = triangles };
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>メッシュをアセットとして保存する。すでにあれば、参照が切れないように中身だけ入れ替える</summary>
    private static Mesh SaveMesh(Mesh mesh)
    {
        EnsureFolder(Root + "/Generated");
        string path = $"{Root}/Generated/{mesh.name}.asset";
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
        EditorUtility.CopySerialized(mesh, existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(mesh);
        return existing;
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
