using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 敵が倒れたときに落とす物（ティア1〜3の玉）のアイテムを作り、ゲームシーンの MapGenerator に
/// EnemyDirector（敵の出入り）を付けて割り当てる。足りないときだけ、スクリプト再読込のあとに自動で行う
/// （作ったあとに直した数値・見た目は残る）。作り直すときは メニュー JackDead/Game/敵の落とし物を作成。
/// いまの玉の見た目は仮のもの。
/// </summary>
[InitializeOnLoad]
public static class EnemyDropBuilder
{
    private const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    private const string DataFolder = "Assets/Data/Enemy";
    private const string PrefabFolder = "Assets/Prefabs/Enemy";

    private static readonly string[] Names = { "オーブ（小）", "オーブ（中）", "オーブ（大）" };
    private static readonly int[] Amounts = { 250, 400, 650 };       // レベル1の基準の価格（金額の幅は EnemyDirector）
    private static readonly float[] Weights = { 1.5f, 3f, 5f };
    private static readonly float[] Sizes = { 0.28f, 0.38f, 0.5f };
    private static readonly Color[] Colors =
    {
        new Color(0.35f, 1f, 0.55f), new Color(0.4f, 0.6f, 1f), new Color(1f, 0.35f, 0.3f),
    };

    static EnemyDropBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Game/敵の落とし物を作成")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (LayerMask.NameToLayer("Items") < 0) return;

        ItemDataAsset[] items = new ItemDataAsset[Names.Length];
        for (int i = 0; i < Names.Length; i++) items[i] = BuildItem(i, force);
        AssetDatabase.SaveAssets();

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) == null) return;
        Scene scene = EditorSceneManager.GetSceneByPath(GameScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            Debug.LogWarning($"[EnemyDropBuilder] {scene.name} に未保存の変更があります。保存してから、メニュー JackDead/Game/敵の落とし物を作成 を実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Additive);

        try
        {
            if (!Assign(scene, items, force)) return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[EnemyDropBuilder] {scene.name} の MapGenerator に、敵の出入りと落とし物を割り当てました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static bool Assign(Scene scene, ItemDataAsset[] items, bool force)
    {
        MapGenerator map = null;
        foreach (GameObject root in scene.GetRootGameObjects())
            if (map == null) map = root.GetComponentInChildren<MapGenerator>(true);
        if (map == null) return false;

        bool changed = false;
        EnemyDirector director = map.GetComponent<EnemyDirector>();
        if (director == null)
        {
            director = map.gameObject.AddComponent<EnemyDirector>();
            changed = true;
        }
        for (int i = 0; i < items.Length && i < director.drops.Length; i++)
        {
            if (director.drops[i].item != null && !force) continue;
            director.drops[i].item = items[i];
            changed = true;
        }
        if (changed) EditorUtility.SetDirty(director);
        return changed;
    }

    /// <summary>玉1種類ぶんの、アイコン・材質・プレハブ・アイテムのデータ</summary>
    private static ItemDataAsset BuildItem(int index, bool force)
    {
        EnsureFolder("Assets/Data", "Enemy");
        EnsureFolder("Assets", "Effects");
        string dataPath = $"{DataFolder}/Orb_Tier{index + 1}.asset";
        ItemDataAsset data = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(dataPath);
        if (data != null && data.ItemPrefab != null && !force) return data;

        Color color = Colors[index];
        Sprite icon = BuildIcon($"Assets/Textures/EnemyOrb{index + 1}.png", color, 0.7f + 0.15f * index);

        string materialPath = $"Assets/Effects/EnemyOrb{index + 1}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            Material unlit = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/RuntimeUnlit.mat");
            material = new Material(unlit) { name = $"EnemyOrb{index + 1}" };
            material.color = new Color(color.r * 1.7f, color.g * 1.7f, color.b * 1.7f, 1f); // 1 を超える明るさで、ぼんやり光って見える
            AssetDatabase.CreateAsset(material, materialPath);
        }

        if (data == null)
        {
            data = ScriptableObject.CreateInstance<ItemDataAsset>();
            AssetDatabase.CreateAsset(data, dataPath);
        }

        GameObject orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        orb.name = $"EnemyOrb{index + 1}";
        orb.layer = LayerMask.NameToLayer("Items");
        orb.transform.localScale = Vector3.one * Sizes[index];
        orb.GetComponent<Renderer>().sharedMaterial = material;
        Rigidbody body = orb.AddComponent<Rigidbody>();
        body.mass = Weights[index];
        body.angularDamping = 1.5f; // 転がり続けないように
        Light glow = orb.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = color;
        glow.range = 2f + index * 0.5f;
        glow.intensity = 1.2f;
        glow.shadows = LightShadows.None;
        SerializedObject item = new SerializedObject(orb.AddComponent<Item>());
        item.FindProperty("itemData").objectReferenceValue = data;
        item.ApplyModifiedPropertiesWithoutUndo();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(orb, $"{PrefabFolder}/EnemyOrb{index + 1}.prefab");
        Object.DestroyImmediate(orb);

        SerializedObject serialized = new SerializedObject(data);
        serialized.FindProperty("amount").intValue = Amounts[index];
        serialized.FindProperty("itemName").stringValue = Names[index];
        serialized.FindProperty("itemIcon").objectReferenceValue = icon;
        serialized.FindProperty("itemWeight").floatValue = Weights[index];
        serialized.FindProperty("itemPrefab").objectReferenceValue = prefab;
        serialized.FindProperty("fragility").floatValue = 0.8f;
        serialized.FindProperty("requiredHoldTime").floatValue = 0.8f;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(data);
        return data;
    }

    /// <summary>光る玉の絵（持ち物欄のアイコン）</summary>
    private static Sprite BuildIcon(string path, Color color, float size)
    {
        const int Pixels = 128;
        Texture2D texture = new Texture2D(Pixels, Pixels, TextureFormat.RGBA32, false);
        float radius = Pixels * 0.4f * size;
        Vector2 center = new Vector2(Pixels * 0.5f, Pixels * 0.5f);
        for (int y = 0; y < Pixels; y++)
        {
            for (int x = 0; x < Pixels; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Vector2.Distance(p, center);
                float body = Mathf.Clamp01(radius - d + 0.5f);
                float shine = Mathf.Clamp01(1f - Vector2.Distance(p, center + new Vector2(-radius * 0.32f, radius * 0.34f)) / (radius * 0.75f));
                float edge = Mathf.Clamp01(d / radius);
                Color c = Color.Lerp(Color.Lerp(color, color * 0.55f, edge * edge), Color.white, shine * shine);
                c.a = body;
                // 玉のまわりの、うすい光
                float halo = Mathf.Clamp01(1f - (d - radius) / (radius * 0.45f)) * 0.45f * (1f - body);
                texture.SetPixel(x, y, body > 0f ? c : new Color(color.r, color.g, color.b, halo * halo * 2f));
            }
        }
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
    }
}
