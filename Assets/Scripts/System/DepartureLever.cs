using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class DepartureLever : MonoBehaviour, IInteractable, IHoldFeedback
{
    [Header("インタラクト設定")]
    [SerializeField, Tooltip("レバーを引くのに必要な長押し時間")]
    private float requiredHoldTime = 1.5f;

    [SerializeField, Tooltip("UIに表示する名称")]
    private string leverPromptName = "出発レバー";
    [SerializeField, Tooltip("UIに表示する名称（英語）")]
    private string leverPromptNameEnglish = "DEPARTURE LEVER";

    [Header("バス参照（未設定なら親またはシーンから自動取得）")]
    [SerializeField] private DisplayTextManager displayTextManager;

    [Header("レバーの動き")]
    [SerializeField, Tooltip("回して動かす軸。ローカルの Z まわりに回る（未設定なら動かない）")]
    private Transform handle;
    [SerializeField, Tooltip("引き切ったときの角度（度）")]
    private float pullAngle = 83f;
    [SerializeField, Tooltip("ノルマに足りないのに引こうとしたときの、がたつきの角度（度）")]
    private float lockedAngle = 9f;

    [Header("マルチプレイ：全員がそろわないうちの出発")]
    [SerializeField, Min(1f), Tooltip("全員がトラックにいないときに引いた場合の、出発までの秒数。この間に一度も乗れなかった人は、置いていかれて倒れる。全員が乗れば、その時点で出発する")]
    private float boardingSeconds = 10f;

    public float RequiredHoldTime => requiredHoldTime;
    public string LeverPromptName => Localization.T(leverPromptName, leverPromptNameEnglish);

    private bool isActivated = false;

    // カウントダウンが終わってから出発させるまでの待ち（最後の瞬間に乗った人の知らせが届くのを待つ）
    private const float SettleGrace = 0.6f;
    // 引いた人が抜けて出発の知らせが来ないとき、ホストが代わりに出発させるまでの待ち
    private const float TakeoverDelay = 3f;
    // 乗り遅れた人がいるときは、その人が崩れ落ちて観戦のカメラに切り替わるまで待ってから出発する（TakeoverDelay より短くする）
    private const float LeftBehindViewDelay = 2.6f;
    // それでも出発しなかったとき（乗った人が全員倒れたなど）、カウントダウンを取りやめるまでの待ち
    private const float GiveUpDelay = 5f;
    // 病院を出る知らせの印（ノルマの不足額の代わりに送る）
    private const int FromHospital = -1;

    private bool isCounting;
    private float countdownEnd;
    private ulong countdownStarter; // このカウントダウンを始めた人（出発の精算をする人）
    private bool localBoarded;      // このカウントダウンの間に、自分が一度でもトラックに乗ったか
    private bool localJudged;       // 自分の乗り遅れの判定が済んだか
    private bool timeUpChecked;     // 時間切れの瞬間の確認が済んだか
    private bool someoneLeft;       // 時間切れの瞬間に、乗っていない生きている人がいた
    private readonly HashSet<ulong> boardedClients = new HashSet<ulong>();
    private readonly List<ulong> aliveRemotes = new List<ulong>();

    /// <summary>出発のカウントダウンをしているレバー（していなければ null）</summary>
    public static DepartureLever Counting { get; private set; }

    /// <summary>出発までの残り秒数</summary>
    public float CountdownRemaining => Mathf.Max(0f, countdownEnd - Time.unscaledTime);

    /// <summary>自分がもう乗ったか（乗ったあとは、外に出ても置いていかれない）</summary>
    public bool LocalBoarded => localBoarded;

    private const float DeniedSeconds = 0.35f;
    private Quaternion handleRest;
    private float angle, angularSpeed;
    private float holdProgress;
    private int holdFrame = -10;
    private float deniedAt = -10f;

    /// <summary>いまのレバーの角度（度）。0 が戻った状態</summary>
    public float HandleAngle => angle;

    // マルチプレイ：進み具合を送る間隔と、届かなくなってから戻し始めるまでの時間（秒）
    private const float HoldSendInterval = 0.05f;
    private const float RemoteHoldTimeout = 0.25f;
    private float nextHoldSend;
    private float remoteProgress;
    private float remoteUntil = -10f;
    private MapGenerator stageSource;

    private int CurrentStage()
    {
        if (stageSource == null) stageSource = FindAnyObjectByType<MapGenerator>();
        return stageSource != null ? stageSource.CurrentStageLevel : 0;
    }

    /// <summary>長押し中：進み具合に合わせて、少しずつ重く引き下ろす（他の人の画面にも伝える）</summary>
    public void OnHoldProgress(float progress)
    {
        holdProgress = progress;
        holdFrame = Time.frameCount;

        if (Time.unscaledTime < nextHoldSend) return;
        nextHoldSend = Time.unscaledTime + HoldSendInterval;
        GameplaySync.NotifyLeverHold(CurrentStage(), progress);
    }

    /// <summary>引けないとき：少しだけ動いて戻る（他の人の画面にも伝える）</summary>
    public void OnHoldDenied()
    {
        if (StartDenied()) GameplaySync.NotifyLeverDenied(CurrentStage());
    }

    private bool StartDenied()
    {
        if (isActivated || isCounting || Time.time - deniedAt <= DeniedSeconds) return false;
        deniedAt = Time.time;
        return true;
    }

    /// <summary>他のプレイヤーがレバーを触っている（GameplaySync から）。前のステージの分が遅れて届いても使わない</summary>
    public void ApplyRemoteHold(int stage, float progress, bool denied)
    {
        if (isActivated || isCounting || stage != CurrentStage()) return;
        if (denied)
        {
            StartDenied();
            return;
        }
        remoteProgress = Mathf.Clamp01(progress);
        remoteUntil = Time.time + RemoteHoldTimeout;
    }

    // PlayerInteraction（Update）が進み具合を知らせたあとに動かす
    private void LateUpdate()
    {
        if (handle == null) return;

        float target = 0f, stiffness = 160f, damping = 17f; // 離すと、少し弾んで戻る
        float denied = (Time.time - deniedAt) / DeniedSeconds;
        if (isActivated || isCounting)
        {
            // 引き切る：勢いで少し行き過ぎて止まる（カウントダウンの間も、下げたまま）
            target = pullAngle;
            stiffness = 520f;
            damping = 20f;
        }
        else if (Time.frameCount - holdFrame <= 1 || Time.time < remoteUntil)
        {
            // 自分と他の人の、深く引いている方に合わせる
            float p = Mathf.Max(Time.frameCount - holdFrame <= 1 ? holdProgress : 0f, Time.time < remoteUntil ? remoteProgress : 0f);
            target = pullAngle * (0.35f * p + 0.65f * p * p) + Mathf.Sin(Time.time * 55f) * 1.2f * p; // 力がかかって震える
            stiffness = 700f;
            damping = 50f;
        }
        else if (denied >= 0f && denied < 1f)
        {
            target = lockedAngle * Mathf.Abs(Mathf.Sin(denied * Mathf.PI * 2f));
            stiffness = 900f;
            damping = 45f;
        }

        // ばねの動き。処理が重いフレームでも暴れないよう、細かく分けて進める
        float remaining = Mathf.Min(Time.deltaTime, 0.1f);
        while (remaining > 0f)
        {
            float dt = Mathf.Min(remaining, 0.008f);
            angularSpeed += ((target - angle) * stiffness - angularSpeed * damping) * dt;
            angle += angularSpeed * dt;
            remaining -= dt;
        }
        handle.localRotation = handleRest * Quaternion.AngleAxis(angle, Vector3.forward);
    }

    private void Awake()
    {
        if (handle != null) handleRest = handle.localRotation;

        if (displayTextManager == null)
        {
            displayTextManager = GetComponentInParent<DisplayTextManager>();
            if (displayTextManager == null)
            {
                displayTextManager = FindAnyObjectByType<DisplayTextManager>();
            }
        }
    }

    // --- IInteractable の実装 ---
    public string GetInteractPrompt() => LeverPromptName;

    public float GetHoldTime() => requiredHoldTime;

    public bool CanInteract()
    {
        if (isActivated || isCounting) return false;

        // チュートリアルでは、出発の案内まで進むまで引けない（途中の練習を飛ばさないように）
        if (TutorialMode.IsActive)
        {
            TutorialController tutorial = FindAnyObjectByType<TutorialController>();
            if (tutorial != null && !tutorial.CanDepart) return false;
        }

        int totalAssets = CalculateTotalAssets(out _, out _, out _);
        MapGenerator mapGen = FindAnyObjectByType<MapGenerator>();
        int quota = mapGen != null ? mapGen.CurrentMapQuota : 0;

        return totalAssets >= quota;
    }

    public void OnInteract()
    {
        OnPullLever();
    }

    private void OnEnable()
    {
        if (NetworkSession.Instance != null)
        {
            NetworkSession.Instance.StageClearReceived += OnRemoteStageClear;
        }
    }

    private void OnDisable()
    {
        EndCountdown();
        if (NetworkSession.Instance != null)
        {
            NetworkSession.Instance.StageClearReceived -= OnRemoteStageClear;
        }
    }

    /// <summary>
    /// 他プレイヤーがレバーを引いたとき、全員のマップが食い違わないよう同じクリア処理を実行する
    /// </summary>
    private void OnRemoteStageClear(int clearedLevel, int newSharedMoney, int shortfall)
    {
        MapGenerator mapGen = FindAnyObjectByType<MapGenerator>();
        // 病院を出る知らせは、不足額の代わりに FromHospital が入る（同じレベル番号のステージと取り違えないように）
        if (mapGen == null || mapGen.CurrentStageLevel != clearedLevel || mapGen.IsHospital != (shortfall == FromHospital)) return;

        ExecuteClear(true, newSharedMoney, false, shortfall);
    }

    public void OnPullLever()
    {
        if (isActivated || isCounting) return;

        if (NeedsCountdown())
        {
            StartCountdown(LocalClientId, boardingSeconds);
            GameplaySync.NotifyDepartCountdown(CurrentStage(), boardingSeconds);
            return;
        }
        ExecuteClear(false, 0, false);
    }

    // ───────── 全員がそろわないうちの出発（マルチプレイ） ─────────

    private static bool IsMultiplayer =>
        NetworkSession.Instance != null && NetworkSession.Instance.IsOnline
        && GameplaySync.Instance != null && RemotePlayerSync.Instance != null;

    private static ulong LocalClientId => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;

    /// <summary>ノルマは足りていて、生きている人の中にトラックの外にいる人がいる</summary>
    private bool NeedsCountdown()
    {
        if (TutorialMode.IsActive || !IsMultiplayer) return false;

        MapGenerator mapGen = FindAnyObjectByType<MapGenerator>();
        if (mapGen != null && CalculateTotalAssets(out _, out _, out _) < mapGen.CurrentMapQuota) return false;
        if (displayTextManager == null) return false;

        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player != null && !player.IsDown && !player.IsInsideTruck()) return true;

        RemotePlayerSync.Instance.GetAliveRemoteIds(aliveRemotes);
        foreach (ulong id in aliveRemotes)
        {
            if (RemotePlayerSync.Instance.TryGetBodyPosition(id, out Vector3 body) && !displayTextManager.IsInsideTruck(body)) return true;
        }
        return false;
    }

    private void StartCountdown(ulong starter, float seconds)
    {
        isCounting = true;
        Counting = this;
        countdownStarter = starter;
        countdownEnd = Time.unscaledTime + seconds;
        localBoarded = false;
        localJudged = false;
        timeUpChecked = false;
        someoneLeft = false;
        boardedClients.Clear();
        PenaltySlotUI.ClearRemoteResults();
        GameAudio.PlayAt(GameSound.Lever, transform.position, 1f, 1f, 40f);
        Debug.Log($"[出発] 全員がそろっていないので、{seconds:0}秒後に出発します。");
        LatchBoarding();
    }

    private void EndCountdown()
    {
        isCounting = false;
        if (Counting == this) Counting = null;
    }

    /// <summary>他の人がカウントダウンを始めた（GameplaySync から）。ほぼ同時に2人が引いたときは、番号の小さい人が精算する</summary>
    public void ApplyRemoteCountdown(int stage, float seconds, ulong starter)
    {
        if (isActivated || stage != CurrentStage()) return;
        if (isCounting)
        {
            if (starter < countdownStarter) countdownStarter = starter;
            return;
        }
        StartCountdown(starter, seconds);
    }

    /// <summary>他の人がトラックに乗った（GameplaySync から）</summary>
    public void ApplyRemoteBoarded(int stage, ulong clientId)
    {
        if (isCounting && stage == CurrentStage()) boardedClients.Add(clientId);
    }

    /// <summary>自分がトラックに入ったら覚えて、全員に知らせる。一度乗れば、外に出てもよい</summary>
    private void LatchBoarding()
    {
        if (localBoarded || localJudged) return;
        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player == null || player.IsDown || !player.IsInsideTruck()) return;

        localBoarded = true;
        GameplaySync.NotifyDepartBoarded(CurrentStage(), LocalClientId);
    }

    /// <summary>時間切れ：一度も乗れなかった自分は、置いていかれて倒れる</summary>
    private void JudgeLocalPlayer()
    {
        if (localJudged) return;
        LatchBoarding();
        localJudged = true;
        if (localBoarded) return;

        PlayerController player = FindAnyObjectByType<PlayerController>();
        // 病院は安全なので、乗り遅れても倒れない（次のステージのトラックに移される）
        if (player != null && !player.IsAtHospital()) player.DieLeftBehind();
    }

    private bool AnyoneAliveBoarded()
    {
        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (localBoarded && player != null && !player.IsDown) return true;

        if (RemotePlayerSync.Instance == null) return false;
        RemotePlayerSync.Instance.GetAliveRemoteIds(aliveRemotes);
        foreach (ulong id in aliveRemotes)
        {
            if (boardedClients.Contains(id)) return true;
        }
        return false;
    }

    private void Update()
    {
        if (!isCounting) return;

        NetworkManager net = NetworkManager.Singleton;
        bool iStarted = countdownStarter == LocalClientId;
        bool starterLeft = net != null && net.IsHost && !net.ConnectedClients.ContainsKey(countdownStarter);

        float over = Time.unscaledTime - countdownEnd; // 0 以上なら時間切れ
        if (over < 0f)
        {
            LatchBoarding();
            // 生きている人が全員乗ったら、時間を待たずに出発する
            if ((iStarted || starterLeft) && EveryoneAliveBoarded()) ExecuteClear(false, 0, true);
            return;
        }

        if (!timeUpChecked)
        {
            timeUpChecked = true;
            LatchBoarding();
            someoneLeft = !EveryoneAliveBoarded();
        }
        JudgeLocalPlayer();

        // 乗った人が全員倒れていれば出発しない（残った人も倒れて、全滅になる）
        if (over > GiveUpDelay)
        {
            EndCountdown();
            return;
        }

        float wait = someoneLeft ? LeftBehindViewDelay : SettleGrace;
        bool settles = iStarted ? over >= wait : starterLeft && over >= TakeoverDelay;
        if (settles && AnyoneAliveBoarded()) ExecuteClear(false, 0, true);
    }

    private bool EveryoneAliveBoarded()
    {
        int alive = 0;
        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player != null && !player.IsDown)
        {
            if (!localBoarded) return false;
            alive++;
        }

        if (RemotePlayerSync.Instance != null)
        {
            RemotePlayerSync.Instance.GetAliveRemoteIds(aliveRemotes);
            foreach (ulong id in aliveRemotes)
            {
                if (!boardedClients.Contains(id)) return false;
                alive++;
            }
        }
        return alive > 0;
    }

    /// <summary>自分のこのステージの記録を締めて、全員に配る。稼いだ金額は、自分がトラックに置いた物と、手に持っている物</summary>
    private void ShareStageRecord(int stage)
    {
        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player == null) return;

        int earned = displayTextManager != null ? displayTextManager.GetBusScrapValueDroppedBy(LocalClientId) : 0;
        if (!player.IsDown) earned += player.GetInventoryValue();

        StageRecord record = StageRecords.Finish(stage, earned, player.IsDown);
        GameplaySync.NotifyStageRecord(stage, record);
    }

    /// <summary>生きている他の人が手に持っているスクラップの売値の合計</summary>
    private int RemoteHeldValue()
    {
        if (RemotePlayerSync.Instance == null) return 0;
        int total = 0;
        RemotePlayerSync.Instance.GetAliveRemoteIds(aliveRemotes);
        foreach (ulong id in aliveRemotes)
        {
            if (RemotePlayerSync.Instance.TryGetStatus(id, out RemotePlayerSync.PlayerStatus status)) total += status.heldValue;
        }
        return total;
    }

    /// <summary>
    /// triggeredByRemote=true のとき remoteSharedMoney と remoteShortfall は、レバーを引いた人が精算した共有所持金とノルマの不足額。
    /// afterCountdown=true は、カウントダウンを経ての出発（引いた時点ではノルマを満たしていた。不足していても出発し、罰を受ける）
    /// </summary>
    private void ExecuteClear(bool triggeredByRemote, int remoteSharedMoney, bool afterCountdown, int remoteShortfall = 0)
    {
        if (isActivated) return;

        if (isCounting)
        {
            // 乗り遅れの判定を、精算より先に済ませる（倒れた人の持ち物は、精算に入れない）。
            // 時間がまだ残っているうちに届いた出発（入れ違いで引かれた）では、誰も置いていかない
            if (CountdownRemaining < 1f) JudgeLocalPlayer();
            EndCountdown();
        }

        MapGenerator hospital = FindAnyObjectByType<MapGenerator>();
        if (hospital != null && hospital.IsHospital)
        {
            LeaveHospital(hospital, triggeredByRemote);
            return;
        }

        int totalAssets = CalculateTotalAssets(out int playerMoney, out int truckItemsValue, out int inventoryItemsValue);

        MapGenerator mapGen = FindAnyObjectByType<MapGenerator>();
        int quota = mapGen != null ? mapGen.CurrentMapQuota : 1000;
        int currentLevel = mapGen != null ? mapGen.CurrentStageLevel : 1;

        Debug.Log($"[出発判定] 所持金: ${playerMoney} + トラック内: ${truckItemsValue} + インベントリ: ${inventoryItemsValue} = 総資産: ${totalAssets} (ノルマ: ${quota})");

        // 1. ノルマ未達成の場合（他プレイヤーからの通知による強制クリアでは判定しない）
        if (!triggeredByRemote && !afterCountdown && totalAssets < quota)
        {
            Debug.Log("[出発システム] ノルマに達していないため、出発できません！");
            return;
        }

        // 2. ノルマ達成の場合
        isActivated = true;
        GameAudio.PlayAt(GameSound.Lever, transform.position, 1f, 1f, 40f);

        // チュートリアルでは、精算も次のステージへの移動もせず、チュートリアルを終える
        if (TutorialMode.IsActive)
        {
            TutorialController tutorial = FindAnyObjectByType<TutorialController>();
            if (tutorial != null) tutorial.OnLeverPulled();
            return;
        }

        // 所持金は全員共通。精算はレバーを引いた人が行い、結果の所持金を他の参加者へ配る
        // カウントダウンの間に、スクラップが他の人の手に渡るなどで不足することがある。そのときの余剰はマイナスのまま配り、
        // 各自の持ち物の売値が足されたあと、次のステージへ進むときに 0 未満を切り上げる
        int surplusProfit = triggeredByRemote ? remoteSharedMoney : totalAssets - quota;

        // ノルマ割れ：仲間が手に持っている分まで数えても足りない額。割れたまま出発すると、回復はなく、リザルトで罰スロット
        int shortfall = triggeredByRemote ? remoteShortfall
            : afterCountdown ? Mathf.Max(0, quota - totalAssets - RemoteHeldValue()) : 0;
        // リザルトに出す総資産
        int shownAssets = shortfall > 0 ? Mathf.Max(0, quota - shortfall)
            : Mathf.Max(quota, triggeredByRemote ? quota + surplusProfit : totalAssets);

        // マルチプレイ中は、他の参加者にもクリアを通知する
        if (!triggeredByRemote && NetworkSession.Instance != null)
        {
            NetworkSession.Instance.BroadcastStageClear(currentLevel, surplusProfit, shortfall);
        }

        // 称号カード用の記録を締める（トラックの中と手持ちのスクラップを消す前に）
        if (IsMultiplayer) ShareStageRecord(currentLevel);

        // 掲示板の数字を止めてから、トラック内のスクラップオブジェクトを消去
        if (displayTextManager != null)
        {
            displayTextManager.FreezeBoard();
            displayTextManager.ClearBusScrapItems();
        }

        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player != null)
        {
            // 手持ちインベントリのスクラップも精算して空にする
            player.ClearAllInventoryItems();

            // ノルマを支払った残額（超えた分の利益）を新しい共有所持金として反映（この時点では他の人へ配らない）
            player.SetMoneyLocal(surplusProfit);

            // 引いた人以外の手持ちスクラップは精算額に入っていないので、売却益を共有所持金へ足す（全員へ配られる）
            if (triggeredByRemote && inventoryItemsValue > 0)
            {
                player.AddMoney(inventoryItemsValue);
            }

            // ステージクリア時の回復（ノルマ割れのときはなし） ＆ 進行データ保存
            player.OnStageCleared(quota, shortfall == 0);

            Debug.Log($"[出発成功] STAGE {currentLevel} クリア！ 精算後の所持金: ${surplusProfit}");
        }

        // 3. 簡易リザルト画面を表示（未配置ならそのまま次レベルへ進行）
        ResultUIController resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null)
        {
            resultUI.ShowStageClearResult(currentLevel, shownAssets, quota, Mathf.Max(0, surplusProfit), shortfall);
        }
        else if (mapGen != null)
        {
            if (player != null) player.ClampMoneyAfterDeparture();
            mapGen.AdvanceToNextLevel();
            if (player != null) player.ReviveIfSpectating();
        }
    }

    /// <summary>病院を出る：精算もリザルトもせず、次のステージへ向かう</summary>
    private void LeaveHospital(MapGenerator map, bool triggeredByRemote)
    {
        isActivated = true;
        GameAudio.PlayAt(GameSound.Lever, transform.position, 1f, 1f, 40f);

        if (!triggeredByRemote && NetworkSession.Instance != null)
        {
            PlayerController owner = FindAnyObjectByType<PlayerController>();
            NetworkSession.Instance.BroadcastStageClear(map.CurrentStageLevel, owner != null ? owner.PlayerMoney : 0, FromHospital);
        }
        StageRecords.DiscardCounting();

        ResultUIController resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null)
        {
            resultUI.LeaveHospital();
        }
        else
        {
            map.AdvanceToNextLevel();
            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player != null) player.ReviveIfSpectating();
        }
    }

    private int CalculateTotalAssets(out int playerMoney,out int truckItemsValue, out int inventoryItemsValue)
    {
        playerMoney = 0;
        truckItemsValue = 0;
        inventoryItemsValue = 0;

        PlayerController player = FindAnyObjectByType<PlayerController>();
        if (player != null)
        {
            playerMoney = player.PlayerMoney;
            // 持っている物は、1個ずつの売値（生成時の揺れと、傷んだ分を含む）で精算する
            inventoryItemsValue = player.GetInventoryValue();
        }

        if (displayTextManager == null)
        {
            displayTextManager = GetComponentInParent<DisplayTextManager>();
            if (displayTextManager == null)
            {
                displayTextManager = FindAnyObjectByType<DisplayTextManager>();
            }
        }

        if (displayTextManager != null)
        {
            truckItemsValue = displayTextManager.GetBusScrapTotalValue();
        }

        return playerMoney + truckItemsValue + inventoryItemsValue;
    }
}