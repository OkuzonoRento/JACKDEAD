using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 銃で使う部品を、SampleScene に置く：
/// プレイヤーの PlayerGun、カメラの子の手持ちのショットガン（ShotgunView）、WorldEffects の銃口の光と火花（GunEffects）。
/// まだ無ければ、スクリプトの読み込み時に自動で一度だけ実行する。作り直すときはメニューから。
/// </summary>
[InitializeOnLoad]
public static class GunBuilder
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string EffectFolder = "Assets/Effects/Gun";
    private const string DisplayFolder = "Assets/Effects"; // 敵の破片の絵と材質がある所（SceneDisplayBuilder が作る）
    private const string Tag = "[GunBuilder] ";

    // 手持ちの銃の置き場所（カメラから見た位置）と大きさ
    private static readonly Vector3 HoldPosition = new Vector3(0.27f, -0.27f, 0.6f);
    private static readonly Vector3 HoldAngles = new Vector3(-1f, -4f, 0f);
    private const float HoldScale = 0.62f;
    private const float HoldShade = 0.38f; // 手元の銃の色の濃さ（すぐ前のライトで白く飛ばないように）

    static GunBuilder()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Item/銃の部品をシーンに作る（作り直す）")]
    private static void RunFromMenu() { Run(true); }

    public static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += () => Run(force);
            return;
        }

        EquipmentImporter.Run(false);
        ItemDataAsset gun = AssetDatabase.LoadAssetAtPath<ItemDataAsset>(EquipmentImporter.DataPath("Shotgun"));
        if (gun == null || gun.ItemPrefab == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(ScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        bool wasDirty = scene.isDirty;

        try
        {
            PlayerMovement movement = Find<PlayerMovement>(scene);
            Transform camera = movement != null
                ? new SerializedObject(movement).FindProperty("cameraTransform").objectReferenceValue as Transform
                : null;
            Transform world = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.name == "WorldEffects") world = root.transform;
            if (movement == null || camera == null || world == null)
            {
                Debug.LogWarning(Tag + "プレイヤー・カメラ・WorldEffects のどれかがありません。");
                return;
            }

            bool changed = false;
            PlayerGun existing = movement.GetComponent<PlayerGun>();
            if (existing == null || force)
            {
                // 作り直すときは、数値もスクリプトの初めの値に戻す
                if (existing != null) Object.DestroyImmediate(existing, true);
                movement.gameObject.AddComponent<PlayerGun>();
                changed = true;
            }
            ShotgunView view = Find<ShotgunView>(scene);
            if (view == null || force)
            {
                if (view != null) Object.DestroyImmediate(view.gameObject);
                BuildView(camera, gun);
                changed = true;
            }
            GunEffects effects = Find<GunEffects>(scene);
            if (effects == null || force)
            {
                if (effects != null) Object.DestroyImmediate(effects.gameObject);
                if (!BuildEffects(world)) return;
                changed = true;
            }
            if (!changed) return;

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            if (wasDirty)
                Debug.LogWarning(Tag + "SampleScene に未保存の変更があったため、保存していません。Ctrl+S で保存してください。");
            else
                EditorSceneManager.SaveScene(scene);
            Debug.Log(Tag + "銃の部品を SampleScene に置きました。");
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

    // ───────── 手持ちの銃 ─────────

    private static void BuildView(Transform camera, ItemDataAsset gun)
    {
        GameObject holder = new GameObject("HeldShotgun");
        holder.transform.SetParent(camera, false);

        Transform model = new GameObject("Model").transform;
        model.SetParent(holder.transform, false);
        model.localScale = Vector3.one * HoldScale;

        // 品物の見た目だけを写す
        GameObject look = Object.Instantiate(gun.ItemPrefab);
        look.name = "Shotgun";
        foreach (MonoBehaviour behaviour in look.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(behaviour);
        foreach (Collider collider in look.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
        foreach (Rigidbody body in look.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
        look.transform.SetParent(model, false);
        look.transform.localPosition = Vector3.zero;
        look.transform.localRotation = Quaternion.identity;
        foreach (Transform t in look.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
        foreach (Renderer renderer in look.GetComponentsInChildren<Renderer>(true))
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++) materials[i] = Shaded(materials[i]);
            renderer.sharedMaterials = materials;
        }

        Transform barrels = null;
        foreach (Transform t in look.GetComponentsInChildren<Transform>(true))
            if (t.name == "Barrels") barrels = t;

        // 銃口：銃身のいちばん前
        Transform muzzle = new GameObject("Muzzle").transform;
        if (barrels != null)
        {
            Bounds bounds = barrels.GetComponent<Renderer>().bounds;
            Vector3 center = holder.transform.InverseTransformPoint(bounds.center);
            float front = holder.transform.InverseTransformPoint(bounds.center + holder.transform.forward * bounds.extents.magnitude).z;
            Mesh mesh = barrels.GetComponent<MeshFilter>().sharedMesh;
            front = float.MinValue;
            foreach (Vector3 vertex in mesh.vertices)
                front = Mathf.Max(front, holder.transform.InverseTransformPoint(barrels.TransformPoint(vertex)).z);
            muzzle.SetParent(barrels, false);
            muzzle.position = holder.transform.TransformPoint(new Vector3(center.x, center.y, front));
        }
        else
        {
            muzzle.SetParent(model, false);
            muzzle.localPosition = new Vector3(0f, 0.2f, 0.55f);
        }

        holder.transform.localPosition = HoldPosition;
        holder.transform.localRotation = Quaternion.Euler(HoldAngles);

        ShotgunView view = holder.AddComponent<ShotgunView>();
        SerializedObject serialized = new SerializedObject(view);
        BodyBetBuilder.Set(serialized, "model", model.gameObject);
        BodyBetBuilder.Set(serialized, "barrels", barrels);
        BodyBetBuilder.Set(serialized, "muzzle", muzzle);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        model.gameObject.SetActive(false);
    }

    // 手元で使う、暗くした材質
    private static Material Shaded(Material source)
    {
        if (source == null) return null;
        System.IO.Directory.CreateDirectory(EffectFolder);
        string path = $"{EffectFolder}/Held_{source.name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(source);
            AssetDatabase.CreateAsset(material, path);
        }
        material.CopyPropertiesFromMaterial(source);
        Color color = source.GetColor("_BaseColor") * HoldShade;
        color.a = 1f;
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0f);
        EditorUtility.SetDirty(material);
        return material;
    }

    // ───────── 銃口の光・煙・火花 ─────────

    private static bool BuildEffects(Transform world)
    {
        Material star = AssetDatabase.LoadAssetAtPath<Material>(DisplayFolder + "/HitSpark.mat");
        Material shard = AssetDatabase.LoadAssetAtPath<Material>(DisplayFolder + "/HitShard.mat");
        Mesh triangle = AssetDatabase.LoadAssetAtPath<Mesh>(DisplayFolder + "/HitShard.asset");
        Shader shader = Resources.Load<Shader>("Shaders/HitParticle");
        if (star == null || shard == null || triangle == null || shader == null)
        {
            Debug.LogWarning(Tag + "敵の破片の材質がありません。先に表示の部品をシーンに作ってください。");
            return false;
        }

        // 煙の絵：ふちがぼやけた丸
        Sprite puff = BodyBetBuilder.Art("puff", 32, 32, FilterMode.Bilinear, TextureWrapMode.Clamp, (x, y) =>
        {
            float d = new Vector2(x - 15.5f, y - 15.5f).magnitude / 15.5f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d) * 0.9f);
        }, EffectFolder);
        string smokePath = EffectFolder + "/GunSmoke.mat";
        Material smokeMaterial = AssetDatabase.LoadAssetAtPath<Material>(smokePath);
        if (smokeMaterial == null)
        {
            smokeMaterial = new Material(shader) { name = "GunSmoke" };
            AssetDatabase.CreateAsset(smokeMaterial, smokePath);
        }
        smokeMaterial.mainTexture = puff.texture;
        EditorUtility.SetDirty(smokeMaterial);

        GameObject parent = new GameObject("GunEffects");
        parent.transform.SetParent(world, false);

        ParticleSystem Particles(string name, Material material, float lifeMin, float lifeMax, float sizeMin, float sizeMax, Color color, float gravity)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent.transform, false);
            ParticleSystem system = obj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.rateOverTime = 0f;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return system;
        }

        ParticleSystem flash = Particles("Flash", star, 0.05f, 0.08f, 0.16f, 0.3f, new Color(1f, 0.82f, 0.4f, 1f), 0f);
        ParticleSystem smoke = Particles("Smoke", smokeMaterial, 0.6f, 1.1f, 0.18f, 0.4f, new Color(0.75f, 0.75f, 0.75f, 0.35f), -0.03f);
        ParticleSystem.SizeOverLifetimeModule grow = smoke.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(1f, 1.5f)));
        ParticleSystem.ColorOverLifetimeModule fade = smoke.colorOverLifetime;
        fade.enabled = true;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        ParticleSystem.LimitVelocityOverLifetimeModule drag = smoke.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.limit = 0.3f;
        drag.dampen = 0.12f;

        ParticleSystem sparks = Particles("Sparks", shard, 0.18f, 0.45f, 0.03f, 0.07f, new Color(1f, 0.85f, 0.45f, 1f), 1f);
        ParticleSystemRenderer sparkRenderer = sparks.GetComponent<ParticleSystemRenderer>();
        sparkRenderer.renderMode = ParticleSystemRenderMode.Mesh;
        sparkRenderer.mesh = triangle;
        sparkRenderer.enableGPUInstancing = false;

        Light light = new GameObject("MuzzleLight").AddComponent<Light>();
        light.transform.SetParent(parent.transform, false);
        light.type = LightType.Point;
        light.color = new Color(1f, 0.72f, 0.35f);
        light.range = 9f;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.enabled = false;

        GunEffects effects = parent.AddComponent<GunEffects>();
        SerializedObject serialized = new SerializedObject(effects);
        BodyBetBuilder.Set(serialized, "flash", flash);
        BodyBetBuilder.Set(serialized, "smoke", smoke);
        BodyBetBuilder.Set(serialized, "sparks", sparks);
        BodyBetBuilder.Set(serialized, "muzzleLight", light);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }
}
