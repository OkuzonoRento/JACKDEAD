using TMPro;
using UnityEngine;

/// <summary>
/// 台に貼った倍率の札。台の倍率に合わせて、数字と色が変わる。
/// 部品はスロットのプレハブの子「Skin」に置いてある（作成: メニュー JackDead/Slot/台の見た目を貼り直す）。
/// </summary>
public class SlotRateSticker : MonoBehaviour
{
    [SerializeField] private Renderer[] plates;
    [SerializeField] private TMP_Text[] numbers;
    [SerializeField, Range(0f, 1f), Tooltip("暗い所でも読めるように、札を自分で光らせる強さ")]
    private float glow = 0.18f;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private MaterialPropertyBlock block;

    public void Show(float multiplier, Color color)
    {
        if (block == null) block = new MaterialPropertyBlock();
        block.SetColor(BaseColorId, color);
        block.SetColor(EmissionColorId, color * glow);

        if (plates != null)
            foreach (Renderer plate in plates)
                if (plate != null) plate.SetPropertyBlock(block);

        if (numbers != null)
            foreach (TMP_Text number in numbers)
                if (number != null) number.text = $"×{multiplier:0.#}";
    }
}
