using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// リザルトの最後に出す称号カード（マルチプレイのみ）。そのステージで何かが一番だった人に、その称号と数値を出す。
/// 1人1枚。部品はシーンに置いてあり（ResultUI の子）、見た目はそこで直せる。
/// 作り直すときは メニュー JackDead/Game/称号カードをシーンに作成。
/// </summary>
public class StageRecordCardsUI : MonoBehaviour
{
    [System.Serializable]
    public class Card
    {
        public RectTransform root;
        public Image bar;                  // 上の帯（倒れた人は灰色）
        public TextMeshProUGUI nameText;
        public TextMeshProUGUI downText;   // 「倒れた」
        public TextMeshProUGUI titleText;
        public TextMeshProUGUI labelText;
        public TextMeshProUGUI valueText;
    }

    public Card[] cards;

    [SerializeField, Min(1f), Tooltip("カードを見せる時間（秒）")]
    private float showSeconds = 7f;
    [SerializeField, Min(0f), Tooltip("カードが1枚ずつ出る間隔（秒）")]
    private float cardInterval = 0.2f;
    [SerializeField, Tooltip("カードの間の幅")]
    private float gap = 24f;
    [SerializeField] private Color aliveColor = new Color(1f, 0.83f, 0.3f, 1f);
    [SerializeField] private Color downColor = new Color(0.5f, 0.48f, 0.48f, 1f);

    // 称号。上にあるものほど、先にその一番の人へ渡す
    private class Title
    {
        public string ja, en, labelJa, labelEn;
        public System.Func<StageRecord, int> value;
        public System.Func<int, string> format;
    }

    private static readonly Title LeftBehind = new Title
    {
        ja = "置いてけぼり", en = "LEFT BEHIND", labelJa = "置いて行かれた", labelEn = "MISSED THE TRUCK",
        value = r => r.leftBehind ? 1 : 0, format = Times
    };

    private static readonly Title Earner = new Title
    {
        ja = "稼ぎ頭", en = "TOP EARNER", labelJa = "稼いだ金額", labelEn = "EARNED",
        value = r => r.earned, format = Money
    };

    private static readonly Title[] Ranked =
    {
        new Title { ja = "裏切り者", en = "TRAITOR", labelJa = "味方を倒した数", labelEn = "TEAMMATES DOWNED", value = r => r.teamKills, format = v => Localization.T($"{v}人", $"x{v}") },
        Earner,
        new Title { ja = "味方の敵", en = "FRIENDLY FIRE", labelJa = "味方にぶつけた回数", labelEn = "TEAMMATES HIT", value = r => r.friendlyHits, format = Times },
        new Title { ja = "ハンター", en = "HUNTER", labelJa = "敵を倒した数", labelEn = "ENEMIES DOWNED", value = r => r.kills, format = v => Localization.T($"{v}体", $"{v}") },
        new Title { ja = "壊し屋", en = "WRECKER", labelJa = "壊した金額", labelEn = "VALUE BROKEN", value = r => r.broke, format = Money },
        new Title { ja = "勝負師", en = "HIGH ROLLER", labelJa = "スロットで得た金額", labelEn = "SLOT WINNINGS", value = r => r.slotWon, format = Money },
        new Title { ja = "カモ", en = "EASY MARK", labelJa = "スロットで失った金額", labelEn = "LOST TO SLOTS", value = r => r.slotSpent, format = Money },
        new Title { ja = "サンドバッグ", en = "PUNCHING BAG", labelJa = "受けたダメージ", labelEn = "DAMAGE TAKEN", value = r => r.damage, format = v => v.ToString() },
        new Title { ja = "逃亡者", en = "FUGITIVE", labelJa = "追われた時間", labelEn = "TIME CHASED", value = r => r.chased, format = v => Localization.T($"{v}秒", $"{v}s") },
        new Title { ja = "黒字の鬼", en = "IN THE BLACK", labelJa = "スロット収支", labelEn = "SLOT BALANCE", value = r => r.SlotNet, format = v => "+" + Money(v) },
        new Title { ja = "韋駄天", en = "SPEEDSTER", labelJa = "走り回った距離", labelEn = "DISTANCE SPRINTED", value = r => r.sprint, format = v => $"{v} m" },
        new Title { ja = "旅人", en = "WANDERER", labelJa = "移動距離", labelEn = "DISTANCE MOVED", value = r => r.distance, format = v => $"{v} m" },
        new Title { ja = "バッタ", en = "GRASSHOPPER", labelJa = "ジャンプ回数", labelEn = "JUMPS", value = r => r.jumps, format = Times },
    };

    // どの項目も一番でなかった人
    private static readonly Title Ordinary = new Title
    {
        ja = "平常運転", en = "BUSINESS AS USUAL", labelJa = "稼いだ金額", labelEn = "EARNED",
        value = r => r.earned, format = Money
    };

    // 記録が届かなかった人（カードは全員分出す）
    private static readonly Title Missing = new Title
    {
        ja = "記録なし", en = "NO RECORD", labelJa = "", labelEn = "",
        value = r => 0, format = v => ""
    };

    private static string Money(int v) => PlayerUIController.FormatMoney(v);
    private static string Times(int v) => Localization.T($"{v}回", $"x{v}");

    private class Entry
    {
        public ulong clientId;
        public string name;
        public StageRecord record;
        public Title title;
    }

    /// <summary>そのステージの称号カードを見せる（長さは全員同じ）</summary>
    public IEnumerator Play(int stage)
    {
        List<Entry> entries = Collect(stage);
        if (entries.Count == 0) yield break;
        Assign(entries);

        gameObject.SetActive(true);
        int count = Mathf.Min(entries.Count, cards.Length);
        for (int i = 0; i < cards.Length; i++) cards[i].root.gameObject.SetActive(false);
        for (int i = 0; i < count; i++) Fill(cards[i], entries[i], i, count);

        float start = Time.unscaledTime;
        int shown = 0;
        while (Time.unscaledTime - start < showSeconds)
        {
            float elapsed = Time.unscaledTime - start;
            if (shown < count && elapsed >= shown * cardInterval)
            {
                cards[shown].root.gameObject.SetActive(true);
                GameAudio.Play(GameSound.CountTick, 0.8f, 1f + shown * 0.06f);
                shown++;
            }
            for (int i = 0; i < shown; i++)
            {
                // 出た瞬間に少し大きく、すぐ元の大きさへ
                float t = Mathf.Clamp01((elapsed - i * cardInterval) / 0.25f);
                cards[i].root.localScale = Vector3.one * Mathf.Lerp(1.12f, 1f, t);
            }
            yield return null;
        }
    }

    /// <summary>
    /// 自分と他の人の全員を、席の番号順に集める（全員の画面で同じ並びになる）。
    /// 記録が届いていない人も「記録なし」のカードにする
    /// </summary>
    private static List<Entry> Collect(int stage)
    {
        List<Entry> entries = new List<Entry>();
        NetworkManager net = NetworkManager.Singleton;
        if (StageRecords.TryGetMine(stage, out StageRecord mine))
        {
            string name = NetworkSession.Instance != null ? NetworkSession.Instance.LocalPlayerName : "Player";
            entries.Add(new Entry { clientId = net != null ? net.LocalClientId : 0UL, name = name, record = mine });
        }

        if (RemotePlayerSync.Instance != null)
        {
            List<ulong> ids = new List<ulong>();
            RemotePlayerSync.Instance.GetRemoteIds(ids);
            foreach (ulong id in ids)
            {
                Entry entry = new Entry { clientId = id, name = RemotePlayerSync.Instance.GetAvatarName(id) };
                if (StageRecords.TryGet(stage, id, out StageRecord record))
                {
                    entry.record = record;
                }
                else
                {
                    entry.record = new StageRecord { down = GameplaySync.IsDead(id) };
                    entry.title = Missing;
                    Debug.LogWarning($"[称号カード] {entry.name} の記録が届いていません（ステージ {stage}）。ゲームの版が違っていないか確認してください。");
                }
                entries.Add(entry);
            }
        }
        entries.Sort((a, b) => a.clientId.CompareTo(b.clientId));

        // 倒した味方の数は、全員の「誰にやられたか」から数える
        foreach (Entry victim in entries)
        {
            if (victim.record.killedBy <= 0) continue;
            ulong killer = (ulong)(victim.record.killedBy - 1);
            Entry found = entries.Find(e => e.clientId == killer && e != victim);
            if (found != null) found.record.teamKills++;
        }
        return entries;
    }

    /// <summary>置いて行かれた人が先。そのあと、称号の順に、その項目が一番（0 より大きい）の人へ渡す</summary>
    private static void Assign(List<Entry> entries)
    {
        foreach (Entry e in entries)
        {
            if (e.record.leftBehind) e.title = LeftBehind;
        }

        foreach (Title title in Ranked)
        {
            int best = 0;
            foreach (Entry e in entries) best = Mathf.Max(best, title.value(e.record));
            if (best <= 0) continue;
            Entry winner = entries.Find(e => e.title == null && title.value(e.record) == best);
            if (winner != null) winner.title = title;
        }

        foreach (Entry e in entries)
        {
            if (e.title == null) e.title = Ordinary;
        }
    }

    private void Fill(Card card, Entry entry, int index, int count)
    {
        float width = card.root.sizeDelta.x;
        card.root.anchoredPosition = new Vector2((index - (count - 1) * 0.5f) * (width + gap), card.root.anchoredPosition.y);

        bool down = entry.record.down;
        card.bar.color = down ? downColor : aliveColor;
        card.nameText.text = entry.name;
        card.nameText.color = down ? downColor : Color.white;
        card.downText.text = down ? Localization.T("倒れた", "DOWN") : "";
        card.titleText.text = Localization.T(entry.title.ja, entry.title.en);
        card.labelText.text = Localization.T(entry.title.labelJa, entry.title.labelEn);
        card.valueText.text = entry.title.format(entry.title.value(entry.record));
    }
}
