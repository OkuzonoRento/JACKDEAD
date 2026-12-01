using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 自分の体と、仲間・敵の体が重ならないようにする。
/// 仲間や敵の体は位置を直接書き換えて動かすので、物理にまかせると、重なった自分が壁や床の向こうへ押し出される。
/// そこで、これらとの物理の当たりは切り、重なった分は CharacterController.Move で横へ押し戻す（Move は壁で止まるので、抜けない）。
/// 投げた物や爆弾の箱と、仲間・敵との当たりは、そのまま。PlayerMovement が自分の体に付ける。
/// </summary>
[DefaultExecutionOrder(-600)] // 移動（PlayerMovement）より先に、物理の当たりを切っておく
public class CharacterSeparation : MonoBehaviour
{
    private const float PushSpeed = 14f; // 押し戻す速さの上限（m/s）。ダッシュ（10）より速くして、体を通り抜けられないようにする

    private static readonly List<Collider> others = new List<Collider>();

    private CharacterController controller;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { others.Clear(); }

    /// <summary>仲間や敵の体の当たり判定を登録する（消えたものは、自動で外れる）</summary>
    public static void Register(Collider body)
    {
        if (body != null && !others.Contains(body)) others.Add(body);
    }

    /// <summary>この当たり判定と、仲間・敵の体との物理の当たりを切る（吹き飛んで転がる体にも使う）</summary>
    public static void IgnoreBodies(Collider self)
    {
        if (self == null || !self.enabled || !self.gameObject.activeInHierarchy) return;
        for (int i = others.Count - 1; i >= 0; i--)
        {
            Collider other = others[i];
            if (other == null) others.RemoveAt(i);
            else if (other.enabled && other.gameObject.activeInHierarchy) Physics.IgnoreCollision(self, other, true);
        }
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
    }

    private void Update()
    {
        // 当たり判定を切り替えると、切った設定は戻るので、毎フレームかけ直す
        IgnoreBodies(controller);
    }

    private void LateUpdate()
    {
        if (controller == null || !controller.enabled) return; // 吹き飛んでいる間などは、何もしない

        Vector3 push = Vector3.zero;
        Bounds mine = controller.bounds;
        foreach (Collider other in others)
        {
            if (other == null || !other.enabled || !other.gameObject.activeInHierarchy) continue;

            Bounds body = other.bounds;
            if (mine.max.y < body.min.y || mine.min.y > body.max.y) continue; // 高さが重なっていない

            Vector3 away = mine.center - body.center;
            away.y = 0f;
            float overlap = controller.radius + Mathf.Max(body.extents.x, body.extents.z) - away.magnitude;
            if (overlap <= 0f) continue;

            // 真上・真下に重なったときは、後ろへ逃がす
            Vector3 direction = away.sqrMagnitude > 0.0001f ? away.normalized : -transform.forward;
            push += direction * overlap;
        }
        if (push == Vector3.zero) return;

        push.y = 0f;
        controller.Move(Vector3.ClampMagnitude(push, PushSpeed * Time.deltaTime));
    }
}
