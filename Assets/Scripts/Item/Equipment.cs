using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 病院のショップで買う道具（装備）の決まり。装備は売れず（金額 0）、傷まず、なくならない：
/// ・出発の精算でも消えない。次の場所へはトラックに積まれて運ばれる（外に置き忘れた物も、トラックへ戻る）
/// ・穴やマップの外へ落ちたら、トラックへ戻る
/// ・セーブには、持っている物（本人ごと）と、トラックに積んである物を残す。銃と弾は「アセット名#弾の数」の形
/// </summary>
public static class Equipment
{
    // 続きから始めたときに、トラックへ出し直す物の ID（マップのスクラップ・落とした物の ID と重ならない範囲。全員が同じ番号になる）
    private const int RestoredIdBase = 950000000;

    // 荷台に置く位置（トラックの中を表す箱に対する割合。0.5 が中央）
    private const int CargoColumns = 4;
    private static readonly Vector2 CargoFrom = new Vector2(0.55f, 0.2f);
    private static readonly Vector2 CargoTo = new Vector2(0.85f, 0.8f);

    /// <summary>マップを作り直す間、覚えておく物</summary>
    public struct Packed
    {
        public Item item;
        public bool inTruck;          // 荷台にあった（同じ場所へ置き直す）
        public Vector3 localPosition; // トラックから見た位置と向き
        public Quaternion localRotation;
    }

    /// <summary>地面にある装備（人の手にある見た目は、アバターの子になっているので数えない）。ID の順（全員の画面で同じ順）</summary>
    private static List<Item> Loose()
    {
        List<Item> found = new List<Item>();
        foreach (Item item in Object.FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (item.transform.parent == null && item.ItemData != null && item.ItemData.IsEquipment) found.Add(item);
        }
        found.Sort((a, b) => a.NetId != b.NetId ? a.NetId.CompareTo(b.NetId) : string.CompareOrdinal(a.ItemData.name, b.ItemData.name));
        return found;
    }

    /// <summary>マップを作り直す前：地面にある装備を覚えて、いったん隠す</summary>
    public static List<Packed> Pack()
    {
        DisplayTextManager truck = Object.FindAnyObjectByType<DisplayTextManager>();
        List<Packed> packed = new List<Packed>();
        foreach (Item item in Loose())
        {
            Packed entry = new Packed { item = item, inTruck = truck != null && truck.IsInsideTruck(item.transform.position) };
            if (entry.inTruck)
            {
                entry.localPosition = truck.transform.InverseTransformPoint(item.transform.position);
                entry.localRotation = Quaternion.Inverse(truck.transform.rotation) * item.transform.rotation;
            }
            Quiet(item);
            item.gameObject.SetActive(false);
            packed.Add(entry);
        }
        return packed;
    }

    /// <summary>マップを作り直した後：覚えた装備を、新しいトラックに置き直す</summary>
    public static void Unpack(List<Packed> packed)
    {
        if (packed == null || packed.Count == 0) return;

        DisplayTextManager truck = Object.FindAnyObjectByType<DisplayTextManager>();
        int slot = 0;
        foreach (Packed entry in packed)
        {
            if (entry.item == null) continue;
            entry.item.gameObject.SetActive(true);
            if (truck == null) continue;

            if (entry.inTruck)
                Place(entry.item, truck.transform.TransformPoint(entry.localPosition) + Vector3.up * 0.03f, truck.transform.rotation * entry.localRotation);
            else
                Place(entry.item, CargoPoint(truck, slot++), truck.transform.rotation);
        }
        Physics.SyncTransforms();
    }

    /// <summary>落ちた装備をトラックへ戻す。トラックが無いときは false</summary>
    public static bool ReturnToTruck(Item item)
    {
        DisplayTextManager truck = Object.FindAnyObjectByType<DisplayTextManager>();
        if (truck == null) return false;

        Quiet(item);
        Place(item, CargoPoint(truck, Mathf.Abs(item.NetId) % (CargoColumns * 2)), truck.transform.rotation);
        return true;
    }

    private const char ChargeMark = '#';

    /// <summary>セーブに書く形（弾を持つ物は、弾の数も）</summary>
    public static string Encode(ItemDataAsset data, int charge) =>
        data.Capacity > 0 ? data.name + ChargeMark + charge.ToString(System.Globalization.CultureInfo.InvariantCulture) : data.name;

    /// <summary>セーブの形を読む。弾の数がなければ -1（新しい物の数）。装備でなければ null</summary>
    public static ItemDataAsset Decode(string text, out int charge)
    {
        charge = -1;
        if (string.IsNullOrEmpty(text)) return null;
        string[] parts = text.Split(ChargeMark);
        if (parts.Length > 1 && int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value))
            charge = value;
        ItemDataAsset data = GameplaySync.ResolveItemData(parts[0]);
        return data != null && data.IsEquipment ? data : null;
    }

    /// <summary>トラックに積んである装備（セーブ用）</summary>
    public static List<string> NamesInTruck()
    {
        DisplayTextManager truck = Object.FindAnyObjectByType<DisplayTextManager>();
        List<string> names = new List<string>();
        if (truck == null) return names;

        foreach (Item item in Loose())
        {
            if (truck.IsInsideTruck(item.transform.position)) names.Add(Encode(item.ItemData, item.Charge));
        }
        return names;
    }

    /// <summary>続きから始めたとき：セーブにあった装備を、トラックに出す</summary>
    public static void Restore(IList<string> names)
    {
        DisplayTextManager truck = Object.FindAnyObjectByType<DisplayTextManager>();
        if (truck == null || names == null) return;

        for (int i = 0; i < names.Count; i++)
        {
            ItemDataAsset data = Decode(names[i], out int charge);
            if (data == null) continue;
            Spawn(data, CargoPoint(truck, i), truck.transform.rotation, RestoredIdBase + i, charge);
        }
    }

    /// <summary>装備を地面に出す</summary>
    public static Item Spawn(ItemDataAsset data, Vector3 position, Quaternion rotation, int netId, int charge = -1)
    {
        if (data == null || data.ItemPrefab == null) return null;

        GameObject obj = Object.Instantiate(data.ItemPrefab, position, rotation);
        obj.layer = LayerMask.NameToLayer("Items");
        Item item = obj.GetComponent<Item>();
        if (item == null) item = obj.AddComponent<Item>();
        item.SetItemData(data);
        item.NetId = netId;
        item.SetCharge(charge);
        return item;
    }

    /// <summary>持ち物のうち、装備だけをセーブの形にする（枠の順のまま。ほかは空文字）</summary>
    /// <param name="charge">その枠の弾の数</param>
    public static string[] FilterNames(string[] inventory, System.Func<int, int> charge)
    {
        string[] result = { "", "", "" };
        for (int i = 0; inventory != null && i < inventory.Length && i < result.Length; i++)
        {
            ItemDataAsset data = GameplaySync.ResolveItemData(inventory[i]);
            if (data != null && data.IsEquipment) result[i] = Encode(data, charge(i));
        }
        return result;
    }

    private static Vector3 CargoPoint(DisplayTextManager truck, int slot)
    {
        int column = slot % CargoColumns;
        int row = slot / CargoColumns % 3;
        int layer = slot / (CargoColumns * 3);
        float u = Mathf.Lerp(CargoFrom.x, CargoTo.x, row / 2f);
        float v = Mathf.Lerp(CargoFrom.y, CargoTo.y, column / (float)(CargoColumns - 1));
        return truck.CargoPoint(u, v) + Vector3.up * (layer * 0.4f);
    }

    // 鳴っているラジオや、位置を合わせる処理を止める
    private static void Quiet(Item item)
    {
        foreach (ThrownRadio radio in item.GetComponents<ThrownRadio>()) radio.Stop();
        RemoteItemFollower follower = item.GetComponent<RemoteItemFollower>();
        if (follower != null) Object.Destroy(follower);
        DroppedItemSettler settler = item.GetComponent<DroppedItemSettler>();
        if (settler != null) Object.Destroy(settler);
        ScrapThrowImpact impact = item.GetComponent<ScrapThrowImpact>();
        if (impact != null) Object.Destroy(impact);
    }

    private static void Place(Item item, Vector3 position, Quaternion rotation)
    {
        item.transform.SetPositionAndRotation(position, rotation);
        Rigidbody body = item.GetComponent<Rigidbody>();
        if (body == null) return;
        body.position = position;
        body.rotation = rotation;
        if (!body.isKinematic)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
    }
}
