using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// トラック（Truck.prefab）を組み立てる。車内と後ろの入口の形は Truck.blend、玄関前の通路は approach.json。
/// ・Truck.blend の TruckMesh（見た目）・Lever（出発レバー）・TruckCollision（当たり判定）を使い、材質 TruckE_* を作って付ける
/// ・掲示板の文字を奥の壁の画面に合わせて置き直し、「Design」の下に札の文字・車内の明かり・蒸気を作る
/// ・出発レバーが引くと動くように、レバーの下に軸と見た目を作る
/// ・玄関前の通路を「Approach」、見えない当たり判定を「Seal」として足す。元のつなぎ部分（Plane）は非表示
/// まだ作っていなければ、スクリプトの読み込み時に自動で一度だけ実行する。作り直すときはメニューから（手で変えた配置は上書きする）。
/// 形とテクスチャは Docs/MapPrototype/Truck/build_truck_interior.py、通路は同じ場所の build_truck.py で作る。
/// 作り直す前のトラックの控えは Docs/MapPrototype/Truck/backup。
/// </summary>
[InitializeOnLoad]
public static class TruckEntranceImporter
{
    private const string Root = "Assets/Models/TruckEntrance";
    private const string TextureDir = Root + "/textures";
    private const string MaterialDir = Root + "/Materials";
    private const string MeshDir = Root + "/Generated";
    private const string JsonPath = Root + "/approach.json";
    private const string SteamShaderName = "JackDead/TruckSteam";
    private const string RyokanTextureDir = "Assets/Models/Map/Ryokan/textures";
    private const string RyokanMaterialDir = "Assets/Models/Map/Ryokan/Materials";
    private const string PrefabPath = "Assets/Prefabs/Truck.prefab";
    private const string BlendPath = "Assets/Models/Truck.blend";
    private const string ApproachName = "Approach";
    private const string DesignName = "Design";
    private const string SealName = "Seal";
    private const string CollisionName = "TruckCollision";
    private const string PivotName = "HandlePivot";
    private const string Tag = "[TruckEntranceImporter] ";

    // 出発レバーの回る軸の位置（m）。build_truck_interior.py の LEVER_BASE と同じ
    private static readonly Vector3 LeverBase = new Vector3(9.9f, 1.68f, -1.71f);
    private const float ValueWidth = 1.22f;  // 掲示板の金額の幅（m）。大きさ 3 で、いちばん長い形（$99999K など）まで収まる
    private const float LevelWidth = 0.55f;  // レベルの文字が見える幅（m）。大きさ 3 で3桁が収まる。札の画面は build_truck_interior.py
    private const string ClipMaterialName = "TruckE_LevelText";
    // 照準が合う球の中心と半径（m）。引く前のつまみ（高さ2.16）と、引き切ったつまみ（高さ約1.36）の両方が入る
    private static readonly Vector3 LeverAimCenter = new Vector3(9.44f, 1.78f, -1.71f);
    private const float LeverAimRadius = 0.55f;

    // 車内の金網つき電球の位置（奥行き m）。build_truck_interior.py の LAMPS と同じ
    private static readonly float[] LampX = { 2.6f, 5.2f, 7.95f };

    // 通路のデータに入っている、これより奥（X が大きい）の部品と明かりは使わない（前の荷台の裸電球）
    private const float OldBulbX = 0.5f;

    [System.Serializable]
    private class ApproachData { public MeshData[] meshes; public LightData[] lights; }

    [System.Serializable]
    private class MeshData { public string name; public PartData[] parts; }

    [System.Serializable]
    private class PartData { public string material; public float[] vertices; public float[] uvs; public int[] triangles; }

    [System.Serializable]
    private class LightData { public float x, y, z, intensity, range; } // 位置はトラックの中の座標（m）

    static TruckEntranceImporter()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Map/トラックと玄関前の通路を作り直す")]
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

        // 作成済みなら、自動では何もしない（手で変えた内容を上書きしない）
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (asset == null) return;
        if (!force && asset.transform.Find(ApproachName) != null && asset.transform.Find(DesignName) != null &&
            asset.transform.Find(SealName) != null) return;

        AssetDatabase.Refresh();
        PrepareNormalMaps();
        ApproachData data = JsonUtility.FromJson<ApproachData>(File.ReadAllText(JsonPath));
        if (data == null || data.meshes == null || data.meshes.Length == 0)
        {
            Debug.LogError(Tag + "approach.json を読めませんでした。");
            return;
        }

        Dictionary<string, Material> materials = BuildApproachMaterials(data);
        if (materials == null) return;

        EnsureFolder(MeshDir);
        GameObject truck = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            if (!ApplyModel(truck.transform)) return;
            if (!BuildApproach(truck.transform, data, materials)) return;
            if (!BuildDesign(truck.transform)) return;
            if (!BuildLever(truck.transform)) return;
            BuildSeal(truck.transform);
            PrefabUtility.SaveAsPrefabAsset(truck, PrefabPath);
            RemoveUnusedMaterials(truck.transform);
            AssetDatabase.SaveAssets();
            Debug.Log(Tag + "完了：トラックの車内と後ろの入口、玄関前の通路を作りました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(truck);
        }
    }

    // ───────── マテリアル ─────────

    private static Shader LitShader()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) Debug.LogError(Tag + "URP の Lit シェーダーが見つかりません。");
        return shader;
    }

    private static Material LoadOrCreate(string name, Shader shader)
    {
        EnsureFolder(MaterialDir);
        string path = $"{MaterialDir}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        return material;
    }

    private static Dictionary<string, Material> BuildApproachMaterials(ApproachData data)
    {
        Shader shader = LitShader();
        if (shader == null) return null;

        Dictionary<string, Material> result = new Dictionary<string, Material>();
        foreach (string name in data.meshes.Where(m => m.name == "Approach_Visual").SelectMany(m => m.parts).Select(p => p.material).Distinct())
        {
            // 旅館マップと同じ素材は、旅館マップのマテリアルをそのまま使う
            if (name.StartsWith("Ryokan_"))
            {
                Material shared = AssetDatabase.LoadAssetAtPath<Material>($"{RyokanMaterialDir}/{name}.mat");
                if (shared == null)
                {
                    Debug.LogError(Tag + $"旅館マップのマテリアルがありません: {name}（先に「旅館マップを取り込む」を実行してください。テクスチャは {RyokanTextureDir}）");
                    return null;
                }
                result[name] = shared;
                continue;
            }

            // 通路の材質は、作ってあればそのまま使う（手で変えた見た目を保つ）
            Material material = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/{name}.mat");
            if (material == null)
            {
                Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureDir}/{name}.png");
                if (texture == null)
                {
                    Debug.LogError(Tag + $"テクスチャがありません: {name}.png");
                    return null;
                }
                material = LoadOrCreate(name, shader);
                Setup(material, texture, 0f, 0f, name == "Entrance_Lantern" ? new Color(1.4f, 1.0f, 0.6f) : Color.black);
            }
            result[name] = material;
        }
        return result;
    }

    private static void Setup(Material material, Texture2D texture, float smoothness, float metallic, Color emission)
    {
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        if (emission != Color.black)
        {
            material.EnableKeyword("_EMISSION");
            material.SetTexture("_EmissionMap", texture);
            material.SetColor("_EmissionColor", emission);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else
        {
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
        }
        EditorUtility.SetDirty(material);
    }

    /// <summary>車内の材質。つやと、自分で光る強さを名前で決める</summary>
    private static Material TruckMaterial(string name)
    {
        Shader shader = LitShader();
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureDir}/{name}.png");
        if (shader == null || texture == null)
        {
            Debug.LogError(Tag + $"テクスチャがありません: {name}.png（build_truck_interior.py で作ります）");
            return null;
        }

        float smooth = 0.25f, metal = 0.1f, glow = 0f;
        switch (name.Substring("TruckE_".Length))
        {
            case "Wall": case "EndWall": smooth = 0.24f; metal = 0.15f; break;
            case "Roof": smooth = 0.18f; break;
            case "Floor": smooth = 0.32f; metal = 0.2f; break;
            case "Steel": case "Rail": case "Shutter": case "Duct": case "Rim": smooth = 0.42f; metal = 0.25f; break;
            case "DarkSteel": case "Frame": smooth = 0.34f; metal = 0.2f; break;
            case "Dark": smooth = 0.15f; metal = 0f; break;
            case "Rubber": smooth = 0.12f; metal = 0f; break;
            case "Glass": smooth = 0.08f; metal = 0f; break; // つやがあると、明かりが丸く映り込む
            case "Keys": smooth = 0.3f; break;
            case "Rust": case "Yellow": case "Green": smooth = 0.38f; metal = 0.15f; break;
            case "Copper": smooth = 0.5f; metal = 0.35f; break;
            case "Brass": smooth = 0.55f; metal = 0.4f; break;
            case "Red": smooth = 0.45f; break;
            case "Strap": smooth = 0.1f; metal = 0f; break;
            case "Screen": smooth = 0.06f; metal = 0f; glow = 0.2f; break;
            case "TermScreen": smooth = 0.5f; metal = 0f; glow = 1.4f; break;
            case "Gauge": smooth = 0.45f; metal = 0f; glow = 0.16f; break;
            case "Glow": metal = 0f; glow = 2.8f; break;
            case "LampRed": case "LampAmber": case "LampGreen": smooth = 0.6f; metal = 0f; glow = 1.9f; break;
            case "Plate": metal = 0f; glow = 0.18f; break;
        }

        Material material = LoadOrCreate(name, shader);
        Setup(material, texture, smooth, metal, glow > 0f ? new Color(glow, glow, glow, 1f) : Color.black);

        // 波板や鋲などの凹凸は、ノーマルマップがある材質だけ
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TextureDir}/{name}_n.png");
        material.SetTexture("_BumpMap", normal);
        material.SetFloat("_BumpScale", 1f);
        if (normal != null) material.EnableKeyword("_NORMALMAP");
        else material.DisableKeyword("_NORMALMAP");
        return material;
    }

    /// <summary>ノーマルマップの画像（*_n.png）を、ノーマルマップとして読み込むようにする</summary>
    private static void PrepareNormalMaps()
    {
        foreach (string file in Directory.GetFiles(TextureDir, "TruckE_*_n.png"))
        {
            TextureImporter importer = AssetImporter.GetAtPath(file.Replace('\\', '/')) as TextureImporter;
            if (importer == null || importer.textureType == TextureImporterType.NormalMap) continue;
            importer.textureType = TextureImporterType.NormalMap;
            importer.SaveAndReimport();
        }
    }

    /// <summary>使わなくなった車内の材質を消す</summary>
    private static void RemoveUnusedMaterials(Transform root)
    {
        HashSet<string> used = new HashSet<string>(root.GetComponentsInChildren<Renderer>(true)
            .SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.name));
        foreach (string file in Directory.GetFiles(MaterialDir, "TruckE_*.mat"))
        {
            if (!used.Contains(Path.GetFileNameWithoutExtension(file))) AssetDatabase.DeleteAsset(file.Replace('\\', '/'));
        }
    }

    // ───────── トラックの形 ─────────

    private static Transform FindPart(Transform root, string name)
    {
        return root.Cast<Transform>().FirstOrDefault(t => t.name == name);
    }

    /// <summary>Truck.blend の形と材質を、プレハブの部品に付ける</summary>
    private static bool ApplyModel(Transform root)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(BlendPath);
        if (model == null)
        {
            Debug.LogError(Tag + "Truck.blend を読めません。");
            return false;
        }

        foreach (string partName in new[] { "TruckMesh", "Lever", CollisionName })
        {
            Transform target = FindPart(root, partName);
            Transform source = FindPart(model.transform, partName);
            MeshFilter filter = source != null ? source.GetComponent<MeshFilter>() : null;
            if (target == null || filter == null || filter.sharedMesh == null)
            {
                Debug.LogError(Tag + $"トラックの部品が見つかりません: {partName}（Truck.blend を build_truck_interior.py で作り直してください）");
                return false;
            }

            target.localPosition = source.localPosition;
            target.localRotation = source.localRotation;
            target.localScale = source.localScale;
            target.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;

            if (partName == CollisionName) continue;
            Material[] materials = source.GetComponent<MeshRenderer>().sharedMaterials
                .Select(m => m != null ? TruckMaterial(m.name) : null).ToArray();
            if (materials.Any(m => m == null)) return false;
            target.GetComponent<MeshRenderer>().sharedMaterials = materials;
        }

        // 当たり判定は、飾り（配管など）を省いた形にする。TruckCollision 自体は表示しない
        Transform body = FindPart(root, "TruckMesh");
        Transform collision = FindPart(root, CollisionName);
        MeshCollider collider = body.GetComponent<MeshCollider>();
        if (collider == null) collider = body.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = collision.GetComponent<MeshFilter>().sharedMesh;
        collision.gameObject.SetActive(false);
        return true;
    }

    // ───────── 文字・明かり・蒸気 ─────────

    private static readonly Color LabelColor = new Color(1f, 0.64f, 0.14f, 1f);
    private static readonly Color ValueColor = new Color(1f, 0.82f, 0.36f, 1f);

    private static bool BuildDesign(Transform root)
    {
        Dictionary<string, TextMeshPro> texts = root.GetComponentsInChildren<TextMeshPro>(true)
            .Where(t => t.transform.parent == root).ToDictionary(t => t.name);
        string[] needed = { "Quota", "QuotaText", "Income", "IncomeText", "Remaining", "RemainingText", "Text (TMP)", "MapLevel" };
        string missing = string.Join(", ", needed.Where(n => !texts.ContainsKey(n)));
        if (missing.Length > 0)
        {
            Debug.LogError(Tag + "掲示板の文字が見つかりません: " + missing);
            return false;
        }

        // 掲示板：奥の壁の画面に、3行で並べる（左に名前、右に金額）。+Z が、入口から見て左
        const float X = 9.945f;
        Place(root, texts["Quota"], new Vector3(X, 2.1f, 1.14f), 1.15f, 2.35f, LabelColor, TextAlignmentOptions.Center);
        Place(root, texts["Income"], new Vector3(X, 1.74f, 1.14f), 1.15f, 2.35f, LabelColor, TextAlignmentOptions.Center);
        Place(root, texts["Remaining"], new Vector3(X, 1.38f, 1.14f), 1.15f, 2.35f, LabelColor, TextAlignmentOptions.Center);
        Place(root, texts["Text (TMP)"], new Vector3(X, 1.36f, 0.46f), 0.3f, 1.3f, LabelColor, TextAlignmentOptions.Center);
        // 項目名は、言語の設定に合わせて切り替える
        Localize(texts["Quota"], "本日のノルマ", "QUOTA");
        Localize(texts["Income"], "本日の収入", "INCOME");
        Localize(texts["Remaining"], "残り返済額", "DEBT LEFT");
        Localize(texts["Text (TMP)"], "あと", " "); // 英語では使わない（空文字は反映されないので、空白）
        foreach (string name in new[] { "Quota", "Income", "Remaining" }) ShrinkToFit(texts[name], 1.15f, 2.35f);

        // 金額とレベルは、文字の大きさを変えない。金額は、桁が多くなると「$ 1.2 M」の形になる（DisplayTextManager）
        foreach ((string name, float y) in new[] { ("QuotaText", 2.1f), ("IncomeText", 1.74f), ("RemainingText", 1.38f) })
            Place(root, texts[name], new Vector3(X, y, -0.28f), ValueWidth, 3f, ValueColor, TextAlignmentOptions.Center);

        // レベルは中央にそろえ、枠より長いとき（4桁から）は左右を同じだけ切る
        Place(root, texts["MapLevel"], new Vector3(9.905f, 2.96f, -1.71f), LevelWidth, 3f, ValueColor, TextAlignmentOptions.Center);
        if (!ClipToRect(texts["MapLevel"])) return false;

        Transform old = root.Find(DesignName);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        Transform design = new GameObject(DesignName).transform;
        design.SetParent(root, false);
        design.localScale = Vector3.one / root.localScale.x; // この下は、1 = 1m

        TextMeshPro template = texts["QuotaText"];
        Label(root, design, template, "LeverLabel", "出発", "DEPART", new Vector3(9.845f, 1.07f, -1.71f), 1.0f, 2.4f, new Color(1f, 0.84f, 0.2f));
        Label(root, design, template, "RearPlate", "JD 7-77", "JD 7-77", new Vector3(-0.462f, 1.77f, -2.79f), 0.4f, 0.9f, new Color(0.07f, 0.16f, 0.1f));

        BuildLights(design);
        return BuildSteam(design);
    }

    /// <summary>文字を、トラックの中の位置（m）に、入口の方へ向けて置く</summary>
    private static void Place(Transform root, TextMeshPro text, Vector3 metres, float width, float size, Color color, TextAlignmentOptions alignment)
    {
        RectTransform rt = text.rectTransform;
        rt.position = root.TransformPoint(metres / root.localScale.x);
        rt.rotation = root.rotation * Quaternion.Euler(0f, 90f, 0f);
        rt.sizeDelta = new Vector2(width, 0.34f);
        text.enableAutoSizing = false;
        text.fontSize = size;
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        EditorUtility.SetDirty(text);
    }

    /// <summary>枠の幅に収まらないときだけ、文字を小さくする</summary>
    private static void ShrinkToFit(TextMeshPro text, float width, float size)
    {
        text.rectTransform.sizeDelta = new Vector2(width, 0.6f); // 高さで小さくならないよう、余裕を持たせる
        text.fontSizeMax = size;
        text.fontSizeMin = 0.8f;
        text.enableAutoSizing = true;
        EditorUtility.SetDirty(text);
    }

    /// <summary>文字の枠からはみ出した部分を、描かないようにする（フォントの材質を写して、切り抜く範囲を指定する）</summary>
    private static bool ClipToRect(TextMeshPro text)
    {
        Material source = text.font != null ? text.font.material : null;
        if (source == null || !source.HasProperty("_ClipRect"))
        {
            Debug.LogError(Tag + "レベルの文字を切り抜けるフォントの材質がありません。");
            return false;
        }

        EnsureFolder(MaterialDir);
        string path = $"{MaterialDir}/{ClipMaterialName}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool isNew = material == null;
        if (isNew) material = new Material(source);
        else
        {
            material.shader = source.shader;
            material.CopyPropertiesFromMaterial(source);
        }
        material.name = ClipMaterialName;

        // 範囲の指定は、アセットにする前に済ませて、すぐ保存する（後から変えると、保存の前の読み直しで失われる）
        Vector2 half = text.rectTransform.sizeDelta * 0.5f;
        material.EnableKeyword("UNITY_UI_CLIP_RECT");
        material.SetVector("_ClipRect", new Vector4(-half.x, -half.y, half.x, half.y));
        if (isNew) AssetDatabase.CreateAsset(material, path);
        else EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
        text.fontSharedMaterial = material;
        return true;
    }

    /// <summary>言語の設定で切り替わる文字にする</summary>
    private static void Localize(TextMeshPro text, string japanese, string english)
    {
        LocalizedText localized = text.GetComponent<LocalizedText>();
        if (localized == null) localized = text.gameObject.AddComponent<LocalizedText>();
        localized.japanese = japanese;
        localized.english = english;
        text.text = japanese;
        EditorUtility.SetDirty(localized);
    }

    private static void Label(Transform root, Transform parent, TextMeshPro template, string name, string japanese, string english,
        Vector3 metres, float width, float size, Color color)
    {
        TextMeshPro text = Object.Instantiate(template.gameObject, parent).GetComponent<TextMeshPro>();
        text.name = name;
        text.rectTransform.localScale = Vector3.one;
        text.text = japanese;
        Place(root, text, metres, width, size, color, TextAlignmentOptions.Center);
        if (japanese == english) return;
        LocalizedText localized = text.gameObject.AddComponent<LocalizedText>();
        localized.japanese = japanese;
        localized.english = english;
    }

    private static void BuildLights(Transform design)
    {
        Transform holder = new GameObject("Lights").transform;
        holder.SetParent(design, false);

        void Add(string name, Vector3 position, Color color, float intensity, float range)
        {
            Light light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(holder, false);
            light.transform.localPosition = position;
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
        }

        Color warm = new Color(1f, 0.76f, 0.47f);
        for (int i = 0; i < LampX.Length; i++) Add($"Lamp_{i + 1}", new Vector3(LampX[i], 3.72f, 0f), warm, 3.2f, 6.5f);
        Add("BoardFill", new Vector3(8.5f, 2.7f, 0.3f), warm, 1.1f, 3.2f);
        Add("Terminal", new Vector3(6.85f, 1.55f, -1.9f), new Color(1f, 0.6f, 0.14f), 0.9f, 2.2f);
        Add("Lever", new Vector3(9.25f, 2.15f, -1.7f), new Color(1f, 0.22f, 0.16f), 0.7f, 1.6f);
        foreach (int s in new[] { -1, 1 })
            Add(s < 0 ? "TailRight" : "TailLeft", new Vector3(-0.85f, 1.0f, s * 2.7f), new Color(1f, 0.16f, 0.1f), 0.9f, 2.2f);
    }

    /// <summary>
    /// 出発レバーが引くと動くようにする。照準を合わせる当たり判定（Lever の球）は動かさず、
    /// 根元の軸（HandlePivot）の下に置いた見た目だけを回して、DepartureLever に渡す
    /// </summary>
    private static bool BuildLever(Transform root)
    {
        Transform lever = FindPart(root, "Lever");
        DepartureLever departure = lever != null ? lever.GetComponent<DepartureLever>() : null;
        if (departure == null)
        {
            Debug.LogError(Tag + "出発レバー（DepartureLever）が見つかりません。");
            return false;
        }

        Transform old = lever.Find(PivotName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        // 軸の向きはトラックにそろえる（ローカルの Z まわりに回すと、レバーが手前へ下がる）
        Transform pivot = new GameObject(PivotName).transform;
        pivot.SetParent(lever, false);
        pivot.SetPositionAndRotation(root.TransformPoint(LeverBase / root.localScale.x), root.rotation);

        GameObject handle = new GameObject("Handle");
        handle.layer = lever.gameObject.layer;
        handle.transform.SetPositionAndRotation(lever.position, lever.rotation);
        handle.transform.SetParent(pivot, true);
        handle.transform.localScale = Vector3.one;
        handle.AddComponent<MeshFilter>().sharedMesh = lever.GetComponent<MeshFilter>().sharedMesh;
        MeshRenderer renderer = lever.GetComponent<MeshRenderer>();
        handle.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        renderer.enabled = false;

        // 照準が合う球は、引く前から引き切った位置までを覆う（動くつまみを目で追っても、長押しが切れないように）
        SphereCollider area = lever.GetComponent<SphereCollider>();
        if (area == null) area = lever.gameObject.AddComponent<SphereCollider>();
        area.isTrigger = true;
        area.center = lever.InverseTransformPoint(root.TransformPoint(LeverAimCenter / root.localScale.x));
        area.radius = LeverAimRadius / Mathf.Abs(lever.lossyScale.x);

        SerializedObject serialized = new SerializedObject(departure);
        serialized.FindProperty("handle").objectReferenceValue = pivot;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    /// <summary>配管の継ぎ目から、うすい蒸気が漏れる</summary>
    private static bool BuildSteam(Transform design)
    {
        Shader shader = Shader.Find(SteamShaderName);
        if (shader == null)
        {
            Debug.LogError(Tag + "蒸気のシェーダーが見つかりません: " + SteamShaderName);
            return false;
        }
        Material material = LoadOrCreate("TruckE_Steam", shader);
        EditorUtility.SetDirty(material);

        Transform holder = new GameObject("Steam").transform;
        holder.SetParent(design, false);

        // 出る位置と、吹き出す向き（m）
        Add("Left", new Vector3(7.05f, 2.15f, 2.2f), new Vector3(-0.5f, 0.45f, -0.7f), 5f);
        Add("Right", new Vector3(8.45f, 2.9f, -2.2f), new Vector3(-0.5f, 0.4f, 0.7f), 4f);
        Add("Low", new Vector3(9.55f, 0.68f, -2.28f), new Vector3(-0.7f, 0.5f, 0.4f), 3f);
        return true;

        void Add(string name, Vector3 position, Vector3 direction, float rate)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(holder, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.LookRotation(direction.normalized);

            ParticleSystem system = go.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
            main.startColor = new Color(0.82f, 0.86f, 0.9f, 0.2f);
            main.gravityModifier = -0.02f;
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = rate;

            ParticleSystem.ShapeModule shape = system.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = 0.02f;

            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 3.2f));

            ParticleSystem.ColorOverLifetimeModule fade = system.colorOverLifetime;
            fade.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.18f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;

            ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    // ───────── 玄関前の通路 ─────────

    private static bool BuildApproach(Transform root, ApproachData data, Dictionary<string, Material> materials)
    {
        MeshData visual = data.meshes.FirstOrDefault(m => m.name == "Approach_Visual");
        MeshData collision = data.meshes.FirstOrDefault(m => m.name == "Approach_Collision");
        if (visual == null || collision == null)
        {
            Debug.LogError(Tag + "approach.json に通路のメッシュがありません。");
            return false;
        }

        // 元のつなぎ部分は、消さずに非表示にする
        Transform oldPlane = root.Find("Plane");
        if (oldPlane != null) oldPlane.gameObject.SetActive(false);
        else Debug.LogWarning(Tag + "元のつなぎ部分（Plane）が見つかりません。");

        Transform old = root.Find(ApproachName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        GameObject approach = new GameObject(ApproachName);
        approach.transform.SetParent(root, false);
        approach.transform.localScale = Vector3.one / root.localScale.x; // この下は、1 = 1m

        GameObject body = new GameObject("Visual");
        body.transform.SetParent(approach.transform, false);
        body.AddComponent<MeshFilter>().sharedMesh = SaveMesh(BuildPartsMesh(visual, true, OldBulbX));
        body.AddComponent<MeshRenderer>().sharedMaterials = visual.parts.Select(p => materials[p.material]).ToArray();

        // 当たり判定は、床・左右の壁・天井・トラック側の壁だけ（見えない。飾りには付けない）
        GameObject wall = new GameObject("Collision");
        wall.transform.SetParent(approach.transform, false);
        wall.AddComponent<MeshCollider>().sharedMesh = SaveMesh(BuildPartsMesh(collision, false, float.MaxValue));

        if (data.lights != null)
        {
            int number = 0;
            foreach (LightData info in data.lights)
            {
                if (info.x > OldBulbX) continue;
                GameObject obj = new GameObject($"Light_{++number}");
                obj.transform.SetParent(approach.transform, false);
                obj.transform.localPosition = new Vector3(info.x, info.y, info.z);

                Light light = obj.AddComponent<Light>();
                light.type = LightType.Point;
                light.shadows = LightShadows.None;
                light.color = new Color(1f, 0.74f, 0.44f);
                light.intensity = info.intensity;
                light.range = info.range;
            }
        }
        return true;
    }

    // ───────── 段差と壁をふさぐ当たり判定 ─────────

    // 通路の床（高さ 0）とトラックの床（高さ約 0.12）の段差には縦の面が無く、床を滑ってきた物がトラックの床の下へ潜って落ちていた。
    // 見えない当たり判定で、トラックの床の下を埋め、入口には短い坂を付ける。
    // また、吹き飛んだ体や投げた物が壁を抜けて落ちないよう、壁の外側にも厚い壁を置く。
    // 座標はトラックの中の位置（m）。X はトラックの奥が +
    private const float TruckFloorTop = 0.118f;  // トラックの床の面より、わずかに下
    private const float TruckLength = 10.0f;
    private const float TruckHalfWidth = 2.57f;
    private const float RampLength = 0.35f;
    private const float WallThickness = 0.4f;  // 速く飛んでも抜けない厚さ
    private const float WallHeight = 4.45f;

    private static void BuildSeal(Transform root)
    {
        Transform old = root.Find(SealName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        GameObject seal = new GameObject(SealName);
        seal.transform.SetParent(root, false);
        seal.transform.localScale = Vector3.one / root.localScale.x; // この下は、1 = 1m

        const float Bottom = -0.25f;
        BoxCollider fill = seal.AddComponent<BoxCollider>();
        fill.center = new Vector3(TruckLength * 0.5f, (TruckFloorTop + Bottom) * 0.5f, 0f);
        fill.size = new Vector3(TruckLength, TruckFloorTop - Bottom, TruckHalfWidth * 2f);

        // 入口の坂（くさび形）
        Mesh ramp = new Mesh { name = "TruckFloorRamp" };
        float w = TruckHalfWidth;
        ramp.vertices = new[]
        {
            new Vector3(-RampLength, -0.02f, -w), new Vector3(0.02f, -0.02f, -w), new Vector3(0.02f, TruckFloorTop, -w),
            new Vector3(-RampLength, -0.02f, w), new Vector3(0.02f, -0.02f, w), new Vector3(0.02f, TruckFloorTop, w),
        };
        ramp.triangles = new[]
        {
            0, 2, 1, 3, 4, 5,       // 左右の面
            0, 1, 4, 0, 4, 3,       // 底
            1, 2, 5, 1, 5, 4,       // トラック側
            0, 3, 5, 0, 5, 2,       // 坂の面
        };
        ramp.RecalculateNormals();
        ramp.RecalculateBounds();

        GameObject slope = new GameObject("Ramp");
        slope.transform.SetParent(seal.transform, false);
        MeshCollider collider = slope.AddComponent<MeshCollider>();
        collider.sharedMesh = SaveMesh(ramp);
        collider.convex = true;

        // 壁の外側の壁（内側の面が、壁の外寄りに来るように置く）
        GameObject walls = new GameObject("Walls");
        walls.transform.SetParent(seal.transform, false);
        float length = TruckLength + WallThickness;
        float side = TruckHalfWidth + WallThickness * 0.5f - 0.01f;
        AddWall(walls, new Vector3(length * 0.5f, WallHeight * 0.5f, side), new Vector3(length, WallHeight, WallThickness));
        AddWall(walls, new Vector3(length * 0.5f, WallHeight * 0.5f, -side), new Vector3(length, WallHeight, WallThickness));
        AddWall(walls, new Vector3(TruckLength + WallThickness * 0.5f + 0.05f, WallHeight * 0.5f, 0f), new Vector3(WallThickness, WallHeight, TruckHalfWidth * 2f));
        AddWall(walls, new Vector3(length * 0.5f, WallHeight + WallThickness * 0.5f, 0f), new Vector3(length, WallThickness, TruckHalfWidth * 2f + WallThickness * 2f));
    }

    private static void AddWall(GameObject parent, Vector3 center, Vector3 size)
    {
        BoxCollider wall = parent.AddComponent<BoxCollider>();
        wall.center = center;
        wall.size = size;
    }

    /// <summary>材質ごとの部品をまとめて、1つのメッシュにする。useSubmeshes なら材質ごとのサブメッシュに分ける。
    /// 3つの頂点がすべて maxX より奥にある三角形は入れない</summary>
    private static Mesh BuildPartsMesh(MeshData data, bool useSubmeshes, float maxX)
    {
        List<Vector3> vertices = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<List<int>> submeshes = new List<List<int>>();

        foreach (PartData part in data.parts)
        {
            if (useSubmeshes || submeshes.Count == 0) submeshes.Add(new List<int>());
            int offset = vertices.Count;
            for (int i = 0; i < part.vertices.Length; i += 3)
                vertices.Add(new Vector3(part.vertices[i], part.vertices[i + 1], part.vertices[i + 2]));
            for (int i = 0; i < part.uvs.Length; i += 2)
                uvs.Add(new Vector2(part.uvs[i], part.uvs[i + 1]));
            for (int i = 0; i < part.triangles.Length; i += 3)
            {
                int a = offset + part.triangles[i], b = offset + part.triangles[i + 1], c = offset + part.triangles[i + 2];
                if (Mathf.Min(vertices[a].x, Mathf.Min(vertices[b].x, vertices[c].x)) > maxX) continue;
                submeshes[submeshes.Count - 1].AddRange(new[] { a, b, c });
            }
        }

        Mesh mesh = new Mesh { name = data.name };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = submeshes.Count;
        for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
        mesh.RecalculateNormals(); // 面ごとに頂点が分かれているので、角は立ったままになる
        mesh.RecalculateBounds();
        return mesh;
    }

    // ───────── 保存 ─────────

    /// <summary>メッシュをアセットとして保存する。すでにあれば、参照が切れないように中身だけ入れ替える</summary>
    private static Mesh SaveMesh(Mesh mesh)
    {
        string path = $"{MeshDir}/{mesh.name}.asset";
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

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
