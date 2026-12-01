using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
    [Header("Player Input Actions アセット")]
    [SerializeField] private InputActionAsset playerInputActions;

    [Header("プレイヤーデータ参照")]
    public PlayerDataAsset PlayerData;

    [Header("投擲設定")]
    [SerializeField, Tooltip("軽い物を投げる速さ（m/s）")]
    private float maxThrowSpeed = 11f;
    [SerializeField, Tooltip("重い物を投げる速さ（m/s）")]
    private float minThrowSpeed = 4.5f;
    [SerializeField, Tooltip("この重さ（kg）以下は、軽い物の速さで投げる")]
    private float lightThrowWeight = 0.3f;
    [SerializeField, Tooltip("この重さ（kg）以上は、重い物の速さで投げる")]
    private float heavyThrowWeight = 8f;
    [SerializeField, Tooltip("投げたスクラップがぶつかったときの決まり")]
    private ThrowImpactSettings throwImpact = new ThrowImpactSettings();
    /// <summary>スクラップの傷みと、投げて当てたときの決まり</summary>
    public ThrowImpactSettings ThrowImpact => throwImpact;

    [Header("正気度・クリア時回復設定")]
    [SerializeField, Tooltip("1秒あたりの基本正気度減少量")]
    private float sanityDrainPerSecond = 0.15f;
    [SerializeField, Tooltip("出発のとき生きていた人が、次のステージで回復する体力の量")]
    private float healthRecoveryOnClear = 20f;
    [SerializeField, Tooltip("出発のとき生きていた人が、次のステージで回復する正気度（Sanity）の量")]
    private float sanityRecoveryOnClear = 20f;

    [Header("落下死設定")]
    [SerializeField, Tooltip("このY座標より下に落ちたら死亡する（マップの床は Y=0 付近）")]
    private float fallDeathHeight = -30f;

    private float _health;
    private float _sanity;
    private float _dopamine;
    private float _stamina;

    private float _maxHealth = 100f;
    private float _maxSanity = 100f;
    private float _maxDopamine = 100f;
    private float _maxStamina = 100f;

    [Header("正気度・ドーパミンの仕様")]
    [SerializeField, Min(1f), Tooltip("敵に追われている間の、正気度の減る速さの倍率（1 = 追われても変わらない）")]
    private float chaseSanityDrainMultiplier = 3f;
    [SerializeField, Tooltip("この距離以内で気づいている敵がいれば、追われているとみなす（m）")]
    private float chaseDetectRadius = 25f;
    [SerializeField, Range(0f, 1f), Tooltip("正気度がこの割合以下になると、デバフが一気にかかる")]
    private float lowSanityThreshold = 0.3f;
    [SerializeField, Min(0f), Tooltip("デバフ中の、スロットの掛け金の上乗せ（1 = 2倍。配当は変わらない）")]
    private float betPenaltyAtZeroSanity = 1f;
    [SerializeField, Min(0f), Tooltip("デバフ中の、スタミナの消費の上乗せ（1 = 2倍）")]
    private float staminaPenaltyAtZeroSanity = 1f;
    [SerializeField, Min(0f), Tooltip("ギャンブルに勝ったときに増えるドーパミン（出目の倍率 1 につき）。例：6 なら、×7 の目で 42、×1.5 の目で 9")]
    private float dopaminePerSymbolMultiplier = 6f;
    [SerializeField, Min(0f), Tooltip("ギャンブルに負けたときに減るドーパミン")]
    private float dopamineOnLose = 5f;
    [SerializeField, Range(0f, 1f), Tooltip("ドーパミンがこの割合以上のとき、ギャンブルの獲得額が増える")]
    private float dopamineBuffThreshold = 0.5f;
    [SerializeField, Min(1f), Tooltip("ドーパミンのバフ中の、獲得額の倍率")]
    private float dopamineBuffPayoutMultiplier = 1.25f;

    // 最後にダメージを与えた味方（いなければ -1）。吹き飛ばされて落ちたときも、その人にやられた扱いにする
    private long lastAttackerId = -1;
    private float lastAttackedAt;
    private const float BlownFallSeconds = 8f;

    private bool pauseSanityDrain = false;
    private bool statusInitialized = false;
    private bool isGameOver = false;

    [Header("マルチプレイ：倒れたときの観戦・復活")]
    [SerializeField, Range(0f, 1f), Tooltip("復活時の体力の減少割合（最大体力に対して。0.7 = 7割減＝最大体力の3割で復活）。最大体力そのものは減らない")]
    private float reviveHealthLossRate = 0.7f;
    [SerializeField, Range(0f, 1f), Tooltip("復活時の正気度の減少割合（最大正気度に対して。0.6 = 6割減＝最大正気度の4割で復活）。最大正気度そのものは減らない")]
    private float reviveSanityLossRate = 0.6f;

    private bool isSpectating = false;
    private string spectateDeathReason = "YOU DIED";
    private SpectatorController spectator;
    private Vector3 lastSafePosition;

    /// <summary>倒れて仲間を観戦中（マルチプレイのみ。次のステージで復活する）</summary>
    public bool IsSpectating => isSpectating;

    /// <summary>倒れている（観戦中・ゲームオーバー中）。敵や爆発の対象にならない</summary>
    public bool IsDown => isGameOver || isSpectating;

    // インベントリに入れている時限爆弾（Box）の残り時間。スロットごとに管理する
    private readonly float[] heldFuse = new float[3];
    private readonly bool[] heldFuseActive = new bool[3];
    // 持っている物の、1個ずつの売値（0 = 基準の価格）
    private readonly int[] heldValue = new int[3];
    // 持っている物の弾の数（銃に込めてある数・箱に残っている数）
    private readonly int[] heldCharge = new int[3];

    public int GetHeldCharge(int slot) =>
        Inventory != null && slot >= 0 && slot < Inventory.Length && slot < heldCharge.Length && Inventory[slot] != null ? heldCharge[slot] : 0;

    public void SetHeldCharge(int slot, int value)
    {
        if (slot < 0 || slot >= heldCharge.Length || Inventory[slot] == null) return;
        heldCharge[slot] = Mathf.Max(0, value);
        SaveInventoryToData();
    }

    /// <summary>持っている弾の合計（使える枠の弾）</summary>
    public int AmmoCount()
    {
        int total = 0;
        for (int i = 0; i < UsableSlots; i++)
            if (Inventory[i] != null && Inventory[i].Kind == ItemKind.Ammo) total += heldCharge[i];
        return total;
    }

    /// <summary>持っている弾から、最大 wanted 発を取り出す。使い切った弾はなくなる。取り出した数を返す</summary>
    public int TakeAmmo(int wanted)
    {
        int taken = 0;
        for (int i = 0; i < UsableSlots && taken < wanted; i++)
        {
            if (Inventory[i] == null || Inventory[i].Kind != ItemKind.Ammo) continue;
            int use = Mathf.Min(wanted - taken, heldCharge[i]);
            heldCharge[i] -= use;
            taken += use;
            if (heldCharge[i] <= 0) Inventory[i] = null;
        }
        SaveInventoryToData();
        return taken;
    }
    private MapGenerator priceSource;

    /// <summary>そのスロットの物の売値（持っていなければ 0）</summary>
    public int GetHeldValue(int slot)
    {
        if (Inventory == null || slot < 0 || slot >= Inventory.Length || Inventory[slot] == null) return 0;
        if (Inventory[slot].IsEquipment) return 0; // 装備は売れない
        if (slot < heldValue.Length && heldValue[slot] > 0) return heldValue[slot];

        if (priceSource == null) priceSource = FindAnyObjectByType<MapGenerator>();
        return priceSource != null ? priceSource.GetScrapValue(Inventory[slot]) : Inventory[slot].Amount;
    }

    /// <summary>持っている物の売値の合計</summary>
    public int GetInventoryValue()
    {
        int total = 0;
        for (int i = 0; Inventory != null && i < Inventory.Length; i++) total += GetHeldValue(i);
        return total;
    }

    /// <summary>ローカルのプレイヤーが実際にダメージを受けたときに通知される（スロットの回転を中止するなど）</summary>
    public static event System.Action Damaged;

    /// <summary>ダメージを受けたときに、受けた量つきで通知される（画面の揺れ・閃光に使う）</summary>
    public static event System.Action<float> DamageTaken;

    /// <summary>レバーでクリアしたあと、リザルト演出と次のステージへの移行が終わるまでは無敵</summary>
    public bool IsInvulnerable()
    {
        ResultUIController resultUI = FindAnyObjectByType<ResultUIController>();
        return resultUI != null && (resultUI.IsResultShowing || resultUI.IsTransitioning);
    }

    /// <summary>爆発などで吹き飛ばされる。着地するまで操作できない</summary>
    public void Launch(Vector3 velocity, float recoveryStunSeconds = 2.5f)
    {
        if (IsDown || IsInvulnerable()) return;
        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.Launch(velocity, recoveryStunSeconds);
    }

    /// <summary>スタンする（Box が当たったとき）。しばらく動けず、視界が揺れる</summary>
    public void Stun(float seconds)
    {
        if (seconds <= 0f || IsDown || IsInvulnerable()) return;
        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.Stun(seconds);
    }

    /// <summary>ダメージを受ける（敵のBox・爆発など）。体力が0になれば CheckGameOver が処理する</summary>
    /// <param name="attackerId">味方の爆発などでダメージを与えた人の席番号（敵やそれ以外は -1）</param>
    public void TakeDamage(float amount, string reason = "", long attackerId = -1)
    {
        if (amount <= 0f || IsDown || !statusInitialized || IsInvulnerable()) return;
        StageRecords.AddDamage(Mathf.Min(amount, _health));
        _health = Mathf.Max(0f, _health - amount);

        // 味方にやられたかを覚える（自分の爆弾は数えない）
        lastAttackerId = attackerId >= 0 && attackerId != GameplaySync.LocalSeat ? attackerId : -1;
        lastAttackedAt = Time.time;
        if (_health <= 0f && lastAttackerId >= 0) StageRecords.SetKilledBy(lastAttackerId);
        Debug.Log($"[ダメージ] {reason} {amount:0.#} → 体力 {_health:0}/{_maxHealth:0}");
        Damaged?.Invoke();
        DamageTaken?.Invoke(amount);
    }

    private static BombBox GetBombSettings(ItemDataAsset data)
    {
        return data != null && data.ItemPrefab != null ? data.ItemPrefab.GetComponent<BombBox>() : null;
    }

    /// <summary>持っている Box の導火線を進め、尽きたらその場で爆発させる</summary>
    private void TickHeldBombs()
    {
        if (isSpectating || isGameOver || Inventory == null) return;

        for (int i = 0; i < Inventory.Length && i < heldFuse.Length; i++)
        {
            ItemDataAsset data = Inventory[i];
            if (data == null || !data.IsBomb)
            {
                heldFuseActive[i] = false;
                continue;
            }

            BombBox settings = GetBombSettings(data);
            float fuseTime = settings != null ? settings.FuseTime : 8f;
            if (!heldFuseActive[i])
            {
                heldFuseActive[i] = true;
                heldFuse[i] = fuseTime;
            }

            heldFuse[i] -= Time.deltaTime;
            if (heldFuse[i] > 0f) continue;

            // 所持中に爆発：その場の全員が範囲内ならダメージを受ける
            float radius = settings != null ? settings.ExplosionRadius : 5f;
            float damage = settings != null ? settings.ExplosionDamage : 40f;
            Inventory[i] = null;
            heldFuseActive[i] = false;
            SaveInventoryToData();

            Vector3 center = transform.position + Vector3.up;
            GameplaySync.NotifyExplosion(center, radius, damage);
            BombBox.ExplodeAt(center, radius, damage, GameplaySync.LocalSeat);
        }
    }

    [Header("インベントリ (所持アイテム)")]
    public ItemDataAsset[] Inventory = new ItemDataAsset[3];

    [Header("経済・所持金")]
    [SerializeField] private int playerMoney = 0;
    public int PlayerMoney => playerMoney;

    [Header("選択中スロット管理")]
    [SerializeField] private int selectedSlotIndex = 0;
    public int SelectedSlotIndex => selectedSlotIndex;

    public InputActionAsset PlayerInputActionsAsset => playerInputActions;

    private InputAction slot1Action;
    private InputAction slot2Action;
    private InputAction slot3Action;
    private InputAction slotPrevAction;
    private InputAction slotNextAction;

    public float Health => _health;
    public float Sanity => _sanity;
    public float Dopamine => _dopamine;
    public float Stamina => _stamina;

    public float MaxHealth => _maxHealth;
    public float MaxSanity => _maxSanity;
    public float MaxDopamine => _maxDopamine;
    public float MaxStamina => _maxStamina;

    private PlayerBody body;

    /// <summary>体の状態（人体賭博で失った部位）</summary>
    public PlayerBody Body
    {
        get
        {
            if (body == null)
            {
                body = GetComponent<PlayerBody>();
                if (body == null) body = gameObject.AddComponent<PlayerBody>();
            }
            return body;
        }
    }

    /// <summary>使える持ち物の枠の数（腕を失うと減る）</summary>
    public int UsableSlots => Mathf.Min(Body.UsableSlots, Inventory.Length);

    private void OnBodyChanged()
    {
        if (PlayerData != null) PlayerData.Body = Body.Code;
        FitInventoryToArms();
    }

    /// <summary>腕を失って使えなくなった枠の物は、空いている枠へ移す。空きがなければ足元に落とす</summary>
    private void FitInventoryToArms()
    {
        if (!statusInitialized) return;
        int usable = UsableSlots;
        for (int from = usable; from < Inventory.Length; from++)
        {
            if (Inventory[from] == null) continue;

            int to = -1;
            for (int i = 0; i < usable && to < 0; i++)
                if (Inventory[i] == null) to = i;

            if (to >= 0)
            {
                Inventory[to] = Inventory[from];
                heldValue[to] = heldValue[from];
                heldCharge[to] = heldCharge[from];
                heldFuse[to] = heldFuse[from];
                heldFuseActive[to] = heldFuseActive[from];
                Inventory[from] = null;
                heldFuseActive[from] = false;
                SaveInventoryToData();
            }
            else
            {
                Vector3 spot = transform.position + Vector3.up * 1.0f + transform.forward * 0.7f;
                SpawnDroppedItem(from, spot, transform.forward * 1.5f + Vector3.up);
            }
        }
        if (selectedSlotIndex >= usable) selectedSlotIndex = usable - 1;
    }

    private void Awake()
    {
        Body.Changed += OnBodyChanged;
        if (playerInputActions != null)
        {
            var map = playerInputActions.FindActionMap("Player");
            if (map != null)
            {
                slot1Action = map.FindAction("SelectSlot1");
                slot2Action = map.FindAction("SelectSlot2");
                slot3Action = map.FindAction("SelectSlot3");
                slotPrevAction = map.FindAction("SlotPrev");
                slotNextAction = map.FindAction("SlotNext");
            }
        }
    }

    private void OnEnable()
    {
        playerInputActions?.FindActionMap("Player")?.Enable();
    }

    private void OnDisable()
    {
        playerInputActions?.FindActionMap("Player")?.Disable();
    }

    private void Start()
    {
        StageRecords.ResetAll(); // ゲーム画面に入った：前に数えた記録は消す
        StatusSetUp();
    }

    // セーブから読み込んだステータス。Start の初期化のあとで反映する（Start で最大値に戻されるため）
    private bool hasPendingSavedStats;
    private float pendingHealth, pendingSanity, pendingDopamine;

    /// <summary>セーブされていたステータスを反映する（負の値は、保存なしとして無視）</summary>
    public void ApplySavedStats(float health, float sanity, float dopamine)
    {
        if (health < 0f || sanity < 0f) return;
        pendingHealth = health;
        pendingSanity = sanity;
        pendingDopamine = Mathf.Max(0f, dopamine);
        hasPendingSavedStats = true;
        if (statusInitialized) ApplyPendingSavedStats();
    }

    private void ApplyPendingSavedStats()
    {
        if (!hasPendingSavedStats) return;
        hasPendingSavedStats = false;
        // 体力が 0 以下のまま始まらないよう、最低でも 1 にする
        _health = Mathf.Clamp(pendingHealth, 1f, _maxHealth);
        _sanity = Mathf.Clamp(pendingSanity, 1f, _maxSanity);
        _dopamine = Mathf.Clamp(pendingDopamine, 0f, _maxDopamine);
    }

    private void StatusSetUp()
    {
        if (PlayerData != null)
        {
            _maxHealth = PlayerData.MaxHealth;
            _health = PlayerData.MaxHealth;

            _maxSanity = PlayerData.MaxSanity;
            _sanity = PlayerData.MaxSanity;

            _maxDopamine = PlayerData.MaxDopamine;
            _dopamine = 0f; // ドーパミンは 0 から始まる（ギャンブルに勝って貯める）

            _maxStamina = PlayerData.MaxStamina;
            _stamina = PlayerData.MaxStamina;

            playerMoney = PlayerData.PlayerMoney;

            if (PlayerData.Inventory != null && PlayerData.Inventory.Length >= 3)
            {
                for (int i = 0; i < 3; i++)
                {
                    Inventory[i] = PlayerData.Inventory[i];
                    bool saved = PlayerData.InventoryValues != null && i < PlayerData.InventoryValues.Length;
                    heldValue[i] = saved && Inventory[i] != null ? PlayerData.InventoryValues[i] : 0;
                    bool charged = PlayerData.InventoryCharges != null && i < PlayerData.InventoryCharges.Length;
                    heldCharge[i] = charged && Inventory[i] != null ? Mathf.Min(PlayerData.InventoryCharges[i], Inventory[i].Capacity) : 0;
                }
            }

            statusInitialized = true;
            ApplyPendingSavedStats();

            Body.SetCode(PlayerData.Body);
            FitInventoryToArms();
        }
    }

    private void Update()
    {
        // 落下死のとき観戦中に体を戻せるよう、最後に安全だった位置を覚えておく
        if (!isSpectating && transform.position.y > fallDeathHeight + 10f)
        {
            lastSafePosition = transform.position;
        }

        bool chased = !isSpectating && statusInitialized && EnemyBrain.IsChasedNear(transform.position, chaseDetectRadius);
        if (chased && !pauseSanityDrain) StageRecords.AddChased(Time.deltaTime);

        // トラックの中と病院にいる間は、時間では減らない（先に減るドーパミンも減らない）
        if (!pauseSanityDrain && !IsInsideTruck() && !IsAtHospital())
        {
            float drain = sanityDrainPerSecond;
            // 敵に追われている間は、正気度がさらに速く減る
            if (chased) drain *= chaseSanityDrainMultiplier;
            // 目や耳を失っている（直した）と、速く減る
            drain *= Body.SanityDrainScale;
            ConsumeSanity(Time.deltaTime * drain);
        }
        HandleSlotSelectionInput();
        TickHeldBombs();
        CheckGameOver();
    }

    /// <summary>病院に寄っている</summary>
    public bool IsAtHospital()
    {
        if (priceSource == null) priceSource = FindAnyObjectByType<MapGenerator>();
        return priceSource != null && priceSource.IsHospital;
    }

    /// <summary>病院に着いた：正気度が無料で少し回復する</summary>
    public void ArriveAtHospital()
    {
        HospitalRules rules = HospitalRules.Instance;
        if (rules != null && !IsDown) RestoreSanity(rules.SanityRecovery);
    }

    private DisplayTextManager truck;

    /// <summary>トラックの中にいるか</summary>
    public bool IsInsideTruck()
    {
        // マップを作り直すと、トラックも作り直される（前の物は破棄されて null になる）
        if (truck == null) truck = FindAnyObjectByType<DisplayTextManager>();
        return truck != null && truck.IsInsideTruck(transform.position);
    }

    public void SetPauseSanityDrain(bool pause)
    {
        pauseSanityDrain = pause;
    }

    /// <summary>
    /// 体力または正気度が尽きたら全滅（ゲームオーバー）演出を一度だけ開始する
    /// </summary>
    private void CheckGameOver()
    {
        if (isGameOver || isSpectating || !statusInitialized) return;

        string deathReason;
        if (transform.position.y < fallDeathHeight)
        {
            // ステージの切り替え中（マップが作り直される間）に落ちても、死亡にはしない（次のステージで配置し直される）
            if (IsInvulnerable()) return;

            // マップの外へ落下した場合は即死
            if (lastAttackerId >= 0 && Time.time - lastAttackedAt <= BlownFallSeconds) StageRecords.SetKilledBy(lastAttackerId);
            _health = 0f;
            deathReason = "FELL TO DEATH";
        }
        else if (_health <= 0f)
        {
            deathReason = "YOU DIED";
        }
        else
        {
            return;
        }

        Die(deathReason);
    }

    /// <summary>出発のカウントダウンまでにトラックへ乗れなかった（マルチプレイのみ）：その場に残されて倒れる</summary>
    public void DieLeftBehind()
    {
        if (IsDown || !statusInitialized) return;
        _health = 0f;
        StageRecords.MarkLeftBehind();
        Damaged?.Invoke(); // スロットを回している途中なら中止する
        Die("LEFT BEHIND");
    }

    /// <summary>倒れる。マルチプレイで他に生きている人がいれば観戦、いなければゲームオーバー</summary>
    private void Die(string deathReason)
    {
        // 原因の確認用（体力・正気度・位置）。何も食らっていないのに終了した、というときはこのログで原因が分かる
        Debug.Log($"[死亡判定] {deathReason} / 体力 {_health:0} / 正気度 {_sanity:0} / 位置 {transform.position}");

        // 吹き飛ばされて転がっている最中に倒れたら、転がりをやめる
        CancelTumble();

        // チュートリアルでは、ゲームオーバーにせず、トラックへ戻して続ける
        if (TutorialMode.IsActive)
        {
            ReturnToTruckInTutorial(deathReason == "FELL TO DEATH");
            return;
        }

        // ゲームオーバーの条件は体力 0（と落下）だけ。正気度が 0 でも死なず、デバフ（掛け金・スタミナ）が強くなるだけ。
        // マルチプレイで他に生きている人がいれば、ゲームオーバーにはならず観戦に回る（次のステージで復活）。全員が倒れたときだけゲームオーバー
        if (TryBeginSpectating(deathReason)) return;

        // 最後の1人として倒れた場合も、ほかの人に「倒れた」と知らせる。
        // （知らせないと、先に倒れて観戦中の人は、この人がまだ生きていると思い続け、全滅に気づけない）
        GameplaySync.NotifyLocalDead(true);

        isGameOver = true;
        pauseSanityDrain = true;

        // 崩れ落ちる死亡演出のあと、ゲームオーバー演出へ進む（演出がシーンになければ、すぐ進む）
        DeathEffect fx = FindAnyObjectByType<DeathEffect>();
        if (fx != null)
        {
            PlayerMovement movement = GetComponent<PlayerMovement>();
            if (movement != null) movement.SetSpectating(true); // 演出の間は、操作できない
            fx.Play(deathReason, true, () => BeginGameOverFlow(deathReason));
        }
        else
        {
            BeginGameOverFlow(deathReason);
        }
    }

    /// <summary>チュートリアルで倒れた・落ちたとき：体力を戻してトラックへ置き直す（落下では持ち物は壊れる）</summary>
    private void ReturnToTruckInTutorial(bool fell)
    {
        if (fell) BreakAllItems();
        _health = _maxHealth;

        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.ClearImpairments();
        MoveToSpawnPoint();
    }

    /// <summary>ゲームオーバー演出とタイトルへのシーン推移は ResultUIController が担当する</summary>
    private void BeginGameOverFlow(string deathReason)
    {
        ResultUIController resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null)
        {
            resultUI.BeginGameOver(deathReason);
        }
        else
        {
            Debug.LogWarning("[ゲームオーバー] ResultUIController がシーンにありません。");
            ResetForNewRun();
        }
    }

    private bool TryBeginSpectating(string deathReason)
    {
        NetworkSession net = NetworkSession.Instance;
        if (net == null || !net.IsOnline || RemotePlayerSync.Instance == null || GameplaySync.Instance == null) return false;

        List<ulong> alive = new List<ulong>();
        RemotePlayerSync.Instance.GetAliveRemoteIds(alive);
        if (alive.Count == 0) return false; // 自分が最後の1人なら全滅 → ゲームオーバー

        isSpectating = true;
        spectateDeathReason = deathReason;
        pauseSanityDrain = true;

        // 落下死の場合は、マップの外に体が残らないよう最後に立っていた場所へ戻す
        bool fell = transform.position.y < fallDeathHeight;
        if (fell)
        {
            CharacterController cc = GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            transform.position = lastSafePosition;
            if (cc != null) cc.enabled = true;
        }

        // 落下死では、持っていたアイテムは壊れてなくなる。それ以外は、その場に落とす
        if (fell) BreakAllItems();
        else DropAllItemsOnDeath();

        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.SetSpectating(true);

        spectator = SpectatorController.Begin(this);
        GameplaySync.NotifyLocalDead(true);
        Debug.Log($"[観戦] 倒れました（{deathReason}）。生きている仲間を観戦します。");

        DeathEffect fx = FindAnyObjectByType<DeathEffect>();
        if (fx != null) fx.Play(deathReason, false, null);
        return true;
    }

    /// <summary>倒れた人が復活するときの体力</summary>
    public float ReviveHealth => Mathf.Max(1f, _maxHealth * (1f - reviveHealthLossRate));
    /// <summary>倒れた人が復活するときの正気度</summary>
    public float ReviveSanity => Mathf.Max(1f, _maxSanity * (1f - reviveSanityLossRate));

    /// <summary>
    /// 倒れて観戦中なら復活させる。ステージクリア後の次のステージで、プレイヤーがバス（トラック）へ移された直後に呼ぶ。
    /// 最大体力・最大正気度は変えず、現在の体力・正気度だけが減った状態で復活する
    /// </summary>
    public void ReviveIfSpectating()
    {
        if (!isSpectating) return;

        DeathEffect fx = FindAnyObjectByType<DeathEffect>();
        if (fx != null) fx.Clear();

        if (spectator != null)
        {
            spectator.End();
            spectator = null;
        }

        _health = ReviveHealth;
        _sanity = ReviveSanity;

        isSpectating = false;
        pauseSanityDrain = false;

        // 転がりや吹き飛びを残さず、新しいマップの出現位置（トラック）へ置き直してから、操作を戻す
        CancelTumble();
        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.ClearImpairments();
        MoveToSpawnPoint();
        if (movement != null) movement.SetSpectating(false);

        GameplaySync.NotifyLocalDead(false);
        Debug.Log($"[観戦] 復活しました。体力 {_health:0}/{_maxHealth:0} / 正気度 {_sanity:0}/{_maxSanity:0}");
    }

    private void CancelTumble()
    {
        PlayerTumble tumble = GetComponent<PlayerTumble>();
        if (tumble != null) tumble.Cancel();
    }

    /// <summary>今のマップの出現位置へ移す</summary>
    private void MoveToSpawnPoint()
    {
        MapGenerator map = FindAnyObjectByType<MapGenerator>();
        if (map == null || !map.HasPlayerSpawnPoint) return;

        CharacterController body = GetComponent<CharacterController>();
        if (body != null) body.enabled = false;
        transform.position = map.PlayerSpawnPoint;
        if (body != null) body.enabled = true;
        lastSafePosition = transform.position;

        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null && map.HasSpawnLookPoint) movement.FaceTowards(map.SpawnLookPoint);
    }

    /// <summary>観戦中に、生きている仲間が全員いなくなった（全滅）ときに SpectatorController から呼ばれる</summary>
    public void BeginGameOverFromSpectating()
    {
        if (isGameOver) return;
        isGameOver = true;
        isSpectating = false;

        if (spectator != null)
        {
            spectator.End();
            spectator = null;
        }

        ResultUIController resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null)
        {
            resultUI.BeginGameOver(spectateDeathReason);
        }
        else
        {
            ResetForNewRun();
        }
    }

    /// <summary>
    /// 全滅後の最初からやり直し：所持金・インベントリ・進行度・ステータスを初期状態に戻す
    /// </summary>
    public void ResetForNewRun()
    {
        DeathEffect fx = FindAnyObjectByType<DeathEffect>();
        if (fx != null) fx.Clear();

        if (spectator != null)
        {
            spectator.End();
            spectator = null;
        }
        isSpectating = false;
        PlayerMovement movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.SetSpectating(false);

        if (PlayerData != null)
        {
            PlayerData.PlayerMoney = 0;
            PlayerData.CurrentStageLevel = 1;
            PlayerData.TotalRepaidDebt = 0;
            PlayerData.Inventory = new ItemDataAsset[3];
            PlayerData.Body = 0;
            PlayerData.EnergyLevel = 0;
            PlayerData.InventoryCharges = new int[3];
        }

        for (int i = 0; i < Inventory.Length; i++)
        {
            Inventory[i] = null;
            if (i < heldFuseActive.Length) heldFuseActive[i] = false;
        }
        playerMoney = 0;
        selectedSlotIndex = 0;

        StatusSetUp();

        isGameOver = false;
        pauseSanityDrain = false;
    }

    public void RestoreHealth(float amount)
    {
        _health = Mathf.Clamp(_health + amount, 0f, _maxHealth);
    }

    public void RestoreSanity(float amount)
    {
        _sanity = Mathf.Clamp(_sanity + amount, 0f, _maxSanity);
    }

    public void RestoreDopamine(float amount)
    {
        _dopamine = Mathf.Clamp(_dopamine + amount, 0f, _maxDopamine);
    }

    private void HandleSlotSelectionInput()
    {
        if (PauseMenu.IsOpen || isSpectating || WorldScreen.IsOpen) return;

        if (slot1Action != null && slot1Action.triggered) SelectSlot(0);
        if (slot2Action != null && slot2Action.triggered) SelectSlot(1);
        if (slot3Action != null && slot3Action.triggered) SelectSlot(2);
        int usable = UsableSlots;
        if (slotPrevAction != null && slotPrevAction.triggered) SelectSlot((selectedSlotIndex - 1 + usable) % usable);
        if (slotNextAction != null && slotNextAction.triggered) SelectSlot((selectedSlotIndex + 1) % usable);

        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            float scrollValue = mouse.scroll.ReadValue().y;
            if (scrollValue > 0f)
            {
                int nextSlot = (selectedSlotIndex - 1 + usable) % usable;
                SelectSlot(nextSlot);
            }
            else if (scrollValue < 0f)
            {
                int nextSlot = (selectedSlotIndex + 1) % usable;
                SelectSlot(nextSlot);
            }
        }
    }

    public void SelectSlot(int index)
    {
        if (index >= 0 && index < UsableSlots)
        {
            if (index != selectedSlotIndex) GameAudio.Play(GameSound.SlotSwitch, 0.7f);
            selectedSlotIndex = index;
            Debug.Log($"[インベントリ] スロット [{selectedSlotIndex + 1}] を選択しました。");
        }
    }

    public void DropSelectedInventoryItem(Transform cameraTransform)
    {
        if (selectedSlotIndex < 0 || selectedSlotIndex >= Inventory.Length) return;

        ItemDataAsset itemDataToDrop = Inventory[selectedSlotIndex];
        if (itemDataToDrop == null) return;

        Vector3 spawnPosition = cameraTransform != null
            ? cameraTransform.position + cameraTransform.forward * 1.2f
            : transform.position + transform.forward * 1.5f + Vector3.up * 0.5f;

        // 重い物ほど、遅く投げる（重くても、敵に届く速さは残す）
        float heaviness = Mathf.InverseLerp(lightThrowWeight, heavyThrowWeight, itemDataToDrop.ItemWeight);
        float throwSpeed = Mathf.Lerp(maxThrowSpeed, minThrowSpeed, heaviness);
        Vector3 throwDirection = cameraTransform != null
            ? (cameraTransform.forward + Vector3.up * 0.2f).normalized
            : (transform.forward + Vector3.up * 0.2f).normalized;

        SpawnDroppedItem(selectedSlotIndex, spawnPosition, throwDirection * throwSpeed, true);
    }

    /// <summary>
    /// スロットのアイテムを、指定の位置・初速でワールドに出し、スロットを空にする（マルチプレイでは他の人にも同じ物が出る）
    /// </summary>
    /// <param name="thrown">投げた（ぶつけると傷み、当てた相手に効く）。倒れて落としたときは false</param>
    private void SpawnDroppedItem(int slotIndex, Vector3 spawnPosition, Vector3 velocity, bool thrown = false)
    {
        ItemDataAsset itemDataToDrop = Inventory[slotIndex];
        if (itemDataToDrop == null) return;

        if (itemDataToDrop.ItemPrefab != null)
        {
            // 時限爆弾なら、持っている間に進んだ導火線の残りを引き継ぐ（投げた本人には少しの間当たらない）
            float fuseToCarry = itemDataToDrop.IsBomb && heldFuseActive[slotIndex] ? heldFuse[slotIndex] : -1f;
            SpawnWorldItem(itemDataToDrop, spawnPosition, velocity, GetHeldValue(slotIndex), fuseToCarry, thrown, heldCharge[slotIndex]);
            if (thrown) GameAudio.Play(GameSound.Throw, 0.7f);

            Debug.Log($"[インベントリ] {itemDataToDrop.ItemName} を投げました（重さ: {itemDataToDrop.ItemWeight}）。");
        }

        Inventory[slotIndex] = null;
        heldFuseActive[slotIndex] = false;
        heldValue[slotIndex] = 0;
        SaveInventoryToData();
    }

    /// <summary>物をワールドに出す（マルチプレイでは他の人にも同じ物が出る）。持ち物から出すときと、ショップの機械から出るときに使う</summary>
    /// <param name="bombFuse">時限爆弾の導火線の残り（負なら指定なし）</param>
    /// <param name="thrown">投げた（スクラップは当てた相手に効く。ラジオは鳴り出す）</param>
    /// <param name="charge">弾の数（負なら、新しい物の数）</param>
    public void SpawnWorldItem(ItemDataAsset data, Vector3 position, Vector3 velocity, int value = 0, float bombFuse = -1f, bool thrown = false, int charge = -1)
    {
        if (data == null || data.ItemPrefab == null) return;

        GameObject obj = Instantiate(data.ItemPrefab, position, Quaternion.identity);
        obj.layer = LayerMask.NameToLayer("Items");

        Item item = obj.GetComponent<Item>();
        if (item == null) item = obj.AddComponent<Item>();
        item.SetItemData(data);
        item.NetId = GameplaySync.AllocateDropId();
        item.SetValue(value);
        item.SetCharge(charge);

        Rigidbody rb = obj.GetComponent<Rigidbody>();
        if (rb == null) rb = obj.AddComponent<Rigidbody>();
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // 速く投げても、壁や敵をすり抜けないように

        rb.linearVelocity = Vector3.zero;
        rb.AddForce(velocity, ForceMode.VelocityChange);

        BombBox bomb = obj.GetComponent<BombBox>();
        if (bomb != null && bombFuse >= 0f) bomb.SetRemaining(bombFuse);

        GameplaySync.NotifyItemDropped(item, data, position, velocity, bombFuse, value, thrown, item.Charge);
        ItemImpactNoise.Attach(obj); // 音は、ぶつかったときに、ぶつかった場所で出る

        if (!thrown || data.IsBomb) return; // 爆弾は BombBox が処理する
        if (data.Kind == ItemKind.Radio) ThrownRadio.Attach(obj);
        // 当てて効くのは、スクラップと、スタンガンだけ（ほかの装備は、当てても何も起きない）
        bool hits = !data.IsEquipment || data.Kind == ItemKind.StunGun;
        if (hits && !TutorialMode.IsActive) ScrapThrowImpact.Attach(obj, this, throwImpact);
    }

    /// <summary>持っているアイテムを、ワールドに出さずにすべて壊す（落下死）。装備は壊れず、最後に立っていた場所に残る</summary>
    private void BreakAllItems()
    {
        if (Inventory == null) return;

        for (int i = 0; i < Inventory.Length; i++)
        {
            if (Inventory[i] == null) continue;
            if (Inventory[i].IsEquipment)
            {
                SpawnDroppedItem(i, lastSafePosition + Vector3.up * (1f + i * 0.4f), Vector3.zero);
                continue;
            }
            Debug.Log($"[インベントリ] {Inventory[i].ItemName} は落下で壊れました。");
            if (!Inventory[i].IsBomb) StageRecords.AddBroken(GetHeldValue(i));
            Inventory[i] = null;
            if (i < heldFuseActive.Length) heldFuseActive[i] = false;
        }
        SaveInventoryToData();
    }

    /// <summary>倒れたとき、持っているアイテムをすべてその場に落とす（周囲に少し散らす）</summary>
    private void DropAllItemsOnDeath()
    {
        if (Inventory == null) return;

        for (int i = 0; i < Inventory.Length; i++)
        {
            if (Inventory[i] == null) continue;

            float angle = (360f / Inventory.Length) * i;
            Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Vector3 spawnPosition = transform.position + Vector3.up * 1.0f + dir * 0.6f;
            SpawnDroppedItem(i, spawnPosition, dir * 1.5f + Vector3.up * 1.5f);
        }
    }

    /// <summary>選んでいる物を使う。使えるのは回復キット・鎮静剤・エナジードリンク（効き目が無いときは、減らない）</summary>
    public void UseSelectedInventoryItem()
    {
        if (IsDown || !statusInitialized || IsInvulnerable()) return;
        if (selectedSlotIndex < 0 || selectedSlotIndex >= Inventory.Length) return;

        ItemDataAsset item = Inventory[selectedSlotIndex];
        if (item == null || !item.IsUsable) return;

        switch (item.Kind)
        {
            case ItemKind.Medkit:
                if (_health >= _maxHealth - 0.5f) return;
                RestoreHealth(item.Power);
                GameAudio.Play(GameSound.Heal, 0.9f);
                break;
            case ItemKind.Sedative:
                if (_sanity >= _maxSanity - 0.5f) return;
                RestoreSanity(item.Power);
                GameAudio.Play(GameSound.Heal, 0.8f, 0.8f);
                break;
            default:
                if (IsEnergized || PlayerData == null) return;
                PlayerData.EnergyLevel = CurrentLevel;
                energyStrength = item.Power;
                GameAudio.Play(GameSound.Drink, 0.9f);
                break;
        }

        Debug.Log($"[インベントリ] {item.ItemName} を使いました。");
        Inventory[selectedSlotIndex] = null;
        SaveInventoryToData();
    }

    [Header("エナジードリンク")]
    [SerializeField, Range(0f, 0.9f), Tooltip("効いている間の、スタミナの消費の減り方（飲んだ物に指定がないとき。0.5 = 半分）")]
    private float energyStrength = 0.5f;

    /// <summary>いまのステージ番号（病院にいる間は、次のステージの番号）</summary>
    private int CurrentLevel
    {
        get
        {
            if (priceSource == null) priceSource = FindAnyObjectByType<MapGenerator>();
            return priceSource != null ? priceSource.CurrentStageLevel : 0;
        }
    }

    /// <summary>エナジードリンクが効いているステージ番号（飲んでいなければ 0）</summary>
    public int EnergyLevel => PlayerData != null ? PlayerData.EnergyLevel : 0;

    /// <summary>エナジードリンクが効いている（飲んだステージの間。病院で飲むと、次のステージの間）</summary>
    public bool IsEnergized => EnergyLevel > 0 && EnergyLevel == CurrentLevel;

    public bool HasInventorySpace()
    {
        if (Inventory == null) return false;
        for (int i = 0; i < UsableSlots; i++)
        {
            if (Inventory[i] == null) return true;
        }
        return false;
    }

    /// <param name="bombFuse">時限爆弾を拾うとき、その時点の導火線の残り（負なら満タンから）</param>
    /// <param name="value">その1個の売値（負なら基準の価格）</param>
    /// <param name="charge">弾の数（負なら、新しい物の数）</param>
    public bool TryAddItem(ItemDataAsset itemData, float bombFuse = -1f, int value = -1, int charge = -1)
    {
        if (itemData == null || Inventory == null) return false;

        if (selectedSlotIndex >= 0 && selectedSlotIndex < UsableSlots && Inventory[selectedSlotIndex] == null)
        {
            StoreItem(selectedSlotIndex, itemData, bombFuse, value, charge);
            return true;
        }

        for (int i = 0; i < UsableSlots; i++)
        {
            if (Inventory[i] == null)
            {
                StoreItem(i, itemData, bombFuse, value, charge);
                return true;
            }
        }

        return false;
    }

    private void StoreItem(int slot, ItemDataAsset itemData, float bombFuse, int value, int charge)
    {
        Inventory[slot] = itemData;
        heldCharge[slot] = charge >= 0 ? Mathf.Min(charge, itemData.Capacity) : itemData.StartCharge;
        heldValue[slot] = Mathf.Max(0, value);
        heldFuseActive[slot] = itemData.IsBomb && bombFuse > 0f;
        if (heldFuseActive[slot]) heldFuse[slot] = bombFuse;
        SaveInventoryToData();
        GameAudio.Play(GameSound.Pickup, 0.8f);
    }

    public float GetTotalInventoryWeight()
    {
        float totalWeight = 0f;
        foreach (var item in Inventory)
        {
            if (item != null)
            {
                totalWeight += item.ItemWeight;
            }
        }
        return totalWeight;
    }

    // ───────── 正気度が低いときのデバフ・ドーパミンの効果 ─────────

    /// <summary>正気度が低くてデバフがかかっているか（しきい値以下で、段階なしに一気にかかる）</summary>
    public bool IsSanityDebuffed => _maxSanity > 0f && _sanity <= _maxSanity * lowSanityThreshold;

    /// <summary>デバフの強さ（かかっていれば 1、いなければ 0）</summary>
    public float LowSanityDebuff => IsSanityDebuffed ? 1f : 0f;

    /// <summary>スロットの掛け金にかける倍率。デバフ中は上がる（もらえる配当は変わらない）</summary>
    public float BetPriceMultiplier => 1f + LowSanityDebuff * betPenaltyAtZeroSanity;

    /// <summary>スタミナの消費にかける倍率。デバフ中は上がる</summary>
    public float StaminaDrainMultiplier =>
        (1f + LowSanityDebuff * staminaPenaltyAtZeroSanity) * (IsEnergized ? 1f - energyStrength : 1f);

    /// <summary>ドーパミンが多いときの、ギャンブルの獲得額の倍率</summary>
    public float GamblePayoutMultiplier =>
        _maxDopamine > 0f && _dopamine / _maxDopamine >= dopamineBuffThreshold ? dopamineBuffPayoutMultiplier : 1f;

    /// <summary>ギャンブルの結果。勝つと出目の倍率に応じてドーパミンが増え、負けると減る</summary>
    /// <param name="symbolMultiplier">そろった目の倍率（負けたときは使わない）</param>
    public void OnGambleResult(bool won, float symbolMultiplier = 0f)
    {
        float change = won ? dopaminePerSymbolMultiplier * Mathf.Max(0f, symbolMultiplier) : -dopamineOnLose;
        _dopamine = Mathf.Clamp(_dopamine + change, 0f, _maxDopamine);
        if (won) Debug.Log($"[ドーパミン] 出目の倍率 x{symbolMultiplier:0.#} → +{change:0} （{_dopamine:0}/{_maxDopamine:0}）");
    }

    public void ConsumeSanity(float amount)
    {
        if (amount <= 0f) return;
        if (_dopamine > 0f)
        {
            float consumeDopamine = Mathf.Min(_dopamine, amount);
            _dopamine -= consumeDopamine;
            float remainder = amount - consumeDopamine;
            if (remainder > 0f) _sanity = Mathf.Max(0f, _sanity - remainder);
        }
        else
        {
            _sanity = Mathf.Max(0f, _sanity - amount);
        }
    }

    /// <summary>
    /// クリア精算時に、持っているスクラップをすべて空にして保存する（装備は持ったまま）
    /// </summary>
    public void ClearAllInventoryItems()
    {
        if (Inventory == null) return;
        for (int i = 0; i < Inventory.Length; i++)
        {
            if (Inventory[i] != null && Inventory[i].IsEquipment) continue;
            Inventory[i] = null;
            if (i < heldFuseActive.Length) heldFuseActive[i] = false;
        }
        SaveInventoryToData();
    }

    /// <summary>ノルマ割れの罰（リザルトの罰スロット）。罰では倒れない（体力は 1 より下がらない）</summary>
    public void ApplyDebtPenalty(float healthLoss, float sanityLoss)
    {
        if (IsDown) return;
        if (healthLoss > 0f) _health = Mathf.Max(Mathf.Min(1f, _health), _health - healthLoss);
        if (sanityLoss > 0f) _sanity = Mathf.Max(0f, _sanity - sanityLoss);
    }

    /// <summary>
    /// ステージクリア時の回復と進行データ保存
    /// </summary>
    /// <param name="recover">ノルマ割れのまま出発したときは false（回復しない）</param>
    public void OnStageCleared(int repaidQuota, bool recover = true)
    {
        // 回復するのは、出発のときに生きていた人だけ（倒れていた人は、少ない体力・正気度で復活する）
        if (recover && !IsDown)
        {
            RestoreHealth(healthRecoveryOnClear);
            RestoreSanity(sanityRecoveryOnClear);
        }

        if (PlayerData != null)
        {
            PlayerData.TotalRepaidDebt += repaidQuota;
            PlayerData.CurrentStageLevel += 1;
        }
    }

    /// <summary>
    /// 所持金を増減する。所持金は全員共通なので、マルチプレイ中は増減分を他の参加者にも配る
    /// </summary>
    public void AddMoney(int amount)
    {
        if (amount == 0) return;
        playerMoney += amount;
        SaveMoneyToData();
        GameplaySync.NotifyMoneyDelta(amount);
    }

    /// <summary>他の参加者から届いた所持金の増減を反映する（再送しない）</summary>
    public void ApplySharedMoneyDelta(int amount)
    {
        playerMoney += amount;
        SaveMoneyToData();
    }

    /// <summary>所持金をこの値にする（他の参加者へは配らない。ステージクリア精算用）</summary>
    public void SetMoneyLocal(int amount)
    {
        playerMoney = amount;
        SaveMoneyToData();
    }

    /// <summary>出発の精算で不足が出ていたら（共有所持金がマイナス）、0 にする。全員が同じことをするので配らない</summary>
    public void ClampMoneyAfterDeparture()
    {
        if (playerMoney < 0) SetMoneyLocal(0);
    }

    public void SaveMoneyToData()
    {
        if (PlayerData != null)
        {
            PlayerData.PlayerMoney = playerMoney;
        }
    }

    public void SaveInventoryToData()
    {
        if (PlayerData != null)
        {
            if (PlayerData.Inventory == null || PlayerData.Inventory.Length < 3)
            {
                PlayerData.Inventory = new ItemDataAsset[3];
            }
            if (PlayerData.InventoryValues == null || PlayerData.InventoryValues.Length < 3)
            {
                PlayerData.InventoryValues = new int[3];
            }
            if (PlayerData.InventoryCharges == null || PlayerData.InventoryCharges.Length < 3)
            {
                PlayerData.InventoryCharges = new int[3];
            }
            for (int i = 0; i < 3; i++)
            {
                PlayerData.Inventory[i] = Inventory[i];
                if (Inventory[i] == null) heldValue[i] = heldCharge[i] = 0; // 空いたスロットに、前の値段や弾を残さない
                PlayerData.InventoryValues[i] = heldValue[i];
                PlayerData.InventoryCharges[i] = heldCharge[i];
            }
        }
    }
}