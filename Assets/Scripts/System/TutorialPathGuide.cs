using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// チュートリアルの道しるべ（床から湧く、光る虫の川）。歩ける範囲（NavMesh）で目的地までの道を調べて、
/// 道に沿って一定の間隔で並ぶ「湧き口」から、光る虫が床から湧き上がり、目的地の方へ流れて消える。
/// 湧き口の位置は目的地側から決めるので、プレイヤーが進んでも動かず、近い方から無くなっていく。
/// 虫は、シーンに置いてある子オブジェクトを使い回す。画面への作成: メニュー JackDead/Game/チュートリアルをシーンに作成。
/// </summary>
public class TutorialPathGuide : MonoBehaviour
{
    [Header("シーンに置いてある部品")]
    [Tooltip("光る虫（使い回す）。数 ÷ 湧き口1つの虫の数 が、同時に出る湧き口の数")]
    public Renderer[] flies;

    [Header("湧き口")]
    [SerializeField, Min(0.3f), Tooltip("湧き口の間隔（m）")]
    private float spacing = 0.9f;
    [SerializeField, Min(1), Tooltip("湧き口1つから出る虫の数")]
    private int fliesPerSpot = 5;
    [SerializeField, Min(2f), Tooltip("湧き口を出す、プレイヤーからの道のり（m）")]
    private float range = 13f;

    [Header("虫の動き")]
    [SerializeField, Tooltip("1匹が湧いて消えるまでを、1秒に何回くり返すかの幅")]
    private Vector2 riseRate = new Vector2(0.42f, 0.54f);
    [SerializeField, Min(0f), Tooltip("湧いてから消えるまでに、目的地の方へ進む距離（m）")]
    private float drift = 1.5f;
    [SerializeField, Tooltip("湧き上がる高さ（m）の幅")]
    private Vector2 riseHeight = new Vector2(0.55f, 0.9f);
    [SerializeField, Min(0f), Tooltip("道の左右に散らばる幅（m）")]
    private float spread = 0.55f;

    [Header("虫の見た目")]
    [SerializeField, Tooltip("虫の光の大きさ（m）の幅")]
    private Vector2 flySize = new Vector2(0.15f, 0.27f);
    [SerializeField, Range(0f, 3f), Tooltip("虫の明るさ")]
    private float brightness = 1.4f;

    [Header("道を調べる")]
    [SerializeField, Min(0.05f), Tooltip("道を調べ直す間隔（秒）")]
    private float updateInterval = 0.25f;

    private const float SampleStep = 0.4f;    // 道の区切り（m）
    private const float CornerRadius = 0.8f;  // 曲がり角を丸める長さ（m）
    private const float StartGap = 1f;        // 足元には出さない（m）
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    private NavMeshPath path;
    private MaterialPropertyBlock block;
    private float nextUpdate;
    private float pathLength;

    private readonly List<Vector3> points = new List<Vector3>();   // 床に沿った道（プレイヤー → 目的地）
    private readonly List<float> distances = new List<float>();    // それぞれの点の、始点からの道のり

    /// <summary>道しるべが出ているか</summary>
    public bool IsVisible { get; private set; }

    /// <summary>目的地までの道が見つかっているか</summary>
    public bool HasPath { get; private set; }

    /// <summary>虫が流れていく道（プレイヤー側から目的地へ）</summary>
    public IReadOnlyList<Vector3> Points => points;

    /// <summary>from（プレイヤーの体の中心）から to（目的地の近く）までの道しるべを出す。毎フレーム呼んでよい</summary>
    public void Show(Vector3 from, Vector3 to)
    {
        if (Time.time >= nextUpdate)
        {
            nextUpdate = Time.time + updateInterval;
            Rebuild(from, to);
        }
        if (HasPath) Animate();
    }

    public void Hide()
    {
        HasPath = false;
        IsVisible = false;
        nextUpdate = 0f;
        points.Clear();
        distances.Clear();
        if (flies == null) return;
        foreach (Renderer fly in flies)
            if (fly != null) SetActive(fly.gameObject, false);
    }

    private static void SetActive(GameObject go, bool active)
    {
        if (go.activeSelf != active) go.SetActive(active);
    }

    // ───────── 道を調べる ─────────

    private void Rebuild(Vector3 from, Vector3 to)
    {
        if (path == null) path = new NavMeshPath();

        if (!NavMesh.SamplePosition(from + Vector3.down, out NavMeshHit start, 3f, NavMesh.AllAreas)
            || !NavMesh.SamplePosition(to + Vector3.down * 0.8f, out NavMeshHit goal, 3f, NavMesh.AllAreas)
            || !NavMesh.CalculatePath(start.position, goal.position, NavMesh.AllAreas, path)
            || path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 2)
        {
            Hide();
            nextUpdate = Time.time + updateInterval;
            return;
        }

        SamplePath(Rounded(path.corners));
        if (points.Count < 2)
        {
            Hide();
            nextUpdate = Time.time + updateInterval;
            return;
        }

        HasPath = true;
        IsVisible = true;
    }

    /// <summary>曲がり角を、なめらかな曲線にする（壁に寄りすぎないよう、丸める長さは短くする）</summary>
    private static List<Vector3> Rounded(Vector3[] corners)
    {
        List<Vector3> result = new List<Vector3> { corners[0] };
        for (int i = 1; i < corners.Length - 1; i++)
        {
            Vector3 corner = corners[i];
            Vector3 before = Vector3.MoveTowards(corner, corners[i - 1], Mathf.Min(CornerRadius, Vector3.Distance(corner, corners[i - 1]) * 0.5f));
            Vector3 after = Vector3.MoveTowards(corner, corners[i + 1], Mathf.Min(CornerRadius, Vector3.Distance(corner, corners[i + 1]) * 0.5f));
            const int Segments = 6;
            for (int k = 0; k <= Segments; k++)
            {
                float t = k / (float)Segments;
                result.Add(Vector3.Lerp(Vector3.Lerp(before, corner, t), Vector3.Lerp(corner, after, t), t));
            }
        }
        result.Add(corners[corners.Length - 1]);
        return result;
    }

    /// <summary>道を一定の間隔で区切り、床の高さに合わせる</summary>
    private void SamplePath(List<Vector3> line)
    {
        points.Clear();
        distances.Clear();

        float total = 0f;
        for (int i = 1; i < line.Count; i++) total += Vector3.Distance(line[i - 1], line[i]);
        pathLength = total;

        int mask = ~(1 << 2);
        int items = LayerMask.NameToLayer("Items");
        if (items >= 0) mask &= ~(1 << items);

        int segment = 1;
        float passed = 0f; // line[segment - 1] までの道のり
        for (float d = 0f; ; d += SampleStep)
        {
            float at = Mathf.Min(d, total);
            while (segment < line.Count - 1 && passed + Vector3.Distance(line[segment - 1], line[segment]) < at)
            {
                passed += Vector3.Distance(line[segment - 1], line[segment]);
                segment++;
            }
            float length = Vector3.Distance(line[segment - 1], line[segment]);
            Vector3 point = Vector3.Lerp(line[segment - 1], line[segment], length > 0.0001f ? (at - passed) / length : 0f);

            // 足元（プレイヤーの体の中）は床を調べない
            if (at > 0.8f && Physics.Raycast(point + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 1.5f, mask, QueryTriggerInteraction.Ignore))
                point.y = hit.point.y;

            points.Add(point);
            distances.Add(at);
            if (at >= total) break;
        }
    }

    // ───────── 虫の動き ─────────

    private void Animate()
    {
        if (flies == null || flies.Length == 0) return;
        if (block == null) block = new MaterialPropertyBlock();

        int perSpot = Mathf.Max(1, fliesPerSpot);
        int spots = Mathf.Max(1, flies.Length / perSpot);
        float reach = Mathf.Min(range, spots * spacing); // 部品の数で出せる長さ
        Camera view = Camera.main;
        float time = Time.time;

        // 湧き口 k は、目的地から k × 間隔 の場所。近くにある物だけを、部品に割り当てる（k を部品の数で割った余りで決めるので、入れ替わらない）
        int nearest = Mathf.FloorToInt((pathLength - StartGap) / spacing);
        for (int slot = 0; slot < spots; slot++)
        {
            int k = nearest - Mathf.FloorToInt(Mathf.Repeat(nearest - slot, spots));
            float spotAlong = pathLength - k * spacing;
            bool used = k >= 0 && spotAlong >= StartGap && spotAlong <= reach;
            // 手前と遠くの端は、だんだん薄くする
            float edge = used ? Mathf.Clamp01((spotAlong - StartGap) / 0.8f + 0.2f) * Mathf.Clamp01((reach - spotAlong) / 2f) : 0f;

            for (int j = 0; j < perSpot; j++)
            {
                int index = slot * perSpot + j;
                Renderer fly = flies[index];
                if (fly == null) continue;
                if (edge <= 0.01f)
                {
                    SetActive(fly.gameObject, false);
                    continue;
                }

                // 湧き口と虫の番号で、ばらつきを決める
                int seed = k * perSpot + j;
                float a = Hash(seed, 1), b = Hash(seed, 2), c = Hash(seed, 3), d = Hash(seed, 4), e = Hash(seed, 5);

                float life = Mathf.Repeat(time * Mathf.Lerp(riseRate.x, riseRate.y, a) + b, 1f); // 0 = 湧いた直後、1 = 消える
                PointAt(Mathf.Min(spotAlong + life * drift, pathLength), out Vector3 point, out Vector3 side);

                float sway = (c - 0.5f) * spread + Mathf.Sin(time * 2.5f + seed) * 0.08f;
                float height = 0.04f + Mathf.Pow(life, 0.75f) * Mathf.Lerp(riseHeight.x, riseHeight.y, d)
                               + Mathf.Cos(time * 3.2f + seed * 1.3f) * 0.04f;
                Vector3 position = point + side * sway + Vector3.up * height;

                Transform t = fly.transform;
                t.position = position;
                if (view != null) t.rotation = view.transform.rotation;
                t.localScale = Vector3.one * Mathf.Lerp(flySize.x, flySize.y, e);

                float fade = Mathf.Clamp01(life * 5f) * Mathf.Clamp01((1f - life) * 2.5f);
                block.SetFloat(IntensityId, fade * edge * brightness);
                fly.SetPropertyBlock(block);
                SetActive(fly.gameObject, fade > 0.01f);
            }
        }
        for (int i = spots * perSpot; i < flies.Length; i++)
            if (flies[i] != null) SetActive(flies[i].gameObject, false);
    }

    /// <summary>始点から distance（m）の、道の上の点と、横の向き</summary>
    private void PointAt(float distance, out Vector3 point, out Vector3 side)
    {
        int i = 1;
        while (i < points.Count - 1 && distances[i] < distance) i++;
        float span = distances[i] - distances[i - 1];
        point = Vector3.Lerp(points[i - 1], points[i], span > 0.0001f ? Mathf.Clamp01((distance - distances[i - 1]) / span) : 0f);
        Vector3 forward = points[i] - points[i - 1];
        forward.y = 0f;
        side = forward.sqrMagnitude > 0.0001f ? Vector3.Cross(Vector3.up, forward.normalized) : Vector3.right;
    }

    /// <summary>番号ごとに決まった、0〜1 のばらつき</summary>
    private static float Hash(int index, int salt)
    {
        return Mathf.Repeat(Mathf.Sin(index * 12.9898f + salt * 78.233f) * 43758.5453f, 1f);
    }
}
