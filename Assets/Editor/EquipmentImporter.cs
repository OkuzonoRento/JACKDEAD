using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 病院のショップで売る装備を取り込む。
/// Assets/Models/Equipment の FBX・アイコン・equipment.json（作るのは Docs/MapPrototype/Hospital/build_items.py）から、
/// マテリアル・プレハブ・ItemDataAsset を作る。スタンガンは、スクラップのモデルとアイコンを使う。
/// SampleScene の MapGenerator では、equipmentList に登録し、スクラップの出現からスタンガンを外す。
/// まだ作っていなければ、スクリプトの読み込み時に自動で一度だけ実行する。作り直すときはメニューから。
/// 値段・重さ・効き目は、ItemDataAsset を最初に作るときだけ入れる（作り直しても、インスペクターで直した値は残る）。
/// </summary>
[InitializeOnLoad]
public static class EquipmentImporter
{
    private const string Root = "Assets/Models/Equipment";
    private const string JsonPath = Root + "/equipment.json";
    private const string MaterialDir = Root + "/Materials";
    private const string PrefabDir = "Assets/Prefabs/Equipment";
    private const string DataDir = "Assets/Data/Equipment";
    private const string StunGunSource = "Assets/Data/Scrap/Scrap_StunGun.asset";
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string Tag = "[EquipmentImporter] ";

    private const float HoldTime = 0.5f;  // 拾うのに押し続ける時間（秒）
    private const int StunGunPrice = 450; // レベル1の基準の値段

    /// <summary>ショップに並べる順（自販機の順）</summary>
    public static readonly string[] Order = { "Medkit", "Sedative", "EnergyDrink", "Radio", "StunGun", "Shotgun", "Ammo" };

    public static string DataPath(string id) => $"{DataDir}/Equip_{id}.asset";

    [System.Serializable]
    private class EquipmentList
    {
        public ItemInfo[] items;
        public MaterialInfo[] materials;
    }

    [System.Serializable]
    private class ItemInfo
    {
        public string id, displayName;
        public int price, kind, capacity;
        public float weight, power;
    }

    [System.Serializable]
    private class MaterialInfo
    {
        public string name;
        public float r, g, b, glow;
    }

    static EquipmentImporter()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Item/装備を取り込む（作り直す）")]
    private static void RunFromMenu() { Run(true); }

    /// <summary>装備を使う取り込み（病院の部屋）の前にも呼ぶ。作成済みなら何もしない</summary>
    public static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(JsonPath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Run(force);
            return;
        }

        // 作成済みなら、自動では何もしない（手で変えた内容を上書きしない）
        if (!force && AllReady()) return;

        AssetDatabase.Refresh();
        EquipmentList list = JsonUtility.FromJson<EquipmentList>(File.ReadAllText(JsonPath));
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        int itemsLayer = LayerMask.NameToLayer("Items");
        ItemDataAsset stunSource = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(StunGunSource);
        if (list == null || list.items == null || shader == null || itemsLayer < 0)
        {
            Debug.LogError(Tag + "equipment.json・URP の Lit シェーダー・Items レイヤーのどれかがありません。");
            return;
        }
        if (stunSource == null || stunSource.ItemPrefab == null)
        {
            Debug.LogWarning(Tag + "スタンガンの元（スクラップ）がありません。メニュー JackDead/Item/スクラップを取り込む を先に実行してください。");
            return;
        }

        EnsureFolder(MaterialDir);
        EnsureFolder(PrefabDir);
        EnsureFolder(DataDir);
        Dictionary<string, Material> materials = BuildMaterials(list.materials, shader);

        Dictionary<string, ItemDataAsset> built = new Dictionary<string, ItemDataAsset>();
        foreach (ItemInfo info in list.items)
        {
            ItemDataAsset data = Build(info, materials, itemsLayer);
            if (data == null) return;
            built[info.id] = data;
        }
        built["StunGun"] = BuildStunGun(stunSource);

        AssetDatabase.SaveAssets();
        List<ItemDataAsset> ordered = new List<ItemDataAsset>();
        foreach (string id in Order)
            if (built.TryGetValue(id, out ItemDataAsset data)) ordered.Add(data);
        RegisterToScene(ordered, stunSource);
        Debug.Log(Tag + $"完了：装備 {ordered.Count} 種類を取り込みました。");
    }

    private static bool AllReady()
    {
        foreach (string id in Order)
        {
            ItemDataAsset data = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(DataPath(id));
            if (data == null || data.ItemPrefab == null) return false;
        }
        return true;
    }

    private static Dictionary<string, Material> BuildMaterials(MaterialInfo[] infos, Shader shader)
    {
        Dictionary<string, Material> result = new Dictionary<string, Material>();
        foreach (MaterialInfo info in infos)
        {
            string path = $"{MaterialDir}/{info.name}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            Color color = new Color(info.r, info.g, info.b);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.2f);
            material.SetFloat("_Metallic", 0f);
            if (info.glow > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                material.SetColor("_EmissionColor", color.linear * info.glow);
            }
            EditorUtility.SetDirty(material);
            result[info.name] = material;
        }
        return result;
    }

    private static ItemDataAsset LoadOrCreate(string path, out bool isNew)
    {
        ItemDataAsset data = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(path);
        isNew = data == null;
        if (isNew)
        {
            data = ScriptableObject.CreateInstance<ItemDataAsset>();
            AssetDatabase.CreateAsset(data, path);
        }
        return data;
    }

    private static ItemDataAsset Build(ItemInfo info, Dictionary<string, Material> materials, int itemsLayer)
    {
        string fbxPath = $"{Root}/fbx/Equip_{info.id}.fbx";
        ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError(Tag + $"FBX がありません: {fbxPath}");
            return null;
        }
        importer.globalScale = 1f;
        importer.useFileScale = true;
        importer.isReadable = true;
        importer.addCollider = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        foreach (KeyValuePair<string, Material> pair in materials)
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
        importer.SaveAndReimport();

        ItemDataAsset data = LoadOrCreate(DataPath(info.id), out bool isNew);
        SerializedObject serialized = new SerializedObject(data);
        if (isNew)
        {
            serialized.FindProperty("kind").enumValueIndex = info.kind;
            serialized.FindProperty("power").floatValue = info.power;
            serialized.FindProperty("amount").intValue = info.price;
            serialized.FindProperty("itemName").stringValue = info.displayName;
            serialized.FindProperty("itemWeight").floatValue = info.weight;
            serialized.FindProperty("requiredHoldTime").floatValue = HoldTime;
            serialized.FindProperty("capacity").intValue = info.capacity;
        }
        serialized.FindProperty("itemIcon").objectReferenceValue = LoadIcon($"{Root}/icons/Icon_{info.id}.png");
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // プレハブ：親に物としての部品を付け、モデルは子にする（モデルの向き・大きさは、取り込んだまま）
        GameObject root = new GameObject("Equip_" + info.id);
        try
        {
            root.layer = itemsLayer;
            GameObject model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath), root.transform);
            model.name = "Model";
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = itemsLayer;
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                MeshCollider collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                collider.convex = true;
            }

            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = Mathf.Max(0.1f, info.weight);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            SetItem(root.AddComponent<Item>(), data);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Equip_{info.id}.prefab");

            serialized.Update();
            serialized.FindProperty("itemPrefab").objectReferenceValue = prefab;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        EditorUtility.SetDirty(data);
        return data;
    }

    // スタンガン：見た目と効き目（しびれる時間）は、スクラップのものを引き継ぐ
    private static ItemDataAsset BuildStunGun(ItemDataAsset source)
    {
        ItemDataAsset data = LoadOrCreate(DataPath("StunGun"), out bool isNew);
        SerializedObject serialized = new SerializedObject(data);
        if (isNew)
        {
            serialized.FindProperty("kind").enumValueIndex = (int)ItemKind.StunGun;
            serialized.FindProperty("amount").intValue = StunGunPrice;
            serialized.FindProperty("itemName").stringValue = source.ItemName;
            serialized.FindProperty("itemWeight").floatValue = source.ItemWeight;
            serialized.FindProperty("requiredHoldTime").floatValue = HoldTime;
            serialized.FindProperty("playerStunSeconds").floatValue = source.PlayerStunSeconds;
            serialized.FindProperty("enemyStunSeconds").floatValue = source.EnemyStunSeconds;
        }
        serialized.FindProperty("itemIcon").objectReferenceValue = source.ItemIcon;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        GameObject root = Object.Instantiate(source.ItemPrefab);
        try
        {
            root.name = "Equip_StunGun";
            Item item = root.GetComponent<Item>();
            if (item == null) item = root.AddComponent<Item>();
            SetItem(item, data);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/Equip_StunGun.prefab");

            serialized.Update();
            serialized.FindProperty("itemPrefab").objectReferenceValue = prefab;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        EditorUtility.SetDirty(data);
        return data;
    }

    private static void SetItem(Item item, ItemDataAsset data)
    {
        SerializedObject serialized = new SerializedObject(item);
        serialized.FindProperty("itemData").objectReferenceValue = data;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static Sprite LoadIcon(string path)
    {
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning(Tag + $"アイコンがありません: {path}");
            return null;
        }

        if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static void RegisterToScene(List<ItemDataAsset> equipment, ItemDataAsset stunScrap)
    {
        Scene scene = EditorSceneManager.GetSceneByPath(ScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        bool wasDirty = scene.isDirty;

        try
        {
            MapGenerator generator = null;
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                generator = rootObject.GetComponentInChildren<MapGenerator>(true);
                if (generator != null) break;
            }
            if (generator == null)
            {
                Debug.LogError(Tag + "SampleScene に MapGenerator が見つかりません。");
                return;
            }

            SerializedObject serialized = new SerializedObject(generator);
            SerializedProperty list = serialized.FindProperty("equipmentList");
            list.arraySize = equipment.Count;
            for (int i = 0; i < equipment.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = equipment[i];

            SerializedProperty scraps = serialized.FindProperty("scrapDataList");
            for (int i = scraps.arraySize - 1; i >= 0; i--)
            {
                if (scraps.GetArrayElementAtIndex(i).objectReferenceValue != stunScrap) continue;
                scraps.GetArrayElementAtIndex(i).objectReferenceValue = null;
                scraps.DeleteArrayElementAtIndex(i);
            }
            if (!serialized.ApplyModifiedPropertiesWithoutUndo()) return;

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
