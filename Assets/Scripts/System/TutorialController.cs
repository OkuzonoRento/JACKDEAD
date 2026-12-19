using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// チュートリアルの進行。操作を1つずつ案内し、実際にできたら次へ進む。
/// 最後は、マップに置いてあるスロットを回して当て、トラックに戻って出発レバーで脱出する。
/// 画面の部品は、ゲームシーンの Hierarchy にある「TutorialUI」と「TutorialCards」、道しるべは「TutorialGuide」
/// （作成: メニュー JackDead/Game/チュートリアルをシーンに作成）。見た目や位置はシーンの上で直せる。案内の文章は、このスクリプトが入れる。
/// チュートリアル（TutorialMode）でないときは、何も表示せず、何もしない。
/// キーの表示は、いまの割り当て（キー設定で変えた内容）と、最後に触った機器（キーボード / コントローラー）に合わせる。
/// </summary>
public class TutorialController : MonoBehaviour
{
    public enum Step { Look, Move, Sprint, Jump, Crouch, Map, PickUp, SwitchSlot, Throw, Carry, Slot, Depart }

    [Header("画面の部品")]
    public GameObject ui;
    public GameObject stepPanel;
    public TextMeshProUGUI progressText;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI bodyText;
    public TextMeshProUGUI footerText;
    [Tooltip("開始の黒い画面に出す「チュートリアル」（出すのは ResultUIController）")]
    public CanvasGroup startCard;
    [Tooltip("脱出したあとの黒い画面に出す「チュートリアル完了」")]
    public CanvasGroup clearCard;

    [Header("スロットまでの道しるべ")]
    public TutorialPathGuide pathGuide;

    [Header("練習用のアイテム")]
    [Tooltip("拾う案内で目の前に出す、拾う・投げる・運ぶ練習用のアイテム")]
    public ItemDataAsset practiceItem;

    [Header("スロットの練習")]
    [SerializeField, Min(0), Tooltip("スロットの練習で渡すお金")]
    private int slotPracticeMoney = 5000;

    [Header("進み方")]
    [SerializeField, Min(0f), Tooltip("できたあと、次の案内へ進むまでの時間（秒）")]
    private float doneDelay = 1.2f;

    private const float LookDegrees = 120f;
    private const float MoveMetres = 4f;
    private const float SprintSeconds = 1f;
    private const float CrouchSeconds = 1f;
    private const float MapSeconds = 2f; // 地図を出したままにする時間（秒）
    private const float ItemCheckInterval = 0.5f;
    private const float ItemDistance = 1.6f; // 練習用のアイテムを出す、前方の距離（m）
    private const float SlotNearDistance = 4f; // この距離まで来たら、スロットの回し方を表示する（m）
    private const string KeyColor = "#FFD34D";

    private PlayerController player;
    private PlayerMovement movement;
    private MapGenerator map;
    private DisplayTextManager truck;
    private ResultUIController resultUI;
    private Transform eye;
    private InputAction moveAction, jumpAction, sprintAction, crouchAction;

    private bool started;
    private bool finished;
    private bool achieved;
    private bool usingPad;
    private Step step;
    private float stepTime;
    private float doneTimer;
    private float progress;
    private float nextItemCheck;
    private Vector3 lastPosition;
    private Vector3 lastForward;
    private int startSlot;
    private int lastItemCount;
    private int practiceValue;
    private GameObject practiceObject;
    private SlotMachineController slotMachine;
    private bool spun;
    private Vector3 slotGoal; // 道しるべの行き先（スロットのボタン）

    /// <summary>いまの案内（確認用）</summary>
    public Step CurrentStep => step;
    public bool IsStarted => started;
    public bool IsFinished => finished;

    /// <summary>スロットを回してよいか（スロットの案内まで進んでいる）</summary>
    public bool CanUseSlot => started && step >= Step.Slot;

    /// <summary>出発レバーを引いてよいか（スロットで当たったあと）</summary>
    public bool CanDepart => started && !finished && step >= Step.Depart;

    /// <summary>練習で回すスロット（スロットの案内より前は null）</summary>
    public SlotMachineController PracticeSlot => slotMachine;

    private void Awake()
    {
        // 画面の部品は、シーンの上では見えていることがある。ゲーム開始時にいったん全部隠す
        if (ui != null) ui.SetActive(false);
        if (startCard != null) startCard.gameObject.SetActive(false);
        if (clearCard != null) clearCard.gameObject.SetActive(false);
        if (pathGuide != null) pathGuide.Hide();
        if (!TutorialMode.IsActive) enabled = false;
    }

    private void Update()
    {
        if (!TutorialMode.IsActive) return;
        if (!started)
        {
            TryStart();
            return;
        }
        if (finished || PauseMenu.IsOpen) return;

        player.SetPauseSanityDrain(true);
        DetectDevice();

        if (step >= Step.PickUp) KeepPracticeItem();

        Measure();

        // 道しるべ：スロットの案内で当てるまではスロットへ。脱出の案内では、トラックの外にいる間、トラックへ
        if (pathGuide != null)
        {
            if (step == Step.Slot && slotMachine != null && !spun) pathGuide.Show(player.transform.position, slotGoal);
            else if (step == Step.Depart && !InsideTruck() && map.HasPlayerSpawnPoint) pathGuide.Show(player.transform.position, map.PlayerSpawnPoint);
            else pathGuide.Hide();
        }

        // スロットを回している間は、リールが見えるように案内の枠を隠し、時間も進めない
        bool spinning = slotMachine != null && slotMachine.IsPlaying;
        if (stepPanel != null && stepPanel.activeSelf == spinning) stepPanel.SetActive(!spinning);
        if (spinning) return;

        if (doneTimer > 0f)
        {
            doneTimer -= Time.deltaTime;
            if (doneTimer <= 0f) EnterStep(step + 1);
            else Refresh();
            return;
        }

        stepTime += Time.deltaTime;
        if (step != Step.Depart && achieved && stepTime >= MinimumSeconds(step))
        {
            doneTimer = doneDelay;
            GameAudio.Play(GameSound.Pickup, 0.7f);
        }
        Refresh();
    }

    /// <summary>開始の黒い画面が終わってから、案内を始める</summary>
    private void TryStart()
    {
        if (resultUI == null) resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null && (resultUI.IsTransitioning || resultUI.IsResultShowing)) return;
        if (Time.timeSinceLevelLoad < 0.5f) return;

        player = FindAnyObjectByType<PlayerController>();
        map = FindAnyObjectByType<MapGenerator>();
        truck = FindAnyObjectByType<DisplayTextManager>();
        if (player == null || map == null || ui == null) return;

        movement = player.GetComponent<PlayerMovement>();
        Camera cam = Camera.main;
        eye = cam != null ? cam.transform : player.transform;

        InputActionMap actions = player.PlayerInputActionsAsset != null ? player.PlayerInputActionsAsset.FindActionMap("Player") : null;
        if (actions != null)
        {
            moveAction = actions.FindAction("Move");
            jumpAction = actions.FindAction("Jump");
            sprintAction = actions.FindAction("Sprint");
            crouchAction = actions.FindAction("Crouch");
        }

        practiceValue = Mathf.Max(1, map.CurrentMapQuota);
        started = true;
        ui.SetActive(true);
        if (stepPanel != null) stepPanel.SetActive(true);
        EnterStep(Step.Look);
    }

    private void EnterStep(Step next)
    {
        step = next;
        stepTime = 0f;
        doneTimer = 0f;
        progress = 0f;
        achieved = false;
        lastPosition = player.transform.position;
        lastForward = eye.forward;
        startSlot = player.SelectedSlotIndex;
        lastItemCount = ItemCount();
        nextItemCheck = 0f;
        if (step == Step.PickUp) KeepPracticeItem();
        if (step == Step.Slot) PrepareSlot();
        Refresh();
    }

    /// <summary>早く終わりすぎて読めない案内は、少し待ってから進む</summary>
    private static float MinimumSeconds(Step s)
    {
        if (s == Step.Carry) return 6f; // 読む時間
        return 1.5f;
    }

    /// <summary>マップに置いてあるスロットを確かめ、回すためのお金を渡す</summary>
    private void PrepareSlot()
    {
        spun = false;
        slotMachine = null;
        foreach (GameObject placed in map.GetSpawnedSlots())
        {
            if (placed != null) slotMachine = placed.GetComponentInChildren<SlotMachineController>();
            if (slotMachine != null) break;
        }
        if (slotMachine == null)
        {
            Debug.LogWarning("[チュートリアル] マップにスロットが無いため、スロットの練習を飛ばします。");
            return;
        }
        player.AddMoney(slotPracticeMoney);

        // 道しるべは、台のボタンがある側（正面）へ向かう
        SlotButtonInteractable[] buttons = slotMachine.GetComponentsInChildren<SlotButtonInteractable>();
        slotGoal = slotMachine.transform.position;
        if (buttons.Length > 0)
        {
            Vector3 sum = Vector3.zero;
            foreach (SlotButtonInteractable button in buttons)
            {
                Renderer look = button.GetComponentInChildren<Renderer>();
                sum += look != null ? look.bounds.center : button.transform.position;
            }
            slotGoal = sum / buttons.Length;
        }
    }

    private void Measure()
    {
        Vector3 position = player.transform.position;
        Vector3 moved = position - lastPosition;
        moved.y = 0f;
        lastPosition = position;
        bool movingInput = moveAction != null && moveAction.ReadValue<Vector2>().sqrMagnitude > 0.04f;
        float turned = Vector3.Angle(lastForward, eye.forward);
        lastForward = eye.forward;
        int count = ItemCount();
        bool dropped = count < lastItemCount;
        lastItemCount = count;

        switch (step)
        {
            case Step.Look:
                progress += turned;
                if (progress >= LookDegrees) achieved = true;
                break;
            case Step.Move:
                // 大きく移動した場合（置き直し）は数えない
                if (movingInput && moved.magnitude < 1f) progress += moved.magnitude;
                if (progress >= MoveMetres) achieved = true;
                break;
            case Step.Sprint:
                // CharacterController.velocity は最後の Move（重力など）の分だけなので、位置の変化から速さを出す
                bool running = moved.magnitude < 1f && moved.magnitude > 3f * Time.deltaTime;
                if (movingInput && sprintAction != null && sprintAction.IsPressed() && running) progress += Time.deltaTime;
                if (progress >= SprintSeconds) achieved = true;
                break;
            case Step.Jump:
                if (jumpAction != null && jumpAction.WasPressedThisFrame()) achieved = true;
                break;
            case Step.Crouch:
                if (movement != null && movement.IsCrouching) progress += Time.deltaTime;
                if (progress >= CrouchSeconds) achieved = true;
                break;
            case Step.Map:
                if (MapScreen.IsOpen) progress += Time.deltaTime;
                if (progress >= MapSeconds) achieved = true;
                break;
            case Step.PickUp:
                if (count > 0) achieved = true;
                break;
            case Step.SwitchSlot:
                if (player.SelectedSlotIndex != startSlot) achieved = true;
                break;
            case Step.Throw:
                if (dropped) achieved = true;
                break;
            case Step.Carry:
                achieved = QuotaMet();
                break;
            case Step.Slot:
                // 回して（練習では必ず当たる）、演出が終わったら次へ。台が無いときは飛ばす
                if (slotMachine == null) achieved = true;
                else if (slotMachine.IsPlaying) spun = true;
                else if (spun) achieved = true;
                break;
        }
    }

    private int ItemCount()
    {
        int count = 0;
        for (int i = 0; player.Inventory != null && i < player.Inventory.Length; i++)
            if (player.Inventory[i] != null) count++;
        return count;
    }

    private bool InsideTruck()
    {
        return truck != null && truck.IsInsideTruck(player.transform.position);
    }

    private bool QuotaMet()
    {
        return truck != null && map != null && truck.CalculateTotalIncome() >= map.CurrentMapQuota;
    }

    // ───────── 練習用のアイテム ─────────

    /// <summary>練習用のアイテムが、持ち物にもマップにも無くなったら（落下して壊れたときなど）、置き直す</summary>
    private void KeepPracticeItem()
    {
        if (practiceItem == null || practiceItem.ItemPrefab == null || Time.time < nextItemCheck) return;
        nextItemCheck = Time.time + ItemCheckInterval;

        if (practiceObject != null) return;
        for (int i = 0; player.Inventory != null && i < player.Inventory.Length; i++)
            if (player.Inventory[i] == practiceItem && player.GetHeldValue(i) == practiceValue) return;

        // 投げたあとのアイテムは、別の実体になる。値段（ノルマと同じ額）で見分ける
        foreach (Item item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (item.ItemData != practiceItem || item.CurrentValue != practiceValue) continue;
            practiceObject = item.gameObject;
            return;
        }
        SpawnPracticeItem();
    }

    private void SpawnPracticeItem()
    {
        Vector3 position = FindSpotInFront();
        practiceObject = Instantiate(practiceItem.ItemPrefab, position, Quaternion.identity);
        practiceObject.layer = LayerMask.NameToLayer("Items");

        Item item = practiceObject.GetComponent<Item>();
        if (item == null) item = practiceObject.AddComponent<Item>();
        item.SetItemData(practiceItem);
        item.NetId = GameplaySync.AllocateDropId();
        item.SetValue(practiceValue); // これ1個で、ノルマに届く

        if (practiceObject.GetComponent<Rigidbody>() == null) practiceObject.AddComponent<Rigidbody>();
    }

    /// <summary>プレイヤーの目の前の床の上。前が壁などで塞がっているときは、左右・後ろの順に探す</summary>
    private Vector3 FindSpotInFront()
    {
        Vector3 origin = player.transform.position; // 体の中心（床から約1m）
        Vector3 forward = player.transform.forward;
        forward.y = 0f;
        forward.Normalize();

        int mask = ~(1 << 2);
        int itemsLayer = LayerMask.NameToLayer("Items");
        if (itemsLayer >= 0) mask &= ~(1 << itemsLayer);

        float[] angles = { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f };
        foreach (float angle in angles)
        {
            Vector3 direction = Quaternion.Euler(0f, angle, 0f) * forward;
            float distance = ItemDistance;
            if (Physics.SphereCast(origin, 0.3f, direction, out RaycastHit wall, ItemDistance + 0.3f, mask, QueryTriggerInteraction.Ignore))
                distance = Mathf.Min(distance, wall.distance - 0.2f);
            if (distance < 0.9f) continue;

            Vector3 above = origin + direction * distance;
            if (Physics.Raycast(above, Vector3.down, out RaycastHit floor, 3f, mask, QueryTriggerInteraction.Ignore)
                && floor.point.y < origin.y - 0.7f) // 棚などの上には出さない
            {
                return floor.point + Vector3.up * 0.4f;
            }
        }
        return origin + forward * 0.9f;
    }

    // ───────── 表示 ─────────

    private void DetectDevice()
    {
        Gamepad pad = Gamepad.current;
        if (pad != null && (pad.leftStick.ReadValue().sqrMagnitude > 0.25f || pad.rightStick.ReadValue().sqrMagnitude > 0.25f
            || pad.buttonSouth.isPressed || pad.buttonEast.isPressed || pad.buttonWest.isPressed || pad.buttonNorth.isPressed
            || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed || pad.leftTrigger.isPressed || pad.rightTrigger.isPressed
            || pad.dpad.ReadValue().sqrMagnitude > 0.25f))
        {
            usingPad = true;
            return;
        }

        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if ((keyboard != null && keyboard.anyKey.isPressed)
            || (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.delta.ReadValue().sqrMagnitude > 4f)))
        {
            usingPad = false;
        }
    }

    /// <summary>操作の、いまの割り当てを色つきで返す</summary>
    private string Key(string action, string part = null)
    {
        KeyBindings.Scheme scheme = usingPad ? KeyBindings.Scheme.Gamepad : KeyBindings.Scheme.KeyboardMouse;
        foreach (KeyBindings.Entry entry in KeyBindings.Entries)
        {
            if (entry.action != action || entry.part != part) continue;
            string display = KeyBindings.GetDisplay(entry, scheme);
            return Colored(string.IsNullOrEmpty(display) ? Localization.T("未設定", "NOT SET") : display);
        }
        return Colored(action);
    }

    private static string Colored(string text)
    {
        return $"<color={KeyColor}>[{text}]</color>";
    }

    private string MoveKeys()
    {
        if (usingPad) return Colored(Localization.T("左スティック", "Left Stick"));
        return Key("Move", "up") + Key("Move", "left") + Key("Move", "down") + Key("Move", "right");
    }

    /// <summary>目的地までの距離と、いま向いている方向から見た向き（直線で測る）</summary>
    private string Guide(Vector3 target)
    {
        Vector3 to = target - player.transform.position;
        to.y = 0f;
        Vector3 forward = player.transform.forward;
        forward.y = 0f;
        float angle = Vector3.SignedAngle(forward, to, Vector3.up);

        string direction;
        if (Mathf.Abs(angle) <= 45f) direction = Localization.T("前", "AHEAD");
        else if (Mathf.Abs(angle) >= 135f) direction = Localization.T("後ろ", "BEHIND");
        else if (angle > 0f) direction = Localization.T("右", "RIGHT");
        else direction = Localization.T("左", "LEFT");

        return Colored(Localization.T($"{direction}の方向 約{to.magnitude:0}m", $"{direction}, ABOUT {to.magnitude:0}m"));
    }

    private bool IsNearSlot()
    {
        if (slotMachine == null) return false;
        Vector3 to = slotMachine.transform.position - player.transform.position;
        to.y = 0f;
        return to.magnitude <= SlotNearDistance;
    }

    private void Refresh()
    {
        if (titleText == null || bodyText == null) return;

        string title;
        string text;
        switch (step)
        {
            case Step.Look:
                title = Localization.T("まわりを見る", "LOOK AROUND");
                string look = usingPad ? Colored(Localization.T("右スティック", "Right Stick")) : Colored(Localization.T("マウス", "Mouse"));
                text = Localization.T($"{look} を動かして、まわりを見回してみよう。", $"MOVE THE {look} TO LOOK AROUND.");
                break;
            case Step.Move:
                title = Localization.T("歩く", "WALK");
                text = Localization.T($"{MoveKeys()} で歩こう。", $"WALK WITH {MoveKeys()}.");
                break;
            case Step.Sprint:
                title = Localization.T("走る", "RUN");
                text = Localization.T($"{Key("Sprint")} を押しながら移動すると走る。\nスタミナを使い、足音は敵に聞こえる。",
                    $"HOLD {Key("Sprint")} WHILE MOVING TO RUN.\nIT USES STAMINA, AND ENEMIES CAN HEAR IT.");
                break;
            case Step.Jump:
                title = Localization.T("ジャンプ", "JUMP");
                text = Localization.T($"{Key("Jump")} でジャンプ。\n跳ぶ音と着地の音は、敵に聞こえる。",
                    $"PRESS {Key("Jump")} TO JUMP.\nENEMIES CAN HEAR YOU JUMP AND LAND.");
                break;
            case Step.Crouch:
                title = Localization.T("しゃがむ", "CROUCH");
                text = Localization.T($"{Key("Crouch")} を押している間はしゃがむ。\n敵に見つかりにくくなる（懐中電灯は消える）。",
                    $"HOLD {Key("Crouch")} TO CROUCH.\nYOU ARE HARDER TO SPOT (THE FLASHLIGHT TURNS OFF).");
                break;
            case Step.Map:
                title = Localization.T("地図を見る", "CHECK THE MAP");
                text = Localization.T($"{Key("Map")} を押している間、手元に地図が出る。\n青い丸が自分で、向いている方が上。\n入った部屋は、中の様子が描かれる。",
                    $"HOLD {Key("Map")} TO LOOK AT THE MAP.\nTHE BLUE DOT IS YOU, AND UP IS WHERE YOU FACE.\nROOMS YOU ENTER GET DRAWN IN.");
                break;
            case Step.PickUp:
                string name = practiceItem != null ? practiceItem.ItemName : "";
                title = Localization.T("拾う", "PICK UP");
                text = Localization.T($"目の前に、練習用の「{name}」を出した。\n照準を合わせて {Key("Interact")} を長押ししよう。",
                    $"A PRACTICE ITEM ({name}) APPEARED IN FRONT OF YOU.\nAIM AT IT AND HOLD {Key("Interact")}.");
                break;
            case Step.SwitchSlot:
                title = Localization.T("持ち物を切り替える", "SWITCH SLOTS");
                string slots = usingPad
                    ? Key("SlotPrev") + Key("SlotNext")
                    : Key("SelectSlot1") + Key("SelectSlot2") + Key("SelectSlot3") + Localization.T("・ホイール", " / Wheel");
                text = Localization.T($"持ち物は3つまで。{slots} で切り替えよう。", $"YOU CAN CARRY 3 ITEMS. SWITCH WITH {slots}.");
                break;
            case Step.Throw:
                title = Localization.T("投げる", "THROW");
                text = Localization.T($"アイテムのある枠を選んで {Key("Drop")} で投げる。\n本番では、トラックの外で何かにぶつけると値段が下がる。",
                    $"SELECT THE ITEM AND PRESS {Key("Drop")} TO THROW.\nIN THE REAL GAME, HITS OUTSIDE THE TRUCK LOWER ITS VALUE.");
                break;
            case Step.Carry:
                title = Localization.T("トラックへ運ぶ", "BRING IT TO THE TRUCK");
                text = Localization.T("アイテムをトラックの中に置くか、\n持ったまま中にいると「収入」になる。\n掲示板の「本日の収入」を見てみよう。",
                    "LEAVE THE ITEM IN THE TRUCK, OR STAY INSIDE WHILE CARRYING IT.\nITEMS LEFT OR CARRIED INSIDE COUNT AS INCOME.\nCHECK TODAY'S INCOME ON THE BOARD.");
                break;
            case Step.Slot:
                title = Localization.T("スロットを回す", "SPIN THE SLOT");
                if (slotMachine != null && !IsNearSlot())
                {
                    // 道しるべが出せないときだけ、向きと距離で案内する
                    string way = pathGuide != null && pathGuide.HasPath
                        ? Localization.T("スロットまで行こう。", "GO TO THE SLOT MACHINE.")
                        : Localization.T($"建物の中のスロットを探そう。\n{Guide(slotMachine.transform.position)}",
                            $"FIND THE SLOT MACHINE IN THE BUILDING.\n{Guide(slotMachine.transform.position)}");
                    text = Localization.T($"練習用に ${slotPracticeMoney:N0} を渡した。\n{way}",
                        $"YOU GOT ${slotPracticeMoney:N0} TO PRACTICE.\n{way}");
                }
                else
                {
                    text = Localization.T(
                        $"下のボタン（金額が掛け金）に照準を合わせて\n{Key("Interact")} を押し続けると回る。\n練習では、必ず当たる。",
                        $"AIM AT A BUTTON (ITS PRICE IS YOUR BET)\nAND HOLD {Key("Interact")} TO SPIN.\nIN THIS PRACTICE YOU ALWAYS WIN.");
                }
                break;
            default:
                title = Localization.T("脱出する", "ESCAPE");
                if (truck != null && !InsideTruck())
                {
                    Vector3 home = map.HasPlayerSpawnPoint ? map.PlayerSpawnPoint : truck.transform.position;
                    // 道しるべが出せないときだけ、向きと距離で案内する
                    text = pathGuide != null && pathGuide.HasPath
                        ? Localization.T("当たった！ トラックに戻ろう。", "YOU WON! GO BACK TO THE TRUCK.")
                        : Localization.T($"当たった！ トラックに戻ろう。\n{Guide(home)}", $"YOU WON! GO BACK TO THE TRUCK.\n{Guide(home)}");
                }
                else if (QuotaMet())
                {
                    text = Localization.T($"出発レバーに照準を合わせて\n{Key("Interact")} を長押しして脱出しよう。",
                        $"AIM AT THE DEPARTURE LEVER\nAND HOLD {Key("Interact")} TO ESCAPE.");
                }
                else
                {
                    text = Localization.T("収入がノルマに足りない。\n練習用のアイテムを、トラックの中へ持ってこよう。",
                        "NOT ENOUGH INCOME YET.\nBRING THE PRACTICE ITEM INTO THE TRUCK.");
                }
                break;
        }

        if (progressText != null)
        {
            int total = (int)Step.Depart + 1;
            progressText.text = $"{(int)step + 1} / {total}";
        }
        titleText.text = doneTimer > 0f ? title + Localization.T("　<color=#6CFF8A>できた！</color>", "  <color=#6CFF8A>DONE!</color>") : title;
        bodyText.text = text;
        if (footerText != null)
        {
            string menu = Colored(usingPad ? Localization.T("スタート", "Start") : "Esc");
            footerText.text = Localization.T($"{menu} メニュー（タイトルへ戻れます）", $"{menu} MENU (RETURN TO TITLE)");
        }
    }

    // ───────── 終わり ─────────

    /// <summary>出発レバーが引かれた（DepartureLever から呼ぶ）。「チュートリアル完了」を出してタイトルへ戻る</summary>
    public void OnLeverPulled()
    {
        if (!started || finished) return;
        finished = true;
        if (ui != null) ui.SetActive(false);
        if (pathGuide != null) pathGuide.Hide();

        if (resultUI == null) resultUI = FindAnyObjectByType<ResultUIController>();
        if (resultUI != null)
        {
            resultUI.ShowTutorialClear();
            return;
        }
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SceneManager.LoadScene(NetworkSession.TitleSceneName);
    }
}
