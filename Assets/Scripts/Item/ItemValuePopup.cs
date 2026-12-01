using TMPro;
using UnityEngine;

/// <summary>
/// 金額が減ったことを、その場に「-$123」と浮かべて見せる。少し上へ昇りながら消える。
/// 部品はゲームシーンの「WorldEffects/ValuePopups」に置いてあり（文字の大きさと色はそこで直せる）、
/// 使っていない物を借りて表示する。全部使っているときは、いちばん古い物を使い回す。
/// </summary>
public class ItemValuePopup : MonoBehaviour
{
    private const float Duration = 1.2f;
    private const float RiseHeight = 0.6f;
    private const float StartHeight = 0.35f;

    public TextMeshPro label;

    private Vector3 origin;
    private float elapsed;

    public static void Spawn(Vector3 position, int loss)
    {
        ItemValuePopup popup = null;
        foreach (ItemValuePopup candidate in FindObjectsByType<ItemValuePopup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!candidate.gameObject.activeSelf) { popup = candidate; break; }
            if (popup == null || candidate.elapsed > popup.elapsed) popup = candidate;
        }
        if (popup == null || popup.label == null) return;

        popup.origin = position + Vector3.up * StartHeight;
        popup.elapsed = 0f;
        popup.transform.position = popup.origin;
        popup.label.text = $"-${loss:N0}";
        popup.SetAlpha(1f);
        popup.gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / Duration);
        transform.position = origin + Vector3.up * (RiseHeight * t);

        Camera cam = Camera.main;
        if (cam != null) transform.rotation = cam.transform.rotation;

        SetAlpha(1f - t * t);

        if (t >= 1f) gameObject.SetActive(false);
    }

    private void SetAlpha(float alpha)
    {
        Color c = label.color;
        c.a = alpha;
        label.color = c;
    }
}
