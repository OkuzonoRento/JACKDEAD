using UnityEngine;

/// <summary>
/// 病院の中央の検査台。台に立って少し待つと、体の検査が始まり、そのあと手術モニター（HospitalMonitor）の操作になる。
/// ・検査：緑の光の輪が下から上へ走って、台の上に自分の体（見本の人形）が映る。失った部位は無い
/// ・手術：緑の光が上から下へ走りながら、失った部位を組み立てる（組み上がった所で、本物になる）
/// 状態を決めるのは HospitalMonitor（他の人が使っているときも、その人の状態を映す）。
/// 部品は部屋のプレハブに置いてある（作成: メニュー JackDead/Map/病院を取り込む）。台を一度下りると、もう一度検査できる。
/// </summary>
public class ScanStation : MonoBehaviour
{
    /// <summary>台の上で起きていること</summary>
    public enum Stage { Idle, Scan, Select, Surgery }

    [System.Serializable]
    public class Part
    {
        public BodyPart part;
        public GameObject solid; // 組み上がった部位
        public GameObject ghost; // 組み立て中の光（同じ形）
    }

    [SerializeField] private HospitalMonitor monitor;

    [Header("乗る判定")]
    [SerializeField, Min(0.3f), Tooltip("台の中心から、この距離（m）以内に立つと始まる")]
    private float radius = 1.05f;
    [SerializeField, Min(0.05f), Tooltip("立ち止まってから始まるまでの時間（秒）")]
    private float waitSeconds = 0.4f;

    [Header("演出を見る視点")]
    [SerializeField] private Transform viewPoint;
    [SerializeField] private float viewFov = 45f;

    [Header("体の見本")]
    [SerializeField] private GameObject patient;
    [SerializeField] private Part[] parts;
    [SerializeField, Tooltip("見本の足元と頭の上の高さ（台の中心の床からの m）")]
    private float bodyBottom = 0.25f, bodyTop = 2.5f;

    [Header("光")]
    [SerializeField, Tooltip("台と天井の機械の光の輪")]
    private Renderer[] padRings;
    [SerializeField, Tooltip("体を上下する光の輪")]
    private Transform sweepRing;
    [SerializeField, Tooltip("光の柱（高さ 1 の筒）")]
    private Transform beam;
    [SerializeField, Tooltip("天井の機械の高さ（m）")]
    private float ceilingHeight = 4.3f;
    [SerializeField] private Light sweepLight;
    [SerializeField] private Light flashLight;
    [SerializeField, Tooltip("手術の光の粒")]
    private Transform[] sparks;
    [SerializeField] private Color lightColor = new Color(0.2f, 1f, 0.5f);
    [SerializeField, Min(0.5f), Tooltip("組み立て中の部位の光の強さ")]
    private float ghostBrightness = 3.4f;

    [Header("手術の進み方（進み具合 0〜1 の中の位置）")]
    [SerializeField, Range(0f, 0.4f)] private float assembleFrom = 0.1f;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ClipId = Shader.PropertyToID("_ClipY");

    private PlayerController player;
    private CharacterController body;
    private Vector3 lastPlayerPosition;
    private float waited;
    private bool needExit; // 一度下りるまで、次の検査は始めない
    private MaterialPropertyBlock block;

    private Stage stage = Stage.Idle;
    private bool assembled;

    public Stage Current => stage;
    public bool PatientShown => patient != null && patient.activeSelf;

    /// <summary>演出のときのカメラ</summary>
    public void GetView(out Vector3 position, out Quaternion rotation, out float fov)
    {
        Transform point = viewPoint != null ? viewPoint : transform;
        position = point.position;
        rotation = point.rotation;
        fov = viewFov;
    }

    private void Awake()
    {
        block = new MaterialPropertyBlock();
        Show(Stage.Idle, 0f, 0f, 0, 0);
    }

    // ───────── 乗ったか ─────────

    private void Update()
    {
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;
            body = player.GetComponent<CharacterController>();
        }

        Vector3 position = player.transform.position;
        Vector3 offset = position - transform.position;
        float distance = new Vector2(offset.x, offset.z).magnitude;
        float feet = (body != null ? body.bounds.min.y : position.y) - transform.position.y;
        Vector3 moved = position - lastPlayerPosition;
        lastPlayerPosition = position;
        float speed = Time.deltaTime > 0f ? new Vector2(moved.x, moved.z).magnitude / Time.deltaTime : 0f;

        if (distance > radius + 0.2f) needExit = false;
        bool standing = distance <= radius && feet > -0.2f && feet < 0.8f && speed < 0.6f && (body == null || body.isGrounded);
        waited = standing && !needExit && stage == Stage.Idle ? waited + Time.deltaTime : 0f;

        if (waited >= waitSeconds && monitor != null && monitor.EnterFromStation())
        {
            needExit = true;
            waited = 0f;
        }
    }

    // ───────── 表示（HospitalMonitor が毎フレーム呼ぶ） ─────────

    /// <param name="progress">検査・手術の進み具合（0〜1）</param>
    /// <param name="applyAt">手術で、体が本物になる進み具合</param>
    /// <param name="code">映す体の状態</param>
    /// <param name="mask">手術で直す部位（部位の番号のビット）</param>
    public void Show(Stage next, float progress, float applyAt, int code, int mask)
    {
        if (block == null) block = new MaterialPropertyBlock();
        bool done = next == Stage.Surgery && progress >= applyAt;
        if (Application.isPlaying)
        {
            if (next != stage && next == Stage.Scan) GameAudio.PlayAt(GameSound.ScanSweep, transform.position + Vector3.up, 0.9f);
            if (next != stage && next == Stage.Surgery) GameAudio.PlayAt(GameSound.SurgeryAssemble, transform.position + Vector3.up, 0.9f);
            if (done && !assembled) GameAudio.PlayAt(GameSound.SurgeryDone, transform.position + Vector3.up, 1f);
        }
        stage = next;
        assembled = done;

        Active(patient, next != Stage.Idle);

        // 台の輪：待ち受けはゆっくり明滅し、乗ると明るくなる
        float glow = next != Stage.Idle ? 1f
            : Mathf.Lerp(0.2f + 0.12f * Mathf.Sin(Time.time * 2.4f), 1f, Mathf.Clamp01(waited / waitSeconds));
        if (padRings != null)
            foreach (Renderer ring in padRings) Tint(ring, lightColor * (0.25f + glow * 1.6f), -1000f);

        float sweep = bodyBottom;
        bool sweeping = false;
        float top = bodyTop;

        if (next == Stage.Scan)
        {
            sweep = Mathf.Lerp(bodyBottom, bodyTop + 0.2f, Mathf.SmoothStep(0f, 1f, progress / 0.92f));
            sweeping = true;
        }

        // 手術で組み立てる範囲（直す部位の上から下まで。部位がなければ全身）
        float low = bodyBottom;
        if (next == Stage.Surgery)
        {
            Range(mask, out low, out top);
            float k = Mathf.Clamp01((progress - assembleFrom) / Mathf.Max(0.01f, applyAt - assembleFrom));
            sweep = Mathf.Lerp(top, low, k);
            sweeping = progress < applyAt;
        }

        float fade = done ? 1f - Mathf.Clamp01((progress - applyAt) / Mathf.Max(0.01f, 1f - applyAt)) : 1f;
        foreach (Part part in parts)
        {
            PartState state = BodyCode.Get(code, part.part);
            bool target = next == Stage.Surgery && (mask & (1 << (int)part.part)) != 0;
            bool building = target && !done;
            // 直す部位は、組み上がるまで光だけ。組み上がったら本物（光は消えていく）
            Active(part.solid, !building && (state != PartState.Lost || (target && done)));
            Active(part.ghost, target && fade > 0.01f);
            if (!target || part.ghost == null) continue;

            Color color = done ? Color.Lerp(lightColor, Color.white, 0.5f) * (2.4f * fade) : lightColor * ghostBrightness;
            color.a = done ? fade : 1f;
            foreach (Renderer renderer in part.ghost.GetComponentsInChildren<Renderer>(true))
                Tint(renderer, color, done ? -1000f : transform.position.y + sweep);
        }

        // 上下する光の輪と、光の柱
        Active(sweepRing != null ? sweepRing.gameObject : null, sweeping);
        Active(beam != null ? beam.gameObject : null, sweeping);
        Active(sweepLight != null ? sweepLight.gameObject : null, sweeping);
        if (sweeping)
        {
            if (sweepRing != null) sweepRing.localPosition = new Vector3(0f, sweep, 0f);
            if (beam != null)
            {
                // 検査は台から輪まで、手術は天井の機械から輪まで
                float from = next == Stage.Surgery ? sweep : bodyBottom;
                float to = next == Stage.Surgery ? ceilingHeight : sweep;
                beam.localPosition = new Vector3(0f, from, 0f);
                beam.localScale = new Vector3(1f, Mathf.Max(0.01f, to - from), 1f);
                Renderer renderer = beam.GetComponentInChildren<Renderer>();
                Color color = lightColor;
                color.a = 0.1f + 0.03f * Mathf.Sin(Time.time * 23f);
                Tint(renderer, color, -1000f);
            }
            if (sweepLight != null) sweepLight.transform.localPosition = new Vector3(0f, sweep, 0.9f);
        }

        if (flashLight != null)
        {
            bool flashing = done && fade > 0.01f;
            Active(flashLight.gameObject, flashing);
            if (flashing) flashLight.intensity = 9f * fade * fade;
        }

        PlaceSparks(next == Stage.Surgery && sweeping && progress > assembleFrom, sweep, mask);
    }

    // 直す部位の、いちばん低い所と高い所
    private void Range(int mask, out float low, out float high)
    {
        low = float.MaxValue;
        high = float.MinValue;
        foreach (Part part in parts)
        {
            if ((mask & (1 << (int)part.part)) == 0 || part.ghost == null) continue;
            foreach (Transform piece in part.ghost.GetComponentsInChildren<Transform>(true))
            {
                if (piece.GetComponent<Renderer>() == null) continue;
                float center = transform.InverseTransformPoint(piece.position).y;
                float half = transform.InverseTransformVector(piece.TransformVector(Vector3.up * 0.5f)).magnitude;
                low = Mathf.Min(low, center - half);
                high = Mathf.Max(high, center + half);
            }
        }
        if (low > high)
        {
            low = bodyBottom;
            high = bodyTop;
            return;
        }
        low = Mathf.Max(bodyBottom, low - 0.08f);
        high += 0.12f;
    }

    // 光の粒：組み立てている高さの、直している部位のまわりに散る
    private void PlaceSparks(bool shown, float height, int mask)
    {
        if (sparks == null) return;
        int used = 0;
        for (int i = 0; i < sparks.Length; i++) Active(sparks[i] != null ? sparks[i].gameObject : null, false);
        if (!shown) return;

        int step = Mathf.FloorToInt(Time.time * 18f);
        foreach (Part part in parts)
        {
            if ((mask & (1 << (int)part.part)) == 0 || part.ghost == null) continue;
            Renderer renderer = part.ghost.GetComponentInChildren<Renderer>(true);
            if (renderer == null) continue;
            Vector3 center = transform.InverseTransformPoint(renderer.transform.position);

            for (int n = 0; n < 8 && used < sparks.Length; n++, used++)
            {
                Transform spark = sparks[used];
                if (spark == null) continue;
                float seed = step * 7.13f + used * 3.71f;
                float x = Mathf.PerlinNoise(seed, 0.3f) - 0.5f;
                float y = Mathf.PerlinNoise(seed, 5.1f) - 0.5f;
                float z = Mathf.PerlinNoise(seed, 9.7f) - 0.5f;
                spark.localPosition = new Vector3(center.x + x * 1.1f, height + y * 0.35f, center.z + z * 1.1f);
                spark.gameObject.SetActive(true);
            }
        }
    }

    private void Tint(Renderer renderer, Color color, float clip)
    {
        if (renderer == null) return;
        renderer.GetPropertyBlock(block);
        block.SetColor(BaseColorId, color);
        block.SetFloat(ClipId, clip);
        renderer.SetPropertyBlock(block);
    }

    private static void Active(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
