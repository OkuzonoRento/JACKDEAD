using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class DisplayTextManager : MonoBehaviour
{
    [Header("UI テキスト参照（3Dテキスト）")]
    [SerializeField] private TextMeshPro quotaText;
    [SerializeField] private TextMeshPro incomeText;
    [SerializeField] private TextMeshPro remainingText;
    [Tooltip("現在のレベル表示")]
    [SerializeField] private TextMeshPro levelText;

    private MapGenerator mapGenerator;
    private PlayerController playerController;

    // バスの中（トリガー内）にあるスクラップを管理するセット
    private readonly HashSet<Item> itemsInBus = new HashSet<Item>();

    // プレイヤーがバスのエリア内に入っているかどうか
    private bool isPlayerInBus = false;

    public bool IsPlayerInBus => isPlayerInBus;

    private BoxCollider area; // トラックの中を表すトリガー
    private bool boardFrozen; // 出発したあとは、掲示板の数字を変えない

    /// <summary>いまの数字のまま掲示板を止める（出発の精算でスクラップが消えても、数字を変えない）</summary>
    public void FreezeBoard()
    {
        UpdateQuotaUI();
        boardFrozen = true;
    }

    private void Start()
    {
        mapGenerator = FindAnyObjectByType<MapGenerator>();
        playerController = FindAnyObjectByType<PlayerController>();
    }

    private void Update()
    {
        if (!boardFrozen) UpdateQuotaUI();
    }

    private void OnTriggerEnter(Collider other)
    {
        RegisterColliderInBus(other);
    }

    // バス内でQキー投擲されたアイテム（Instantiate後にItemが付与されるケース）も確実に拾う
    private void OnTriggerStay(Collider other)
    {
        RegisterColliderInBus(other);
    }

    private void OnTriggerExit(Collider other)
    {
        Item item = other.GetComponent<Item>();
        if (item == null) item = other.GetComponentInParent<Item>();

        if (item != null)
        {
            itemsInBus.Remove(item);
        }

        PlayerController player = other.GetComponent<PlayerController>();
        if (player == null) player = other.GetComponentInParent<PlayerController>();

        if (player != null || other.CompareTag("Player"))
        {
            isPlayerInBus = false;
        }
    }

    private void RegisterColliderInBus(Collider other)
    {
        Item item = other.GetComponent<Item>();
        if (item == null) item = other.GetComponentInParent<Item>();

        if (item != null && item.ItemData != null)
        {
            itemsInBus.Add(item);
        }

        PlayerController player = other.GetComponent<PlayerController>();
        if (player == null) player = other.GetComponentInParent<PlayerController>();

        if (player != null || other.CompareTag("Player"))
        {
            isPlayerInBus = true;
        }
    }

    /// <summary>掲示板（ノルマ・収入・残りの数字）の中央。ステージの開始時に、プレイヤーはここを向く</summary>
    public bool TryGetBoardCenter(out Vector3 center)
    {
        center = Vector3.zero;
        int count = 0;
        foreach (TextMeshPro text in new[] { quotaText, incomeText, remainingText })
        {
            if (text == null) continue;
            center += text.rectTransform.TransformPoint(text.rectTransform.rect.center);
            count++;
        }
        if (count == 0) return false;

        center /= count;
        return true;
    }

    /// <summary>
    /// トラック（バス）のトリガー内にある床置きスクラップの合計金額を返す（DepartureLeverと共通利用）
    /// </summary>
    public int GetBusScrapTotalValue()
    {
        int total = 0;
        itemsInBus.RemoveWhere(item => item == null);

        foreach (var item in itemsInBus)
        {
            if (item != null && item.ItemData != null)
            {
                total += item.CurrentValue;
            }
        }
        return total;
    }

    /// <summary>トラックの中の床置きスクラップのうち、その人が置いた（落とした・投げ入れた）物の合計金額</summary>
    public int GetBusScrapValueDroppedBy(ulong clientId)
    {
        int total = 0;
        itemsInBus.RemoveWhere(item => item == null);
        foreach (Item item in itemsInBus)
        {
            // 敵が投げた Box はホストの番号を持つので、爆弾は数えない
            if (item.ItemData != null && !item.ItemData.IsBomb && GameplaySync.IsDroppedBy(item.NetId, clientId)) total += item.CurrentValue;
        }
        return total;
    }

    /// <summary>この位置が、トラックの中（トリガーの範囲。床や壁の表面も含むよう少し広め）かどうか</summary>
    public bool IsInsideTruck(Vector3 worldPoint)
    {
        const float Margin = 0.25f; // m

        if (!FindArea()) return false;

        Vector3 local = area.transform.InverseTransformPoint(worldPoint) - area.center;
        Vector3 scale = area.transform.lossyScale;
        return Mathf.Abs(local.x) <= area.size.x * 0.5f + Margin / Mathf.Max(0.001f, Mathf.Abs(scale.x))
            && Mathf.Abs(local.y) <= area.size.y * 0.5f + Margin / Mathf.Max(0.001f, Mathf.Abs(scale.y))
            && Mathf.Abs(local.z) <= area.size.z * 0.5f + Margin / Mathf.Max(0.001f, Mathf.Abs(scale.z));
    }

    /// <summary>
    /// 荷台の床の少し上の点。u は箱の x 方向、v は z 方向の割合（0〜1）
    /// </summary>
    public Vector3 CargoPoint(float u, float v)
    {
        if (!FindArea()) return transform.position + Vector3.up;

        Vector3 local = area.center + Vector3.Scale(area.size, new Vector3(u - 0.5f, 0f, v - 0.5f));
        Vector3 point = area.transform.TransformPoint(local);
        float floor = area.transform.TransformPoint(area.center - Vector3.up * (area.size.y * 0.5f)).y;
        point.y = floor + 0.3f;
        return point;
    }

    private bool FindArea()
    {
        if (area != null) return true;
        foreach (BoxCollider box in GetComponents<BoxCollider>())
        {
            if (box.isTrigger) { area = box; break; }
        }
        return area != null;
    }

    /// <summary>
    /// レベルクリア精算時にバス内の床置きスクラップをすべて消去する（装備は残す）
    /// </summary>
    public void ClearBusScrapItems()
    {
        itemsInBus.RemoveWhere(item => item == null);
        foreach (var item in itemsInBus)
        {
            if (item != null && (item.ItemData == null || !item.ItemData.IsEquipment))
            {
                Destroy(item.gameObject);
            }
        }
        itemsInBus.Clear();
    }

    private void UpdateQuotaUI()
    {
        if (mapGenerator == null)
        {
            mapGenerator = FindAnyObjectByType<MapGenerator>();
            if (mapGenerator == null) return;
        }

        if (playerController == null)
        {
            playerController = FindAnyObjectByType<PlayerController>();
        }

        int currentQuota = mapGenerator.CurrentMapQuota;
        int totalIncome = CalculateTotalIncome();

        // 残りは、借金全体の残額（ステージクリアで払ったノルマの分だけ減る。完済したら 0）
        int repaid = playerController != null && playerController.PlayerData != null ? playerController.PlayerData.TotalRepaidDebt : 0;
        int remaining = Mathf.Max(0, mapGenerator.TotalDebt - repaid);

        // 文字の大きさは変えない。レベルは中央にそろえ、4桁からは左右が切れる（切るのは材質の範囲指定）
        if (levelText != null)
            levelText.text = mapGenerator.CurrentStageLevel.ToString();

        if (quotaText != null)
            quotaText.text = PlayerUIController.FormatMoney(currentQuota);

        if (incomeText != null)
            incomeText.text = PlayerUIController.FormatMoney(totalIncome);

        if (remainingText != null)
            remainingText.text = PlayerUIController.FormatMoney(remaining);
    }

    public int CalculateTotalIncome()
    {
        int total = GetBusScrapTotalValue();

        if (isPlayerInBus && playerController != null)
        {
            total += playerController.PlayerMoney;
            total += playerController.GetInventoryValue();
        }

        return total;
    }
}