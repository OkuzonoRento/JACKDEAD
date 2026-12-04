using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// リザルト表示とシーン推移を担当する。
/// ・クリア時：リザルト演出 → 暗転 → 次マップ生成 → 明転
/// ・ゲームオーバー時：暗転 → GAME OVER 表示 → タイトルシーンへ
/// </summary>
public class ResultUIController : MonoBehaviour
{
    [Header("リザルト画面ルートパネル")]
    [Tooltip("簡易リザルト画面全体の親パネル（初期状態は非表示）")]
    [SerializeField] private GameObject resultPanelObj;

    [Header("REPO風演出タイミング設定")]
    [Tooltip("各項目が順番に表示される間隔（秒）")]
    [SerializeField, Min(0.05f)] private float stepInterval = 0.35f;
    [Tooltip("金額やゲージがカウントアップするアニメーション時間（秒）")]
    [SerializeField, Min(0.1f)] private float countUpDuration = 0.75f;
    [Tooltip("すべての演出が終わってから自動で次ステージへ進むまでの余韻時間（秒）")]
    [SerializeField, Min(0.5f)] private float autoAdvanceDelay = 2.0f;
    [Tooltip("レバーを引き切ってから、結果の画面を出すまでの時間（秒）。レバーが下まで落ちるのを見せる")]
    [SerializeField, Min(0f)] private float leverViewSeconds = 0.7f;

    [Header("テキスト表示参照")]
    [Tooltip("クリアしたステージ番号（例: STAGE 1 CLEAR）")]
    [SerializeField] private TextMeshProUGUI stageClearTitleText;
    [Tooltip("今回のマップでの総資産（収集金額＋所持金）")]
    [SerializeField] private TextMeshProUGUI totalCollectedText;
    [Tooltip("今回の目標ノルマ金額")]
    [SerializeField] private TextMeshProUGUI quotaAmountText;
    [Tooltip("ノルマ返済後の残り所持金（利益）")]
    [SerializeField] private TextMeshProUGUI surplusMoneyText;

    [Header("ステータスゲージ参照（スタミナ除外）")]
    [SerializeField] private Slider healthGaugeSlider;
    [SerializeField] private Slider sanityGaugeSlider;
    [SerializeField] private Slider dopamineGaugeSlider;

    [Header("指示書と処分通知")]
    [Tooltip("左側の指示書（シーンの ResultUI の子）。見出しと金額の文字は、この紙の上にある")]
    [SerializeField] private InstructionSheetUI instructionSheet;
    [Tooltip("右側の処分通知（シーンの ResultUI の子）。ノルマ割れなら罰のハンコ、満たせば「処分無し」")]
    [SerializeField] private PenaltySlotUI penaltySlot;

    [Header("称号カード")]
    [Tooltip("マルチプレイで、リザルトの最後に出す称号カード（シーンの ResultUI の子）")]
    [SerializeField] private StageRecordCardsUI recordCards;

    [Header("身体欠損・デバフ確認UI（拡張用）")]
    [Tooltip("身体部位の状態を表示するUIオブジェクト群（任意）")]
    [SerializeField] private GameObject bodyStatusContainerObj;
    [SerializeField] private TextMeshProUGUI debuffSummaryText;

    [Header("シーン推移設定")]
    [Tooltip("暗転・明転にかける時間（秒）")]
    [SerializeField, Min(0.05f)] private float fadeDuration = 0.6f;
    [Tooltip("暗転したあと、タイトルカード（ステージ名・GAME OVER）を見せる時間（秒）。クリアでもゲームオーバーでも同じ")]
    [SerializeField, Min(0.5f)] private float cardHoldDuration = 2.5f;
    [Tooltip("タイトルカードの文字が浮かび上がる時間（秒）")]
    [SerializeField, Min(0.05f)] private float cardTextFadeDuration = 0.5f;
    [Tooltip("ゲーム開始時にも、現在のステージ・ノルマ・借金のタイトルカードを見せる")]
    [SerializeField] private bool showOpeningCard = true;
    [Tooltip("ゲームオーバー後に遷移するタイトルシーン名（Build Settings に登録が必要）")]
    [SerializeField] private string titleSceneName = "TitleScene";

    [Header("暗転とタイトルカード（シーンの TransitionFaderCanvas）")]
    [Tooltip("画面全体を黒くする板")]
    [SerializeField] private Image fadeImage;
    [Tooltip("暗転した画面に出す、ステージ名・GAME OVER の文字")]
    [SerializeField] private TextMeshProUGUI cardText;

    [Header("参照")]
    [SerializeField] private MapGenerator mapGenerator;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerMovement playerMovement;

    // --- 内部固定パラメータ（static不使用） ---
    private const float LockTransitionDuration = 0.05f;
    private const float PopPunchScale = 1.25f;
    private const float TitlePopDuration = 0.25f;
    private const float EaseOutPower = 3f;
    private bool isTransitioning = false;

    private readonly Color surplusFlashColor = new Color(0.06f, 0.55f, 0.18f, 1f); // 指示書の紙の上で読める濃い緑
    private readonly Color paperInkColor = new Color(0.14f, 0.11f, 0.09f, 1f);     // 指示書の黒い文字
    private readonly Color shortInkColor = new Color(0.66f, 0.11f, 0.08f, 1f);     // 不足のときの赤い文字
    private readonly Color stageCardColor = new Color(1f, 0.85f, 0.2f, 1f);

    private bool isResultShowing = false;
    private int quotaShortfall; // 今回の出発で足りなかった額（0 = 足りた）
    private Coroutine resultSequenceCoroutine;

    private Vector3 titleDefaultScale = Vector3.one;
    private Vector3 totalTextDefaultScale = Vector3.one;
    private Vector3 quotaTextDefaultScale = Vector3.one;
    private Vector3 surplusTextDefaultScale = Vector3.one;
    private Color surplusDefaultColor = Color.white;

    public bool IsResultShowing => isResultShowing;
    public bool IsTransitioning => isTransitioning;

    // リザルトのスキップは無し。マルチプレイで全員が同じタイミングで次のステージへ出現できるよう、
    // 演出は全員同じ長さで最後まで流れる（skipRequested は常に false のまま）
    private bool skipRequested = false;

    /// <summary>指定秒数待つ。スキップが押されたら即座に抜ける</summary>
    private IEnumerator WaitSkippable(float seconds)
    {
        float elapsed = 0f;
        while (elapsed < seconds && !skipRequested)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private void Awake()
    {
        if (mapGenerator == null) mapGenerator = FindAnyObjectByType<MapGenerator>();
        if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        if (playerMovement == null && playerController != null)
        {
            playerMovement = playerController.GetComponent<PlayerMovement>();
        }

        CacheDefaultUIStates();
        if (fadeImage == null || cardText == null)
        {
            Debug.LogError("[リザルト] 暗転の部品がありません。メニュー JackDead/Game/表示の部品をシーンに作成 を実行してください。");
        }
        else
        {
            // シーン上で確かめるために出していても、始まりは必ず透明で、文字は隠す
            SetFadeAlpha(0f);
            fadeImage.raycastTarget = false;
            cardText.gameObject.SetActive(false);
        }

        if (resultPanelObj != null)
        {
            resultPanelObj.SetActive(false);
        }
    }

    private void Start()
    {
        if (showOpeningCard) StartCoroutine(OpeningCardRoutine());
    }

    // ------------------------------------------------------------------
    // シーン推移：ゲーム開始時
    // ------------------------------------------------------------------

    /// <summary>
    /// ゲーム開始時：暗転したまま、現在のステージ・ノルマ・借金を見せてから明転する（見せている間は操作できず、無敵）
    /// </summary>
    private IEnumerator OpeningCardRoutine()
    {
        isTransitioning = true;
        SetFadeAlpha(1f);
        if (fadeImage != null) fadeImage.raycastTarget = true;

        // マップ生成（ノルマの決定と、出現位置への移動）が終わるのを待つ
        yield return null;

        if (playerController != null) playerController.SetPauseSanityDrain(true);
        if (playerMovement != null)
        {
            Vector3 spawned = playerMovement.transform.position;
            Camera eye = Camera.main;
            Vector3 lookFrom = eye != null ? eye.transform.position : spawned;
            playerMovement.LockControlAndMoveTo(spawned,
                SpawnLookTarget(lookFrom + playerMovement.transform.forward * 5f), LockTransitionDuration);
        }

        float cardStart = Time.unscaledTime;
        int stage = mapGenerator != null ? mapGenerator.CurrentStageLevel : 1;
        string quotaLine = mapGenerator != null
            ? Localization.T($"ノルマ  ${mapGenerator.CurrentMapQuota:N0}\n", $"QUOTA  ${mapGenerator.CurrentMapQuota:N0}\n")
            : "";
        bool atHospital = mapGenerator != null && mapGenerator.IsHospital; // 病院から再開した

        GameAudio.Play(GameSound.StageStart);
        if (TutorialMode.IsActive)
        {
            yield return ShowTutorialCard(false);
        }
        else if (atHospital)
        {
            if (playerController != null) playerController.ArriveAtHospital();
            yield return ShowCard(HospitalTitle, stageCardColor, BuildDebtStatus());
        }
        else
        {
            yield return ShowCard(DayTitle(stage), stageCardColor, $"{quotaLine}{BuildDebtStatus()}");
        }

        float remainingHold = cardHoldDuration - (Time.unscaledTime - cardStart);
        if (remainingHold > 0f) yield return new WaitForSecondsRealtime(remainingHold);
        HideCard();
        if (playerMovement != null) playerMovement.UnlockControl();
        if (playerController != null) playerController.SetPauseSanityDrain(false);

        yield return FadeTo(0f, fadeDuration);

        isTransitioning = false;
    }

    /// <summary>ステージの開始時に向く点。トラック内の掲示板があればそこ、なければ fallback</summary>
    private Vector3 SpawnLookTarget(Vector3 fallback)
    {
        return mapGenerator != null && mapGenerator.HasSpawnLookPoint ? mapGenerator.SpawnLookPoint : fallback;
    }

    private void CacheDefaultUIStates()
    {
        if (stageClearTitleText != null) titleDefaultScale = stageClearTitleText.rectTransform.localScale;
        if (totalCollectedText != null) totalTextDefaultScale = totalCollectedText.rectTransform.localScale;
        if (quotaAmountText != null) quotaTextDefaultScale = quotaAmountText.rectTransform.localScale;
        if (surplusMoneyText != null)
        {
            surplusTextDefaultScale = surplusMoneyText.rectTransform.localScale;
            surplusDefaultColor = surplusMoneyText.color;
        }
    }

    /// <summary>
    /// ステージクリア時に DepartureLever から呼び出され、REPO風の段階的リザルト演出を開始する
    /// </summary>
    public void ShowStageClearResult(int clearedStageLevel, int totalCollectedAssets, int quotaAmount, int surplusMoney, int shortfall = 0)
    {
        quotaShortfall = shortfall;
        // ここから先は無敵で、ポーズは開けない（画面を出すのは、レバーが下まで落ちるのを見せてから）
        isResultShowing = true;
        skipRequested = false;

        if (playerController != null)
        {
            playerController.SetPauseSanityDrain(true);
        }

        if (resultSequenceCoroutine != null)
        {
            StopCoroutine(resultSequenceCoroutine);
        }
        resultSequenceCoroutine = StartCoroutine(
            OpenResultAfterLever(clearedStageLevel, totalCollectedAssets, quotaAmount, surplusMoney)
        );
    }

    private IEnumerator OpenResultAfterLever(int clearedStageLevel, int totalCollectedAssets, int quotaAmount, int surplusMoney)
    {
        yield return new WaitForSeconds(leverViewSeconds);

        GameAudio.Play(GameSound.StageClear);
        if (resultPanelObj != null)
        {
            resultPanelObj.SetActive(true);
        }
        if (playerMovement != null)
        {
            playerMovement.LockControlAndMoveTo(
                playerMovement.transform.position,
                playerMovement.transform.position + playerMovement.transform.forward,
                LockTransitionDuration
            );
        }

        yield return PlayRepoStyleResultSequence(clearedStageLevel, totalCollectedAssets, quotaAmount, surplusMoney);
    }

    /// <summary>クリアの見出し。ノルマ不足のまま出発したときは「?」を付ける</summary>
    private string ClearTitle(int stageLevel)
    {
        string title = Localization.T($"{stageLevel}日目 クリア", $"DAY {stageLevel} CLEAR");
        return quotaShortfall > 0 ? title + "?" : title;
    }

    private IEnumerator PlayRepoStyleResultSequence(int clearedStageLevel, int totalCollectedAssets, int quotaAmount, int surplusMoney)
    {
        // 演出開始前に各表示を初期状態（非表示または0）にリセット
        ResetResultUIForSequence();
        if (instructionSheet != null) instructionSheet.Open(clearedStageLevel, IsDebtCleared());

        // --- 1. ステージクリアタイトルをポップ表示 ---
        if (stageClearTitleText != null)
        {
            stageClearTitleText.gameObject.SetActive(true);
            stageClearTitleText.text = ClearTitle(clearedStageLevel);
            // ノルマ不足のときは、見出しと回収額を赤で出す
            stageClearTitleText.color = quotaShortfall > 0 ? shortInkColor : paperInkColor;
            if (totalCollectedText != null) totalCollectedText.color = quotaShortfall > 0 ? shortInkColor : paperInkColor;
            yield return StartCoroutine(AnimateRectPop(stageClearTitleText.rectTransform, titleDefaultScale, TitlePopDuration));
        }

        yield return WaitSkippable(stepInterval);

        // --- 2. 目標ノルマ額をポップ表示 ---
        if (quotaAmountText != null)
        {
            quotaAmountText.gameObject.SetActive(true);
            quotaAmountText.text = $"${quotaAmount:N0}";
            yield return StartCoroutine(AnimateRectPop(quotaAmountText.rectTransform, quotaTextDefaultScale, TitlePopDuration));
        }

        yield return WaitSkippable(stepInterval * 0.6f);

        // --- 3. 総資産（収集額＋所持金）を 0 からカウントアップ ---
        if (totalCollectedText != null)
        {
            totalCollectedText.gameObject.SetActive(true);
            yield return StartCoroutine(
                AnimateMoneyCountUp(totalCollectedText, totalTextDefaultScale, 0, totalCollectedAssets, countUpDuration, false)
            );
        }

        yield return WaitSkippable(stepInterval);

        // --- 4. ノルマ精算後の残り所持金（利益）をカウントアップ＆緑フラッシュ ---
        if (surplusMoneyText != null)
        {
            surplusMoneyText.gameObject.SetActive(true);
            yield return StartCoroutine(
                AnimateMoneyCountUp(surplusMoneyText, surplusTextDefaultScale, 0, surplusMoney, countUpDuration, true)
            );
        }

        // --- 4.5. 借金の進捗（完済前は残額、完済後は純利益）を表示 ---
        if (instructionSheet != null && instructionSheet.debtText != null)
        {
            TextMeshProUGUI debt = instructionSheet.debtText;
            debt.text = $"${DebtAmount():N0}";
            debt.gameObject.SetActive(true);
            yield return StartCoroutine(AnimateRectPop(debt.rectTransform, Vector3.one, TitlePopDuration));
        }

        yield return WaitSkippable(stepInterval * 0.6f);

        // --- 4.6. 指示書に「完了」か「不足」のハンコを押して、指示を出す ---
        if (instructionSheet != null) yield return instructionSheet.Judge(quotaShortfall > 0);

        // --- 4.8. 処分通知（全員の画面で同じ長さ） ---
        // ノルマ割れ：生きている人がそれぞれ罰のハンコを押す／満たした：大きく「処分無し」
        if (penaltySlot != null)
        {
            yield return quotaShortfall > 0
                ? penaltySlot.Play(clearedStageLevel, playerController)
                : penaltySlot.PlayNone(playerController);
        }

        // --- 5. ステータスゲージ（体力・正気度・ドーパミン）を滑らかに上昇 ---
        yield return StartCoroutine(AnimateStatusGauges(countUpDuration));

        // --- 6. 身体欠損・デバフ確認UIを表示 ---
        if (bodyStatusContainerObj != null)
        {
            bodyStatusContainerObj.SetActive(true);
        }
        if (debuffSummaryText != null)
        {
            debuffSummaryText.gameObject.SetActive(true);
            if (string.IsNullOrEmpty(debuffSummaryText.text))
            {
                debuffSummaryText.text = "欠損部位・後遺症なし";
            }
        }

        // --- 7. 余韻のあと自動で次のステージへ遷移 ---
        // 演出を早送りした場合も、最終結果を確認できるよう、ここでもう一度ボタン待ちに戻す（もう一度押せば次へ）
        skipRequested = false;
        yield return WaitSkippable(autoAdvanceDelay);

        // --- 8. マルチプレイ：そのステージの称号カード ---
        if (recordCards != null && NetworkSession.Instance != null && NetworkSession.Instance.IsOnline)
        {
            yield return recordCards.Play(clearedStageLevel);
        }
        AdvanceToNextStage();
    }

    private void ResetResultUIForSequence()
    {
        if (stageClearTitleText != null) stageClearTitleText.gameObject.SetActive(false);

        if (quotaAmountText != null)
        {
            quotaAmountText.text = "$0";
            quotaAmountText.gameObject.SetActive(false);
        }

        if (totalCollectedText != null)
        {
            totalCollectedText.text = "$0";
            totalCollectedText.gameObject.SetActive(false);
        }

        if (surplusMoneyText != null)
        {
            surplusMoneyText.text = "$0";
            surplusMoneyText.color = surplusDefaultColor;
            surplusMoneyText.gameObject.SetActive(false);
        }

        if (healthGaugeSlider != null) healthGaugeSlider.value = 0f;
        if (sanityGaugeSlider != null) sanityGaugeSlider.value = 0f;
        if (dopamineGaugeSlider != null) dopamineGaugeSlider.value = 0f;

        if (bodyStatusContainerObj != null) bodyStatusContainerObj.SetActive(false);
        if (debuffSummaryText != null) debuffSummaryText.gameObject.SetActive(false);
        if (penaltySlot != null) penaltySlot.gameObject.SetActive(false);
        if (recordCards != null) recordCards.gameObject.SetActive(false);
    }

    private IEnumerator AnimateRectPop(RectTransform targetRect, Vector3 baseScale, float duration)
    {
        if (targetRect == null) yield break;

        float elapsed = 0f;
        while (elapsed < duration && !skipRequested)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float bounce = Mathf.Sin(t * Mathf.PI);
            float scaleMult = Mathf.Lerp(1f, PopPunchScale, bounce);
            targetRect.localScale = baseScale * scaleMult;
            yield return null;
        }

        targetRect.localScale = baseScale;
    }

    private IEnumerator AnimateMoneyCountUp(
        TextMeshProUGUI targetText,
        Vector3 baseScale,
        int startValue,
        int endValue,
        float duration,
        bool useFlashColor)
    {
        if (targetText == null) yield break;

        RectTransform rect = targetText.rectTransform;
        Color baseColor = targetText.color;
        float elapsed = 0f;
        float nextTick = 0f;

        while (elapsed < duration && !skipRequested)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float easeOut = 1f - Mathf.Pow(1f - t, EaseOutPower);

            int currentVal = Mathf.RoundToInt(Mathf.Lerp(startValue, endValue, easeOut));
            targetText.text = $"${currentVal:N0}";

            if (startValue != endValue && elapsed >= nextTick)
            {
                nextTick = elapsed + Mathf.Lerp(0.05f, 0.14f, t); // 終わりに近いほど、ゆっくり
                GameAudio.Play(GameSound.CountTick, 0.8f, Mathf.Lerp(0.9f, 1.35f, easeOut));
            }

            float bounce = Mathf.Sin(t * Mathf.PI);
            rect.localScale = baseScale * Mathf.Lerp(1f, PopPunchScale, bounce);

            if (useFlashColor)
            {
                targetText.color = Color.Lerp(surplusFlashColor, surplusDefaultColor, t);
            }

            yield return null;
        }

        targetText.text = $"${endValue:N0}";
        rect.localScale = baseScale;
        if (useFlashColor)
        {
            targetText.color = baseColor;
        }
    }

    private IEnumerator AnimateStatusGauges(float duration)
    {
        if (playerController == null) yield break;

        float targetHealth = playerController.MaxHealth > 0f
            ? Mathf.Clamp01(playerController.Health / playerController.MaxHealth)
            : 0f;
        float targetSanity = playerController.MaxSanity > 0f
            ? Mathf.Clamp01(playerController.Sanity / playerController.MaxSanity)
            : 0f;
        float targetDopamine = playerController.MaxDopamine > 0f
            ? Mathf.Clamp01(playerController.Dopamine / playerController.MaxDopamine)
            : 0f;

        float elapsed = 0f;
        while (elapsed < duration && !skipRequested)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float easeOut = 1f - Mathf.Pow(1f - t, EaseOutPower);

            if (healthGaugeSlider != null) healthGaugeSlider.value = Mathf.Lerp(0f, targetHealth, easeOut);
            if (sanityGaugeSlider != null) sanityGaugeSlider.value = Mathf.Lerp(0f, targetSanity, easeOut);
            if (dopamineGaugeSlider != null) dopamineGaugeSlider.value = Mathf.Lerp(0f, targetDopamine, easeOut);

            yield return null;
        }

        if (healthGaugeSlider != null) healthGaugeSlider.value = targetHealth;
        if (sanityGaugeSlider != null) sanityGaugeSlider.value = targetSanity;
        if (dopamineGaugeSlider != null) dopamineGaugeSlider.value = targetDopamine;
    }

    public void AdvanceToNextStage()
    {
        if (!isResultShowing) return;
        isResultShowing = false;
        resultSequenceCoroutine = StartCoroutine(StageClearTransitionRoutine(false));
    }

    private static string HospitalTitle => Localization.T("病院", "HOSPITAL");

    // 画面では、ステージの番号は「何日目か」として見せる
    private static string DayTitle(int day) => Localization.T($"{day}日目", $"DAY {day}");

    // 倒れた理由（中では英語の名前で持っている）を、画面の言語にする
    private static string ReasonText(string reason)
    {
        switch (reason)
        {
            case "FELL TO DEATH": return Localization.T("落下死", reason);
            case "YOU DIED": return Localization.T("死亡", reason);
            case "LEFT BEHIND": return Localization.T("置き去り", reason);
            default: return reason;
        }
    }

    /// <summary>病院で出発レバーを引いた：リザルトは出さず、暗転して次のステージへ</summary>
    public void LeaveHospital()
    {
        if (isTransitioning || isResultShowing) return;
        isTransitioning = true; // レバーが下まで落ちるのを見せる間も、無敵・ポーズ不可
        resultSequenceCoroutine = StartCoroutine(StageClearTransitionRoutine(true));
    }

    // ------------------------------------------------------------------
    // シーン推移：クリア時
    // ------------------------------------------------------------------

    /// <summary>
    /// R.E.P.O.風：暗転 → リザルトを閉じて次マップ生成 → 明転
    /// </summary>
    private IEnumerator StageClearTransitionRoutine(bool fromHospital)
    {
        isTransitioning = true;

        // 共通の流れ：暗転 → タイトルカード → （暗転中に処理）→ カードを消す → 明転
        int clearedStage = mapGenerator != null ? mapGenerator.CurrentStageLevel : 1;
        string debtStatus = BuildDebtStatus();
        bool toHospital = !fromHospital && mapGenerator != null && mapGenerator.VisitsHospitalAfter(clearedStage);
        // 病院にいる間のレベルは、次のステージの番号になっている
        string cardTitle = fromHospital ? DayTitle(clearedStage) : toHospital ? HospitalTitle : DayTitle(clearedStage + 1);
        string cardSub = fromHospital ? debtStatus : $"{ClearTitle(clearedStage)}\n{debtStatus}";

        if (fromHospital)
        {
            if (playerController != null) playerController.SetPauseSanityDrain(true);
            if (playerMovement != null)
            {
                Vector3 pos = playerMovement.transform.position;
                playerMovement.LockControlAndMoveTo(pos, pos + playerMovement.transform.forward, LockTransitionDuration);
            }
            yield return new WaitForSeconds(leverViewSeconds);
        }

        yield return FadeTo(1f, fadeDuration);

        if (resultPanelObj != null)
        {
            resultPanelObj.SetActive(false);
        }

        float cardStart = Time.unscaledTime;
        GameAudio.Play(GameSound.TruckStart, 0.8f); // 次の現場へ向かう
        GameAudio.Play(GameSound.StageStart, 0.8f);
        yield return ShowCard(cardTitle, stageCardColor, cardSub);

        // 暗転中に次のマップを生成し、操作ロックと正気度減少を再開する
        if (playerController != null) playerController.ClampMoneyAfterDeparture();
        if (mapGenerator != null)
        {
            mapGenerator.AdvanceToNextLevel();
            GameSaveBridge.SaveProgress(playerController, mapGenerator);
        }
        // 操作ロックの目標は、前のマップの立ち位置のまま。カードの間に前の位置へ引き戻されて落ちないよう、
        // 新しいマップの出現位置で、ロックをかけ直す
        if (playerMovement != null)
        {
            Vector3 spawned = playerMovement.transform.position;
            playerMovement.LockControlAndMoveTo(spawned,
                SpawnLookTarget(spawned + playerMovement.transform.forward), LockTransitionDuration);
        }
        // カードを見せる時間は、マップの生成にかかった時間も含めて、いつも同じ長さにする
        float remainingHold = cardHoldDuration - (Time.unscaledTime - cardStart);
        if (remainingHold > 0f) yield return new WaitForSecondsRealtime(remainingHold);
        HideCard();
        // 倒れて観戦中だった人は、次のステージのバス（トラック）の中で復活する（マップ生成でバスへ移動済み）
        if (playerController != null) playerController.ReviveIfSpectating();
        if (playerController != null && mapGenerator != null && mapGenerator.IsHospital) playerController.ArriveAtHospital();
        if (playerMovement != null) playerMovement.UnlockControl();
        if (playerController != null) playerController.SetPauseSanityDrain(false);

        yield return FadeTo(0f, fadeDuration);

        isTransitioning = false;
        resultSequenceCoroutine = null;
    }

    // ------------------------------------------------------------------
    // シーン推移：チュートリアルの脱出（タイトルへ）
    // ------------------------------------------------------------------

    /// <summary>チュートリアルで出発レバーを引いた：暗転 → 「チュートリアル完了」→ タイトルへ</summary>
    public void ShowTutorialClear()
    {
        if (isTransitioning) return;
        StartCoroutine(TutorialClearRoutine());
    }

    private IEnumerator TutorialClearRoutine()
    {
        isTransitioning = true;

        if (playerController != null) playerController.SetPauseSanityDrain(true);
        if (playerMovement != null)
        {
            Vector3 pos = playerMovement.transform.position;
            playerMovement.LockControlAndMoveTo(pos, pos + playerMovement.transform.forward, LockTransitionDuration);
        }

        yield return FadeTo(1f, fadeDuration);

        GameAudio.Play(GameSound.TruckStart, 0.8f);
        yield return ShowTutorialCard(true);
        yield return new WaitForSecondsRealtime(cardHoldDuration);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(titleSceneName);
    }

    // ------------------------------------------------------------------
    // シーン推移：ゲームオーバー時（タイトルへ）
    // ------------------------------------------------------------------

    /// <summary>
    /// 体力または正気度が尽きたときに PlayerController から呼ばれる
    /// </summary>
    public void BeginGameOver(string deathReason = null)
    {
        if (isTransitioning) return;
        StartCoroutine(GameOverTransitionRoutine(deathReason));
    }

    /// <summary>
    /// 借金の進捗表示。完済前は残額、完済後は借金を除いた純利益（ゲームは終わらず無限に続く）
    /// </summary>
    private string BuildDebtStatus()
    {
        if (mapGenerator == null || playerController == null || playerController.PlayerData == null) return "";

        return IsDebtCleared()
            ? Localization.T($"借金完済   純利益  ${DebtAmount():N0}", $"DEBT CLEARED   NET PROFIT  ${DebtAmount():N0}")
            : Localization.T($"残りの借金  ${DebtAmount():N0}", $"DEBT REMAINING  ${DebtAmount():N0}");
    }

    private bool IsDebtCleared()
    {
        if (mapGenerator == null || playerController == null || playerController.PlayerData == null) return false;
        return playerController.PlayerData.TotalRepaidDebt >= mapGenerator.TotalDebt;
    }

    /// <summary>完済前は借金の残り、完済後は借金を除いた純利益</summary>
    private int DebtAmount()
    {
        if (mapGenerator == null || playerController == null || playerController.PlayerData == null) return 0;

        int totalDebt = mapGenerator.TotalDebt;
        int repaid = playerController.PlayerData.TotalRepaidDebt;
        return repaid < totalDebt ? totalDebt - repaid : repaid - totalDebt + playerController.PlayerMoney;
    }

    private IEnumerator GameOverTransitionRoutine(string deathReason)
    {
        isTransitioning = true;

        if (playerController != null) playerController.SetPauseSanityDrain(true);
        if (playerMovement != null)
        {
            Vector3 pos = playerMovement.transform.position;
            playerMovement.LockControlAndMoveTo(pos, pos + playerMovement.transform.forward, LockTransitionDuration);
        }

        int reachedStage = mapGenerator != null ? mapGenerator.CurrentStageLevel : 1;
        string debtStatus = BuildDebtStatus();
        string reasonLine = string.IsNullOrEmpty(deathReason) ? "" : $"{ReasonText(deathReason)}\n";

        // クリアと同じ流れ：暗転 → タイトルカード（同じ時間）→ 次の場所へ
        yield return FadeTo(1f, fadeDuration);

        GameAudio.Play(GameSound.GameOver);
        yield return ShowCard(
            "GAME OVER",
            new Color(0.85f, 0.05f, 0.05f, 1f),
            $"{reasonLine}{DayTitle(reachedStage)}\n{debtStatus}");
        yield return new WaitForSecondsRealtime(cardHoldDuration);

        // 次回のプレイが最初から始まるよう、進行データを初期化してからタイトルへ
        GameSaveBridge.DeleteSaveOnDeath();
        if (playerController != null) playerController.ResetForNewRun();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        // マルチプレイ：全員が倒れたら、部屋は維持したまま、新しいセーブデータでロビーへ戻って待機する
        NetworkSession net = NetworkSession.Instance;
        if (net != null && net.IsOnline)
        {
            GameSaveBridge.StartFreshSlot();

            if (net.ReturnToLobbyAfterGameOver())
            {
                if (net.IsHost) yield break; // ホストがタイトル（ロビー）へ全員を移す。この画面は、移動で片付く

                // 参加者：ホストの移動を待つ。来なければ（ホストが落ちたなど）部屋を出てタイトルへ
                float waited = 0f;
                while (waited < 10f && SceneManager.GetActiveScene().name != titleSceneName)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                if (SceneManager.GetActiveScene().name == titleSceneName) yield break;
            }
            net.LeaveRoom();
        }

        if (Application.CanStreamedLevelBeLoaded(titleSceneName))
        {
            SceneManager.LoadScene(titleSceneName);
        }
        else
        {
            Debug.LogError($"[ゲームオーバー] シーン '{titleSceneName}' が Build Settings にありません。現在のシーンを再読み込みします。");
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    // ------------------------------------------------------------------
    // 共通：フェード
    // ------------------------------------------------------------------

    /// <summary>暗転した画面に、大きなタイトルと小さな補足を出す（クリア・ゲームオーバー共通）。文字は浮かび上がる</summary>
    private IEnumerator ShowCard(string title, Color titleColor, string sub)
    {
        if (cardText == null) yield break;

        cardText.color = new Color(titleColor.r, titleColor.g, titleColor.b, 0f);
        cardText.text = $"{title}\n<size=40%><color=#CCCCCC>{sub}</color></size>";
        cardText.gameObject.SetActive(true);

        float elapsed = 0f;
        while (elapsed < cardTextFadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            Color c = cardText.color;
            c.a = Mathf.Clamp01(elapsed / cardTextFadeDuration);
            cardText.color = c;
            yield return null;
        }
        Color done = cardText.color;
        done.a = 1f;
        cardText.color = done;
    }

    private GameObject tutorialCard; // 出しているチュートリアルのカード

    /// <summary>チュートリアルのカード（開始 / 完了）は、シーンに置いてある物（TutorialCards）を浮かび上がらせる</summary>
    private IEnumerator ShowTutorialCard(bool cleared)
    {
        TutorialController tutorial = FindAnyObjectByType<TutorialController>();
        CanvasGroup card = tutorial == null ? null : cleared ? tutorial.clearCard : tutorial.startCard;
        if (card == null) yield break;

        tutorialCard = card.gameObject;
        card.alpha = 0f;
        tutorialCard.SetActive(true);

        float elapsed = 0f;
        while (elapsed < cardTextFadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            card.alpha = Mathf.Clamp01(elapsed / cardTextFadeDuration);
            yield return null;
        }
        card.alpha = 1f;
    }

    private void HideCard()
    {
        if (cardText != null) cardText.gameObject.SetActive(false);
        if (tutorialCard != null) tutorialCard.SetActive(false);
    }

    private IEnumerator FadeTo(float targetAlpha, float duration)
    {
        if (fadeImage == null) yield break;
        float startAlpha = fadeImage.color.a;
        fadeImage.raycastTarget = true;

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            SetFadeAlpha(Mathf.Lerp(startAlpha, targetAlpha, Mathf.Clamp01(elapsed / duration)));
            yield return null;
        }

        SetFadeAlpha(targetAlpha);
        fadeImage.raycastTarget = targetAlpha > 0.01f;
    }

    private void SetFadeAlpha(float alpha)
    {
        if (fadeImage == null) return;
        Color c = fadeImage.color;
        c.a = alpha;
        fadeImage.color = c;
    }
}