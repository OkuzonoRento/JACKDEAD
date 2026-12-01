using UnityEngine;

/// <summary>物の種類。Scrap（売る物）以外は、病院のショップで買う道具（装備）</summary>
public enum ItemKind
{
    Scrap,
    Medkit,      // 使うと体力が回復する
    Sedative,    // 使うと正気度が回復する
    EnergyDrink, // 使うと、そのステージの間、スタミナが減りにくい
    Radio,       // 投げると鳴り出して、敵を引き寄せる
    StunGun,     // 投げて当てると、しびれて動けなくなる（ダメージはない）
    Shotgun,     // ショットガン：弾を1発込めて撃つ
    Ammo,        // 散弾1発：持っていると、銃に自動で込める
}

[CreateAssetMenu(fileName = "NewItemData", menuName = "JackDead/ObjectData/ItemData")]
public class ItemDataAsset : ScriptableObject
{
    [Header("装備（病院のショップで買う道具）")]
    [SerializeField, Tooltip("Scrap 以外は装備：売れない・傷まない・なくならない。amount は、ショップの値段（レベル1の基準）になる")]
    private ItemKind kind = ItemKind.Scrap;
    [SerializeField, Min(0f), Tooltip("効き目。回復キット・鎮静剤は回復する量、エナジードリンクはスタミナの消費を減らす割合（0.5 = 半分）")]
    private float power = 0f;

    [SerializeField, Min(0), Tooltip("弾の数の上限。銃は込められる数、弾はその1個に入っている数（ほかの物は 0）")]
    private int capacity = 0;

    public int Capacity => capacity;
    /// <summary>新しく出したときの弾の数（銃は空、弾は満タン）</summary>
    public int StartCharge => kind == ItemKind.Ammo ? capacity : 0;
    public bool IsGun => kind == ItemKind.Shotgun;

    /// <summary>弾の数つきの名前（銃は「名前 1/1」、2発以上入る弾は「名前 ×4」）</summary>
    public string Label(int charge) => IsGun ? $"{itemName}  {charge}/{capacity}" : capacity > 1 ? $"{itemName}  ×{charge}" : itemName;

    public ItemKind Kind => kind;
    public float Power => power;
    public bool IsEquipment => kind != ItemKind.Scrap;
    /// <summary>持っているときに「使う」と効く物</summary>
    public bool IsUsable => kind == ItemKind.Medkit || kind == ItemKind.Sedative || kind == ItemKind.EnergyDrink;
    /// <summary>投げて使う物</summary>
    public bool IsThrownTool => kind == ItemKind.Radio || kind == ItemKind.StunGun;

    [SerializeField, Min(0)] private int amount = 0;
    [SerializeField] private string itemName = "New Item";
    [SerializeField] private Sprite itemIcon;
    [SerializeField, Min(0.0f)] private float itemWeight = 0.0f;
    [SerializeField] private GameObject itemPrefab;

    [Header("壊れやすさ")]
    [SerializeField, Range(0f, 3f), Tooltip("投げてぶつけたときの、金額の減りやすさ（1 が標準。0 なら減らない）")]
    private float fragility = 1f;

    public float Fragility => fragility;

    [Header("投げて当てたときの特別な効果（スタンガンなど）")]
    [SerializeField, Min(0f), Tooltip("当てたプレイヤーがスタンする時間（秒）。0 なら通常の時間")]
    private float playerStunSeconds = 0f;
    [SerializeField, Min(0f), Tooltip("当てた敵がスタンする時間（秒）。0 なら通常の時間")]
    private float enemyStunSeconds = 0f;

    public float PlayerStunSeconds => playerStunSeconds;
    public float EnemyStunSeconds => enemyStunSeconds;

    [Header("手に持って選んでいる間の明かり（懐中電灯など）")]
    [SerializeField, Min(0.1f), Tooltip("自分のライトの強さに掛ける倍率（1 = 変わらない）")]
    private float heldLightIntensity = 1f;
    [SerializeField, Min(0.1f), Tooltip("光が届く距離に掛ける倍率")]
    private float heldLightRange = 1f;
    [SerializeField, Min(0.1f), Tooltip("照らす広さ（角度）に掛ける倍率")]
    private float heldLightAngle = 1f;

    public float HeldLightIntensity => heldLightIntensity;
    public float HeldLightRange => heldLightRange;
    public float HeldLightAngle => heldLightAngle;

    [Header("インタラクト設定")]
    [SerializeField, Min(0.1f)] private float requiredHoldTime = 1.0f;

    [Header("特殊アイテム")]
    [Tooltip("時限爆弾（持ち続けると爆発する）かどうか。Box 用")]
    [SerializeField] private bool isBomb = false;

    public bool IsBomb => isBomb;
    public int Amount => amount;
    public string ItemName => itemName;
    public Sprite ItemIcon => itemIcon;
    public float ItemWeight => itemWeight;
    public GameObject ItemPrefab => itemPrefab;
    public float RequiredHoldTime => requiredHoldTime;
}