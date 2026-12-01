using UnityEngine;

/// <summary>
/// 自分の画面に見える、手に持ったショットガン。カメラの子としてシーンに置く（作るのは Editor の GunBuilder）。
/// 撃つと跳ね、弾を込める間は銃身を折り、壁が近いと手前へ引く。観戦中は、見ている相手が銃を持っていれば出す。
/// </summary>
public class ShotgunView : MonoBehaviour
{
    [SerializeField, Tooltip("銃の見た目（持っていない間は隠す）")] private GameObject model;
    [SerializeField, Tooltip("折れる銃身")] private Transform barrels;
    [SerializeField, Tooltip("銃口の位置")] private Transform muzzle;

    [Header("動き")]
    [SerializeField, Tooltip("撃ったとき、手前へ下がる距離（m）")] private float recoilBack = 0.09f;
    [SerializeField, Tooltip("撃ったとき、銃口が上がる角度（度）")] private float recoilUp = 14f;
    [SerializeField, Tooltip("弾を込めるときに銃身を折る角度（度）")] private float openAngle = 38f;
    [SerializeField, Tooltip("この距離（m）より近くに壁があると、銃を手前へ引く")] private float wallDistance = 1.15f;

    private PlayerController player;
    private PlayerMovement movement;
    private PlayerGun gun;
    private Vector3 restPosition;
    private Quaternion restRotation, barrelRest;
    private float recoil;
    private float pulled;
    private float opened;

    /// <summary>撃った弾の光が出る場所</summary>
    public Vector3 MuzzlePosition => muzzle != null ? muzzle.position : transform.position + transform.forward * 0.6f;
    public bool IsShown => model != null && model.activeSelf;

    public void Recoil()
    {
        recoil = 1f;
    }

    private void Awake()
    {
        restPosition = transform.localPosition;
        restRotation = transform.localRotation;
        if (barrels != null) barrelRest = barrels.localRotation;
        if (model != null) model.SetActive(false);
    }

    private void LateUpdate()
    {
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;
            movement = player.GetComponent<PlayerMovement>();
        }
        if (gun == null) gun = player.GetComponent<PlayerGun>();

        bool show = ShouldShow();
        if (model != null && model.activeSelf != show) model.SetActive(show);
        if (!show)
        {
            recoil = opened = pulled = 0f;
            return;
        }

        recoil = Mathf.MoveTowards(recoil, 0f, Time.deltaTime * 4.5f);
        float kick = recoil * recoil;

        // 込めている間：銃を少し起こして、銃身を折り、戻す
        float progress = gun != null && !player.IsSpectating ? gun.ReloadProgress : 0f;
        float want = progress > 0f ? Mathf.Clamp01(Mathf.Min(progress / 0.25f, (1f - progress) / 0.2f)) : 0f;
        opened = Mathf.MoveTowards(opened, want, Time.deltaTime * 6f);

        // 壁にめり込まないように、手前へ引く
        Transform eye = transform.parent != null ? transform.parent : transform;
        float near = 0f;
        if (Physics.Raycast(eye.position, eye.forward, out RaycastHit hit, wallDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
            !hit.collider.transform.IsChildOf(player.transform))
            near = 1f - Mathf.Clamp01((hit.distance - 0.35f) / Mathf.Max(0.05f, wallDistance - 0.35f));
        pulled = Mathf.MoveTowards(pulled, near, Time.deltaTime * 5f);

        Vector3 position = restPosition + new Vector3(-0.04f * opened, 0.03f * opened - 0.1f * pulled, -recoilBack * kick - 0.16f * pulled);
        transform.localPosition = position;
        transform.localRotation = Quaternion.Euler(-recoilUp * kick - 8f * opened + 28f * pulled, -14f * opened - 20f * pulled, 18f * opened) * restRotation;
        if (barrels != null)
        {
            Vector3 axis = barrels.parent.InverseTransformDirection(transform.right);
            barrels.localRotation = Quaternion.AngleAxis(openAngle * opened, axis) * barrelRest;
        }
    }

    private bool ShouldShow()
    {
        long target = RemotePlayerSync.SpectatedClientId;
        if (MapScreen.IsOpen) return false; // 地図の端末を持っている
        if (player.IsSpectating)
        {
            return target >= 0 && RemotePlayerSync.Instance != null &&
                   RemotePlayerSync.Instance.TryGetStatus((ulong)target, out RemotePlayerSync.PlayerStatus status) &&
                   status.panelSlot == 0 && IsGun(GameplaySync.ResolveItemData(status.Held));
        }
        if (player.IsDown || movement == null || movement.IsPanelView || movement.IsControlLocked || movement.IsStunned || WorldScreen.IsOpen) return false;
        int slot = player.SelectedSlotIndex;
        return player.Inventory != null && slot >= 0 && slot < player.Inventory.Length && IsGun(player.Inventory[slot]);
    }

    private static bool IsGun(ItemDataAsset item) => item != null && item.IsGun;
}
