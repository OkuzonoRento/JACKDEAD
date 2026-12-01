using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 銃（単発のショットガン）を撃つ・弾を込める。プレイヤーに付く（シーンに用意するのは Editor の GunBuilder）。
/// ・銃を選んで撃つ（左クリック）。弾が無ければ、空打ちの音
/// ・散弾を持っていれば、撃つたび（銃を選んで空のとき）に自動で1発込める。込めている間に持ち替えると中止（弾は減らない）
/// ・当たりは撃った人の PC で決める：敵はダメージ・短いスタン・後ろへ押される。味方はダメージを受けて吹き飛ぶ
/// ・銃声は遠くの敵にも聞こえる
/// </summary>
public class PlayerGun : MonoBehaviour
{
    [Header("散弾")]
    [SerializeField, Min(1), Tooltip("1発で飛ぶ粒の数")] private int pellets = 8;
    [SerializeField, Range(0f, 20f), Tooltip("粒が広がる角度（度）")] private float spreadDegrees = 5.5f;
    [SerializeField, Min(1f), Tooltip("粒が届く距離（m）")] private float range = 18f;
    [SerializeField, Min(0f), Tooltip("この距離（m）までは、威力が落ちない")] private float fullDamageRange = 4f;
    [SerializeField, Range(0f, 1f), Tooltip("届く限界の距離での威力の割合")] private float farDamageRate = 0.2f;

    [Header("敵に当たったとき（全部の粒が近くで当たった場合の値）")]
    [SerializeField, Min(0f), Tooltip("敵の体力は 100。近くで粒がほとんど当たれば、1発で倒れる")] private float enemyDamage = 120f;
    [SerializeField, Min(0f)] private float enemyStun = 1f;
    [SerializeField, Min(0f), Tooltip("後ろへ押される速さ（m/s）")] private float enemyPush = 13f;

    [Header("味方に当たったとき（全部の粒が近くで当たった場合の値）")]
    [SerializeField, Min(0f)] private float playerDamage = 50f;
    [SerializeField, Min(0f), Tooltip("吹き飛ぶ速さ（m/s）")] private float playerLaunch = 9f;

    [Header("撃つ・込める")]
    [SerializeField, Min(0f), Tooltip("撃ってから（持ち替えてから）、弾を込め始めるまでの時間（秒）")] private float reloadDelay = 0.35f;
    [SerializeField, Min(0.2f), Tooltip("弾を込める時間（秒）")] private float reloadSeconds = 1.4f;
    [SerializeField, Min(0f), Tooltip("銃声が敵に聞こえる距離（m）")] private float noiseLoudness = 30f;
    [SerializeField, Min(0f), Tooltip("撃ったとき、視点が上へ跳ねる角度（度）")] private float kickDegrees = 6f;

    private PlayerController player;
    private PlayerMovement movement;
    private PlayerInteraction interaction;
    private ShotgunView view;
    private GunEffects effects;
    private InputAction fireAction;

    private float nextClick;   // 次に空打ちの音を出せる時刻
    private float loadAt;      // この時刻から、自動で込め始める
    private int lastSlot = -1;
    private float reloadTime;
    private int reloadSlot = -1;
    private ItemDataAsset reloadGun;

    private static readonly RaycastHit[] hits = new RaycastHit[32];

    public bool IsReloading => reloadSlot >= 0;
    public float ReloadProgress => IsReloading ? Mathf.Clamp01(reloadTime / reloadSeconds) : 0f;

    private void Start()
    {
        player = GetComponent<PlayerController>();
        movement = GetComponent<PlayerMovement>();
        interaction = GetComponentInChildren<PlayerInteraction>();
        if (interaction == null) interaction = FindAnyObjectByType<PlayerInteraction>();
        InputActionMap map = player != null && player.PlayerInputActionsAsset != null ? player.PlayerInputActionsAsset.FindActionMap("Player") : null;
        fireAction = map?.FindAction("Fire");
    }

    private ItemDataAsset SelectedItem
    {
        get
        {
            int slot = player.SelectedSlotIndex;
            return player.Inventory != null && slot >= 0 && slot < player.Inventory.Length ? player.Inventory[slot] : null;
        }
    }

    /// <summary>銃を扱える状況（画面を開いている・倒れている・固定されている間は扱えない）</summary>
    private bool CanAct()
    {
        return player != null && movement != null && !PauseMenu.IsOpen && !WorldScreen.BlocksInput && !player.IsDown &&
               !player.IsInvulnerable() && !movement.IsStunned && !movement.IsControlLocked && !movement.IsPanelView;
    }

    // 選んでいる銃が空いていて、弾を持っている
    private bool NeedsLoad()
    {
        if (player == null || IsReloading) return false;
        ItemDataAsset gun = SelectedItem;
        return gun != null && gun.IsGun && player.GetHeldCharge(player.SelectedSlotIndex) < gun.Capacity && player.AmmoCount() > 0;
    }

    private void Update()
    {
        if (player == null) return;

        if (IsReloading)
        {
            UpdateReload();
            return;
        }
        if (player.SelectedSlotIndex != lastSlot)
        {
            lastSlot = player.SelectedSlotIndex;
            loadAt = Time.time + reloadDelay;
        }
        if (!CanAct()) return;

        ItemDataAsset held = SelectedItem;
        if (held == null || !held.IsGun) return;

        // 画面になっている物（人体賭博のパネル）を狙っているときの左クリックは、画面の操作。地図を見ている間は撃てない
        if (fireAction != null && fireAction.WasPressedThisFrame() && !MapScreen.IsOpen && (interaction == null || !interaction.ClickTargeted)) TryFire();
        if (Time.time >= loadAt && NeedsLoad()) StartReload();
    }

    // ───────── 撃つ ─────────

    public void TryFire()
    {
        ItemDataAsset gun = SelectedItem;
        if (gun == null || !gun.IsGun || IsReloading || !CanAct()) return;

        int slot = player.SelectedSlotIndex;
        int loaded = player.GetHeldCharge(slot);
        if (loaded <= 0)
        {
            // 弾があれば、このあと自動で込める。無ければ、空打ち
            if (player.AmmoCount() > 0 || Time.time < nextClick) return;
            nextClick = Time.time + 0.2f;
            GameAudio.Play(GameSound.DryFire, 0.8f);
            return;
        }
        loadAt = Time.time + reloadDelay;
        player.SetHeldCharge(slot, loaded - 1);
        Shoot();
    }

    private void Shoot()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 origin = cam.transform.position;
        Vector3 forward = cam.transform.forward;
        int seed = Random.Range(1, int.MaxValue);

        Dictionary<EnemyBrain, (float share, Vector3 point)> enemies = new Dictionary<EnemyBrain, (float, Vector3)>();
        Dictionary<ulong, float> friends = new Dictionary<ulong, float>();
        List<(Vector3 point, Vector3 normal)> marks = new List<(Vector3, Vector3)>();

        foreach (Vector3 direction in Spread(forward, seed))
        {
            if (!Trace(origin, direction, transform, -1, out RaycastHit hit)) continue;

            // 粒1つぶんの割合（遠いほど弱い）
            float share = Mathf.Lerp(1f, farDamageRate, Mathf.InverseLerp(fullDamageRange, range, hit.distance)) / pellets;
            EnemyBrain enemy = hit.collider.GetComponentInParent<EnemyBrain>();
            if (enemy != null)
            {
                enemies.TryGetValue(enemy, out (float share, Vector3 point) sum);
                enemies[enemy] = (sum.share + share, hit.point);
            }
            else if (RemotePlayerSync.Instance != null && RemotePlayerSync.Instance.TryGetClientId(hit.collider, out ulong friend))
            {
                friends.TryGetValue(friend, out float sum);
                friends[friend] = sum + share;
            }
            else
            {
                marks.Add((hit.point, hit.normal));
            }
        }

        Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
        foreach (KeyValuePair<EnemyBrain, (float share, Vector3 point)> target in enemies)
        {
            GameplaySync.HitEnemy(target.Key, enemyDamage * target.Value.share, enemyStun, target.Value.point,
                flat * (enemyPush * Mathf.Clamp01(target.Value.share + 0.2f)));
        }
        foreach (KeyValuePair<ulong, float> friend in friends)
        {
            float strength = Mathf.Clamp01(friend.Value);
            Vector3 launch = flat * (playerLaunch * Mathf.Lerp(0.4f, 1f, strength)) + Vector3.up * (3.5f * strength);
            GameplaySync.NotifyGunHit(friend.Key, playerDamage * strength, launch);
            StageRecords.AddFriendlyHit();
        }

        if (view == null) view = FindAnyObjectByType<ShotgunView>(FindObjectsInactive.Include);
        Vector3 muzzle = view != null ? view.MuzzlePosition : origin + forward * 0.8f;
        if (view != null) view.Recoil();
        ShowShot(muzzle, forward, marks);

        movement.Kick(kickDegrees);
        HitFeedback feedback = FindAnyObjectByType<HitFeedback>();
        if (feedback != null) feedback.Impact(0.3f);
        GameplaySync.NotifyGunFire(muzzle, forward, seed);
        GameplaySync.NotifyNoise(origin, noiseLoudness);
    }

    /// <summary>他の人が撃った：銃口の光・音・当たった跡を、この画面にも出す</summary>
    public void ShowRemoteShot(Vector3 muzzle, Vector3 forward, int seed, long shooter)
    {
        List<(Vector3 point, Vector3 normal)> marks = new List<(Vector3, Vector3)>();
        foreach (Vector3 direction in Spread(forward, seed))
        {
            if (!Trace(muzzle, direction, null, shooter, out RaycastHit hit)) continue;
            if (hit.collider.GetComponentInParent<EnemyBrain>() == null && hit.collider.GetComponentInParent<PlayerController>() == null)
                marks.Add((hit.point, hit.normal));
        }
        ShowShot(muzzle, forward, marks);
    }

    private void ShowShot(Vector3 muzzle, Vector3 forward, List<(Vector3 point, Vector3 normal)> marks)
    {
        if (effects == null) effects = FindAnyObjectByType<GunEffects>();
        if (effects != null) effects.Play(muzzle, forward, marks);
        else GameAudio.PlayAt(GameSound.Gunshot, muzzle, 1f, 1f, 60f);
    }

    // 粒の向き（同じ番号なら、どの PC でも同じ）
    private IEnumerable<Vector3> Spread(Vector3 forward, int seed)
    {
        System.Random random = new System.Random(seed);
        Quaternion aim = Quaternion.LookRotation(forward);
        float radius = Mathf.Tan(spreadDegrees * Mathf.Deg2Rad);
        for (int i = 0; i < pellets; i++)
        {
            double angle = random.NextDouble() * System.Math.PI * 2.0;
            float r = radius * Mathf.Sqrt((float)random.NextDouble());
            yield return (aim * new Vector3((float)System.Math.Cos(angle) * r, (float)System.Math.Sin(angle) * r, 1f)).normalized;
        }
    }

    // いちばん手前で当たる物（撃った本人の体は数えない）
    private bool Trace(Vector3 origin, Vector3 direction, Transform self, long shooter, out RaycastHit best)
    {
        best = default;
        float nearest = float.MaxValue;
        // 他のプレイヤーの体は、調べる物の邪魔をしないレイヤー（Ignore Raycast）にあるので、全部のレイヤーを調べる
        int count = Physics.RaycastNonAlloc(origin, direction, hits, range, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance >= nearest || (self != null && hit.collider.transform.IsChildOf(self))) continue;
            if (shooter >= 0 && RemotePlayerSync.Instance != null &&
                RemotePlayerSync.Instance.TryGetClientId(hit.collider, out ulong id) && (long)id == shooter) continue;
            nearest = hit.distance;
            best = hit;
        }
        return nearest < float.MaxValue;
    }

    // ───────── 込める ─────────

    private void StartReload()
    {
        reloadSlot = player.SelectedSlotIndex;
        reloadGun = SelectedItem;
        reloadTime = 0f;
        GameAudio.Play(GameSound.ReloadOpen, 0.9f);
    }

    private void UpdateReload()
    {
        // 持ち替えた・吹き飛ばされた・画面を開いたら、やめる（弾は減らない）
        if (!CanAct() || player.SelectedSlotIndex != reloadSlot || player.Inventory[reloadSlot] != reloadGun)
        {
            reloadSlot = -1;
            return;
        }

        reloadTime += Time.deltaTime;
        if (reloadTime < reloadSeconds) return;

        int loaded = player.GetHeldCharge(reloadSlot);
        int added = player.TakeAmmo(reloadGun.Capacity - loaded);
        player.SetHeldCharge(reloadSlot, loaded + added);
        reloadSlot = -1;
        GameAudio.Play(GameSound.ReloadClose, 0.9f);
    }
}
