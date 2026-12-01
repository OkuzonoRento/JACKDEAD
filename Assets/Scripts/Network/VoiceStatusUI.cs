using TMPro;
using UnityEngine;

/// <summary>
/// ボイスチャットに参加している間、画面の右下に出すマイクの状態。
/// 部品はシーンに置いてあり（ゲームとタイトルの両方の「VoiceStatusCanvas」）、位置や文字の大きさはそこで直せる。
/// 文と色は ProximityVoice が決め、参加していないときは消える。
/// </summary>
public class VoiceStatusUI : MonoBehaviour
{
    public TextMeshProUGUI text;

    private void Awake()
    {
        if (text != null) text.enabled = false; // シーンに入れてある見本の文は、始まったら隠す
    }

    private void Update()
    {
        if (text == null) return;

        bool show = ProximityVoice.TryGetStatus(out string message, out Color color);
        if (show)
        {
            if (text.text != message) text.text = message;
            if (text.color != color) text.color = color;
        }
        if (text.enabled != show) text.enabled = show;
    }
}
