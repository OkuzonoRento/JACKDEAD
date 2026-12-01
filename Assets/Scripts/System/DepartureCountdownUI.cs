using TMPro;
using UnityEngine;

/// <summary>
/// 出発のカウントダウンの表示（画面の上の中央）。
/// マルチプレイで全員がそろわないうちに出発レバーを引くと出る。部品はシーンに置いてあり（PlayerStatusUI の子）、
/// 見た目や位置はそこで直せる。作り直すときは メニュー JackDead/Game/出発カウントダウンをシーンに作成。
/// </summary>
public class DepartureCountdownUI : MonoBehaviour
{
    public CanvasGroup group;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI secondsText;
    public TextMeshProUGUI statusText;

    [SerializeField, Tooltip("まだ乗っていないときの文と、残り3秒の数字の色")]
    private Color waitingColor = new Color(1f, 0.32f, 0.25f, 1f);
    [SerializeField, Tooltip("秒が変わった瞬間に、数字が膨らむ大きさ")]
    private float tickScale = 1.35f;

    private PlayerController player;
    private int shownSecond = -1;
    private float tickAt;
    private float fullHeight; // 文を出すときの枠の高さ

    private void Awake()
    {
        Show(false);
    }

    private void Update()
    {
        DepartureLever lever = DepartureLever.Counting;
        if (lever == null)
        {
            if (shownSecond >= 0) Show(false);
            shownSecond = -1;
            return;
        }

        int second = Mathf.CeilToInt(lever.CountdownRemaining);
        if (second != shownSecond)
        {
            if (shownSecond < 0) Show(true);
            shownSecond = second;
            tickAt = Time.unscaledTime;
            if (secondsText != null) secondsText.text = second.ToString();
            if (second > 0) GameAudio.Play(GameSound.CountTick, 1f, second <= 3 ? 1.35f : 1f);
        }

        if (secondsText != null)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - tickAt) / 0.25f);
            secondsText.rectTransform.localScale = Vector3.one * Mathf.Lerp(tickScale, 1f, t);
            secondsText.color = second <= 3 ? waitingColor : Color.white;
        }

        if (titleText != null) titleText.text = Localization.T("まもなく出発", "DEPARTING SOON");

        if (statusText != null)
        {
            // 呼び戻す文は、まだ乗っていない生きている人にだけ出す
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            bool hurry = !lever.LocalBoarded && (player == null || !player.IsDown);
            statusText.text = hurry ? Localization.T("トラックへ急いで戻れ！", "HURRY BACK TO THE TRUCK!") : "";
            statusText.color = waitingColor;
            FitHeight(hurry);
        }
    }

    /// <summary>文を出さないときは、その分だけ枠を縮める（枠は上の端を基準に置いてある）</summary>
    private void FitHeight(bool withStatus)
    {
        RectTransform panel = (RectTransform)transform;
        if (fullHeight <= 0f) fullHeight = panel.sizeDelta.y;
        float height = withStatus ? fullHeight : fullHeight - statusText.rectTransform.rect.height;
        panel.sizeDelta = new Vector2(panel.sizeDelta.x, height);
    }

    private void Show(bool visible)
    {
        if (group != null) group.alpha = visible ? 1f : 0f;
    }
}
