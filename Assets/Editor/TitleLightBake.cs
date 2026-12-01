using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// タイトルのスロット台のライト演出（スポットライト・背後の赤い光・周りを暗くする）を、シーンのデータとして保存する。
/// これで、再生していないときも、再生したときと同じ見た目になる（ちらつき・揺れは再生中だけ動く）。
/// 台に EerieSpotPivot が無いときだけ、スクリプト再読込のあとに一度行う。
/// 調整したいときは、TitleSlotMachine の値を変えて、メニュー JackDead/Title/スロットのライトをシーンに反映 を実行する。
/// </summary>
[InitializeOnLoad]
public static class TitleLightBake
{
    private const string TitleScenePath = "Assets/Scenes/TitleScene.unity";

    static TitleLightBake()
    {
        EditorApplication.delayCall += () => Run(false);
    }

    [MenuItem("JackDead/Title/スロットのライトをシーンに反映")]
    private static void RunFromMenu() { Run(true); }

    private static void Run(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(TitleScenePath) == null) return;

        Scene scene = EditorSceneManager.GetSceneByPath(TitleScenePath);
        bool wasLoaded = scene.IsValid() && scene.isLoaded;
        if (wasLoaded && scene.isDirty)
        {
            if (force) Debug.LogWarning("[TitleLightBake] TitleScene に未保存の変更があります。保存してから再実行してください。");
            return;
        }
        if (!wasLoaded) scene = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Additive);

        try
        {
            SlotMachineController machine = null;
            TitleSlotMachine title = null;
            Vector3 pos = new Vector3(2f, -1f, 5f);
            Quaternion rot = Quaternion.identity;
            Vector3 scl = Vector3.one * 0.7f;
            bool restored = false;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (title == null) title = root.GetComponentInChildren<TitleSlotMachine>(true);
                foreach (SlotMachineController c in root.GetComponentsInChildren<SlotMachineController>(true))
                {
                    // 台の本体は、リール（SlotReelScroller）を子に持つ。持たないものは、壊れた残骸
                    if (c.GetComponentInChildren<SlotReelScroller>(true) != null) { if (machine == null) machine = c; continue; }
                    pos = c.transform.position;
                    rot = c.transform.rotation;
                    scl = c.transform.localScale;
                    Object.DestroyImmediate(c);
                    restored = true;
                }
            }

            // 台がシーンに無い（壊れて消えた）ときは、プレハブから置き直す
            if (machine == null)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Slots/SlotMachine-DEMO.prefab");
                if (prefab == null) return;
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetPositionAndRotation(pos, rot);
                inst.transform.localScale = scl;
                machine = inst.GetComponent<SlotMachineController>();
                if (machine == null) return;
                restored = true;
                Debug.Log("[TitleLightBake] スロット台をプレハブから置き直しました。");
            }
            bool baked = machine.transform.Find("EerieSpotPivot") != null;
            if (baked && title != null && !force && !restored) return;

            // 1. TitleSlotMachine をシーンに置く
            if (title == null)
            {
                GameObject go = new GameObject("TitleSlotMachine");
                SceneManager.MoveGameObjectToScene(go, scene);
                title = go.AddComponent<TitleSlotMachine>();
            }
            title.machine = machine;
            if (!title.eerieLight) return;

            // 2. 周りを暗くする（再実行で二重に暗くならないよう、まだ反映していないときだけ）
            DimSceneLights(title, scene);

            // 3. スポットと赤い光を作る
            BuildLights(title, machine);

            // 4. タイトルの飾り用に、ボタンとゲーム用の文字を切る（実行時の PrepareForTitle と同じ）
            foreach (SlotButtonInteractable b in machine.GetComponentsInChildren<SlotButtonInteractable>(true))
                b.enabled = false;
            foreach (TMPro.TextMeshPro t in machine.GetComponentsInChildren<TMPro.TextMeshPro>(true))
                t.gameObject.SetActive(false);

            EditorUtility.SetDirty(title);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[TitleLightBake] スロット台のライトと周りの暗さを、タイトルシーンに保存しました。");
        }
        finally
        {
            if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>周りの明るさ（このシーンのディレクショナルライトと、環境光）を落とす</summary>
    private static void DimSceneLights(TitleSlotMachine title, Scene scene)
    {
        if (title.sceneDimmed) return;
        title.sceneDimmed = true;
        // すでに暗くなっている（環境光が目標以下）ときは、重ねて暗くしない
        if (RenderSettings.ambientIntensity <= title.surroundingBrightness + 0.05f) return;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Light l in root.GetComponentsInChildren<Light>(true))
            {
                if (l.type == LightType.Directional) l.intensity *= title.surroundingBrightness;
            }
        }
        RenderSettings.ambientIntensity *= title.surroundingBrightness;
    }

    /// <summary>台のまわりに、スポットライトと背後の赤い光をシーンのオブジェクトとして作る</summary>
    private static void BuildLights(TitleSlotMachine title, SlotMachineController machine)
    {
        foreach (string n in new[] { "EerieSpotPivot", "EerieRim" })
        {
            Transform old = machine.transform.Find(n);
            if (old != null) Object.DestroyImmediate(old.gameObject);
        }

        Bounds b = MachineBounds(machine);
        Vector3 center = b.center;

        Camera cam = Camera.main;
        Vector3 toCam = cam != null ? cam.transform.position - center : Vector3.back;
        toCam.y = 0f;
        toCam = toCam.sqrMagnitude > 0.0001f ? toCam.normalized : Vector3.back;

        // 1. 真上のやや手前から吊り下げ照明のように照らす、冷たいスポットライト
        Transform pivot = new GameObject("EerieSpotPivot").transform;
        SceneManager.MoveGameObjectToScene(pivot.gameObject, machine.gameObject.scene);
        pivot.SetParent(machine.transform, true);
        pivot.position = new Vector3(center.x, b.max.y + title.spotHeight, center.z) + toCam * 0.6f;
        pivot.rotation = Quaternion.LookRotation(center - pivot.position);

        Light spot = new GameObject("EerieSpot").AddComponent<Light>();
        spot.transform.SetParent(pivot, false);
        spot.type = LightType.Spot;
        spot.color = title.spotColor;
        spot.range = title.spotHeight + b.size.y + 4f;
        spot.spotAngle = title.spotAngle;
        spot.innerSpotAngle = title.spotAngle * 0.35f;
        spot.intensity = title.spotIntensity;
        spot.shadows = LightShadows.Soft;

        // 2. 台の背後から輪郭を赤く縁取る光
        Light rim = new GameObject("EerieRim").AddComponent<Light>();
        SceneManager.MoveGameObjectToScene(rim.gameObject, machine.gameObject.scene);
        rim.transform.SetParent(machine.transform, true);
        rim.transform.position = center - toCam * (b.extents.magnitude + 0.5f) + Vector3.up * (b.extents.y * 0.2f);
        rim.type = LightType.Point;
        rim.color = title.rimColor;
        rim.range = b.extents.magnitude * 3.5f + 2f;
        rim.intensity = title.rimIntensity;
        rim.shadows = LightShadows.None;
    }

    private static Bounds MachineBounds(SlotMachineController machine)
    {
        Bounds bounds = new Bounds(machine.transform.position, Vector3.zero);
        bool found = false;
        foreach (Renderer r in machine.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (r is ParticleSystemRenderer) continue;
            if (!found) { bounds = r.bounds; found = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return bounds;
    }
}
