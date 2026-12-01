using UnityEngine;

/// <summary>
/// 敵に当たったとき・敵が弾けたときの、破片と閃光。
/// 部品はゲームシーンの「WorldEffects/HitBursts」に置いてあり（破片の色・大きさ・速さは、その中の ParticleSystem で直せる）、
/// 使っていない物を借りて表示する。全部使っているときは、いちばん古い物を使い回す。
/// </summary>
public class HitBurstEffect : MonoBehaviour
{
    private const float LifeSeconds = 1.3f;
    private const float FlashSeconds = 0.18f;

    public ParticleSystem shards;
    public ParticleSystem spark;
    public Light flash;

    [Header("当たったとき")]
    [Min(0)] public int hitShards = 34;
    [Min(0f)] public float hitSparkSize = 0.85f;
    [Min(0f)] public float hitLight = 5f;
    [Header("弾けて消えるとき")]
    [Min(0)] public int burstShards = 120;
    [Min(0f)] public float burstSparkSize = 2f;
    [Min(0f)] public float burstLight = 9f;

    private float elapsed;
    private float peak;

    /// <param name="toward">破片が主に飛ぶ向き</param>
    /// <param name="big">敵が弾けて消えるとき</param>
    public static void Play(Vector3 position, Vector3 toward, bool big)
    {
        HitBurstEffect effect = null;
        foreach (HitBurstEffect candidate in FindObjectsByType<HitBurstEffect>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!candidate.gameObject.activeSelf) { effect = candidate; break; }
            if (effect == null || candidate.elapsed > effect.elapsed) effect = candidate;
        }
        if (effect == null) return;
        effect.Show(position, toward, big);
    }

    private void Show(Vector3 position, Vector3 toward, bool big)
    {
        elapsed = 0f;
        peak = big ? burstLight : hitLight;
        transform.SetPositionAndRotation(position, Quaternion.LookRotation((toward.normalized + Vector3.up * 0.35f).normalized));
        gameObject.SetActive(true);

        if (shards != null)
        {
            shards.Clear();
            ParticleSystem.ShapeModule shape = shards.shape;
            shape.angle = big ? 85f : 55f; // 弾けるときは、広く飛び散る
            shards.Play();
            shards.Emit(big ? burstShards : hitShards);
        }
        if (spark != null)
        {
            spark.Clear();
            spark.Play();
            ParticleSystem.EmitParams one = new ParticleSystem.EmitParams { startSize = big ? burstSparkSize : hitSparkSize };
            spark.Emit(one, 1);
        }
        if (flash != null) flash.intensity = peak;
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        if (flash != null) flash.intensity = peak * (1f - Mathf.Clamp01(elapsed / FlashSeconds));
        if (elapsed >= LifeSeconds) gameObject.SetActive(false);
    }
}
