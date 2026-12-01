using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 観戦中に画面の下へ出す、観戦先の名前と切り替えの案内（◀ 名前 ▶ と、押すボタンの印）。
/// 部品はシーンに置いてあり（PlayerStatusUI の子「SpectatorTarget」）、位置や大きさはそこで直せる。
/// 観戦先は SpectatorController が決め、観戦していないときは消える。
/// 切り替えの案内は、生きている人が2人以上いるときだけ出す。最後に触ったのがコントローラーなら LB・RB を出す。
/// </summary>
public class SpectatorTargetUI : MonoBehaviour
{
    [Tooltip("観戦していない間は、これを隠す")]
    public GameObject content;
    public TextMeshProUGUI nameText;

    [Header("切り替えの案内")]
    public GameObject previous;
    public GameObject next;
    [Tooltip("キーボード・マウスのときに出す印")]
    public GameObject[] mouseMarks;
    [Tooltip("コントローラーのときに出す文字")]
    public GameObject[] padMarks;

    private bool usingPad;

    private void Awake()
    {
        if (content != null) content.SetActive(false); // シーンに入れてある見本は、始まったら隠す
    }

    private void Update()
    {
        if (content == null) return;

        SpectatorController spectator = SpectatorController.Current;
        string target = spectator != null ? spectator.TargetName : "";
        bool show = !string.IsNullOrEmpty(target);
        if (content.activeSelf != show) content.SetActive(show);
        if (!show) return;

        if (nameText != null && nameText.text != target) nameText.text = target;

        bool canSwitch = spectator.CanSwitch;
        SetActive(previous, canSwitch);
        SetActive(next, canSwitch);

        DetectDevice();
        foreach (GameObject mark in mouseMarks) SetActive(mark, !usingPad);
        foreach (GameObject mark in padMarks) SetActive(mark, usingPad);
    }

    private void DetectDevice()
    {
        Gamepad pad = Gamepad.current;
        if (pad != null && (pad.leftStick.ReadValue().sqrMagnitude > 0.25f || pad.rightStick.ReadValue().sqrMagnitude > 0.25f
            || pad.leftShoulder.isPressed || pad.rightShoulder.isPressed || pad.buttonSouth.isPressed || pad.buttonEast.isPressed
            || pad.startButton.isPressed || pad.dpad.ReadValue().sqrMagnitude > 0.25f))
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

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
