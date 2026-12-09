using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// スロット台の左のパネル（人体賭博の電子画面）。部品はスロットのプレハブの子「BodyBetPanel」に置いてある
/// （作成: メニュー JackDead/Slot/人体賭博のパネルを作り直す）。
/// ・ふだんは「TOUCH」の待ち受け。触る（クリック／調べるキー）と、視点がパネルに寄ってカーソルが出る
/// ・部位を選び、「賭ける」を押し続けると、その部位を差し出して台が回る。部位は勝っても負けても失う
/// ・閉じる：×・右クリック・Esc・コントローラーの B。攻撃を受けたときも閉じる
/// マルチプレイでは、触っている人の選択が他の人の画面のパネルにも出る（その間、他の人はこの台を使えない）
/// </summary>
public class BodyBetPanel : WorldScreen
{
    [System.Serializable]
    public class PartView
    {
        public BodyPart part;
        [Tooltip("部位の絵")]
        public Image image;
        [Tooltip("押せる範囲")]
        public RectTransform hitArea;
        [Tooltip("失っているときに重ねる×")]
        public GameObject cross;
    }

    [Header("台")]
    [SerializeField] private SlotMachineController machine;

    [Header("画面の部品")]
    [SerializeField] private CanvasGroup screen;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private GameObject idleGroup;
    [SerializeField] private TMP_Text touchText;
    [SerializeField] private GameObject selectGroup;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text priceText;
    [SerializeField] private RectTransform betButton;
    [SerializeField] private Image betBack;
    [SerializeField] private Image betFill;
    [SerializeField] private TMP_Text betText;
    [SerializeField] private RectTransform closeButton;
    [SerializeField] private Graphic closeMark;
    [SerializeField] private PartView[] parts;
    [Tooltip("体の絵のまとまり（待ち受けでは中央、選ぶときは左へ寄せる）")]
    [SerializeField] private RectTransform figure;
    [SerializeField] private float figureSelectX = -136f;
    [Tooltip("体の絵のうち、選べないところ（頭・胴）")]
    [SerializeField] private Graphic[] bodyBase;

    [Header("電子画面らしさ")]
    [SerializeField] private RawImage scanlines;
    [SerializeField] private RectTransform refreshBar;

    [Header("色")]
    [SerializeField] private Color partColor = new Color(0.25f, 0.9f, 0.95f);
    [SerializeField] private Color repairedColor = new Color(1f, 0.82f, 0.25f);
    [SerializeField] private Color lostColor = new Color(0.22f, 0.24f, 0.3f);
    [SerializeField] private Color selectColor = new Color(1f, 0.24f, 0.7f);
    [SerializeField] private Color stakeColor = new Color(1f, 0.16f, 0.12f);
    [SerializeField] private Color priceColor = new Color(1f, 0.9f, 0.24f);

    [Header("操作")]
    [SerializeField, Min(0.2f), Tooltip("「賭ける」を押し続ける時間（秒）。押し間違いで部位を失わないように")]
    private float betHoldSeconds = 1f;

    /// <summary>自分が部位を賭けて、回しているパネル</summary>
    private static BodyBetPanel staked;

    private int selected = -1;
    private float hold;
    private bool pointerHolding;
    private BodyPart stakedPart;

    public override int SyncId => machine != null ? machine.NetId : 0;

    private void Awake()
    {
        if (machine == null) machine = GetComponentInParent<SlotMachineController>();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (staked == this) staked = null;
    }

    protected override bool CanUse() => machine != null && machine.IsVisualReady && !machine.IsPlaying && machine.IsBodyBetUnlocked;

    // 開いている間に仲間が稼いで、掛け金が払えるようになったら閉じる
    protected override bool CanStayOpen() => machine != null && !machine.IsPlaying && machine.IsBodyBetUnlocked;

    protected override void OnOpened()
    {
        selected = -1;
        hold = 0f;
        pointerHolding = false;
    }

    protected override void WriteSelection(ref RemotePlayerSync.PlayerStatus status)
    {
        status.panelPart = selected;
        status.panelHold = hold / betHoldSeconds;
    }

    /// <summary>賭けて回している間の状態（他の人の画面のパネルに出す）</summary>
    public static void WriteStaked(ref RemotePlayerSync.PlayerStatus status)
    {
        if (staked == null || staked.machine == null || !staked.machine.IsPlaying) return;
        status.panelSlot = staked.machine.NetId;
        status.panelPart = (int)staked.stakedPart;
        status.panelHold = RollingMark;
    }

    // ───────── 操作 ─────────

    protected override void Update()
    {
        if (staked == this && (machine == null || !machine.IsPlaying)) staked = null;
        base.Update();
    }

    protected override void Operate(Keyboard keys, Gamepad pad, Mouse mouse)
    {
        // マウス：押したところで、閉じる・部位を選ぶ・賭ける
        bool onBet = false;
        if (mouse != null)
        {
            Vector2 point = mouse.position.ReadValue();
            onBet = Contains(betButton, point);
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (Contains(closeButton, point))
                {
                    GameAudio.Play(GameSound.UiClick, 0.7f);
                    Close();
                    return;
                }
                foreach (PartView view in parts)
                {
                    if (Contains(view.hitArea, point)) Select((int)view.part);
                }
                pointerHolding = onBet;
            }
            if (!mouse.leftButton.isPressed) pointerHolding = false;
        }

        MoveSelection(ReadDirection(keys, pad));

        if ((pointerHolding && onBet || ConfirmHeld(keys, pad)) && CanBet(selected))
        {
            hold += Time.deltaTime;
            if (hold >= betHoldSeconds) Confirm();
        }
        else
        {
            hold = 0f;
        }
    }

    // 上下：目 → 耳 → 腕 → 脚の順。左右：画面の左が「右」の部位
    private static readonly BodyPart[,] Grid =
    {
        { BodyPart.RightEye, BodyPart.LeftEye },
        { BodyPart.RightEar, BodyPart.LeftEar },
        { BodyPart.RightArm, BodyPart.LeftArm },
        { BodyPart.RightLeg, BodyPart.LeftLeg },
    };

    private void MoveSelection(Vector2Int direction)
    {
        if (direction == Vector2Int.zero) return;

        int row = 0, column = 0;
        for (int r = 0; r < Grid.GetLength(0); r++)
            for (int c = 0; c < 2; c++)
                if ((int)Grid[r, c] == selected) { row = r; column = c; }

        if (selected >= 0)
        {
            row = Mathf.Clamp(row - direction.y, 0, Grid.GetLength(0) - 1);
            if (direction.x != 0) column = direction.x < 0 ? 0 : 1;
        }
        Select((int)Grid[row, column]);
    }

    private void Select(int part)
    {
        if (part == selected || !CanBet(part)) return;
        selected = part;
        hold = 0f;
        GameAudio.Play(GameSound.UiHover, 0.9f);
    }

    private bool CanBet(int part)
    {
        return part >= 0 && player != null && player.Body.Get((BodyPart)part) != PartState.Lost;
    }

    private void Confirm()
    {
        BodyPart part = (BodyPart)selected;
        hold = 0f;
        Close();
        if (machine.OnBodyBet(part))
        {
            staked = this;
            stakedPart = part;
        }
    }

    // ───────── 表示 ─────────

    protected override void Draw()
    {
        if (screen == null) return;

        // 何を映すか：自分が触っている／自分が回している／他の人が使っている／待ち受け
        bool choosing = false, rolling = false;
        int part = -1, code = PlayerBody.Local != null ? PlayerBody.Local.Code : 0;
        float progress = 0f;

        if (IsMine)
        {
            choosing = true;
            part = selected;
            progress = hold / betHoldSeconds;
        }
        else if (staked == this)
        {
            rolling = true;
            part = (int)stakedPart;
        }
        else if (machine != null && TryGetRemoteUser(machine.NetId, out RemotePlayerSync.PlayerStatus user))
        {
            code = user.body;
            part = user.panelPart;
            if (user.panelHold >= RollingMark) rolling = true;
            else { choosing = true; progress = user.panelHold; }
        }

        float time = Time.unscaledTime;
        SetActive(idleGroup, !choosing && !rolling);
        SetActive(selectGroup, choosing || rolling);
        if (figure != null) figure.anchoredPosition = new Vector2(choosing || rolling ? figureSelectX : 0f, figure.anchoredPosition.y);
        if (titleText != null) titleText.text = Localization.T("人体賭博", "BODY BET");
        if (touchText != null && !choosing && !rolling)
        {
            // 掛け金が払える間は、鍵がかかっている
            bool locked = machine != null && !machine.IsBodyBetUnlocked;
            touchText.text = locked ? "<size=50%>" + Localization.T("掛け金が尽きたら解放", "UNLOCKS WHEN BROKE") : "TOUCH";
            touchText.alpha = locked ? 0.75f : Mathf.Repeat(time, 1.2f) < 0.8f ? 1f : 0.15f;
        }

        bool blink = Mathf.Repeat(time, 0.4f) < 0.24f;
        foreach (PartView view in parts)
        {
            PartState state = BodyCode.Get(code, view.part);
            bool isPicked = (int)view.part == part && (choosing || rolling);
            Color color = state == PartState.Lost ? lostColor : state == PartState.Repaired ? repairedColor : partColor;
            if (isPicked) color = rolling ? (blink ? stakeColor : stakeColor * 0.45f) : selectColor;
            color.a = 1f;
            if (view.image != null) view.image.color = color;
            // 回している間、賭けた部位が先に失われても、点滅は続ける
            SetActive(view.cross, state == PartState.Lost && !(rolling && isPicked));
        }
        foreach (Graphic graphic in bodyBase)
        {
            if (graphic != null) graphic.color = partColor * 0.55f + new Color(0f, 0f, 0f, 0.45f);
        }

        bool hasPart = part >= 0;
        if (nameText != null) nameText.text = hasPart ? BodyCode.Name((BodyPart)part) : Localization.T("部位を選択", "SELECT");
        if (priceText != null)
        {
            priceText.text = hasPart && machine != null ? $"${machine.BodyPrice((BodyPart)part):N0}" : "$---";
            priceText.color = priceColor;
        }
        if (betText != null)
        {
            betText.text = rolling ? Localization.T("抽選中", "ROLLING") : Localization.T("賭ける", "BET");
        }
        if (betBack != null)
        {
            Color back = rolling ? stakeColor * 0.6f : hasPart ? selectColor * 0.55f : lostColor;
            back.a = 1f;
            betBack.color = back;
        }
        if (betFill != null) betFill.fillAmount = choosing ? Mathf.Clamp01(progress) : 0f;
        SetActive(closeButton != null ? closeButton.gameObject : null, choosing);

        if (IsMine && Mouse.current != null)
        {
            Vector2 point = Mouse.current.position.ReadValue();
            if (closeMark != null) closeMark.color = Contains(closeButton, point) ? Color.white : selectColor;
        }

        // 電子画面：かすかなちらつき、流れる走査線、ゆっくり下りる明るい帯
        screen.alpha = 0.95f + Mathf.PerlinNoise(time * 14f, 0.3f) * 0.05f;
        if (scanlines != null)
        {
            Rect uv = scanlines.uvRect;
            uv.y = Mathf.Repeat(time * 1.5f, 1f);
            scanlines.uvRect = uv;
        }
        if (refreshBar != null)
        {
            float height = ((RectTransform)transform).rect.height;
            float k = Mathf.Repeat(time / 3.2f, 1f);
            refreshBar.anchoredPosition = new Vector2(0f, Mathf.Lerp(height * 0.5f, -height * 0.5f, k));
        }
    }
}
