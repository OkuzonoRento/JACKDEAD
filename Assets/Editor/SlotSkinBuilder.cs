using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// スロット台の見た目（汚れた金属にステッカーと落書き）を、台のプレハブに貼る。
///   ・台のモデル（SlotMachine.blend）は変えず、UV を付けた形（Assets/Models/SlotSkin）に差し替える
///   ・倍率の札を、正面と右の横に置く（プレハブの子「Skin」）
/// 画像は Assets/Textures/Slot（作成: Docs/SlotSkin/make_textures.py）。
/// 足りないときだけ、スクリプト再読込のあとに自動で貼る。台のモデルを直したら メニュー JackDead/Slot/台の見た目を貼り直す。
/// </summary>
[InitializeOnLoad]
public static class SlotSkinBuilder
{
    private const string Tag = "[SlotSkinBuilder] ";
    private const string SlotPrefabPath = "Assets/Prefabs/Slots/SlotMachine-DEMO.prefab";
    private const string TextureFolder = "Assets/Textures/Slot";
    private const string OutFolder = "Assets/Models/SlotSkin";
    private const string ModelPath = "Assets/Models/SlotMachine.blend";
    private const string SkinName = "Skin";
    private const float ModelHeight = 3.34f; // 画像の縦が表す高さ（make_textures.py と同じ）

    static SlotSkinBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Slot/台の見た目を貼り直す")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(SlotPrefabPath);
        if (asset == null || (!force && asset.GetComponentInChildren<SlotRateSticker>(true) != null)) return;

        Texture2D front = LoadTexture("front"), side = LoadTexture("side"), top = LoadTexture("top"), rate = LoadTexture("rate");
        if (front == null || side == null || top == null || rate == null)
        {
            Debug.LogWarning(Tag + TextureFolder + " に画像がそろっていません。");
            return;
        }
        Directory.CreateDirectory(OutFolder);
        AssetDatabase.Refresh();

        GameObject root = PrefabUtility.LoadPrefabContents(SlotPrefabPath);
        try
        {
            if (!Build(root, front, side, top, rate)) return;
            PrefabUtility.SaveAsPrefabAsset(root, SlotPrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log(Tag + "スロット台に、ステッカーと倍率の札を貼りました。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static Texture2D LoadTexture(string name)
    {
        string path = $"{TextureFolder}/{name}.png";
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return null;
        if (importer.wrapMode != TextureWrapMode.Clamp)
        {
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static bool Build(GameObject root, Texture2D front, Texture2D side, Texture2D top, Texture2D rate)
    {
        Material trim = Lit("trim", new Color32(104, 100, 92, 255));

        // 本体：面の向きで、貼る画像を分ける（0 正面・1 横と背面・2 上・3 画像を貼らない所）
        Material[] body = { Lit("front", Color.white, front), Lit("side", Color.white, side), Lit("top", Color.white, top), trim };
        if (!Reskin(root, "SlotMachine", body, (center, normal) =>
        {
            bool windowWall = center.z > 2.2f && center.z < 3.3f &&
                              ((Mathf.Abs(normal.x) > 0.9f && Mathf.Abs(center.x) < 0.95f) || Mathf.Abs(normal.z) > 0.9f);
            if (windowWall || center.x > 1.02f) return 3; // 窓の内側と、レバーの付け根
            if (Mathf.Abs(normal.x) > 0.9f || normal.y > 0.9f) return 1;
            return normal.z > 0.9f ? 2 : 0;
        })) return false;

        Material[] lever = { Lit("lever", new Color32(132, 130, 124, 255)), Lit("knob", new Color32(140, 36, 32, 255)) };
        if (!Reskin(root, "Lever", lever, (center, normal) => center.z > 2.8f ? 1 : 0)) return false;
        if (!Reskin(root, "Bet-Body", new[] { trim }, (center, normal) => 0)) return false;

        Color32[] buttons = { new Color32(150, 52, 44, 255), new Color32(176, 140, 60, 255), new Color32(78, 112, 84, 255) };
        for (int i = 0; i < buttons.Length; i++)
        {
            string name = $"Bet-{i + 1}";
            if (!Reskin(root, name, new[] { Lit(name, buttons[i]) }, (center, normal) => 0)) return false;
        }

        return BuildRateStickers(root, rate);
    }

    // 台の座標：x = 正面から見て右、y = 奥（正面は -）、z = 上。台のプレハブは +X が上、+Y が正面、-Z が右
    private static Vector3 ToMachine(Vector3 p) => new Vector3(-p.z, -p.y, p.x);
    private static Vector3 ToRoot(Vector3 m) => new Vector3(m.z, -m.y, -m.x);

    /// <summary>モデルの形を写し取り、面ごとに材質の番号と UV を付け直して、差し替える</summary>
    private static bool Reskin(GameObject root, string name, Material[] materials, System.Func<Vector3, Vector3, int> pick)
    {
        Transform part = root.transform.Find(name);
        MeshFilter filter = part != null ? part.GetComponent<MeshFilter>() : null;
        MeshRenderer renderer = part != null ? part.GetComponent<MeshRenderer>() : null;
        Mesh source = null;
        // 差し替え済みでも、元の形はモデルから取り直す
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
            if (asset is Mesh mesh && mesh.name == name) source = mesh;
        if (filter == null || renderer == null || source == null)
        {
            Debug.LogWarning(Tag + $"台の部品 {name} が見つかりません。");
            return false;
        }

        Vector3[] vertices = source.vertices, normals = source.normals;
        int[] triangles = source.triangles;
        List<Vector3> outVertices = new List<Vector3>(), outNormals = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int>[] subs = new List<int>[materials.Length];
        for (int i = 0; i < subs.Length; i++) subs[i] = new List<int>();

        for (int t = 0; t < triangles.Length; t += 3)
        {
            Vector3 center = Vector3.zero, normal = Vector3.zero;
            Vector3[] corner = new Vector3[3];
            for (int k = 0; k < 3; k++)
            {
                int v = triangles[t + k];
                corner[k] = ToMachine(root.transform.InverseTransformPoint(part.TransformPoint(vertices[v])));
                center += corner[k] / 3f;
                normal += ToMachine(root.transform.InverseTransformDirection(part.TransformDirection(normals[v])));
            }
            normal.Normalize();
            int sub = Mathf.Clamp(pick(center, normal), 0, materials.Length - 1);

            for (int k = 0; k < 3; k++)
            {
                int v = triangles[t + k];
                Vector3 p = corner[k];
                Vector2 uv;
                if (Mathf.Abs(normal.x) > 0.9f) uv = new Vector2((normal.x > 0f ? p.y + 1f : 1f - p.y) * 0.5f, p.z / ModelHeight);
                else if (normal.y > 0.9f) uv = new Vector2((1f - p.x) * 0.5f, p.z / ModelHeight);
                else if (normal.z > 0.9f) uv = new Vector2((p.x + 1f) * 0.5f, (p.y + 1f) * 0.5f);
                else uv = new Vector2((p.x + 1f) * 0.5f, p.z / ModelHeight);

                subs[sub].Add(outVertices.Count);
                outVertices.Add(vertices[v]);
                outNormals.Add(normals[v]);
                uvs.Add(uv);
            }
        }

        Mesh result = new Mesh { name = name };
        result.SetVertices(outVertices);
        result.SetNormals(outNormals);
        result.SetUVs(0, uvs);
        result.subMeshCount = subs.Length;
        for (int i = 0; i < subs.Length; i++) result.SetTriangles(subs[i], i);
        result.RecalculateBounds();

        string path = $"{OutFolder}/{name}.asset";
        Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (saved == null)
        {
            AssetDatabase.CreateAsset(result, path);
            saved = result;
        }
        else
        {
            EditorUtility.CopySerialized(result, saved);
            EditorUtility.SetDirty(saved);
        }
        filter.sharedMesh = saved;
        renderer.sharedMaterials = materials;
        return true;
    }

    private static Material Lit(string name, Color color, Texture2D texture = null)
    {
        string path = $"{OutFolder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
        }
        material.SetColor("_BaseColor", color);
        material.SetTexture("_BaseMap", texture);
        material.SetFloat("_Smoothness", 0.12f);
        material.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static bool BuildRateStickers(GameObject root, Texture2D rate)
    {
        SlotMachineController machine = root.GetComponent<SlotMachineController>();
        if (machine == null) return false;
        SerializedObject serialized = new SerializedObject(machine);
        TextMeshPro label = serialized.FindProperty("rarityLabel").objectReferenceValue as TextMeshPro;
        if (label == null)
        {
            Debug.LogWarning(Tag + "台に倍率の文字（RarityLabel）がありません。");
            return false;
        }

        Material plate = Lit("rate", Color.white, rate);
        plate.EnableKeyword("_EMISSION");
        plate.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        plate.SetTexture("_EmissionMap", rate);
        plate.SetColor("_EmissionColor", new Color(0.18f, 0.18f, 0.18f));

        Transform old = root.transform.Find(SkinName);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        GameObject skin = new GameObject(SkinName) { layer = root.layer };
        skin.transform.SetParent(root.transform, false);

        List<Renderer> plates = new List<Renderer>();
        List<TMP_Text> numbers = new List<TMP_Text>();
        // 名前・中心（台の座標）・面の向き・半分の大きさ・傾き（見る人から反時計回り、ラジアン）
        AddSticker(skin.transform, "RateFront", new Vector3(-0.04f, -1.004f, 0.74f), new Vector3(0f, -1f, 0f), new Vector2(0.367f, 0.258f), 0.1f, plate, label.font, plates, numbers);
        AddSticker(skin.transform, "RateSide", new Vector3(1.004f, 0.32f, 0.42f), new Vector3(1f, 0f, 0f), new Vector2(0.27f, 0.19f), -0.15f, plate, label.font, plates, numbers);

        SlotRateSticker sticker = skin.AddComponent<SlotRateSticker>();
        SerializedObject so = new SerializedObject(sticker);
        SetArray(so.FindProperty("plates"), plates);
        SetArray(so.FindProperty("numbers"), numbers);
        so.ApplyModifiedPropertiesWithoutUndo();

        serialized.FindProperty("rateSticker").objectReferenceValue = sticker;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        label.gameObject.SetActive(false);
        return true;
    }

    private static void SetArray<T>(SerializedProperty property, List<T> values) where T : Object
    {
        property.arraySize = values.Count;
        for (int i = 0; i < values.Count; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static void AddSticker(Transform parent, string name, Vector3 center, Vector3 outward, Vector2 half, float tilt,
        Material material, TMP_FontAsset font, List<Renderer> plates, List<TMP_Text> numbers)
    {
        GameObject holder = new GameObject(name) { layer = parent.gameObject.layer };
        holder.transform.SetParent(parent, false);
        Vector3 forward = -ToRoot(outward); // 見る人の側が -Z
        Vector3 up = Quaternion.AngleAxis(tilt * Mathf.Rad2Deg, forward) * ToRoot(new Vector3(0f, 0f, 1f));
        holder.transform.localPosition = ToRoot(center);
        holder.transform.localRotation = Quaternion.LookRotation(forward, up);

        GameObject plate = new GameObject("Plate") { layer = holder.layer };
        plate.transform.SetParent(holder.transform, false);
        plate.transform.localScale = new Vector3(half.x * 2f, half.y * 2f, 1f);
        plate.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        MeshRenderer renderer = plate.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        plates.Add(renderer);

        GameObject textObject = new GameObject("Number") { layer = holder.layer };
        textObject.transform.SetParent(holder.transform, false);
        TextMeshPro text = textObject.AddComponent<TextMeshPro>();
        text.rectTransform.sizeDelta = new Vector2(half.x * 1.75f, half.y * 1.2f);
        text.rectTransform.localPosition = new Vector3(0f, -half.y * 0.24f, -0.004f);
        text.font = font;
        text.text = "×1.5";
        text.color = new Color32(24, 20, 28, 255);
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.enableAutoSizing = true;
        text.fontSizeMin = 0.2f;
        text.fontSizeMax = 20f;
        numbers.Add(text);
    }
}
