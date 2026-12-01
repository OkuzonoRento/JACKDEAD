using UnityEngine;

/// <summary>
/// 実行中に色を決める図形（他のプレイヤーのカプセルなど）に付ける材質。
/// CreatePrimitive が付ける標準の材質は、ビルドしたゲームでは描けず、マゼンタ（紫がかったピンク）になる。
/// そのため、Resources/Materials に置いた URP の材質を使う（Resources にあるので、必ずビルドに入る）。
/// </summary>
public static class RuntimeMaterials
{
    private const string LitPath = "Materials/RuntimeLit";

    private static Material lit;

    /// <summary>周りの明かりを受ける材質を付けて、色を決める</summary>
    public static void ApplyLit(Renderer target, Color color)
    {
        if (target == null) return;
        if (lit == null) lit = Resources.Load<Material>(LitPath);
        if (lit == null)
        {
            Debug.LogWarning($"[材質] Resources/{LitPath} がありません。");
            return;
        }

        target.sharedMaterial = lit;
        target.material.color = color; // この 1 個だけの複製に、色を付ける
    }
}
