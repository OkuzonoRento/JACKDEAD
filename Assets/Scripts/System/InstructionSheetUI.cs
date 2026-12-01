using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// リザルトの左側の「指示書」（依頼主からの書類）。見出しと金額は ResultUIController が1つずつ出し、
/// 最後にここで「完了」か「不足」のハンコを押して、指示の文を出す。
/// 部品はシーンに置いてあり（ResultUI の子）、見た目や位置はそこで直せる。
/// 作り直すときは メニュー JackDead/Game/指示書をシーンに作成。
/// </summary>
public class InstructionSheetUI : MonoBehaviour
{
    [Header("見出しまわり")]
    public TextMeshProUGUI sheetTitleText;   // 指示書
    public TextMeshProUGUI addressText;      // 依頼主 → 回収員各位
    public TextMeshProUGUI numberText;       // No.001
    public TextMeshProUGUI signatureText;    // 依頼主

    [Header("項目の名前")]
    public TextMeshProUGUI collectedLabel;
    public TextMeshProUGUI quotaLabel;
    public TextMeshProUGUI surplusLabel;
    public TextMeshProUGUI debtLabel;

    [Header("借金の残り（完済後は純利益）の金額")]
    public TextMeshProUGUI debtText;

    [Header("指示とハンコ")]
    public TextMeshProUGUI orderLabel;
    public TextMeshProUGUI orderText;
    public RectTransform stamp;              // 丸いハンコ（完了・不足）
    public TextMeshProUGUI stampText;

    [SerializeField] private Color orderColor = new Color(0.14f, 0.11f, 0.09f, 1f);
    [SerializeField] private Color shortColor = new Color(0.66f, 0.11f, 0.08f, 1f);

    private const float StampSeconds = 0.22f; // ハンコが落ちる時間
    private const float HoldSeconds = 0.35f;  // 押したあとの間

    /// <summary>紙を出す：項目の名前をいまの言語にして、金額より後の欄は空にする</summary>
    public void Open(int stage, bool debtCleared)
    {
        gameObject.SetActive(true);
        Set(sheetTitleText, "指　示　書", "ORDERS");
        Set(addressText, "依頼主 → 回収員各位", "FROM: CLIENT   TO: CREW");
        if (numberText != null) numberText.text = $"No.{stage:000}";
        Set(signatureText, "依頼主", "CLIENT");
        Set(collectedLabel, "回収額", "COLLECTED");
        Set(quotaLabel, "本日のノルマ", "QUOTA");
        Set(surplusLabel, "手元に残る金", "CASH LEFT");
        if (debtCleared) Set(debtLabel, "純利益", "NET PROFIT");
        else Set(debtLabel, "借金の残り", "DEBT LEFT");
        Set(orderLabel, "指示", "ORDER");

        if (debtText != null) debtText.gameObject.SetActive(false);
        if (orderText != null) orderText.text = "";
        if (stamp != null) stamp.gameObject.SetActive(false);
    }

    /// <summary>ハンコを押して、指示の文を出す</summary>
    public IEnumerator Judge(bool shortfall)
    {
        Set(stampText, shortfall ? "不足" : "完了", shortfall ? "SHORT" : "DONE");
        if (stamp != null)
        {
            stamp.gameObject.SetActive(true);
            float t = 0f;
            while (t < StampSeconds)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / StampSeconds);
                stamp.localScale = Vector3.one * Mathf.Lerp(2.4f, 1f, k * k);
                yield return null;
            }
            stamp.localScale = Vector3.one;
            GameAudio.Play(GameSound.ImpactWood, 0.9f);
        }

        if (orderText != null)
        {
            orderText.text = shortfall
                ? Localization.T("不足分は、体で払ってもらう。", "PAY THE REST WITH YOUR BODIES.")
                : Localization.T("次の現場へ向かえ。", "HEAD TO THE NEXT SITE.");
            orderText.color = shortfall ? shortColor : orderColor;
        }
        yield return new WaitForSeconds(HoldSeconds);
    }

    private static void Set(TextMeshProUGUI text, string ja, string en)
    {
        if (text != null) text.text = Localization.T(ja, en);
    }
}
