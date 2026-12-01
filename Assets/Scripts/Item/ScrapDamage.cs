using UnityEngine;

/// <summary>
/// スクラップ（爆弾以外）の傷み。REPO と同じように、投げたかどうかに関係なく、
/// ・何かに勢いよくぶつかる（落ちる・壁に当たる・吹き飛ばされる・何かをぶつけられる）と、金額が減る
/// ・爆発に巻き込まれると、金額が減る
/// ・0 になったら壊れる。トラックの中では傷まない（チュートリアルでも傷まない）。敵が落とした物は、少しの間は傷まない
/// Item が自分に付ける。数値は PlayerController のインスペクターの「Throw Impact」。
///
/// マルチプレイ：同じ物の傷みは、受け持つ1台だけが決めて全員へ伝える。
/// 誰かが落とした（投げた）物は、落とした人。マップに置かれた物と、落とした人が抜けた物は、ホスト。
/// </summary>
public class ScrapDamage : MonoBehaviour
{
    private const float ArmRestSeconds = 0.3f;     // マップに置かれた物は、最初に落ち着くまで傷まない
    private const float ArmMaxSeconds = 3f;        // 落ち着かなくても、この時間で傷むようになる
    private const float RestSpeedSqr = 0.04f;
    private const float OwnBodyGraceSeconds = 0.6f; // 出した直後に、本人の体に当たっても傷まない

    private static PlayerController cachedPlayer;
    private static DisplayTextManager cachedTruck;

    private Item item;
    private Rigidbody body;
    private float bornTime;
    private float restTime;
    private bool armed;
    private float lastLossTime = -10f;

    public static void Attach(GameObject itemObject)
    {
        if (itemObject.GetComponent<ScrapDamage>() == null) itemObject.AddComponent<ScrapDamage>();
    }

    private void Start()
    {
        item = GetComponent<Item>();
        body = GetComponent<Rigidbody>();
        bornTime = Time.time;
        // 持ち物から出した物（ID が無いか、落とした物の ID）は、すぐ傷む。
        // マップに置かれた物は、落ち着いてから（落ちてきた最初の着地では傷まない）
        armed = item == null || item.NetId == 0 || GameplaySync.IsDropId(item.NetId);
    }

    private void Update()
    {
        if (armed) return;
        bool resting = body == null || body.linearVelocity.sqrMagnitude < RestSpeedSqr;
        restTime = resting ? restTime + Time.deltaTime : 0f;
        if (restTime >= ArmRestSeconds || Time.time - bornTime >= ArmMaxSeconds) armed = true;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!armed) return;
        ThrowImpactSettings settings = Settings();
        if (settings == null) return;

        // ぶつかった面に向かう速さだけを見る（床を滑っているだけでは傷まない）
        Vector3 point = transform.position;
        float speed = collision.relativeVelocity.magnitude;
        if (collision.contactCount > 0)
        {
            ContactPoint contact = collision.GetContact(0);
            point = contact.point;
            speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, contact.normal));
        }
        if (speed < settings.minImpactSpeed) return;
        if (Time.time - bornTime < OwnBodyGraceSeconds && collision.collider.GetComponentInParent<PlayerController>() != null) return;

        float strength = Mathf.InverseLerp(settings.minImpactSpeed, settings.fullImpactSpeed, speed);
        long dropper = item != null ? GameplaySync.DropperSeat(item.NetId) : -1;
        Damage(Mathf.Lerp(settings.minLossRate, settings.maxLossRate, strength), point, dropper);
    }

    /// <summary>爆発の範囲内にあるスクラップを傷ませる（爆心に近いほど大きく）。どのPCでも呼んでよい（受け持つ物だけ処理する）</summary>
    /// <param name="ownerId">爆発させたプレイヤーの席番号（敵の物は -1）。壊した金額の記録に使う</param>
    public static void Explode(Vector3 position, float radius, long ownerId)
    {
        ThrowImpactSettings settings = Settings();
        int layer = LayerMask.NameToLayer("Items");
        if (settings == null || layer < 0) return;

        System.Collections.Generic.HashSet<ScrapDamage> done = new System.Collections.Generic.HashSet<ScrapDamage>();
        foreach (Collider col in Physics.OverlapSphere(position, radius, 1 << layer, QueryTriggerInteraction.Ignore))
        {
            ScrapDamage scrap = col.GetComponentInParent<ScrapDamage>();
            if (scrap == null || !done.Add(scrap)) continue;

            float distance = Vector3.Distance(position, col.bounds.center);
            float closeness = 1f - Mathf.Clamp01(distance / radius);
            scrap.lastLossTime = -10f; // 爆発は、直前にぶつかっていても効く
            scrap.Damage(Mathf.Lerp(settings.explosionMinLossRate, settings.explosionMaxLossRate, closeness),
                col.bounds.center, ownerId);
        }
    }

    /// <summary>基準の価格に対する割合（壊れやすさを掛ける）だけ、金額を減らす</summary>
    private void Damage(float rate, Vector3 point, long creditSeat)
    {
        if (item == null) item = GetComponent<Item>();
        if (item == null || item.ItemData == null || item.ItemData.IsBomb || item.ItemData.Fragility <= 0f) return;
        if (item.IsInvincible) return; // 敵が落とした直後は、ぶつかりも爆発も効かない
        ThrowImpactSettings settings = Settings();
        if (settings == null || Time.time - lastLossTime < settings.lossInterval) return;
        if (TutorialMode.IsActive || !GameplaySync.OwnsItemDamage(item.NetId)) return;
        if (IsInTruck(point)) return; // トラックの中では、傷まない

        int current = item.CurrentValue;
        if (current <= 0) return;

        int loss = Mathf.Max(1, Mathf.RoundToInt(item.BaseValue * rate * item.ItemData.Fragility));
        int next = Mathf.Max(0, current - loss);

        lastLossTime = Time.time;
        // 「壊した金額」は、爆発させた人か、最後に落とした（投げた）人の記録に数える
        if (creditSeat >= 0 && creditSeat == GameplaySync.LocalSeat) StageRecords.AddBroken(current - next);
        GameplaySync.NotifyItemValue(item, next, creditSeat);
        item.ApplyDamagedValue(next);
    }

    private bool IsInTruck(Vector3 point)
    {
        if (cachedTruck == null) cachedTruck = FindAnyObjectByType<DisplayTextManager>();
        return cachedTruck != null && (cachedTruck.IsInsideTruck(point) || cachedTruck.IsInsideTruck(transform.position));
    }

    private static ThrowImpactSettings Settings()
    {
        if (cachedPlayer == null) cachedPlayer = FindAnyObjectByType<PlayerController>();
        return cachedPlayer != null ? cachedPlayer.ThrowImpact : null;
    }
}
