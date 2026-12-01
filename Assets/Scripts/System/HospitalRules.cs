using UnityEngine;

/// <summary>
/// 病院の値段と回復量（ゲームシーンの MapGenerator に付く。数値は Inspector で直せる）。
/// 値段はレベル1の基準で、直前にクリアしたステージの価格倍率が掛かる。
/// ・体力の治療：減っている分だけ有料。お金が足りなければ、払える分だけ回復する
/// ・欠損部位の修復：部位ごとに有料。直しても、小さい後遺症は残る
/// ・正気度：着いたときに、無料で少し回復する
/// ・ショップ（VendingMachine）：装備の ItemDataAsset の amount が値段の基準
/// </summary>
public class HospitalRules : MonoBehaviour
{
    [Header("欠損部位の修復の値段（レベル1の基準）")]
    [SerializeField, Min(0), Tooltip("目。人体賭博の基準の額（4000）の 1.2 倍より安いと、賭けて直す繰り返しで稼げてしまう")]
    private int eyePrice = 8000;
    [SerializeField, Min(0), Tooltip("腕")] private int armPrice = 6000;
    [SerializeField, Min(0), Tooltip("脚")] private int legPrice = 7000;
    [SerializeField, Min(0), Tooltip("耳")] private int earPrice = 4000;

    [Header("治療")]
    [SerializeField, Min(0), Tooltip("体力を 1 回復する値段（レベル1の基準）")]
    private int healthPricePerPoint = 10;
    [SerializeField, Min(0f), Tooltip("病院に着いたとき、無料で回復する正気度の量")]
    private float sanityRecovery = 30f;

    private static HospitalRules instance;
    private MapGenerator map;

    public static HospitalRules Instance
    {
        get
        {
            if (instance == null) instance = FindAnyObjectByType<HospitalRules>();
            return instance;
        }
    }

    public float SanityRecovery => sanityRecovery;

    /// <summary>ショップの値段（装備の amount が、レベル1の基準）</summary>
    public int ShopPrice(ItemDataAsset item) => item != null ? Price(item.Amount) : 0;

    private int Price(int basePrice)
    {
        if (map == null) map = FindAnyObjectByType<MapGenerator>();
        // 病院にいる間の「いまのレベル」は次のステージなので、直前にクリアしたレベルの価格にする
        return map != null ? map.ScaleToPrice(basePrice, Mathf.Max(1, map.CurrentStageLevel - 1)) : basePrice;
    }

    public int PartPrice(BodyPart part)
    {
        switch (part)
        {
            case BodyPart.RightEye:
            case BodyPart.LeftEye: return Price(eyePrice);
            case BodyPart.RightArm:
            case BodyPart.LeftArm: return Price(armPrice);
            case BodyPart.RightLeg:
            case BodyPart.LeftLeg: return Price(legPrice);
            default: return Price(earPrice);
        }
    }

    /// <summary>この量の体力を回復する値段</summary>
    public int HealthPrice(float missing)
    {
        int points = Mathf.CeilToInt(missing - 0.01f);
        return points <= 0 ? 0 : Mathf.Max(1, Price(points * healthPricePerPoint));
    }
}
