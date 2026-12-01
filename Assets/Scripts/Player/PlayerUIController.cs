using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class PlayerUIController : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] private PlayerController playerController;
    [SerializeField] private PlayerMovement playerMovement; // スタミナ参照用

    [Header("UI スライダー")]
    [SerializeField] private Slider healthSlider;
    [SerializeField] private Slider sanitySlider;
    [SerializeField] private Slider dopamineSlider;
    [SerializeField] private Slider staminaSlider;

    [Header("所持金UI")]
    [SerializeField] private TextMeshProUGUI moneyText;

    [Header("所持金アニメーション設定")]
    [Tooltip("金額が変化しきるまでの時間（秒）")]
    [SerializeField] private float moneyAnimDuration = 0.6f;
    [Tooltip("金額変化時にテキストが弾む最大スケール倍率")]
    [SerializeField] private float moneyPunchScale = 1.3f;
    [Tooltip("お金が増えたときの一時的な文字色")]
    [SerializeField] private Color moneyGainColor = new Color(0.3f, 1f, 0.4f);
    [Tooltip("お金が減ったときの一時的な文字色")]
    [SerializeField] private Color moneyLossColor = new Color(1f, 0.35f, 0.35f);

    [System.Serializable]
    public struct InventorySlotUI
    {
        public RectTransform slotRectTransform; // スロット自体のRectTransform（サイズ変更用）
        public Image slotBackgroundImage;       // スロット自体の背景（選択中でSpriteを変更）
        public Image itemIconImage;             // アイテムのアイコンを表示するImage
        public GameObject disabledMark;         // 腕を失って使えない枠に出す印（暗い面と×）
    }

    [Header("インベントリ スロットUI (3つ分)")]
    [SerializeField] private InventorySlotUI[] inventorySlots = new InventorySlotUI[3];

    [Header("スロット選択時の見た目設定")]
    [SerializeField] private Sprite normalSlotSprite;     // 通常時のスロット画像
    [SerializeField] private Sprite selectedSlotSprite;   // 選択中のスロット画像
    [SerializeField] private float normalScale = 1.0f;    // 通常時のサイズ倍率
    [SerializeField] private float selectedScale = 1.2f;  // 選択中のサイズ倍率
    [SerializeField] private float scaleLerpSpeed = 15f;  // サイズ変更のスムーズさ

    [Header("選択中アイテム名・重量（シーンの PlayerStatusUI の子）")]
    [SerializeField] private TextMeshProUGUI selectedNameText;
    [SerializeField] private TextMeshProUGUI weightText;

    private int targetMoney = 0;
    private float currentDisplayedMoney = 0f;
    private bool isMoneyInitialized = false;

    private Coroutine moneyAnimCoroutine;
    private Color defaultMoneyColor = Color.white;
    private Vector3 defaultMoneyScale = Vector3.one;

    private void Awake()
    {
        if (moneyText != null)
        {
            defaultMoneyColor = moneyText.color;
            defaultMoneyScale = moneyText.rectTransform.localScale;
        }
    }

    private void Update()
    {
        if (playerController != null)
        {
            // 観戦中は、観戦先のプレイヤーの状態を表示する
            hasSpectated = TryGetSpectatedStatus(out spectated);

            // --- 1. ステータスUIの更新 ---
            if (healthSlider != null)
            {
                healthSlider.value = (hasSpectated ? spectated.health : playerController.Health) / 100f;
            }
            if (sanitySlider != null)
            {
                sanitySlider.value = (hasSpectated ? spectated.sanity : playerController.Sanity) / 100f;
            }
            if (dopamineSlider != null)
            {
                dopamineSlider.value = (hasSpectated ? spectated.dopamine : playerController.Dopamine) / 100f;
            }

            // --- 2. 所持金UIの更新 ---
            UpdateMoneyUI();

            // --- 3. インベントリスロットUIの更新 ---
            UpdateInventoryUI();
        }

        bool watchingScreen = hasSpectated && WorldScreen.IsChoosing(spectated);
        HideBottomHud(WorldScreen.IsOpen || watchingScreen || MapScreen.IsOpen);
        HideStatusHud(WorldScreen.CoversStatusHud || (watchingScreen && spectated.panelSlot >= HospitalMonitor.FirstSyncId));

        // スタミナの更新 (PlayerMovementから取得)
        if (staminaSlider != null && playerMovement != null)
        {
            float stamina = hasSpectated ? spectated.stamina : playerMovement.CurrentStamina;
            staminaSlider.value = stamina / 100f;
            TintStamina(IsViewedEnergized());
        }
    }

    [Header("エナジードリンクが効いている間のスタミナの色")]
    [SerializeField] private Color energizedStaminaColor = new Color(0.2f, 0.92f, 1f);

    private Graphic staminaFill;
    private Color staminaColor;
    private MapGenerator map;

    private bool IsViewedEnergized()
    {
        if (!hasSpectated) return playerController != null && playerController.IsEnergized;
        if (map == null) map = FindAnyObjectByType<MapGenerator>();
        return map != null && spectated.energyLevel > 0 && spectated.energyLevel == map.CurrentStageLevel;
    }

    private void TintStamina(bool energized)
    {
        if (staminaFill == null)
        {
            if (staminaSlider.fillRect == null) return;
            staminaFill = staminaSlider.fillRect.GetComponent<Graphic>();
            if (staminaFill == null) return;
            staminaColor = staminaFill.color;
        }
        Color color = energized ? energizedStaminaColor : staminaColor;
        if (staminaFill.color != color) staminaFill.color = color;
    }

    private bool hasSpectated;
    private RemotePlayerSync.PlayerStatus spectated;

    private bool bottomHidden;
    private bool statusHidden;

    // 病院のモニターは横に広いので、左上の体力・正気度・ドーパミンと、右上の所持金も隠す
    private void HideStatusHud(bool hide)
    {
        if (hide == statusHidden) return;
        statusHidden = hide;

        if (healthSlider != null) healthSlider.gameObject.SetActive(!hide);
        if (sanitySlider != null) sanitySlider.gameObject.SetActive(!hide);
        if (dopamineSlider != null) dopamineSlider.gameObject.SetActive(!hide);
        if (moneyText != null) moneyText.gameObject.SetActive(!hide);
    }

    // 人体賭博のパネルに寄っている間は、画面の下の表示（持ち物・スタミナ）が画面に被るので、隠す
    private void HideBottomHud(bool hide)
    {
        if (hide == bottomHidden) return;
        bottomHidden = hide;

        if (inventorySlots.Length > 0 && inventorySlots[0].slotRectTransform != null)
            inventorySlots[0].slotRectTransform.parent.gameObject.SetActive(!hide);
        if (staminaSlider != null) staminaSlider.gameObject.SetActive(!hide);
        if (selectedNameText != null) selectedNameText.gameObject.SetActive(!hide);
        if (weightText != null) weightText.gameObject.SetActive(!hide);
    }

    private bool TryGetSpectatedStatus(out RemotePlayerSync.PlayerStatus status)
    {
        status = default;
        long id = RemotePlayerSync.SpectatedClientId;
        if (id < 0 || RemotePlayerSync.Instance == null) return false;
        return RemotePlayerSync.Instance.TryGetStatus((ulong)id, out status);
    }

    private void UpdateMoneyUI()
    {
        if (moneyText == null) return;

        int actualMoney = playerController.PlayerMoney;

        // 初回フレームはアニメーションなしで即座に反映
        if (!isMoneyInitialized)
        {
            isMoneyInitialized = true;
            targetMoney = actualMoney;
            currentDisplayedMoney = actualMoney;
            moneyText.text = FormatMoney(actualMoney);
            return;
        }

        // 所持金が変動した瞬間にアニメーションを開始
        if (actualMoney != targetMoney)
        {
            bool isGain = actualMoney > targetMoney;
            targetMoney = actualMoney;

            if (moneyAnimCoroutine != null)
            {
                StopCoroutine(moneyAnimCoroutine);
            }
            moneyAnimCoroutine = StartCoroutine(AnimateMoneyChange(isGain));
        }
    }

    private IEnumerator AnimateMoneyChange(bool isGain)
    {
        float startMoney = currentDisplayedMoney;
        float elapsed = 0f;

        Color flashColor = isGain ? moneyGainColor : moneyLossColor;
        RectTransform textRect = moneyText.rectTransform;

        while (elapsed < moneyAnimDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / moneyAnimDuration);

            // イージング（最初は速く、目標値に近づくほどゆっくり止まる）
            float easeOut = 1f - Mathf.Pow(1f - t, 3f);

            // 1. 数値のカウントアップ／ダウン
            currentDisplayedMoney = Mathf.Lerp(startMoney, targetMoney, easeOut);
            moneyText.text = FormatMoney(Mathf.RoundToInt(currentDisplayedMoney));

            // 2. スケールのバウンス演出（前半で膨らみ、後半で元のサイズに戻る）
            float bounce = Mathf.Sin(t * Mathf.PI);
            float scaleMultiplier = Mathf.Lerp(1f, moneyPunchScale, bounce);
            textRect.localScale = defaultMoneyScale * scaleMultiplier;

            // 3. 文字色のフラッシュ（増減色から元の色へ徐々に戻す）
            moneyText.color = Color.Lerp(flashColor, defaultMoneyColor, t);

            yield return null;
        }

        // 最終値をピタッと確定
        currentDisplayedMoney = targetMoney;
        moneyText.text = FormatMoney(targetMoney);
        textRect.localScale = defaultMoneyScale;
        moneyText.color = defaultMoneyColor;
        moneyAnimCoroutine = null;
    }

    private const int KUnitFrom = 1000000;   // この金額からは K 単位
    private const int MUnitFrom = 100000000; // K 単位では長くなりすぎるので、この金額からは M 単位

    /// <summary>
    /// 金額の表示。所持金とトラックの掲示板で同じ形を使う。
    /// 100万未満は $500、100万以上は $1234K、1億以上は $123.4M（10億以上は $1888M）の形。端数は切り捨て
    /// </summary>
    public static string FormatMoney(int amount)
    {
        long abs = System.Math.Abs((long)amount);
        string head = amount < 0 ? "-$" : "$";

        if (abs < KUnitFrom) return $"{head}{abs}";
        if (abs < MUnitFrom) return $"{head}{abs / 1000}K";

        long tenths = abs / 100000;
        // 10億以上は、小数まで出すと掲示板の幅をはみ出すので整数にする
        if (tenths >= 10000 || tenths % 10 == 0) return $"{head}{tenths / 10}M";
        return $"{head}{tenths / 10}.{tenths % 10}M";
    }

    private void UpdateInventoryUI()
    {
        int selectedIndex = hasSpectated ? spectated.selectedSlot : playerController.SelectedSlotIndex;

        int usable = PlayerBody.UsableSlotsFor(PlayerBody.ViewedCode);

        for (int i = 0; i < inventorySlots.Length; i++)
        {
            bool isSelected = (i == selectedIndex);

            GameObject mark = inventorySlots[i].disabledMark;
            if (mark != null && mark.activeSelf != (i >= usable)) mark.SetActive(i >= usable);

            // A. スロットの選択状態に応じた背景Spriteの切り替え
            if (inventorySlots[i].slotBackgroundImage != null)
            {
                if (isSelected)
                {
                    if (selectedSlotSprite != null)
                        inventorySlots[i].slotBackgroundImage.sprite = selectedSlotSprite;
                }
                else
                {
                    if (normalSlotSprite != null)
                        inventorySlots[i].slotBackgroundImage.sprite = normalSlotSprite;
                }
            }

            // B. 選択中スロットのサイズ（スケール）を滑らかに変更
            if (inventorySlots[i].slotRectTransform != null)
            {
                float targetScale = isSelected ? selectedScale : normalScale;
                Vector3 targetV3 = new Vector3(targetScale, targetScale, 1f);
                inventorySlots[i].slotRectTransform.localScale = Vector3.Lerp(
                    inventorySlots[i].slotRectTransform.localScale,
                    targetV3,
                    Time.deltaTime * scaleLerpSpeed
                );
            }

            // C. インベントリ内のアイテムに応じたアイコンの切り替え
            if (inventorySlots[i].itemIconImage != null)
            {
                ItemDataAsset itemData = hasSpectated
                    ? (spectated.inventory != null && i < spectated.inventory.Length ? GameplaySync.ResolveItemData(spectated.inventory[i]) : null)
                    : playerController.Inventory[i];
                if (itemData != null && itemData.ItemIcon != null)
                {
                    inventorySlots[i].itemIconImage.sprite = itemData.ItemIcon;
                    inventorySlots[i].itemIconImage.gameObject.SetActive(true);
                }
                else
                {
                    inventorySlots[i].itemIconImage.sprite = null;
                    inventorySlots[i].itemIconImage.gameObject.SetActive(false);
                }
            }
        }

        UpdateNameAndWeight(selectedIndex);
    }

    private PlayerGun gun;

    private ItemDataAsset GetSlotItem(int i)
    {
        if (hasSpectated)
            return spectated.inventory != null && i < spectated.inventory.Length ? GameplaySync.ResolveItemData(spectated.inventory[i]) : null;
        return i >= 0 && i < playerController.Inventory.Length ? playerController.Inventory[i] : null;
    }

    private void UpdateNameAndWeight(int selectedIndex)
    {
        if (selectedNameText != null)
        {
            ItemDataAsset sel = GetSlotItem(selectedIndex);
            // 装備は、名前の後ろに使うキー（投げて使う物は投げるキー）を出す。銃は込めた数も
            if (gun == null && playerController != null) gun = playerController.GetComponent<PlayerGun>();
            bool own = !hasSpectated && sel != null && sel.IsGun && gun != null;
            string key = sel == null ? "" : sel.IsUsable ? KeyBindings.KeyboardDisplay("Use")
                : sel.IsThrownTool ? KeyBindings.KeyboardDisplay("Drop") : "";
            string label = sel == null ? ""
                : sel.Label(hasSpectated ? spectated.Charge(selectedIndex) : playerController.GetHeldCharge(selectedIndex));
            if (own && gun.IsReloading) label = $"{sel.ItemName}  {Localization.T("装填中", "RELOADING")}";
            selectedNameText.text = key == "" ? label : $"{label}  [{key}]";
        }

        if (weightText != null)
        {
            float total = 0f;
            for (int i = 0; i < inventorySlots.Length; i++)
            {
                ItemDataAsset d = GetSlotItem(i);
                if (d != null) total += d.ItemWeight;
            }
            weightText.text = total.ToString("0.#") + " kg";
        }
    }
}