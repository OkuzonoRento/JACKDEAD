using UnityEngine;

/// <summary>
/// 目を失っているときの視界。失った目の側の半分を黒くする（両目なら全部）。
/// 人体賭博のパネルや病院の手術モニター、地図の端末を見ている間だけは、黒を薄くして、かすんで読めるようにする。
/// 部品はシーンに置いてあり（PlayerStatusUI の子「BodyVision」。画面の表示より後ろ）、観戦中は相手の体と見ている物に合わせる。
/// </summary>
public class BodyVisionUI : MonoBehaviour
{
    [Tooltip("右目を失ったときに黒くする、画面の右半分")]
    public GameObject rightCover;
    [Tooltip("左目を失ったときに黒くする、画面の左半分")]
    public GameObject leftCover;
    [Tooltip("両目を失ったときに、画面全体を黒くする")]
    public GameObject fullCover;
    [Tooltip("黒い板の濃さをまとめて変える")]
    public CanvasGroup group;

    [SerializeField, Range(0f, 1f), Tooltip("パネルやモニターを見ている間の、黒の濃さ（1 = 真っ黒のまま。0.9 で、かすんで読める）")]
    private float screenAlpha = 0.9f;
    [SerializeField, Min(0.01f), Tooltip("濃さが変わりきるまでの時間（秒）。視点が画面へ寄る時間に合わせる")]
    private float fadeSeconds = 0.35f;

    private void Update()
    {
        int code = PlayerBody.ViewedCode;
        bool right = BodyCode.Get(code, BodyPart.RightEye) == PartState.Lost;
        bool left = BodyCode.Get(code, BodyPart.LeftEye) == PartState.Lost;
        SetActive(fullCover, right && left);
        SetActive(rightCover, right && !left);
        SetActive(leftCover, left && !right);

        if (group == null) return;
        float target = LookingAtScreen() ? screenAlpha : 1f;
        float step = Mathf.Max(0.001f, 1f - screenAlpha) * Time.unscaledDeltaTime / fadeSeconds;
        group.alpha = Mathf.MoveTowards(group.alpha, target, step);
    }

    /// <summary>画面に映している人が、パネルやモニターに寄って見ている</summary>
    private static bool LookingAtScreen()
    {
        long spectated = RemotePlayerSync.SpectatedClientId;
        if (MapScreen.IsOpen) return true;
        if (spectated < 0) return WorldScreen.IsOpen;
        return RemotePlayerSync.Instance != null &&
               RemotePlayerSync.Instance.TryGetStatus((ulong)spectated, out RemotePlayerSync.PlayerStatus status) &&
               WorldScreen.IsChoosing(status);
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
