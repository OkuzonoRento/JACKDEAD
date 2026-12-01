using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ゲージ（Slider）の中に、いまの値（0〜100）を数字で出す。数字は、影の分も含めて同じ内容にする。
/// 画面への作成: メニュー JackDead/Game/ゲージのデザインをシーンに反映。
/// </summary>
public class GaugeValueLabel : MonoBehaviour
{
    public Slider slider;
    [Tooltip("数字を出す文字（影と本体）")]
    public TMP_Text[] texts;

    private int shown = -1;

    private void LateUpdate()
    {
        if (slider == null || texts == null) return;

        // 少しでも残っていれば 0 と表示しない
        int value = Mathf.CeilToInt(slider.normalizedValue * 100f - 0.001f);
        if (value == shown) return;
        shown = value;

        string s = value.ToString();
        foreach (TMP_Text t in texts)
            if (t != null) t.text = s;
    }
}
