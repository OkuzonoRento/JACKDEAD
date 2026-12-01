using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵に攻撃が当たった手応えと、倒れ方（REPO 風。数字や体力バーは出さない）。
/// ・当たった瞬間：体が赤く光り、当たった向きにのけぞって、破片が飛び、鈍い音とうめき声がする
/// ・倒れるとき：当たった向きに崩れ落ちて、少しはねてから、弾けて消える
/// 見た目と音だけで、体力の計算は EnemyBrain が行う。マルチプレイでは、全員の画面で同じように再生する。
/// 敵のプレハブに付いている（無ければ EnemyBrain が付ける）。破片は、ゲームシーンの「WorldEffects/HitBursts」。
/// </summary>
public class EnemyHitReaction : MonoBehaviour
{
    [Header("当たった瞬間の赤い光")]
    [SerializeField, Tooltip("光っている間の色（1 を超えると明るくなる）")]
    private Color flashColor = new Color(2.6f, 0.28f, 0.22f, 1f);
    [SerializeField, Min(0f), Tooltip("真っ赤なままの時間（秒）")] private float flashHold = 0.09f;
    [SerializeField, Min(0.01f), Tooltip("元の色に戻る時間（秒）")] private float flashFade = 0.28f;

    [Header("のけぞり")]
    [SerializeField, Tooltip("背骨が反る角度（度）")] private float flinchAngle = 32f;
    [SerializeField, Tooltip("頭が反る角度（度）")] private float headAngle = 24f;
    [SerializeField, Min(0.1f)] private float flinchSeconds = 0.55f;

    [Header("倒れ方")]
    [SerializeField, Min(0.1f), Tooltip("倒れきるまでの時間（秒）")] private float fallSeconds = 0.6f;
    [SerializeField, Tooltip("倒れる角度（度）")] private float fallAngle = 86f;
    [SerializeField, Min(0f), Tooltip("倒れ始めてから、弾けて消えるまでの時間（秒）")] private float burstAfter = 1.2f;
    [SerializeField, Tooltip("倒れたとき、体が床に埋まらないように持ち上げる高さ（m）")] private float lyingHeight = 0.35f;

    private const float PeakSeconds = 0.07f; // のけぞりが最大になるまで

    private class Bone
    {
        public Transform transform;
        public Quaternion before, written;
        public bool applied;
    }

    private readonly List<Material> materials = new List<Material>();
    private readonly List<Color> homeColors = new List<Color>();
    private bool materialsReady;
    private Bone spine, head;
    private float hitAge = -1f;
    private Vector3 flinchAxis = Vector3.right;
    private Vector3 lastPush = Vector3.back;
    private bool dying;

    /// <summary>最後に当たった場所（倒れる向きに使う）</summary>
    public Vector3 LastHitPoint { get; private set; }

    private void Awake()
    {
        LastHitPoint = transform.position + Vector3.up + transform.forward;
        Animator animator = GetComponentInChildren<Animator>();
        if (animator == null || !animator.isHuman) return;
        spine = MakeBone(animator.GetBoneTransform(HumanBodyBones.Spine));
        head = MakeBone(animator.GetBoneTransform(HumanBodyBones.Head));
    }

    private static Bone MakeBone(Transform t) => t != null ? new Bone { transform = t } : null;

    /// <summary>攻撃が当たった</summary>
    public void Hit(Vector3 point)
    {
        if (dying) return;

        LastHitPoint = point;
        lastPush = PushDirection(point);
        flinchAxis = Vector3.Cross(Vector3.up, lastPush);
        hitAge = 0f;

        HitBurstEffect.Play(point, -lastPush, false);
        GameAudio.PlayAt(GameSound.ImpactWood, point, 1f, Random.Range(0.68f, 0.8f), 32f);
        GameAudio.PlayAt(GameSound.EnemyGrunt, Mouth, 1f, Random.Range(1.22f, 1.38f), 32f);
    }

    /// <summary>倒れた：崩れ落ちて、弾けて消える（終わると、この敵は消える）</summary>
    public void Die(Vector3 from)
    {
        if (dying) return;
        dying = true;
        lastPush = PushDirection(from);
        StartCoroutine(Fall());
    }

    private Vector3 Mouth => transform.position + Vector3.up * 1.6f;

    /// <summary>当たった所から、体の中心へ向かう向き（水平）。体が押される向き</summary>
    private Vector3 PushDirection(Vector3 point)
    {
        Vector3 push = transform.position - point;
        push.y = 0f;
        return push.sqrMagnitude > 0.001f ? push.normalized : -transform.forward;
    }

    private IEnumerator Fall()
    {
        GameAudio.PlayAt(GameSound.EnemyGrunt, Mouth, 1f, 0.62f, 40f);

        Quaternion standing = transform.rotation;
        Vector3 feet = transform.position;
        Vector3 axis = Vector3.Cross(Vector3.up, lastPush);

        // だんだん速く倒れる
        for (float t = 0f; t < fallSeconds; t += Time.deltaTime)
        {
            float k = Mathf.Pow(t / fallSeconds, 2.2f);
            transform.SetPositionAndRotation(feet + Vector3.up * (lyingHeight * k), Quaternion.AngleAxis(fallAngle * k, axis) * standing);
            yield return null;
        }
        GameAudio.PlayAt(GameSound.ImpactWood, feet, 1f, 0.5f, 36f);

        // 床で一度はねる
        const float BounceSeconds = 0.25f;
        for (float t = 0f; t < BounceSeconds; t += Time.deltaTime)
        {
            float lift = Mathf.Sin(t / BounceSeconds * Mathf.PI);
            transform.SetPositionAndRotation(feet + Vector3.up * (lyingHeight + 0.08f * lift),
                Quaternion.AngleAxis(fallAngle - 8f * lift, axis) * standing);
            yield return null;
        }
        transform.SetPositionAndRotation(feet + Vector3.up * lyingHeight, Quaternion.AngleAxis(fallAngle, axis) * standing);

        // 点滅してから、弾ける
        float rest = Mathf.Max(0f, burstAfter - fallSeconds - BounceSeconds);
        for (float t = 0f; t < rest; t += Time.deltaTime)
        {
            Tint(Mathf.Repeat(t * Mathf.Lerp(5f, 14f, t / rest), 1f) < 0.5f ? 1f : 0.15f);
            yield return null;
        }

        Vector3 center = transform.position + transform.up * 0.95f;
        HitBurstEffect.Play(center, Vector3.up, true);
        GameAudio.PlayAt(GameSound.Explosion, center, 0.45f, 1.65f, 40f);
        GameAudio.PlayAt(GameSound.Bells, center, 1f, 0.72f, 40f);
        Destroy(gameObject);
    }

    private void Update()
    {
        if (hitAge < 0f) return;

        hitAge += Time.deltaTime;
        if (!dying) Tint(1f - Mathf.Clamp01((hitAge - flashHold) / flashFade));
        if (hitAge >= Mathf.Max(flashHold + flashFade, flinchSeconds))
        {
            hitAge = -1f;
            if (!dying) Tint(0f);
        }
    }

    // のけぞりは、アニメーションが骨を動かした後に重ねる
    private void LateUpdate()
    {
        float weight = 0f;
        if (hitAge >= 0f && !dying)
        {
            float after = hitAge - PeakSeconds;
            weight = after < 0f ? hitAge / PeakSeconds : Mathf.Exp(-after * 7f) * Mathf.Cos(after * 13f);
        }
        Bend(spine, flinchAngle * weight);
        Bend(head, headAngle * weight);
    }

    private void Bend(Bone bone, float angle)
    {
        if (bone == null || bone.transform == null) return;
        // 誰も書き換えていなければ（アニメーションが止まっているとき）、前に足した分を戻してから足し直す
        if (bone.applied && bone.transform.localRotation == bone.written) bone.transform.localRotation = bone.before;
        bone.applied = false;
        if (Mathf.Abs(angle) < 0.01f) return;

        bone.before = bone.transform.localRotation;
        bone.transform.rotation = Quaternion.AngleAxis(angle, flinchAxis) * bone.transform.rotation;
        bone.written = bone.transform.localRotation;
        bone.applied = true;
    }

    /// <summary>体の色を、赤い光の色へ寄せる（0 = 元の色）</summary>
    private void Tint(float amount)
    {
        if (!materialsReady)
        {
            materialsReady = true;
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue;
                foreach (Material material in r.materials) // この敵だけの複製にする
                {
                    materials.Add(material);
                    homeColors.Add(material.HasProperty("_BaseColor") || material.HasProperty("_Color") ? material.color : Color.white);
                }
            }
        }
        for (int i = 0; i < materials.Count; i++)
        {
            if (materials[i] != null) materials[i].color = Color.Lerp(homeColors[i], flashColor, amount);
        }
    }

    private void OnDestroy()
    {
        foreach (Material material in materials)
        {
            if (material != null) Destroy(material);
        }
    }
}
