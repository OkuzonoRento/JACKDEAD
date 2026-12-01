using TMPro;
using UnityEngine;

/// <summary>
/// 病院のショップの自販機（1台に1品）。長押しで買うと、全員共通の所持金から払い、取り出し口から品物が出る。
/// 値段は、直前にクリアしたステージの価格倍率（治療と同じ）。品物は装備なので、売れず、なくならない。
/// 部屋に置くのは HospitalMapImporter（Assets/Editor）。
/// </summary>
public class VendingMachine : MonoBehaviour, IInteractable, IHoldFeedback
{
    [SerializeField] private ItemDataAsset item;
    [SerializeField, Tooltip("値段の文字")]
    private TMP_Text priceText;
    [SerializeField, Tooltip("品物が出る場所。前（青い矢印）が、機械の外向き")]
    private Transform outlet;
    [SerializeField, Min(0.1f), Tooltip("買うときの長押しの時間（秒）")]
    private float holdSeconds = 0.6f;
    [SerializeField, Min(0f), Tooltip("続けて買えるようになるまでの時間（秒）")]
    private float restSeconds = 1f;
    [SerializeField] private Color priceColor = new Color(1f, 0.84f, 0.27f);
    [SerializeField, Tooltip("お金が足りないのに操作したときの、値段の色")]
    private Color shortColor = new Color(1f, 0.22f, 0.18f);

    private PlayerController player;
    private float readyAt;
    private float deniedUntil;
    private int shownPrice = -1;

    public ItemDataAsset Item => item;

    public int Price => item != null && HospitalRules.Instance != null ? HospitalRules.Instance.ShopPrice(item) : 0;

    private PlayerController Player
    {
        get
        {
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            return player;
        }
    }

    private void Update()
    {
        if (priceText == null) return;

        int price = Price;
        if (price != shownPrice)
        {
            shownPrice = price;
            priceText.text = PlayerUIController.FormatMoney(price);
        }
        priceText.color = Time.time < deniedUntil ? shortColor : priceColor;
    }

    public string GetInteractPrompt() => item != null ? $"{item.ItemName}  {PlayerUIController.FormatMoney(Price)}" : "";

    public float GetHoldTime() => holdSeconds;

    public bool CanInteract()
    {
        return item != null && outlet != null && Time.time >= readyAt && Player != null && !Player.IsDown && Player.PlayerMoney >= Price;
    }

    public void OnInteract()
    {
        if (!CanInteract()) return;

        readyAt = Time.time + restSeconds;
        Player.AddMoney(-Price);
        // 少し横へ散らして、続けて買った物が重ならないようにする
        Vector3 spot = outlet.position + outlet.right * Random.Range(-0.12f, 0.12f);
        Player.SpawnWorldItem(item, spot, outlet.forward * 1.1f + Vector3.up * 0.4f);
        GameAudio.PlayAt(GameSound.Vend, outlet.position, 1f, 1f, 18f);
        Debug.Log($"[ショップ] {item.ItemName} を買いました。");
    }

    public void OnHoldProgress(float progress) { }

    public void OnHoldDenied()
    {
        if (Player != null && Player.PlayerMoney < Price) deniedUntil = Time.time + 0.7f;
    }
}
