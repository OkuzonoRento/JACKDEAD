using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// リザルトの右側の「処分通知」。
/// ノルマ割れのまま出発したとき：生きている人がそれぞれ、インタラクトのキーで自分の欄にハンコを1回だけ押して、出た罰を受ける。
/// 時間切れでは自動で押される。全員の結果は、全員の画面に並んで出る。倒れている人は、名前と塗りつぶした欄だけが出る。
/// ノルマを満たしたとき：紙の上から大きく「処分無し」のハンコが押される。
/// 部品はシーンに置いてあり（ResultUI の子）、見た目や位置はそこで直せる。
/// 作り直すときは メニュー JackDead/Game/処分通知をシーンに作成。
/// </summary>
public class PenaltySlotUI : MonoBehaviour
{
    /// <summary>1人分の行</summary>
    [System.Serializable]
    public class Row
    {
        public GameObject root;
        public TextMeshProUGUI nameText;
        public GameObject strike;            // 倒れた人の名前の打ち消し線
        public RectTransform tool;           // 振り下ろす前のハンコ
        public RectTransform seal;           // 押した跡
        public Graphic sealFill;             // 跡の薄い塗り
        public Graphic[] sealInk;            // 跡の枠
        public TextMeshProUGUI sealText;
        public GameObject downCover;         // 倒れた人の塗りつぶし
        public TextMeshProUGUI downText;
    }

    private const int OutcomeCount = 3; // 0 = 体力, 1 = 正気度, 2 = セーフ

    public TextMeshProUGUI titleText;
    public TextMeshProUGUI footerText;
    public RectTransform noneSeal;           // 「処分無し」の大きなハンコ
    public CanvasGroup noneSealGroup;
    public TextMeshProUGUI noneSealText;
    public Row[] rows;

    [Header("罰の量")]
    [Min(0f)] public float healthPenalty = 20f;
    [Min(0f)] public float sanityPenalty = 30f;

    [Header("時間（秒）")]
    [SerializeField, Min(1f), Tooltip("自分でハンコを押せる時間。過ぎると自動で押される")]
    private float pressSeconds = 5f;
    [SerializeField, Min(1f), Tooltip("押せる時間のあと、結果を見せる時間")]
    private float revealSeconds = 2.5f;
    [SerializeField, Min(0.1f), Tooltip("押してから跡が付くまでの時間")]
    private float stampSeconds = 0.35f;
    [SerializeField, Min(1f), Tooltip("「処分無し」を見せる時間")]
    private float noneSeconds = 1.8f;

    [Header("色")]
    [SerializeField] private Color healthColor = new Color(0.75f, 0.12f, 0.09f, 1f);
    [SerializeField] private Color sanityColor = new Color(0.11f, 0.24f, 0.67f, 1f);
    [SerializeField] private Color safeColor = new Color(0.09f, 0.47f, 0.2f, 1f);
    [SerializeField] private Color nameColor = new Color(0.14f, 0.11f, 0.09f, 1f);
    [SerializeField] private Color downNameColor = new Color(0.47f, 0.44f, 0.41f, 1f);

    private class Entry
    {
        public ulong clientId;
        public bool down;
        public float stopTime = -1f;
        public int outcome = -1;    // 決まった罰（-1 = まだ押していない）
        public bool landed;
        public float landTime;
        public Vector2 toolHome;
    }

    // 他の人の結果（自分の画面で処分通知が始まる前に届くこともあるので、覚えておく）
    private static readonly Dictionary<ulong, (int stage, int outcome)> remoteResults = new Dictionary<ulong, (int, int)>();

    private readonly List<Entry> entries = new List<Entry>();
    private Vector2[] toolHomes;

    public static void ReceiveRemoteResult(int stage, ulong clientId, int outcome)
    {
        if (outcome >= 0 && outcome < OutcomeCount) remoteResults[clientId] = (stage, outcome);
    }

    /// <summary>次の出発の前に、前の結果を忘れる</summary>
    public static void ClearRemoteResults()
    {
        remoteResults.Clear();
    }

    /// <summary>処分なし：全員の名前を並べて、紙の上から大きなハンコを押す</summary>
    public IEnumerator PlayNone(PlayerController player)
    {
        gameObject.SetActive(true);
        Setup(player);
        SetTitle();
        if (footerText != null) footerText.text = "";
        foreach (Row row in rows) row.tool.gameObject.SetActive(false);

        if (noneSealText != null) noneSealText.text = Localization.T("処分無し", "NO PENALTY");
        float start = Time.unscaledTime;
        const float Wait = 0.35f, Drop = 0.22f;
        bool hit = false;
        while (Time.unscaledTime - start < noneSeconds)
        {
            float k = Mathf.Clamp01((Time.unscaledTime - start - Wait) / Drop);
            if (noneSeal != null)
            {
                noneSeal.gameObject.SetActive(k > 0f);
                noneSeal.localScale = Vector3.one * Mathf.Lerp(2.8f, 1f, k * k);
                if (noneSealGroup != null) noneSealGroup.alpha = k;
            }
            if (!hit && k >= 1f)
            {
                hit = true;
                GameAudio.Play(GameSound.ImpactWood, 1f, 0.8f);
            }
            yield return null;
        }
    }

    /// <summary>罰のハンコを最初から最後まで流す。長さは、押したかどうかに関係なく同じ</summary>
    public IEnumerator Play(int stage, PlayerController player)
    {
        gameObject.SetActive(true);
        Entry mine = Setup(player);
        SetTitle();

        InputAction interact = player != null && player.PlayerInputActionsAsset != null
            ? player.PlayerInputActionsAsset.FindAction("Player/Interact")
            : null;
        string key = KeyName();

        float start = Time.unscaledTime;
        float end = start + pressSeconds + revealSeconds;
        bool applied = false;
        while (Time.unscaledTime < end)
        {
            float left = start + pressSeconds - Time.unscaledTime;

            // 始まった瞬間の押しっぱなしでは押さないよう、少し待ってから受け付ける
            if (mine != null && mine.outcome < 0)
            {
                bool pressed = Time.unscaledTime - start > 0.3f && interact != null && interact.WasPressedThisFrame();
                if (pressed || left <= 0f)
                {
                    int outcome = Random.Range(0, OutcomeCount);
                    Decide(mine, outcome);
                    GameplaySync.NotifyPenaltyStop(stage, outcome);
                }
            }

            foreach (Entry e in entries)
            {
                if (e != mine && !e.down && e.outcome < 0
                    && remoteResults.TryGetValue(e.clientId, out (int stage, int outcome) result) && result.stage == stage)
                {
                    Decide(e, result.outcome);
                }
            }

            Animate(mine);

            if (mine != null && mine.landed && !applied)
            {
                applied = true;
                Apply(player, mine.outcome);
            }

            // 押すキーと残り秒数は、自分がまだ押していない間だけ出す
            if (footerText != null)
            {
                int seconds = Mathf.CeilToInt(Mathf.Max(0f, left));
                footerText.text = mine != null && mine.outcome < 0
                    ? Localization.T($"[{key}] で押す　{seconds}", $"[{key}] STAMP  {seconds}")
                    : "";
            }
            yield return null;
        }

        // 画面の切り替わりが重なっても、罰は必ず受ける
        if (mine != null && !applied && mine.outcome >= 0) Apply(player, mine.outcome);

        // 結果が届かなかった人（抜けた人など）は、空の欄のままにする
        for (int i = 0; i < entries.Count && i < rows.Length; i++)
        {
            if (entries[i].down || entries[i].outcome >= 0) continue;
            rows[i].tool.gameObject.SetActive(false);
        }
    }

    private void SetTitle()
    {
        if (titleText != null) titleText.text = Localization.T("処 分 通 知", "NOTICE");
    }

    /// <summary>全員の行を作る（自分が先頭）。自分の押せる欄（倒れていれば null）を返す</summary>
    private Entry Setup(PlayerController player)
    {
        if (toolHomes == null)
        {
            toolHomes = new Vector2[rows.Length];
            for (int i = 0; i < rows.Length; i++) toolHomes[i] = rows[i].tool.anchoredPosition;
        }

        entries.Clear();
        Entry mine = null;
        List<string> names = new List<string>();

        NetworkManager net = NetworkManager.Singleton;
        if (player != null)
        {
            Entry own = new Entry { clientId = net != null && net.IsListening ? net.LocalClientId : 0UL, down = player.IsDown };
            if (!own.down) mine = own;
            entries.Add(own);
            bool online = NetworkSession.Instance != null && NetworkSession.Instance.IsOnline;
            string myName = NetworkSession.Instance != null ? NetworkSession.Instance.LocalPlayerName : "Player";
            names.Add(online ? myName + Localization.T("（あなた）", " (YOU)") : Localization.T("あなた", "YOU"));
        }

        if (RemotePlayerSync.Instance != null)
        {
            List<ulong> others = new List<ulong>();
            RemotePlayerSync.Instance.GetRemoteIds(others);
            foreach (ulong id in others)
            {
                entries.Add(new Entry { clientId = id, down = GameplaySync.IsDead(id) });
                names.Add(RemotePlayerSync.Instance.GetAvatarName(id));
            }
        }

        if (noneSeal != null) noneSeal.gameObject.SetActive(false);

        for (int i = 0; i < rows.Length; i++)
        {
            Row row = rows[i];
            bool used = i < entries.Count;
            row.root.SetActive(used);
            if (!used) continue;

            Entry e = entries[i];
            e.toolHome = toolHomes[i];
            row.nameText.text = names[i];
            row.nameText.color = e.down ? downNameColor : nameColor;
            row.strike.SetActive(e.down);
            row.downCover.SetActive(e.down);
            if (row.downText != null) row.downText.text = Localization.T("倒れた", "DOWN");
            row.tool.gameObject.SetActive(!e.down);
            row.tool.anchoredPosition = e.toolHome;
            row.seal.gameObject.SetActive(false);
        }
        return mine;
    }

    private void Decide(Entry entry, int outcome)
    {
        entry.outcome = outcome;
        entry.stopTime = Time.unscaledTime;
    }

    private void Animate(Entry mine)
    {
        for (int i = 0; i < entries.Count && i < rows.Length; i++)
        {
            Entry e = entries[i];
            if (e.down) continue;
            Row row = rows[i];

            if (e.outcome < 0)
            {
                // まだ押していない：ハンコが小さく浮き沈みする
                row.tool.anchoredPosition = e.toolHome + Vector2.up * (Mathf.Sin(Time.unscaledTime * 7f + i) * 5f);
            }
            else if (!e.landed)
            {
                // 押す：中央の上へ振り上げてから、一気に下ろす
                float t = Mathf.Clamp01((Time.unscaledTime - e.stopTime) / stampSeconds);
                Vector2 center = new Vector2(row.seal.anchoredPosition.x, row.seal.anchoredPosition.y);
                Vector2 above = center + Vector2.up * 46f;
                row.tool.anchoredPosition = t < 0.6f
                    ? Vector2.Lerp(e.toolHome, above, t / 0.6f)
                    : Vector2.Lerp(above, center, (t - 0.6f) / 0.4f);
                if (t >= 1f) Land(e, row, e == mine);
            }
            else
            {
                float t = Mathf.Clamp01((Time.unscaledTime - e.landTime) / 0.15f);
                row.seal.localScale = Vector3.one * Mathf.Lerp(1.25f, 1f, t);
            }
        }
    }

    private void Land(Entry e, Row row, bool isMine)
    {
        e.landed = true;
        e.landTime = Time.unscaledTime;
        row.tool.gameObject.SetActive(false);
        row.seal.gameObject.SetActive(true);

        Color ink = ColorOf(e.outcome);
        foreach (Graphic g in row.sealInk) g.color = ink;
        if (row.sealFill != null) row.sealFill.color = new Color(ink.r, ink.g, ink.b, 0.13f);
        row.sealText.text = Label(e.outcome);
        row.sealText.color = ink;
        GameAudio.Play(GameSound.ImpactWood, isMine ? 0.9f : 0.5f);
    }

    private string Label(int outcome)
    {
        switch (outcome)
        {
            case 0: return Localization.T($"体力 -{healthPenalty:0}", $"HEALTH -{healthPenalty:0}");
            case 1: return Localization.T($"正気度 -{sanityPenalty:0}", $"SANITY -{sanityPenalty:0}");
            default: return Localization.T("セーフ", "SAFE");
        }
    }

    private Color ColorOf(int outcome)
    {
        return outcome == 0 ? healthColor : outcome == 1 ? sanityColor : safeColor;
    }

    private void Apply(PlayerController player, int outcome)
    {
        if (player == null) return;
        player.ApplyDebtPenalty(outcome == 0 ? healthPenalty : 0f, outcome == 1 ? sanityPenalty : 0f);
        Debug.Log($"[処分通知] {Label(outcome)} → 体力 {player.Health:0} / 正気度 {player.Sanity:0}");
    }

    private static string KeyName()
    {
        foreach (KeyBindings.Entry e in KeyBindings.Entries)
        {
            if (e.action != "Interact") continue;
            string shown = KeyBindings.GetDisplay(e, KeyBindings.Scheme.KeyboardMouse);
            return string.IsNullOrEmpty(shown) ? "-" : shown;
        }
        return "-";
    }
}
