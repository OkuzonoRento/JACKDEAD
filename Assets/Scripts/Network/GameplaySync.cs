using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ゲーム中の出来事（アイテムの拾得・投擲、スロットの稼働）を他プレイヤーへ同期する。
/// マップとスクラップ・スロットの配置は共通シードで全員同じになるので、それぞれに連番ID（NetId）を振り、
/// 「どれが拾われた／どれが回っている」をIDで伝える。参加者のイベントはホストが中継する。
/// ゲームシーンに入ったときに NetworkSession が自動生成する。
/// </summary>
public class GameplaySync : MonoBehaviour
{
    private const string MsgEvent = "jd.ev";
    // NetId の範囲：マップのスクラップ＝ステージ番号×100000＋連番（ステージごとに重ならない）/ 落とした物＝10億＋席番号×1億＋連番
    private const int DropIdBase = 1000000000;
    private const int DropIdStride = 100000000;

    private enum EventType : byte
    {
        ItemPick = 1,   // id = Item.NetId
        ItemDrop = 2,   // id = 新しいNetId / text = ItemDataAsset名 / v1 = 位置 / v2 = 初速
        SlotBegin = 3,  // id = SlotMachineController.NetId
        SlotRoll = 4,   // id = 同上 / text = 各リールの出目（カンマ区切り）
        SlotEnd = 5,
        PickRequest = 6, // 参加者 → ホスト：このアイテムを拾いたい（id = Item.NetId）
        PickGrant = 7,   // ホスト → 要求者：拾ってよい
        PickDeny = 8,    // ホスト → 要求者：先に他の人が拾った
        MoneyDelta = 9,  // id = 共有所持金の増減額
        ItemSettle = 10, // id = NetId / v1 = 静止した位置 / v2 = 静止した回転（オイラー角）
        PlayerDead = 11,  // id = 倒れたプレイヤーの席番号（clientId）
        PlayerAlive = 12, // id = 復活したプレイヤーの席番号
        EnemyPose = 13,   // id = 敵のNetId / v1 = 位置 / v2 = (向きY, 状態, 0)。ホスト → 参加者
        Explosion = 14,   // id = 持っていた人の席番号+1 / v1 = 爆発位置 / v2 = (半径, 最大ダメージ, 0)。所持中の爆弾が爆発したとき
        Voice = 15,       // v1 = 音が出た位置 / v2 = (音の大きさ, 0, 0)。参加者 → ホストだけ（敵が声やジャンプの音などに反応するため）
        ItemPose = 16,    // id = アイテムのID / v1 = 位置 / v2 = 回転（オイラー角）。落とした／投げた本人 → 全員。動いている間、短い間隔で送る
        ItemValue = 17,   // id = アイテムのID / text = "傷んで変わった売値（0 = 壊れた）|壊した金額を数える席番号（無ければ -1）"。受け持つ人 → 全員
        PlayerStun = 18,  // id = 当てられたプレイヤーの席番号 / v1.x = スタンする秒数。投げた本人 → 当てられた人
        EnemyHit = 19,    // id = 敵のNetId / v1 = (ダメージ, スタン秒数, 0) / v2 = 当たった場所。参加者 → ホストだけ（敵を動かしているのはホスト）
        SlotWin = 20,     // id = SlotMachineController.NetId / text = 獲得額 / v1 = (当たりの大きさ, 出目の倍率, ドーパミンの上乗せ)
        LeverHold = 21,   // id = ステージ番号 / v1 = (長押しの進み具合, 引けないのに操作したら 1, 0)。出発レバーを触っている本人 → 全員
        DepartCountdown = 22, // id = ステージ番号 / v1 = (出発までの秒数, 引いた人の席番号, 0)。全員がそろわないうちに引いた本人 → 全員
        DepartBoarded = 23,   // id = ステージ番号 / v1.x = 乗った人の席番号。カウントダウン中にトラックへ乗った本人 → 全員
        PenaltyStop = 24,     // id = クリアしたステージ番号 / v1 = (席番号, 出た罰, 0)。ノルマ割れの罰スロットを止めた本人 → 全員
        StageRecordShare = 25, // id = クリアしたステージ番号 / text = StageRecord / v1.x = 席番号。出発のとき本人 → 全員
        EnemyKilled = 26,     // ホスト → 投げた物で敵を倒した参加者
        EnemyHurt = 27,       // id = 敵のNetId / v1 = 当たった場所。ホスト → 参加者（当てた手応えを全員の画面に出す）
        EnemySpawn = 28,      // id = 新しい敵のNetId / v1 = 位置 / v2 = (向きY, 最初に出した順の番号, 0)。出直し。ホスト → 参加者
        BoxHit = 29,          // id = 当てられたプレイヤーの席番号 / v1 = (ダメージ, スタン秒数, 箱の持ち主の席番号)。箱を受け持つ人 → 当てられた人
        GunFire = 30,         // id = 撃った人の席番号 / v1 = 銃口の位置 / v2 = 向き / text = 散らばりの番号。撃った本人 → 全員
        GunHit = 31,          // id = 撃たれたプレイヤーの席番号 / v1 = 吹き飛ぶ速さ / v2 = (ダメージ, 撃った人の席番号, 0)。撃った本人 → 撃たれた人
        MapDiscover = 32      // id = ステージ番号 / text = 地図で新しく分かったもの（「R x,y」＝入った部屋、「I ID」＝見つけた物。; で区切る）。見た本人 → 全員
    }

    private struct NetEvent
    {
        public EventType type;
        public int id;
        public string text;
        public Vector3 v1;
        public Vector3 v2;
    }

    public static GameplaySync Instance { get; private set; }

    private NetworkManager networkManager;
    private int dropCounter;
    private static Dictionary<string, ItemDataAsset> itemDataByName;

    // ホストが管理する「すでに誰かが拾ったアイテムID」。同時に拾っても先着1人だけが取れるようにする
    private readonly HashSet<int> claimedIds = new HashSet<int>();
    // 参加者側：ホストの許可待ちのアイテム
    private readonly Dictionary<int, Item> pendingPicks = new Dictionary<int, Item>();

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        networkManager = NetworkManager.Singleton;
        if (networkManager == null || !networkManager.IsListening)
        {
            Destroy(gameObject);
            return;
        }

        networkManager.CustomMessagingManager.RegisterNamedMessageHandler(MsgEvent, OnEventMessage);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;

        if (networkManager != null && networkManager.CustomMessagingManager != null)
        {
            networkManager.CustomMessagingManager.UnregisterNamedMessageHandler(MsgEvent);
        }
    }

    // ------------------------------------------------------------------
    // 呼び出し口（オフライン・未接続のときは何もしない）
    // ------------------------------------------------------------------

    // 倒れている（観戦中の）プレイヤーの席番号
    private readonly HashSet<ulong> deadClients = new HashSet<ulong>();

    public static bool IsDead(ulong clientId)
    {
        return Instance != null && Instance.deadClients.Contains(clientId);
    }

    /// <summary>自分が倒れた／復活したことを全員へ伝える</summary>
    public static void NotifyLocalDead(bool dead)
    {
        if (Instance == null || Instance.networkManager == null) return;

        ulong me = Instance.networkManager.LocalClientId;
        if (dead) Instance.deadClients.Add(me); else Instance.deadClients.Remove(me);
        Instance.Send(new NetEvent { type = dead ? EventType.PlayerDead : EventType.PlayerAlive, id = (int)me });
    }

    /// <summary>プレイヤーが落とした／投げたアイテム用の、全員で重ならないID</summary>
    public static int AllocateDropId()
    {
        if (Instance == null || Instance.networkManager == null) return 0;
        Instance.dropCounter++;
        return DropIdBase + (int)Instance.networkManager.LocalClientId * DropIdStride + Instance.dropCounter;
    }

    /// <summary>そのアイテムIDが、その席の人が落とした（投げた）物のIDか</summary>
    public static bool IsDroppedBy(int netId, ulong clientId)
    {
        return netId > DropIdBase && (ulong)((netId - DropIdBase) / DropIdStride) == clientId;
    }

    /// <summary>自分が落とした（投げた）物か（マルチプレイ中だけ）</summary>
    public static bool IsDroppedByMe(int netId)
    {
        return Instance != null && Instance.networkManager != null && IsDroppedBy(netId, Instance.networkManager.LocalClientId);
    }

    /// <summary>プレイヤーが落とした（投げた）物のIDか</summary>
    public static bool IsDropId(int netId) => netId > DropIdBase;

    /// <summary>その物を落とした（投げた）人の席番号。マップに置かれた物などは -1</summary>
    public static long DropperSeat(int netId) => IsDropId(netId) ? (netId - DropIdBase) / DropIdStride : -1;

    /// <summary>
    /// この物の傷みを、このPCが決めるか。落とした物は落とした人、マップに置かれた物と、落とした人が抜けた物はホスト。
    /// ソロや同期しない物は、いつも true
    /// </summary>
    public static bool OwnsItemDamage(int netId)
    {
        if (Instance == null || netId == 0) return true;
        NetworkManager net = Instance.networkManager;
        if (net == null || !net.IsListening) return true;

        long dropper = DropperSeat(netId);
        if (dropper == (long)net.LocalClientId) return true;
        if (!net.IsHost) return false;
        return dropper < 0 || !net.ConnectedClients.ContainsKey((ulong)dropper);
    }

    /// <summary>
    /// 拾う前の確認。他の人がすでに拾っていたら true（拾えない）。ホストが自分で拾うとき用
    /// </summary>
    public static bool IsClaimed(Item item)
    {
        return Instance != null && item != null && item.NetId != 0
            && Instance.networkManager != null && Instance.networkManager.IsHost
            && Instance.claimedIds.Contains(item.NetId);
    }

    /// <summary>
    /// 参加者がアイテムを拾うときは、ホストの許可が要る。許可待ちにした（＝呼び出し側はここで中断する）なら true。
    /// ホスト・オフライン・同期対象外のアイテムは false（そのまま拾ってよい）
    /// </summary>
    public static bool RequestPickIfClient(Item item)
    {
        if (Instance == null || item == null || item.NetId == 0) return false;
        if (Instance.networkManager == null || Instance.networkManager.IsHost) return false;

        // 返事待ちの間に連打されても、要求は1回だけ
        if (Instance.pendingPicks.ContainsKey(item.NetId)) return true;

        Instance.pendingPicks[item.NetId] = item;
        Instance.Send(new NetEvent { type = EventType.PickRequest, id = item.NetId });
        return true;
    }

    /// <summary>ホストが自分で拾ったとき、全員に知らせる</summary>
    public static void NotifyItemPicked(Item item)
    {
        if (Instance == null || item == null || item.NetId == 0) return;
        Instance.claimedIds.Add(item.NetId);
        Instance.Send(new NetEvent { type = EventType.ItemPick, id = item.NetId });
    }

    /// <param name="bombFuse">時限爆弾なら導火線の残り（秒）。負なら指定なし</param>
    /// <param name="value">その1個の売値。負なら基準の価格</param>
    /// <param name="thrown">投げた（ラジオは、全員の画面で鳴り出す）</param>
    /// <param name="charge">弾の数（負なら、新しい物の数）</param>
    public static void NotifyItemDropped(Item item, ItemDataAsset data, Vector3 position, Vector3 velocity, float bombFuse = -1f, int value = -1, bool thrown = false, int charge = -1)
    {
        if (Instance == null || item == null || item.NetId == 0 || data == null) return;
        Instance.claimedIds.Remove(item.NetId);
        // 爆弾は、最後に投げた（置いた）人を覚える。敵が投げた物と、倒れて落とした物は、誰の物でもない
        long owner = -1;
        BombBox bomb = item.GetComponent<BombBox>();
        if (bomb != null && !bomb.FromEnemy)
        {
            PlayerController local = FindAnyObjectByType<PlayerController>();
            if (local != null && !local.IsDown) owner = LocalSeat;
            bomb.OwnerId = owner;
        }

        // "アセット名|導火線の残り|売値|爆弾の持ち主の席番号|投げたか(1/0)|弾の数"
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        string text = $"{data.name}|{bombFuse.ToString("F2", invariant)}|{value.ToString(invariant)}|{owner.ToString(invariant)}|{(thrown ? 1 : 0)}|{charge.ToString(invariant)}";
        Instance.Send(new NetEvent
        {
            type = EventType.ItemDrop, id = item.NetId, text = text, v1 = position, v2 = velocity
        });

        // 着地点が全員でずれないよう、投げた本人のPCで静止した位置を後から全員へ配る
        if (item.GetComponent<DroppedItemSettler>() == null) item.gameObject.AddComponent<DroppedItemSettler>();
    }

    public static void NotifyItemSettled(Item item, Vector3 position, Vector3 eulerAngles)
    {
        if (Instance == null || item == null || item.NetId == 0) return;
        Instance.Send(new NetEvent { type = EventType.ItemSettle, id = item.NetId, v1 = position, v2 = eulerAngles });
    }

    /// <summary>落とした／投げた本人：動いているアイテムの位置と回転を、全員へ配る（短い間隔。止まっていても、止まるまで送る）</summary>
    public static void NotifyItemPose(Item item, Vector3 position, Vector3 eulerAngles)
    {
        if (Instance == null || item == null || item.NetId == 0) return;
        Instance.Send(new NetEvent { type = EventType.ItemPose, id = item.NetId, v1 = position, v2 = eulerAngles });
    }

    /// <summary>箱が他のプレイヤーに直撃した：当てられた人の画面で、ダメージとスタンを与える</summary>
    public static void NotifyBoxHit(ulong clientId, float damage, float stunSeconds, long ownerId)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.BoxHit, id = (int)clientId, v1 = new Vector3(damage, stunSeconds, ownerId) });
    }

    /// <summary>受け持つ人：傷んで売値が変わった（0 = 壊れた）ことを全員へ伝える</summary>
    /// <param name="creditSeat">減った額を「壊した金額」に数える人の席番号（無ければ -1）</param>
    public static void NotifyItemValue(Item item, int value, long creditSeat)
    {
        if (Instance == null || item == null || item.NetId == 0) return;
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        Instance.Send(new NetEvent
        {
            type = EventType.ItemValue, id = item.NetId, text = $"{value.ToString(invariant)}|{creditSeat.ToString(invariant)}"
        });
    }

    /// <summary>投げた物を他のプレイヤーに当てた：当てられた人の画面でスタンさせる</summary>
    public static void NotifyPlayerStun(ulong clientId, float seconds)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.PlayerStun, id = (int)clientId, v1 = new Vector3(seconds, 0f, 0f) });
    }

    /// <summary>銃を撃った：他の人の画面にも、銃口の光と音を出す</summary>
    public static void NotifyGunFire(Vector3 muzzle, Vector3 forward, int seed)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.GunFire, id = (int)LocalSeat, v1 = muzzle, v2 = forward,
            text = seed.ToString(System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    /// <summary>銃が他のプレイヤーに当たった：撃たれた人の画面で、ダメージを受けて吹き飛ぶ</summary>
    public static void NotifyGunHit(ulong clientId, float damage, Vector3 launch)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.GunHit, id = (int)clientId, v1 = launch, v2 = new Vector3(damage, LocalSeat, 0f) });
    }

    /// <summary>投げた物・撃った弾を敵に当てた：ソロとホストはその場で、参加者はホストに頼んで、ダメージとスタンを与える</summary>
    /// <param name="push">敵を押す速さ（撃ったとき）</param>
    public static void HitEnemy(EnemyBrain enemy, float damage, float stunSeconds, Vector3 hitPoint, Vector3 push = default)
    {
        if (enemy == null) return;

        // 当てた本人の画面は、少し揺らす
        HitFeedback feedback = FindAnyObjectByType<HitFeedback>();
        if (feedback != null) feedback.Impact(0.12f);

        if (Instance == null || Instance.networkManager == null || !Instance.networkManager.IsListening
            || Instance.networkManager.IsHost)
        {
            if (enemy.TakeThrownHit(damage, stunSeconds, hitPoint, ulong.MaxValue, push)) StageRecords.AddKill();
            return;
        }

        enemy.ShowHurt(hitPoint); // 参加者：当てた本人には、待たせずに手応えを出す
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        string pushText = push == Vector3.zero ? "" : $"{push.x.ToString("F2", invariant)}|{push.y.ToString("F2", invariant)}|{push.z.ToString("F2", invariant)}";
        Instance.WriteAndSend(
            new NetEvent { type = EventType.EnemyHit, id = enemy.NetId, text = pushText, v1 = new Vector3(damage, stunSeconds, 0f), v2 = hitPoint },
            NetworkManager.ServerClientId);
    }

    /// <summary>ホスト：倒れた・姿を消した敵が出直した</summary>
    public static void NotifyEnemySpawn(int enemyId, int slotIndex, Vector3 position, float yaw)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.EnemySpawn, id = enemyId, v1 = position, v2 = new Vector3(yaw, slotIndex, 0f) });
    }

    /// <summary>ホスト：敵に攻撃が当たったことを、参加者へ知らせる（手応えを出し済みの人は除く）</summary>
    public static void NotifyEnemyHurt(int enemyId, Vector3 hitPoint, ulong exceptClientId)
    {
        if (Instance == null || Instance.networkManager == null || !Instance.networkManager.IsListening
            || !Instance.networkManager.IsHost) return;
        Instance.Relay(new NetEvent { type = EventType.EnemyHurt, id = enemyId, v1 = hitPoint }, exceptClientId);
    }

    /// <summary>ホスト：敵の位置・向き・状態を全員へ配る（参加者側の敵は見た目だけ）</summary>
    public static void NotifyEnemyPose(int enemyId, Vector3 position, float yaw, int state)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.EnemyPose, id = enemyId, v1 = position, v2 = new Vector3(yaw, state, 0f)
        });
    }

    /// <summary>持っていた爆弾が爆発したとき、周りの人にも爆発を伝える</summary>
    public static void NotifyExplosion(Vector3 position, float radius, float damage)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.Explosion, id = (int)(LocalSeat + 1), v1 = position, v2 = new Vector3(radius, damage, 0f)
        });
    }

    /// <summary>自分が地図で新しく見たものを、全員へ配る</summary>
    public static void NotifyMapDiscover(int stage, string text)
    {
        if (Instance == null || string.IsNullOrEmpty(text)) return;
        Instance.Send(new NetEvent { type = EventType.MapDiscover, id = stage, text = text });
    }

    /// <summary>自分の席番号（マルチプレイでなければ -1）</summary>
    public static long LocalSeat =>
        Instance != null && Instance.networkManager != null ? (long)Instance.networkManager.LocalClientId : -1;

    /// <summary>爆発で敵が倒れた：爆発させた人の記録に数える（敵を倒す判定をするのはホストだけ）</summary>
    public static void CreditEnemyKills(long ownerId, int count)
    {
        if (count <= 0 || ownerId < 0 || Instance == null || Instance.networkManager == null) return;
        for (int i = 0; i < count; i++)
        {
            if (ownerId == LocalSeat) StageRecords.AddKill();
            else if (Instance.networkManager.IsHost && Instance.networkManager.ConnectedClients.ContainsKey((ulong)ownerId))
                Instance.WriteAndSend(new NetEvent { type = EventType.EnemyKilled }, (ulong)ownerId);
        }
    }

    /// <summary>
    /// 自分が立てた音（声・ジャンプ・着地・物を落とすなど）を、敵に知らせる。敵の判断はホストが行うので、参加者はホストだけに送る
    /// </summary>
    public static void NotifyNoise(Vector3 position, float loudness)
    {
        if (Instance == null || Instance.networkManager == null || !Instance.networkManager.IsListening)
        {
            EnemyNoise.Emit(position, loudness); // ソロ
            return;
        }

        if (Instance.networkManager.IsHost)
        {
            EnemyNoise.Emit(position, loudness);
            return;
        }
        Instance.WriteAndSend(new NetEvent { type = EventType.Voice, v1 = position, v2 = new Vector3(loudness, 0f, 0f) }, NetworkManager.ServerClientId);
    }

    /// <summary>所持金は全員共通。増減分を全員へ配る</summary>
    public static void NotifyMoneyDelta(int amount)
    {
        if (Instance == null || amount == 0) return;
        Instance.Send(new NetEvent { type = EventType.MoneyDelta, id = amount });
    }

    /// <summary>出発レバーを長押ししている間、進み具合を全員へ配る（短い間隔で呼ぶ）</summary>
    public static void NotifyLeverHold(int stage, float progress)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.LeverHold, id = stage, v1 = new Vector3(progress, 0f, 0f) });
    }

    /// <summary>引けないのに出発レバーを操作した（がたつきを全員の画面で見せる）</summary>
    public static void NotifyLeverDenied(int stage)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.LeverHold, id = stage, v1 = new Vector3(0f, 1f, 0f) });
    }

    /// <summary>全員がそろわないうちに出発レバーを引いた：カウントダウンを全員で始める</summary>
    public static void NotifyDepartCountdown(int stage, float seconds)
    {
        if (Instance == null || Instance.networkManager == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.DepartCountdown, id = stage, v1 = new Vector3(seconds, Instance.networkManager.LocalClientId, 0f)
        });
    }

    /// <summary>カウントダウン中に、自分がトラックへ乗った</summary>
    public static void NotifyDepartBoarded(int stage, ulong clientId)
    {
        if (Instance == null) return;
        Instance.Send(new NetEvent { type = EventType.DepartBoarded, id = stage, v1 = new Vector3(clientId, 0f, 0f) });
    }

    /// <summary>リザルトの罰スロットで、自分のリールを止めた</summary>
    public static void NotifyPenaltyStop(int stage, int outcome)
    {
        if (Instance == null || Instance.networkManager == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.PenaltyStop, id = stage, v1 = new Vector3(Instance.networkManager.LocalClientId, outcome, 0f)
        });
    }

    /// <summary>出発のときに、自分のこのステージの記録を配る</summary>
    public static void NotifyStageRecord(int stage, StageRecord record)
    {
        if (Instance == null || Instance.networkManager == null) return;
        Instance.Send(new NetEvent
        {
            type = EventType.StageRecordShare, id = stage, text = record.Serialize(),
            v1 = new Vector3(Instance.networkManager.LocalClientId, 0f, 0f)
        });
    }

    public static void NotifySlotBegin(SlotMachineController slot)
    {
        if (Instance == null || slot == null || slot.NetId == 0) return;
        Instance.Send(new NetEvent { type = EventType.SlotBegin, id = slot.NetId });
    }

    public static void NotifySlotRoll(SlotMachineController slot, int[] results)
    {
        if (Instance == null || slot == null || slot.NetId == 0 || results == null) return;
        Instance.Send(new NetEvent { type = EventType.SlotRoll, id = slot.NetId, text = string.Join(",", results) });
    }

    /// <summary>当たった（再ロールを含む）。他の人の画面でも、台の演出を出す</summary>
    public static void NotifySlotWin(SlotMachineController slot, SlotWinInfo win)
    {
        if (Instance == null || slot == null || slot.NetId == 0) return;
        Instance.Send(new NetEvent
        {
            type = EventType.SlotWin,
            id = slot.NetId,
            text = win.reward.ToString(System.Globalization.CultureInfo.InvariantCulture),
            v1 = new Vector3((int)win.tier, win.symbolMultiplier, win.buffMultiplier),
            v2 = new Vector3(win.machineMultiplier, 0f, 0f)
        });
    }

    /// <param name="aborted">攻撃を受けて途中で中止したとき true（他の人の画面でも回転を止める）</param>
    public static void NotifySlotEnd(SlotMachineController slot, bool aborted = false)
    {
        if (Instance == null || slot == null || slot.NetId == 0) return;
        Instance.Send(new NetEvent { type = EventType.SlotEnd, id = slot.NetId, text = aborted ? "abort" : "" });
    }

    // ------------------------------------------------------------------
    // 送受信
    // ------------------------------------------------------------------

    private void Send(NetEvent e)
    {
        if (networkManager == null || !networkManager.IsListening) return;

        if (networkManager.IsHost)
        {
            Relay(e, ulong.MaxValue);
        }
        else
        {
            WriteAndSend(e, NetworkManager.ServerClientId);
        }
    }

    private void Relay(NetEvent e, ulong exceptClientId)
    {
        foreach (ulong clientId in networkManager.ConnectedClientsIds)
        {
            if (clientId == networkManager.LocalClientId || clientId == exceptClientId) continue;
            WriteAndSend(e, clientId);
        }
    }

    /// <summary>
    /// 敵の位置のように毎秒何回も送るものは、信頼性なし（古いものは捨てる）で送る。
    /// 信頼性ありで大量に送ると送信キューが詰まり、通信が切断されるため。敵が倒された通知だけは確実に届ける
    /// </summary>
    private static NetworkDelivery DeliveryFor(NetEvent e)
    {
        bool isDeadNotice = e.type == EventType.EnemyPose && ((int)e.v2.y == 9 || (int)e.v2.y == 8); // 倒れた・姿を消した
        if (e.type == EventType.Voice || e.type == EventType.ItemPose) return NetworkDelivery.UnreliableSequenced;
        if (e.type == EventType.EnemyPose && !isDeadNotice) return NetworkDelivery.UnreliableSequenced;
        if (e.type == EventType.LeverHold && e.v1.y < 0.5f) return NetworkDelivery.UnreliableSequenced; // 進み具合は何度も送る
        return NetworkDelivery.ReliableSequenced;
    }

    private void WriteAndSend(NetEvent e, ulong targetClientId)
    {
        string text = e.text ?? "";
        using (FastBufferWriter writer = new FastBufferWriter(96 + text.Length * 2, Allocator.Temp))
        {
            writer.WriteValueSafe((byte)e.type);
            writer.WriteValueSafe(e.id);
            writer.WriteValueSafe(text);
            writer.WriteValueSafe(e.v1);
            writer.WriteValueSafe(e.v2);
            networkManager.CustomMessagingManager.SendNamedMessage(
                MsgEvent, targetClientId, writer, DeliveryFor(e));
        }
    }

    private void OnEventMessage(ulong senderId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte type);
        NetEvent e = new NetEvent { type = (EventType)type };
        reader.ReadValueSafe(out e.id);
        reader.ReadValueSafe(out e.text);
        reader.ReadValueSafe(out e.v1);
        reader.ReadValueSafe(out e.v2);

        // 拾う許可の要求はホストだけが処理する（中継しない）
        if (e.type == EventType.PickRequest)
        {
            if (networkManager.IsHost) HandlePickRequest(senderId, e.id);
            return;
        }

        // 参加者が立てた音は、ホストだけが受けて、敵に聞かせる（中継しない）
        if (e.type == EventType.Voice)
        {
            if (networkManager.IsHost) EnemyNoise.Emit(e.v1, e.v2.x);
            return;
        }

        // 参加者が敵に物を当てた：敵を動かしているホストだけが処理する（中継しない）
        if (e.type == EventType.EnemyHit)
        {
            EnemyBrain enemy = networkManager.IsHost ? EnemyBrain.Find(e.id) : null;
            if (enemy != null && enemy.TakeThrownHit(e.v1.x, e.v1.y, e.v2, senderId, ParseVector(e.text)))
                WriteAndSend(new NetEvent { type = EventType.EnemyKilled, id = e.id }, senderId);
            return;
        }

        // ホストは、送ってきた人以外の参加者へ中継する
        if (networkManager.IsHost) Relay(e, senderId);
        Apply(e);
    }

    /// <summary>ホスト：先着1人にだけ拾わせる。許可した人以外には「拾われた」を、要求者には許可/拒否を返す</summary>
    private void HandlePickRequest(ulong requesterId, int itemId)
    {
        Item item = FindItem(itemId);
        if (item == null || claimedIds.Contains(itemId))
        {
            WriteAndSend(new NetEvent { type = EventType.PickDeny, id = itemId }, requesterId);
            return;
        }

        claimedIds.Add(itemId);
        // 要求者へ許可を先に送り、その後に他の全員へ「拾われた」を伝える
        WriteAndSend(new NetEvent { type = EventType.PickGrant, id = itemId }, requesterId);
        Relay(new NetEvent { type = EventType.ItemPick, id = itemId }, requesterId);
        Destroy(item.gameObject);
    }

    // ------------------------------------------------------------------
    // 反映
    // ------------------------------------------------------------------

    private void Apply(NetEvent e)
    {
        switch (e.type)
        {
            case EventType.ItemPick:
            {
                Item item = FindItem(e.id);
                if (item != null) Destroy(item.gameObject);
                break;
            }
            case EventType.ItemDrop:
                claimedIds.Remove(e.id);
                SpawnRemoteDroppedItem(e);
                break;
            case EventType.PlayerDead:
                deadClients.Add((ulong)e.id);
                break;
            case EventType.PlayerAlive:
                deadClients.Remove((ulong)e.id);
                break;
            case EventType.EnemyPose:
                EnemyBrain.ApplyRemotePose(e.id, e.v1, e.v2.x, (int)e.v2.y);
                break;
            case EventType.Explosion:
                BombBox.ExplodeAt(e.v1, e.v2.x, e.v2.y, e.id - 1);
                break;
            case EventType.LeverHold:
            {
                DepartureLever lever = FindAnyObjectByType<DepartureLever>();
                if (lever != null) lever.ApplyRemoteHold(e.id, e.v1.x, e.v1.y > 0.5f);
                break;
            }
            case EventType.DepartCountdown:
            {
                DepartureLever lever = FindAnyObjectByType<DepartureLever>();
                if (lever != null) lever.ApplyRemoteCountdown(e.id, e.v1.x, (ulong)e.v1.y);
                break;
            }
            case EventType.DepartBoarded:
            {
                DepartureLever lever = FindAnyObjectByType<DepartureLever>();
                if (lever != null) lever.ApplyRemoteBoarded(e.id, (ulong)e.v1.x);
                break;
            }
            case EventType.PenaltyStop:
                PenaltySlotUI.ReceiveRemoteResult(e.id, (ulong)e.v1.x, (int)e.v1.y);
                break;
            case EventType.StageRecordShare:
                StageRecords.Receive(e.id, (ulong)e.v1.x, e.text);
                break;
            case EventType.EnemySpawn:
                if (EnemyDirector.Instance != null) EnemyDirector.Instance.SpawnRemote(e.id, (int)e.v2.y, e.v1, e.v2.x);
                break;
            case EventType.EnemyKilled:
                StageRecords.AddKill();
                break;
            case EventType.EnemyHurt:
            {
                EnemyBrain hurt = EnemyBrain.Find(e.id);
                if (hurt != null) hurt.ShowHurt(e.v1);
                break;
            }
            case EventType.PickGrant:
                CompletePick(e.id);
                break;
            case EventType.PickDeny:
                pendingPicks.Remove(e.id);
                break;
            case EventType.MoneyDelta:
            {
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) pc.ApplySharedMoneyDelta(e.id);
                break;
            }
            case EventType.ItemPose:
            {
                Item item = FindItem(e.id);
                if (item == null) break;
                RemoteItemFollower follower = item.GetComponent<RemoteItemFollower>();
                if (follower == null) follower = item.gameObject.AddComponent<RemoteItemFollower>();
                follower.SetTarget(e.v1, Quaternion.Euler(e.v2));
                break;
            }
            case EventType.ItemValue:
            {
                Item item = FindItem(e.id);
                string[] parts = (e.text ?? "").Split('|');
                System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
                if (item == null || !int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, invariant, out int value)) break;

                // 自分が爆発させた・落とした物なら、減った額を自分の「壊した金額」に数える
                if (parts.Length > 1 && long.TryParse(parts[1], System.Globalization.NumberStyles.Integer, invariant, out long credit)
                    && credit >= 0 && credit == LocalSeat)
                {
                    StageRecords.AddBroken(item.CurrentValue - Mathf.Max(0, value));
                }
                item.ApplyDamagedValue(value);
                break;
            }
            case EventType.BoxHit:
            {
                if (networkManager == null || (ulong)e.id != networkManager.LocalClientId) break;
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc == null) break;
                pc.TakeDamage(e.v1.x, "HIT BY BOX", (long)e.v1.z);
                pc.Stun(e.v1.y);
                break;
            }
            case EventType.GunFire:
            {
                PlayerGun gun = FindAnyObjectByType<PlayerGun>();
                if (gun != null && int.TryParse(e.text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int seed))
                    gun.ShowRemoteShot(e.v1, e.v2, seed, e.id);
                break;
            }
            case EventType.GunHit:
            {
                if (networkManager == null || (ulong)e.id != networkManager.LocalClientId) break;
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc == null) break;
                pc.TakeDamage(e.v2.x, "SHOT", (long)e.v2.y);
                pc.Launch(e.v1, 1f);
                break;
            }
            case EventType.MapDiscover:
            {
                MapScreen screen = FindAnyObjectByType<MapScreen>();
                if (screen != null) screen.Receive(e.id, e.text);
                break;
            }
            case EventType.PlayerStun:
            {
                if (networkManager == null || (ulong)e.id != networkManager.LocalClientId) break;
                PlayerController pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) pc.Stun(e.v1.x);
                break;
            }
            case EventType.ItemSettle:
            {
                Item item = FindItem(e.id);
                if (item == null) break;
                RemoteItemFollower follower = item.GetComponent<RemoteItemFollower>();
                if (follower != null) Destroy(follower);
                item.transform.SetPositionAndRotation(e.v1, Quaternion.Euler(e.v2));
                Rigidbody rb = item.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.Sleep();
                }
                break;
            }
            case EventType.SlotBegin:
            {
                SlotMachineController slot = FindSlot(e.id);
                if (slot != null)
                {
                    slot.SetRemoteBusy(true);
                    slot.PlayRemoteStart();
                }
                break;
            }
            case EventType.SlotRoll:
            {
                SlotMachineController slot = FindSlot(e.id);
                if (slot != null) slot.PlayRemoteRoll(ParseResults(e.text));
                break;
            }
            case EventType.SlotWin:
            {
                SlotMachineController slot = FindSlot(e.id);
                if (slot != null && int.TryParse(e.text, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int reward))
                {
                    SlotWinTier tier = (SlotWinTier)Mathf.Clamp((int)e.v1.x, 0, (int)SlotWinTier.Jackpot);
                    slot.PlayRemoteWin(tier, reward, e.v1.y, e.v1.z, e.v2.x);
                }
                break;
            }
            case EventType.SlotEnd:
            {
                SlotMachineController slot = FindSlot(e.id);
                if (slot != null)
                {
                    slot.SetRemoteBusy(false);
                    if (e.text == "abort") slot.AbortVisual();
                }
                break;
            }
        }
    }

    /// <summary>参加者：ホストが拾うことを許可した。インベントリに入れて、ワールドのアイテムを消す</summary>
    private void CompletePick(int itemId)
    {
        if (!pendingPicks.TryGetValue(itemId, out Item item)) return;
        pendingPicks.Remove(itemId);
        if (item == null) return;

        PlayerController pc = FindAnyObjectByType<PlayerController>();
        BombBox bomb = item.GetComponent<BombBox>();
        float fuse = bomb != null ? bomb.Remaining : -1f;
        if (pc != null && item.ItemData != null && pc.TryAddItem(item.ItemData, fuse, item.CurrentValue, item.Charge))
        {
            Destroy(item.gameObject);
            return;
        }

        // 許可を待つ間にインベントリが埋まった：その場に落とし直して、全員にもう一度見えるようにする
        if (item.ItemData != null)
        {
            NotifyItemDropped(item, item.ItemData, item.transform.position, Vector3.zero, fuse, item.CurrentValue, false, item.Charge);
        }
    }

    // アイテムの位置は毎秒何十回も届くので、見つけた物は覚えておく（毎回、全部を探さない）
    private static readonly Dictionary<int, Item> itemCache = new Dictionary<int, Item>();

    private static readonly Dictionary<int, float> itemMissUntil = new Dictionary<int, float>();

    private static Item FindItem(int netId)
    {
        if (itemCache.TryGetValue(netId, out Item cached))
        {
            if (cached != null && cached.NetId == netId) return cached;
            itemCache.Remove(netId);
        }

        // 見つからなかった物（すでに拾われたなど）を、続けて全部探さないようにする
        if (itemMissUntil.TryGetValue(netId, out float until) && Time.unscaledTime < until) return null;

        foreach (Item item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (item.NetId != 0) itemCache[item.NetId] = item;
        }
        if (itemCache.TryGetValue(netId, out Item found) && found != null)
        {
            itemMissUntil.Remove(netId);
            return found;
        }
        itemMissUntil[netId] = Time.unscaledTime + 0.5f;
        return null;
    }

    private static SlotMachineController FindSlot(int netId)
    {
        foreach (SlotMachineController slot in FindObjectsByType<SlotMachineController>(FindObjectsSortMode.None))
        {
            if (slot.NetId == netId) return slot;
        }
        return null;
    }

    // "x|y|z" の形（空なら 0）
    private static Vector3 ParseVector(string text)
    {
        string[] parts = (text ?? "").Split('|');
        if (parts.Length != 3) return Vector3.zero;
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        float.TryParse(parts[0], System.Globalization.NumberStyles.Float, invariant, out float x);
        float.TryParse(parts[1], System.Globalization.NumberStyles.Float, invariant, out float y);
        float.TryParse(parts[2], System.Globalization.NumberStyles.Float, invariant, out float z);
        return new Vector3(x, y, z);
    }

    private static int[] ParseResults(string text)
    {
        if (string.IsNullOrEmpty(text)) return new int[0];
        string[] parts = text.Split(',');
        int[] results = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) int.TryParse(parts[i], out results[i]);
        return results;
    }

    /// <summary>アセット名から ItemDataAsset を引く（空文字は null）</summary>
    public static ItemDataAsset ResolveItemData(string assetName)
    {
        if (string.IsNullOrEmpty(assetName)) return null;

        if (itemDataByName == null) RebuildItemDataIndex();
        if (itemDataByName.TryGetValue(assetName, out ItemDataAsset found) && found != null) return found;

        // 見つからないときは、敵の出現設定（Box のデータを持つ）を読み込んでから、一覧を作り直して、もう一度探す
        EnemySpawnConfig.Load();
        RebuildItemDataIndex();
        itemDataByName.TryGetValue(assetName, out found);
        return found != null ? found : null;
    }

    /// <summary>
    /// 読み込まれているアイテムデータの一覧を作る。
    /// Resources.LoadAll("") は、Resources の中のすべて（フォントの画像など）を読み込んでしまい重く、警告も出るので使わない。
    /// </summary>
    private static void RebuildItemDataIndex()
    {
        itemDataByName = new Dictionary<string, ItemDataAsset>();
        foreach (ItemDataAsset data in Resources.FindObjectsOfTypeAll<ItemDataAsset>())
        {
            itemDataByName[data.name] = data;
        }
    }

    /// <summary>他プレイヤーが落とした／投げたアイテムを、こちらにも出す（PlayerController.DropSelectedInventoryItem と同じ作り）</summary>
    private void SpawnRemoteDroppedItem(NetEvent e)
    {
        if (FindItem(e.id) != null) return;

        // "アセット名|導火線の残り|売値" で届く（導火線と売値は、負なら指定なし）
        string[] parts = (e.text ?? "").Split('|');
        string assetName = parts[0];
        float fuse = -1f;
        int value = -1;
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (parts.Length > 1 && !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, invariant, out fuse)) fuse = -1f;
        if (parts.Length > 2 && !int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, invariant, out value)) value = -1;

        ItemDataAsset data = ResolveItemData(assetName);
        if (data == null || data.ItemPrefab == null)
        {
            Debug.LogWarning($"[ONLINE] 落とされたアイテム '{e.text}' が見つからないため表示できません。");
            return;
        }

        GameObject obj = Instantiate(data.ItemPrefab, e.v1, Quaternion.identity);
        obj.layer = LayerMask.NameToLayer("Items");

        Item item = obj.GetComponent<Item>();
        if (item == null) item = obj.AddComponent<Item>();
        item.SetItemData(data);
        item.NetId = e.id;
        item.SetValue(value);
        if (parts.Length > 5 && int.TryParse(parts[5], System.Globalization.NumberStyles.Integer, invariant, out int charge)) item.SetCharge(charge);

        Rigidbody rb = obj.GetComponent<Rigidbody>();
        if (rb == null) rb = obj.AddComponent<Rigidbody>();
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = e.v2;

        BombBox bomb = obj.GetComponent<BombBox>();
        if (bomb != null && fuse >= 0f) bomb.SetRemaining(fuse);
        if (bomb != null && parts.Length > 3 && long.TryParse(parts[3], System.Globalization.NumberStyles.Integer, invariant, out long owner))
            bomb.OwnerId = owner;

        if (parts.Length > 4 && parts[4] == "1" && data.Kind == ItemKind.Radio) ThrownRadio.Attach(obj);
    }
}
