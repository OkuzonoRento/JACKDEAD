using UnityEngine;

/// <summary>
/// 爆発の見た目（ふくらむ光の球と、まわりを照らす光）。
/// 部品はゲームシーンの「WorldEffects/Explosions」に置いてあり（球の材質と光の色はそこで直せる）、
/// 使っていない物を借りて表示する。全部使っているときは、いちばん古い物を使い回す。
/// </summary>
public class ExplosionEffect : MonoBehaviour
{
    private const float Duration = 0.4f;
    private const float StartScale = 0.5f;
    private const float StartIntensity = 8f;

    public Light flash;

    private float radius;
    private float elapsed;

    public static void Play(Vector3 position, float explosionRadius)
    {
        ExplosionEffect effect = null;
        foreach (ExplosionEffect candidate in FindObjectsByType<ExplosionEffect>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!candidate.gameObject.activeSelf) { effect = candidate; break; }
            if (effect == null || candidate.elapsed > effect.elapsed) effect = candidate;
        }
        if (effect == null) return;

        effect.radius = explosionRadius;
        effect.elapsed = 0f;
        effect.transform.position = position;
        effect.transform.localScale = Vector3.one * StartScale;
        if (effect.flash != null)
        {
            effect.flash.range = explosionRadius * 2f;
            effect.flash.intensity = StartIntensity;
        }
        effect.gameObject.SetActive(true);
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / Duration);
        float scale = Mathf.Lerp(StartScale, radius * 2f, 1f - (1f - t) * (1f - t));
        transform.localScale = Vector3.one * scale;
        if (flash != null) flash.intensity = Mathf.Lerp(StartIntensity, 0f, t);
        if (t >= 1f) gameObject.SetActive(false);
    }
}
