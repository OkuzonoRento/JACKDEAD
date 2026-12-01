using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// ゲームの中にある画面（人体賭博のパネル・病院の手術モニター）の共通の部分。
/// ・触る（クリック／調べるキー）と、視点が画面に寄ってカーソルが出る
/// ・閉じる：右クリック・Esc・コントローラーの B／Start（画面の中の×や「帰る」は、それぞれの画面が閉じる）。攻撃を受けたときも閉じる
/// ・マルチプレイでは、触っている人の選択が他の人の画面にも出る（その間、他の人はその画面を使えない）
/// </summary>
public abstract class WorldScreen : MonoBehaviour, IInteractable, IClickInteractable
{
    [Header("寄って見る")]
    [SerializeField, Range(0.5f, 0.98f), Tooltip("寄ったとき、画面が表示の縦の何割になるか")]
    protected float viewFill = 0.86f;
    [SerializeField, Tooltip("寄ったときの視野角")]
    protected float viewFov = 42f;

    /// <summary>通信で送る「回している」の印（押し続けの割合の代わり）</summary>
    public const float RollingMark = 2f;
    /// <summary>通信で送る値がこれ以上なら、画面を使っている間の演出中（病院の検査・手術）</summary>
    public const float CinematicMark = 3f;

    /// <summary>自分が触っている画面</summary>
    private static WorldScreen operating;
    private static int closedFrame = -1;
    private static readonly List<ulong> remoteIds = new List<ulong>();

    private int openedFrame;
    private Vector2 lastStick;
    private TutorialController tutorial;
    protected PlayerController player;
    protected PlayerMovement movement;

    /// <summary>自分が画面を触っている</summary>
    public static bool IsOpen => operating != null;

    /// <summary>画面を触っている間と閉じたフレームは、ほかの操作（拾う・ポーズ）を受け付けない</summary>
    public static bool BlocksInput => operating != null || closedFrame == Time.frameCount;

    /// <summary>自分が触っている画面が、左上の表示（体力・正気度・所持金）にも被る大きさ</summary>
    public static bool CoversStatusHud => operating != null && operating.IsWide;

    /// <summary>横に広い画面（寄っている間は、左上の表示も隠す）</summary>
    protected virtual bool IsWide => false;

    /// <summary>この画面を、自分が触っている</summary>
    protected bool IsMine => operating == this;

    /// <summary>通信で画面を見分ける番号（0 は同期しない）</summary>
    public abstract int SyncId { get; }

    /// <summary>その人が、画面で選んでいるか、検査・手術の演出を見ている（回している間は含まない）</summary>
    public static bool IsChoosing(RemotePlayerSync.PlayerStatus status) =>
        status.panelSlot != 0 && (status.panelHold < RollingMark || status.panelHold >= CinematicMark);

    /// <summary>他の人に送る、自分の画面の状態（触っていなければ番号は 0）</summary>
    public static void WriteStatus(ref RemotePlayerSync.PlayerStatus status)
    {
        if (operating != null)
        {
            status.panelSlot = operating.SyncId;
            operating.WriteSelection(ref status);
        }
        else
        {
            BodyBetPanel.WriteStaked(ref status);
        }
    }

    /// <summary>他の人が、この番号の画面を使っているか（そのときは、その人の状態を返す）</summary>
    public static bool TryGetRemoteUser(int syncId, out RemotePlayerSync.PlayerStatus status) => TryGetRemoteUser(syncId, out status, out _);

    /// <summary>使っている人の席番号も返す</summary>
    public static bool TryGetRemoteUser(int syncId, out RemotePlayerSync.PlayerStatus status, out ulong clientId)
    {
        status = default;
        clientId = 0;
        RemotePlayerSync sync = RemotePlayerSync.Instance;
        if (syncId == 0 || sync == null) return false;

        sync.GetAliveRemoteIds(remoteIds);
        foreach (ulong id in remoteIds)
        {
            if (!sync.TryGetStatus(id, out status) || status.panelSlot != syncId) continue;
            clientId = id;
            return true;
        }
        return false;
    }

    /// <summary>選んでいる内容と、押し続けの割合を書き込む</summary>
    protected abstract void WriteSelection(ref RemotePlayerSync.PlayerStatus status);

    /// <summary>この画面の側の、使える条件</summary>
    protected virtual bool CanUse() => true;

    /// <summary>開いたままにできなくなったら false（閉じる）</summary>
    protected virtual bool CanStayOpen() => true;

    /// <summary>開いた直後（選択を最初に戻す）</summary>
    protected abstract void OnOpened();

    /// <summary>開いている間の操作（閉じる操作は、共通の側で済ませてある）</summary>
    protected abstract void Operate(Keyboard keys, Gamepad pad, Mouse mouse);

    /// <summary>画面の表示</summary>
    protected abstract void Draw();

    // ───────── IInteractable ─────────

    public string GetInteractPrompt() => "";

    public float GetHoldTime() => 0.2f;

    public bool CanInteract() => CanUse() && CanOpen();

    public void OnInteract()
    {
        if (CanInteract()) Open();
    }

    /// <summary>いま開ける状況か（誰も使っていない・自分が動ける）</summary>
    protected bool CanOpen()
    {
        if (operating != null || TryGetRemoteUser(SyncId, out _)) return false;
        if (DepartureLever.Counting != null) return false; // 出発の直前は使えない
        if (TutorialMode.IsActive)
        {
            if (tutorial == null) tutorial = FindAnyObjectByType<TutorialController>();
            if (tutorial != null) return false;
        }
        return FindPlayer() && !player.IsDown && !player.IsInvulnerable() && !movement.IsStunned && !movement.IsPanelView && !movement.IsControlLocked;
    }

    private bool FindPlayer()
    {
        if (player == null) player = FindAnyObjectByType<PlayerController>();
        if (player != null && movement == null) movement = player.GetComponent<PlayerMovement>();
        return player != null && movement != null;
    }

    // ───────── 開く・閉じる ─────────

    protected void Open()
    {
        operating = this;
        openedFrame = Time.frameCount;
        PlayerController.Damaged += Close;
        OnOpened();
        MoveView(0.35f);

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        GameAudio.Play(GameSound.UiClick);
    }

    /// <summary>カメラの寄り先。ふつうは画面の正面</summary>
    protected virtual void GetView(out Vector3 position, out Quaternion rotation, out float fov)
    {
        RectTransform rect = (RectTransform)transform;
        float height = rect.rect.height * rect.lossyScale.y;
        float distance = height * 0.5f / viewFill / Mathf.Tan(viewFov * 0.5f * Mathf.Deg2Rad);
        Vector3 center = rect.TransformPoint(rect.rect.center);
        position = center - rect.forward * distance;
        rotation = Quaternion.LookRotation(rect.forward, Vector3.up);
        fov = viewFov;
    }

    /// <summary>開いている間に、寄り先を変える</summary>
    protected void MoveView(float seconds)
    {
        if (operating != this || movement == null) return;
        GetView(out Vector3 position, out Quaternion rotation, out float fov);
        movement.BeginPanelView(position, rotation, fov, seconds);
    }

    /// <summary>右クリック・Esc などで閉じられる</summary>
    protected virtual bool CanCancel => true;

    /// <summary>閉じたとき、寄っていた向きのままにする（false なら、開く前の向きに戻す）</summary>
    protected virtual bool KeepFacingOnClose => true;

    /// <summary>閉じた（攻撃を受けた・出発した場合も）</summary>
    protected virtual void OnClosed() { }

    protected void Close()
    {
        if (operating != this) return;
        bool keepFacing = KeepFacingOnClose;
        operating = null;
        closedFrame = Time.frameCount;
        PlayerController.Damaged -= Close;
        OnClosed();

        if (movement != null) movement.EndPanelView(keepFacing);
        if (!PauseMenu.IsOpen)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    protected virtual void OnDisable()
    {
        if (operating == this) Close();
    }

    protected virtual void Update()
    {
        if (operating == this) HandleInput();
        Draw();
    }

    private void HandleInput()
    {
        // 状況が変わったら閉じる（攻撃は、受けた瞬間に閉じる）
        if (player == null || player.IsDown || player.IsInvulnerable() || movement.IsStunned ||
            DepartureLever.Counting != null || !CanStayOpen())
        {
            Close();
            return;
        }
        if (Time.frameCount == openedFrame) return; // 開いた操作を、そのまま使わない

        Keyboard keys = Keyboard.current;
        Gamepad pad = Gamepad.current;
        Mouse mouse = Mouse.current;

        if (CanCancel && ((keys != null && keys.escapeKey.wasPressedThisFrame) ||
            (mouse != null && mouse.rightButton.wasPressedThisFrame) ||
            (pad != null && (pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame))))
        {
            GameAudio.Play(GameSound.UiClick, 0.7f);
            Close();
            return;
        }
        Operate(keys, pad, mouse);
    }

    // ───────── 画面の中の操作の部品 ─────────

    protected static bool Contains(RectTransform rect, Vector2 screenPoint)
    {
        return rect != null && rect.gameObject.activeInHierarchy && Camera.main != null &&
               RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, Camera.main);
    }

    /// <summary>矢印・WASD・十字キー・左スティックの、このフレームに入れた向き</summary>
    protected Vector2Int ReadDirection(Keyboard keys, Gamepad pad)
    {
        Vector2Int direction = Vector2Int.zero;
        if (keys != null)
        {
            if (keys.leftArrowKey.wasPressedThisFrame || keys.aKey.wasPressedThisFrame) direction.x = -1;
            if (keys.rightArrowKey.wasPressedThisFrame || keys.dKey.wasPressedThisFrame) direction.x = 1;
            if (keys.upArrowKey.wasPressedThisFrame || keys.wKey.wasPressedThisFrame) direction.y = 1;
            if (keys.downArrowKey.wasPressedThisFrame || keys.sKey.wasPressedThisFrame) direction.y = -1;
        }
        if (pad != null)
        {
            Vector2 stick = pad.leftStick.ReadValue();
            if (pad.dpad.left.wasPressedThisFrame || (stick.x < -0.6f && lastStick.x >= -0.6f)) direction.x = -1;
            if (pad.dpad.right.wasPressedThisFrame || (stick.x > 0.6f && lastStick.x <= 0.6f)) direction.x = 1;
            if (pad.dpad.up.wasPressedThisFrame || (stick.y > 0.6f && lastStick.y <= 0.6f)) direction.y = 1;
            if (pad.dpad.down.wasPressedThisFrame || (stick.y < -0.6f && lastStick.y >= -0.6f)) direction.y = -1;
            lastStick = stick;
        }
        return direction;
    }

    protected static bool ConfirmHeld(Keyboard keys, Gamepad pad)
    {
        return (keys != null && (keys.enterKey.isPressed || keys.spaceKey.isPressed)) || (pad != null && pad.buttonSouth.isPressed);
    }

    protected static bool ConfirmPressed(Keyboard keys, Gamepad pad)
    {
        return (keys != null && (keys.enterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame)) ||
               (pad != null && pad.buttonSouth.wasPressedThisFrame);
    }

    protected static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
