using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>1ステージ分の、1人の記録（リザルトの称号カードに使う）</summary>
public struct StageRecord
{
    public int earned;        // 稼いだ金額：トラックへ置いたスクラップと、出発のとき持っていた物の売値
    public int broke;         // 壊した金額：ぶつけて下げた売値と、落として壊した物の売値
    public int damage;        // 受けたダメージ
    public int chased;        // 敵に追われた秒数
    public int slotWon;       // スロットで得た金額（配当）
    public int slotSpent;     // スロットで失った金額（掛け金）
    public int kills;         // 倒した敵の数（投げた物と爆発）
    public int killedBy;      // 味方にやられた場合の、その人の席番号 + 1（0 = 味方ではない）
    public int teamKills;     // 倒した味方の数（配らない。全員の killedBy からカードを出すときに数える）
    public int friendlyHits;  // 味方に投げた物をぶつけた回数
    public int sprint;        // 走り回った距離（m）
    public int distance;      // 移動した距離（m）
    public int jumps;         // ジャンプした回数
    public bool leftBehind;   // 出発に間に合わなかった
    public bool down;         // 出発のとき倒れていた

    public int SlotNet => slotWon - slotSpent;

    public string Serialize()
    {
        int[] values = { earned, broke, damage, chased, slotWon, slotSpent, kills, friendlyHits, sprint, distance, jumps, leftBehind ? 1 : 0, down ? 1 : 0, killedBy };
        return string.Join(",", values);
    }

    public static bool TryParse(string text, out StageRecord record)
    {
        record = default;
        string[] parts = (text ?? "").Split(',');
        if (parts.Length != 14) return false;
        int[] v = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return false;
        }
        record = new StageRecord
        {
            earned = v[0], broke = v[1], damage = v[2], chased = v[3], slotWon = v[4], slotSpent = v[5], kills = v[6],
            friendlyHits = v[7], sprint = v[8], distance = v[9], jumps = v[10], leftBehind = v[11] != 0, down = v[12] != 0,
            killedBy = v[13]
        };
        return true;
    }
}

/// <summary>
/// ステージ中の自分の記録を数え、出発のときに締めて、他の人の記録と一緒に持っておく。
/// 数えるのは各自の PC で、締めた記録は GameplaySync で全員へ配る。
/// </summary>
public static class StageRecords
{
    private static StageRecord counting;                  // 数えている途中の記録（整数の項目）
    private static float damage, chased, sprint, distance; // 端数が出る項目

    private static int mineStage = -1;
    private static StageRecord mine;
    private static readonly Dictionary<ulong, (int stage, StageRecord record)> others = new Dictionary<ulong, (int, StageRecord)>();

    /// <summary>ゲーム画面に入ったとき：数えている分も、届いた記録も消す</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetAll()
    {
        ResetCounting();
        mineStage = -1;
        others.Clear();
    }

    private static void ResetCounting()
    {
        counting = default;
        damage = chased = sprint = distance = 0f;
    }

    /// <summary>ここまで数えた分を捨てる（病院で動いた分は、次のステージの記録に入れない）</summary>
    public static void DiscardCounting() => ResetCounting();

    public static void AddBroken(int value) { counting.broke += Mathf.Max(0, value); }
    public static void AddDamage(float amount) { damage += Mathf.Max(0f, amount); }
    public static void AddChased(float seconds) { chased += seconds; }
    public static void AddSlotWon(int value) { counting.slotWon += Mathf.Max(0, value); }
    public static void AddSlotSpent(int value) { counting.slotSpent += Mathf.Max(0, value); }
    public static void AddKill() { counting.kills++; }
    public static void AddFriendlyHit() { counting.friendlyHits++; }
    public static void AddJump() { counting.jumps++; }
    public static void MarkLeftBehind() { counting.leftBehind = true; }
    public static void SetKilledBy(long clientId) { counting.killedBy = (int)clientId + 1; }

    public static void AddMovement(float meters, bool sprinting)
    {
        distance += meters;
        if (sprinting) sprint += meters;
    }

    /// <summary>出発：自分の記録を締めて返し、次のステージ用に数え直す</summary>
    public static StageRecord Finish(int stage, int earned, bool down)
    {
        mine = counting;
        mine.earned = Mathf.Max(0, earned);
        mine.down = down;
        mine.damage = Mathf.CeilToInt(damage);
        mine.chased = Mathf.CeilToInt(chased);
        mine.sprint = Mathf.RoundToInt(sprint);
        mine.distance = Mathf.RoundToInt(distance);
        mineStage = stage;
        ResetCounting();
        return mine;
    }

    public static void Receive(int stage, ulong clientId, string text)
    {
        if (StageRecord.TryParse(text, out StageRecord record)) others[clientId] = (stage, record);
    }

    public static bool TryGetMine(int stage, out StageRecord record)
    {
        record = mine;
        return mineStage == stage;
    }

    public static bool TryGet(int stage, ulong clientId, out StageRecord record)
    {
        bool found = others.TryGetValue(clientId, out (int stage, StageRecord record) entry) && entry.stage == stage;
        record = found ? entry.record : default;
        return found;
    }
}
