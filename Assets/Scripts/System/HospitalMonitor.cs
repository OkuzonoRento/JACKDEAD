using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 病院の手術台の横のモニター。部品は病院の部屋のプレハブに置いてある
/// （作成: メニュー JackDead/Map/病院を取り込む）。
/// ・体力の治療と、直したい部位を選び、「手術」を押し続けると支払って治る（所持金は全員共通）
/// ・直さない部位は選ばなければよい。お金が足りないときの体力の治療は、払える分だけ
/// ・「帰る」・右クリック・Esc・コントローラーの B で離れる。出発はトラックのレバー
/// マルチプレイでは、触っている人の体と選択が他の人の画面にも出る（その間、他の人はそのモニターを使えない）
/// </summary>
public class HospitalMonitor : WorldScreen
{
    /// <summary>通信の番号の始まり（スロット台の番号と重ならないように）</summary>
    public const int FirstSyncId = 100000;
    private const int HealthBit = 1 << BodyCode.PartCount;

    [System.Serializable]
    public class PartRow
    {
        public GameObject root;
        public RectTransform hitArea;
        public Image frame;
        public Image back;
        public TMP_Text nameText;
        public TMP_Text priceText;
    }

    [Tooltip("部屋の中で何台目のモニターか（通信で見分ける）")]
    [SerializeField] private int monitorIndex;

    [Header("画面の部品")]
    [SerializeField] private CanvasGroup screen;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text moneyText;
    [SerializeField] private BodyBetPanel.PartView[] parts;
    [SerializeField] private Graphic[] bodyBase;
    [SerializeField] private RawImage heartbeat;
    [SerializeField] private TMP_Text healthLabel;
    [SerializeField] private Image healthFill;
    [Tooltip("治療を選んだときの、回復する分")]
    [SerializeField] private Image healthPreview;
    [SerializeField] private RectTransform healthButton;
    [SerializeField] private Image healthButtonBack;
    [SerializeField] private Image healthButtonFrame;
    [SerializeField] private TMP_Text healthPriceText;
    [SerializeField] private TMP_Text sanityText;
    [SerializeField] private PartRow[] rows;
    [SerializeField] private GameObject buttonGroup;
    [SerializeField] private RectTransform surgeryButton;
    [SerializeField] private Image surgeryBack;
    [SerializeField] private Image surgeryFill;
    [SerializeField] private TMP_Text surgeryText;
    [SerializeField] private RectTransform leaveButton;
    [SerializeField] private Image leaveFrame;
    [SerializeField] private TMP_Text leaveText;
    [SerializeField] private TMP_Text touchText;

    [Header("色")]
    [SerializeField] private Color green = new Color(0.27f, 0.94f, 0.63f);
    [SerializeField] private Color darkGreen = new Color(0.05f, 0.28f, 0.22f);
    [SerializeField] private Color amber = new Color(1f, 0.84f, 0.27f);
    [SerializeField] private Color red = new Color(1f, 0.28f, 0.24f);

    [Header("操作")]
    [SerializeField, Min(0.2f), Tooltip("「手術」を押し続ける時間（秒）")]
    private float surgeryHoldSeconds = 1f;

    private int selection;  // 選んでいる内容（部位ごとに1ビット＋体力の治療）
    private int cursor;     // キー・パッドで指している項目（-1 は無し。0 = 体力、1〜 = 部位の行、その次が手術、最後が帰る）
    private float hold;
    private bool pointerHolding;
    private readonly List<BodyPart> lost = new List<BodyPart>();

    public override int SyncId => FirstSyncId + monitorIndex;

    protected override bool IsWide => true; // 所持金と体力は、この画面にも出ている

    /// <summary>選んでいる内容から決まる支払い</summary>
    private struct Bill
    {
        public int healthPrice;  // 体力の治療の値段（払える分に合わせたもの）
        public float healAmount; // 回復する量
        public int total;
        public bool canPay;
    }

    private Bill Calculate(int code, float health, float maxHealth, int money, int chosen)
    {
        Bill bill = new Bill();
        HospitalRules rules = HospitalRules.Instance;
        if (rules == null) return bill;

        int partsPrice = 0;
        for (int i = 0; i < BodyCode.PartCount; i++)
        {
            if ((chosen & (1 << i)) != 0 && BodyCode.Get(code, (BodyPart)i) == PartState.Lost) partsPrice += rules.PartPrice((BodyPart)i);
        }

        float missing = Mathf.Max(0f, maxHealth - health);
        int full = rules.HealthPrice(missing);
        int available = money - partsPrice;
        // 全部は払えないときは、払える分だけ回復する
        bill.healthPrice = full > available && available > 0 ? available : full;
        bill.healAmount = full > 0 ? missing * bill.healthPrice / full : 0f;

        bill.total = partsPrice + ((chosen & HealthBit) != 0 ? bill.healthPrice : 0);
        bill.canPay = bill.total > 0 && bill.total <= money;
        return bill;
    }

    private void CollectLost(int code)
    {
        lost.Clear();
        for (int i = 0; i < BodyCode.PartCount; i++)
            if (BodyCode.Get(code, (BodyPart)i) == PartState.Lost) lost.Add((BodyPart)i);
    }

    protected override bool CanUse() => HospitalRules.Instance != null;

    protected override void OnOpened()
    {
        selection = 0;
        cursor = -1;
        hold = 0f;
        pointerHolding = false;
    }

    protected override void WriteSelection(ref RemotePlayerSync.PlayerStatus status)
    {
        status.panelPart = selection;
        status.panelHold = hold / surgeryHoldSeconds;
    }

    // ───────── 操作 ─────────

    private int SurgeryItem => lost.Count + 1;
    private int LeaveItem => lost.Count + 2;

    protected override void Operate(Keyboard keys, Gamepad pad, Mouse mouse)
    {
        CollectLost(player.Body.Code);
        Bill bill = Calculate(player.Body.Code, player.Health, player.MaxHealth, player.PlayerMoney, selection);

        bool onSurgery = false;
        if (mouse != null)
        {
            Vector2 point = mouse.position.ReadValue();
            onSurgery = Contains(surgeryButton, point);
            if (mouse.delta.ReadValue().sqrMagnitude > 0.5f) cursor = -1; // マウスを動かしたら、キーの指し示しは消す
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (Contains(leaveButton, point))
                {
                    GameAudio.Play(GameSound.UiClick, 0.7f);
                    Close();
                    return;
                }
                if (Contains(healthButton, point)) ToggleHealth();
                for (int i = 0; i < rows.Length && i < lost.Count; i++)
                    if (Contains(rows[i].hitArea, point)) Toggle(lost[i]);
                foreach (BodyBetPanel.PartView view in parts)
                    if (Contains(view.hitArea, point)) Toggle(view.part);
                pointerHolding = onSurgery;
            }
            if (!mouse.leftButton.isPressed) pointerHolding = false;
        }

        Vector2Int direction = ReadDirection(keys, pad);
        if (direction != Vector2Int.zero)
        {
            cursor = cursor < 0 ? 0 : Move(cursor, direction);
            GameAudio.Play(GameSound.UiHover, 0.9f);
        }

        if (ConfirmPressed(keys, pad) && cursor >= 0)
        {
            if (cursor == 0) ToggleHealth();
            else if (cursor <= lost.Count) Toggle(lost[cursor - 1]);
            else if (cursor == LeaveItem)
            {
                Close();
                return;
            }
        }

        bool holding = pointerHolding && onSurgery || cursor == SurgeryItem && ConfirmHeld(keys, pad);
        if (holding && bill.canPay)
        {
            hold += Time.deltaTime;
            if (hold >= surgeryHoldSeconds) Operation();
        }
        else
        {
            hold = 0f;
        }
    }

    // 画面の並び：上から、体力 → 部位（2列）→ 下に「手術」「帰る」
    private int Move(int from, Vector2Int direction)
    {
        bool down = direction.y < 0, up = direction.y > 0;
        int last = lost.Count; // 部位の行は 1〜last
        if (from == 0)
        {
            if (down) return last > 0 ? 1 : SurgeryItem;
            return from;
        }
        if (from <= last)
        {
            if (up) return from > 2 ? from - 2 : 0;
            if (down) return from + 2 <= last ? from + 2 : SurgeryItem;
            return Mathf.Clamp(from + direction.x, 1, last);
        }
        if (up) return last > 0 ? last : 0;
        if (direction.x < 0) return SurgeryItem;
        if (direction.x > 0) return LeaveItem;
        return from;
    }

    private void ToggleHealth()
    {
        if (player.Health >= player.MaxHealth - 0.01f) return;
        selection ^= HealthBit;
        hold = 0f;
        GameAudio.Play(GameSound.UiClick, 0.8f);
    }

    private void Toggle(BodyPart part)
    {
        if (player.Body.Get(part) != PartState.Lost) return;
        selection ^= 1 << (int)part;
        hold = 0f;
        GameAudio.Play(GameSound.UiClick, 0.8f);
    }

    /// <summary>支払って、選んだ治療を受ける</summary>
    private void Operation()
    {
        Bill bill = Calculate(player.Body.Code, player.Health, player.MaxHealth, player.PlayerMoney, selection);
        hold = 0f;
        pointerHolding = false;
        if (!bill.canPay) return;

        player.AddMoney(-bill.total);
        if ((selection & HealthBit) != 0) player.RestoreHealth(bill.healAmount);
        for (int i = 0; i < BodyCode.PartCount; i++)
            if ((selection & (1 << i)) != 0) player.Body.Repair((BodyPart)i);
        Debug.Log($"[病院] ${bill.total} 支払いました。体力 {player.Health:0}/{player.MaxHealth:0}");
        selection = 0;
        cursor = -1;
        GameAudio.Play(GameSound.Pickup);
    }

    // ───────── 表示 ─────────

    protected override void Draw()
    {
        if (screen == null) return;
        if (player == null) player = FindAnyObjectByType<PlayerController>();
        if (player == null) return;

        // 何を映すか：自分が触っている／他の人が使っている／待ち受け（自分の体）
        bool choosing = false;
        int code = player.Body.Code, chosen = 0;
        float health = player.Health, progress = 0f;
        if (IsMine)
        {
            choosing = true;
            chosen = selection;
            progress = hold / surgeryHoldSeconds;
        }
        else if (TryGetRemoteUser(SyncId, out RemotePlayerSync.PlayerStatus user))
        {
            choosing = true;
            code = user.body;
            health = user.health;
            chosen = user.panelPart;
            progress = user.panelHold;
        }

        CollectLost(code);
        float time = Time.unscaledTime;
        bool blink = Mathf.Repeat(time, 0.8f) < 0.5f;
        Vector2 point = IsMine && Mouse.current != null ? Mouse.current.position.ReadValue() : new Vector2(-9999f, -9999f);
        HospitalRules rules = HospitalRules.Instance;
        Bill bill = Calculate(code, health, player.MaxHealth, player.PlayerMoney, chosen);

        if (titleText != null) titleText.text = Localization.T("病院", "HOSPITAL");
        if (moneyText != null) moneyText.text = $"${player.PlayerMoney:N0}";

        foreach (BodyBetPanel.PartView view in parts)
        {
            PartState state = BodyCode.Get(code, view.part);
            bool picked = state == PartState.Lost && (chosen & (1 << (int)view.part)) != 0;
            Color color = state == PartState.Healthy ? green * 0.75f
                : state == PartState.Repaired ? amber
                : picked ? green : blink ? red : red * 0.5f;
            color.a = 1f;
            if (view.image != null) view.image.color = color;
            SetActive(view.cross, state == PartState.Lost && !picked);
        }
        foreach (Graphic graphic in bodyBase)
        {
            if (graphic == null) continue;
            Color color = green * 0.5f;
            color.a = 1f;
            graphic.color = color;
        }

        // 体力
        bool healthChosen = (chosen & HealthBit) != 0;
        float ratio = Mathf.Clamp01(health / Mathf.Max(1f, player.MaxHealth));
        if (healthLabel != null) healthLabel.text = Localization.T("体力", "HP");
        if (healthFill != null) healthFill.fillAmount = ratio;
        if (healthPreview != null)
            healthPreview.fillAmount = healthChosen ? Mathf.Clamp01((health + bill.healAmount) / Mathf.Max(1f, player.MaxHealth)) : 0f;
        bool needsHeal = bill.healthPrice > 0;
        if (healthPriceText != null)
        {
            healthPriceText.text = needsHeal ? $"${bill.healthPrice:N0}" : "---";
            healthPriceText.color = healthChosen ? Color.white : needsHeal ? amber : green * 0.7f;
        }
        Paint(healthButtonBack, healthButtonFrame, healthChosen, IsMine && (cursor == 0 || Contains(healthButton, point)), green);

        if (sanityText != null && rules != null)
            sanityText.text = $"{Localization.T("正気", "SANITY")} <color=#{ColorUtility.ToHtmlStringRGB(amber)}>+{rules.SanityRecovery:0}</color>";

        // 失った部位の一覧
        for (int i = 0; i < rows.Length; i++)
        {
            PartRow row = rows[i];
            bool shown = i < lost.Count;
            SetActive(row.root, shown);
            if (!shown) continue;

            BodyPart part = lost[i];
            bool picked = (chosen & (1 << (int)part)) != 0;
            if (row.nameText != null)
            {
                row.nameText.text = BodyCode.Name(part);
                row.nameText.color = picked ? Color.white : red;
            }
            if (row.priceText != null && rules != null) row.priceText.text = $"${rules.PartPrice(part):N0}";
            Paint(row.back, row.frame, picked, IsMine && (cursor == i + 1 || Contains(row.hitArea, point)), picked ? green : red);
        }

        SetActive(buttonGroup, choosing);
        SetActive(touchText != null ? touchText.gameObject : null, !choosing);
        if (touchText != null) touchText.alpha = Mathf.Repeat(time, 1.2f) < 0.8f ? 1f : 0.15f;

        if (surgeryText != null)
        {
            surgeryText.text = bill.total > 0 ? $"{Localization.T("手術", "PAY")}  ${bill.total:N0}" : Localization.T("手術", "PAY");
            surgeryText.color = bill.canPay ? Color.white : bill.total > 0 ? red : green * 0.7f;
        }
        if (surgeryBack != null)
        {
            bool pointed = IsMine && (cursor == LeaveItem - 1 || Contains(surgeryButton, point));
            Color color = bill.canPay ? green * (pointed ? 0.65f : 0.45f) : darkGreen * (pointed ? 1f : 0.7f);
            color.a = 1f;
            surgeryBack.color = color;
        }
        if (surgeryFill != null) surgeryFill.fillAmount = choosing ? Mathf.Clamp01(progress) : 0f;
        bool leaving = IsMine && (cursor == LeaveItem || Contains(leaveButton, point));
        if (leaveFrame != null) leaveFrame.color = leaving ? Color.white : green;
        if (leaveText != null)
        {
            leaveText.text = Localization.T("帰る", "LEAVE");
            leaveText.color = leaving ? Color.white : green;
        }

        // 心電図と、かすかなちらつき
        if (heartbeat != null)
        {
            Rect uv = heartbeat.uvRect;
            uv.x = Mathf.Repeat(time * 0.9f, 1f);
            heartbeat.uvRect = uv;
        }
        screen.alpha = 0.95f + Mathf.PerlinNoise(time * 14f, 0.7f + monitorIndex) * 0.05f;
    }

    private void Paint(Image back, Image frame, bool chosen, bool pointed, Color edge)
    {
        if (back != null)
        {
            Color color = chosen ? green * 0.42f : darkGreen * (pointed ? 0.9f : 0.35f);
            color.a = 1f;
            back.color = color;
        }
        if (frame != null) frame.color = pointed ? Color.white : edge;
    }
}
