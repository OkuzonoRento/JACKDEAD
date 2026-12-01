using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

/// <summary>
/// 敵の出入り（REPO と同じ仕組み）。ゲームシーンの MapGenerator に付いていて、数値は Inspector で直せる。
/// ・倒すと、敵のティア（出現設定の Tier 1〜3）に応じた金額の物を落とす。同じ敵からは 3 回まで
/// ・倒した敵は、時間がたつと出直す（倒した場合は長く待つ）。自分たちから 2 部屋以上離れた所に出る
/// ・待ち時間は、ステージに長くいるほど短くなり（33分で 0）、大きな音を立てるたびに縮む
/// ・しばらく誰にも近づかず、追ってもいない敵は、姿を消してから別の場所に出直す
/// マルチプレイ：決めるのはホストだけで、出直し・姿を消す・倒れたを参加者へ知らせる。
/// </summary>
public class EnemyDirector : MonoBehaviour
{
    [Serializable]
    public class Drop
    {
        public ItemDataAsset item;
        [Tooltip("金額の下限（レベル1の基準。レベルの価格倍率が掛かる）")]
        [Min(0)] public int minValue;
        [Tooltip("金額の上限")]
        [Min(0)] public int maxValue;
    }

    [Header("倒すと落とす物（上から Tier 1・2・3）")]
    public Drop[] drops =
    {
        new Drop { minValue = 200, maxValue = 300 },
        new Drop { minValue = 350, maxValue = 450 },
        new Drop { minValue = 550, maxValue = 750 },
    };
    [Min(0), Tooltip("同じ敵が1ステージで落とす回数の上限")] public int maxDropsPerEnemy = 3;
    [Min(0f), Tooltip("倒れてから落とすまで（弾けて消える瞬間に合わせる）")] public float dropDelay = 1.2f;
    [Min(0f), Tooltip("落としてから、ぶつけても爆発に巻き込まれても傷まない時間（秒）")] public float dropInvincibleSeconds = 3f;

    [Header("出直し（秒）")]
    [Min(0f), Tooltip("倒したとき")] public float respawnAfterKill = 600f;
    [Min(0f), Tooltip("姿を消したとき")] public float respawnAfterDespawn = 120f;
    [Min(1f), Tooltip("ステージにこの時間いると、待ち時間が 0 になる（それまで少しずつ短くなる）")] public float instantAfterSeconds = 1980f;
    [Min(0f), Tooltip("大きな音を立てた1秒ごとに、待ち時間を縮める秒数")] public float noiseShortenSeconds = 5f;
    [Min(0f), Tooltip("縮める音の大きさ（聞こえる距離 m）の下限")] public float noiseMinLoudness = EnemyNoise.ItemImpact;
    [Min(0), Tooltip("プレイヤーとトラックから、これ以上（部屋数）離れた部屋に出直す")] public int respawnMinRooms = 2;

    [Header("姿を消す")]
    [Tooltip("誰にも近づかず、追ってもいない時間がこれ（秒。この範囲でランダム）を超えると消える")] public Vector2 despawnAfter = new Vector2(180f, 300f);
    [Min(0f), Tooltip("この距離（m）に誰かがいる間は、数えない")] public float despawnPauseDistance = 20f;

    private class Slot
    {
        public GameObject prefab;
        public int tier;
        public int baseId;
        public int generation;
        public EnemyBrain brain;
        public int dropped;
        public bool waiting;
        public float waited;
        public float need;
        public float idle;
        public float idleLimit;
    }

    private const int GenerationStep = 1000000; // 出直すたびに ID を変える（前の敵への知らせが混ざらないように）
    private const float CheckInterval = 0.5f;

    private readonly List<Slot> slots = new List<Slot>();
    private readonly List<ulong> remoteIds = new List<ulong>();
    private readonly List<Vector3> players = new List<Vector3>();
    private MapGenerator map;
    private float stageTime;
    private float checkTimer;
    private float lastNoise = -10f;

    public static EnemyDirector Instance { get; private set; }

    /// <summary>決めるのは、ソロかホスト</summary>
    private static bool Authority
    {
        get
        {
            NetworkSession net = NetworkSession.Instance;
            return net == null || !net.IsOnline || net.IsHost;
        }
    }

    private void Awake()
    {
        Instance = this;
        map = GetComponent<MapGenerator>();
    }

    private void OnEnable() => EnemyNoise.Heard += OnNoise;
    private void OnDisable() => EnemyNoise.Heard -= OnNoise;

    /// <summary>マップを作り直すとき：前のステージの分を忘れる</summary>
    public void Clear()
    {
        StopAllCoroutines();
        slots.Clear();
        stageTime = 0f;
    }

    /// <summary>ステージの最初に出した敵を覚える（全員の画面で、同じ順に呼ぶ）</summary>
    public void Register(GameObject prefab, int tier, EnemyBrain brain)
    {
        if (map == null) map = GetComponent<MapGenerator>();
        slots.Add(new Slot { prefab = prefab, tier = tier, baseId = brain.NetId, brain = brain, idleLimit = RollIdleLimit() });
    }

    private float RollIdleLimit() => Random.Range(despawnAfter.x, Mathf.Max(despawnAfter.x, despawnAfter.y));

    /// <summary>ホスト／ソロ：敵が倒された</summary>
    public void Killed(EnemyBrain brain, Vector3 position)
    {
        Slot slot = slots.Find(s => s.brain == brain);
        if (slot == null) return;

        StartWaiting(slot, respawnAfterKill);
        if (slot.dropped >= maxDropsPerEnemy) return;
        slot.dropped++;
        StartCoroutine(DropAfter(position, slot.tier));
    }

    private static void StartWaiting(Slot slot, float seconds)
    {
        slot.brain = null;
        slot.waiting = true;
        slot.waited = 0f;
        slot.need = seconds;
    }

    private void OnNoise(Vector3 position, float loudness)
    {
        if (EnemyNoise.IsLure || loudness < noiseMinLoudness || Time.time - lastNoise < 1f) return;
        lastNoise = Time.time;
        foreach (Slot slot in slots)
        {
            if (slot.waiting) slot.waited += noiseShortenSeconds;
        }
    }

    private void Update()
    {
        if (slots.Count == 0 || !Authority) return;

        stageTime += Time.deltaTime;
        checkTimer += Time.deltaTime;
        if (checkTimer < CheckInterval) return;
        float dt = checkTimer;
        checkTimer = 0f;

        CollectPlayers();

        foreach (Slot slot in slots)
        {
            if (slot.waiting)
            {
                slot.waited += dt;
                float need = slot.need * Mathf.Clamp01(1f - stageTime / instantAfterSeconds);
                if (slot.waited >= need) Respawn(slot);
            }
            else if (slot.brain == null)
            {
                StartWaiting(slot, respawnAfterDespawn); // 知らせのないまま消えた（落下など）
            }
            else
            {
                // 追っている間は数え直し、誰かが近くにいる間は止める
                if (slot.brain.IsChasing) slot.idle = 0f;
                else if (!AnyPlayerWithin(slot.brain.transform.position, despawnPauseDistance)) slot.idle += dt;
                if (slot.idle >= slot.idleLimit)
                {
                    slot.brain.Despawn();
                    StartWaiting(slot, respawnAfterDespawn);
                }
            }
        }
    }

    /// <summary>生きているプレイヤーの位置</summary>
    private void CollectPlayers()
    {
        players.Clear();
        PlayerController local = FindAnyObjectByType<PlayerController>();
        if (local != null && !local.IsDown) players.Add(local.transform.position);
        if (RemotePlayerSync.Instance == null) return;
        RemotePlayerSync.Instance.GetAliveRemoteIds(remoteIds);
        foreach (ulong id in remoteIds)
        {
            if (RemotePlayerSync.Instance.TryGetBodyPosition(id, out Vector3 position)) players.Add(position);
        }
    }

    private bool AnyPlayerWithin(Vector3 position, float distance)
    {
        foreach (Vector3 player in players)
        {
            if ((player - position).sqrMagnitude <= distance * distance) return true;
        }
        return false;
    }

    // ───────── 出直し ─────────

    private void Respawn(Slot slot)
    {
        if (slot.prefab == null || !TryPickRespawnPoint(out Vector3 position)) return; // 場所がなければ、次の機会に

        slot.generation++;
        float yaw = Random.Range(0f, 360f);
        Create(slot, position, yaw);
        GameplaySync.NotifyEnemySpawn(slot.baseId + slot.generation * GenerationStep, slots.IndexOf(slot), position, yaw);
        Debug.Log($"[敵] 出直しました（Tier {slot.tier}）: {position}");
    }

    /// <summary>参加者：ホストが敵を出直させた</summary>
    public void SpawnRemote(int netId, int slotIndex, Vector3 position, float yaw)
    {
        if (slotIndex < 0 || slotIndex >= slots.Count || EnemyBrain.Find(netId) != null) return;
        Slot slot = slots[slotIndex];
        slot.generation = (netId - slot.baseId) / GenerationStep;
        Create(slot, position, yaw);
    }

    private void Create(Slot slot, Vector3 position, float yaw)
    {
        GameObject obj = Instantiate(slot.prefab, position, Quaternion.Euler(0f, yaw, 0f), transform);
        EnemyBrain brain = obj.GetComponent<EnemyBrain>();
        if (brain == null) brain = obj.AddComponent<EnemyBrain>();
        brain.Init(slot.baseId + slot.generation * GenerationStep);
        slot.brain = brain;
        slot.waiting = false;
        slot.idle = 0f;
        slot.idleLimit = RollIdleLimit();
    }

    /// <summary>
    /// 全員とトラックから respawnMinRooms 部屋以上離れた部屋の中から選ぶ。
    /// そういう部屋がなければ 1 部屋以上、それもなければ一番遠い部屋
    /// </summary>
    private bool TryPickRespawnPoint(out Vector3 position)
    {
        position = Vector3.zero;
        if (map == null) return false;
        List<MapGenerator.GeneratedRoom> rooms = map.GetSpawnedRooms();
        if (rooms.Count == 0) return false;

        List<Vector2Int> occupied = new List<Vector2Int>();
        foreach (Vector3 player in players) occupied.Add(NearestRoom(rooms, player).gridPos);
        if (map.GetBusGridPos().HasValue) occupied.Add(map.GetBusGridPos().Value);

        List<MapGenerator.GeneratedRoom> candidates = new List<MapGenerator.GeneratedRoom>();
        for (int need = respawnMinRooms; need >= 1 && candidates.Count == 0; need--)
        {
            candidates = rooms.FindAll(r => RoomsFrom(r.gridPos, occupied) >= need);
        }
        if (candidates.Count == 0)
        {
            int best = -1;
            foreach (MapGenerator.GeneratedRoom room in rooms) best = Mathf.Max(best, RoomsFrom(room.gridPos, occupied));
            candidates = rooms.FindAll(r => RoomsFrom(r.gridPos, occupied) == best);
        }

        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (map.TryGetEnemyPoint(candidates[Random.Range(0, candidates.Count)], Random.insideUnitCircle, out position)) return true;
        }
        return false;
    }

    private static MapGenerator.GeneratedRoom NearestRoom(List<MapGenerator.GeneratedRoom> rooms, Vector3 position)
    {
        MapGenerator.GeneratedRoom best = rooms[0];
        float bestDistance = float.MaxValue;
        foreach (MapGenerator.GeneratedRoom room in rooms)
        {
            Vector3 d = room.worldPos - position;
            d.y = 0f;
            if (d.sqrMagnitude < bestDistance) { bestDistance = d.sqrMagnitude; best = room; }
        }
        return best;
    }

    /// <summary>いちばん近い相手の部屋まで、部屋いくつ分か（縦横の合計）</summary>
    private static int RoomsFrom(Vector2Int room, List<Vector2Int> others)
    {
        int nearest = int.MaxValue;
        foreach (Vector2Int other in others)
        {
            nearest = Mathf.Min(nearest, Mathf.Abs(room.x - other.x) + Mathf.Abs(room.y - other.y));
        }
        return nearest;
    }

    // ───────── 落とし物 ─────────

    private IEnumerator DropAfter(Vector3 position, int tier)
    {
        yield return new WaitForSeconds(dropDelay);
        SpawnDrop(position, tier);
    }

    private void SpawnDrop(Vector3 position, int tier)
    {
        if (drops == null || drops.Length == 0 || map == null) return;
        Drop drop = drops[Mathf.Clamp(tier - 1, 0, drops.Length - 1)];
        if (drop == null || drop.item == null || drop.item.ItemPrefab == null)
        {
            Debug.LogWarning($"[敵] Tier {tier} の落とし物が設定されていません（JackDead/Game/敵の落とし物を作成）。");
            return;
        }

        int value = map.ScaleToCurrentPrice(Random.Range(drop.minValue, drop.maxValue + 1));
        Vector3 from = position + Vector3.up * 0.8f;
        Vector3 velocity = new Vector3(Random.Range(-0.6f, 0.6f), 2.2f, Random.Range(-0.6f, 0.6f));

        GameObject obj = Instantiate(drop.item.ItemPrefab, from, Quaternion.identity, transform);
        obj.layer = LayerMask.NameToLayer("Items");
        Item item = obj.GetComponent<Item>();
        if (item == null) item = obj.AddComponent<Item>();
        item.SetItemData(drop.item);
        item.NetId = GameplaySync.AllocateDropId();
        item.SetValue(value);
        item.MakeInvincible(dropInvincibleSeconds);

        Rigidbody body = obj.GetComponent<Rigidbody>();
        if (body == null) body = obj.AddComponent<Rigidbody>();
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.linearVelocity = velocity;

        GameplaySync.NotifyItemDropped(item, drop.item, from, velocity, -1f, value);
        Debug.Log($"[敵] Tier {tier} が {drop.item.ItemName} を落としました（${value:N0}）。");
    }
}
