using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// PV の追加の場面（人体賭博・ショットガン・病院とショップ）。引数 s は、その場面が始まってからの秒数。
/// 再生しないので、ゲームの部品の見た目をここから直接動かす（値や色は、ゲーム側の部品から読む）。
/// </summary>
public partial class PVDirector
{
    private static readonly Vector3 HospitalPosition = new Vector3(0f, 900f, 0f); // ほかの場面に映らない高さ

    private BodyBetPanel bodyPanel;
    private ShotgunView gunView;
    private GameObject gunModel;
    private Transform gunBarrels, gunMuzzle;
    private Vector3 gunRestPosition;
    private Quaternion gunRestRotation, gunBarrelRest;
    private GameObject muzzleFlash;
    private readonly List<Transform> shards = new List<Transform>();
    private GameObject orb;
    private float shotStart;

    private GameObject hospital;
    private ScanStation station;
    private Vector3 shopCenter, shopFront;
    private float shopWidth;

    // ═════════ 準備 ═════════

    private void BuildNewScenes()
    {
        PVSlot slot = mapSlot ?? titleSlot;
        bodyPanel = slot.Root.GetComponentInChildren<BodyBetPanel>(true);
        if (bodyPanel == null) throw new System.Exception("スロット台に BodyBetPanel がありません。");

        BuildGun();
        BuildHospital();
        shotStart = FindClearSection(new List<Vector2>(), 3f, 7f, 1f);
    }

    private void BuildGun()
    {
        ShotgunView source = Object.FindAnyObjectByType<ShotgunView>(FindObjectsInactive.Include);
        if (source == null) throw new System.Exception("SampleScene に手持ちのショットガン（ShotgunView）がありません。");

        GameObject gun = Object.Instantiate(source.gameObject);
        gun.transform.SetParent(cam.transform, false);
        gun.transform.localPosition = source.transform.localPosition;
        gun.transform.localRotation = source.transform.localRotation;
        gun.SetActive(true);

        gunView = gun.GetComponent<ShotgunView>();
        gunModel = (GameObject)GetField(gunView, "model");
        gunBarrels = (Transform)GetField(gunView, "barrels");
        gunMuzzle = (Transform)GetField(gunView, "muzzle");
        gunRestPosition = gun.transform.localPosition;
        gunRestRotation = gun.transform.localRotation;
        if (gunBarrels != null) gunBarrelRest = gunBarrels.localRotation;

        // 銃口の光：十字に重ねた細い板
        Material fire = Lit(Color.black, new Color(9f, 5f, 1.6f));
        muzzleFlash = new GameObject("PVMuzzleFlash");
        for (int i = 0; i < 4; i++)
        {
            GameObject ray = Cube(muzzleFlash.transform, fire);
            ray.transform.localRotation = Quaternion.Euler(0f, 0f, i * 45f);
            ray.transform.localScale = new Vector3(i % 2 == 0 ? 0.2f : 0.12f, 0.018f, 0.018f);
        }
        Cube(muzzleFlash.transform, fire).transform.localScale = Vector3.one * 0.055f;

        Material chip = Lit(new Color(0.5f, 0.02f, 0.02f), new Color(2.6f, 0.3f, 0.15f));
        Material spark = Lit(Color.black, new Color(5f, 3.2f, 0.8f));
        for (int i = 0; i < 40; i++) shards.Add(Cube(null, i % 3 == 0 ? spark : chip).transform);

        orb = Object.Instantiate(Load<GameObject>("Assets/Prefabs/Enemy/EnemyOrb1.prefab"));
    }

    private static GameObject Cube(Transform parent, Material material)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(cube.GetComponent<Collider>());
        cube.transform.SetParent(parent, false);
        cube.GetComponent<Renderer>().sharedMaterial = material;
        return cube;
    }

    private void BuildHospital()
    {
        MapChipData chip = (MapChipData)GetField(generator, "hospitalChip");
        if (chip == null || chip.chipPrefab == null) throw new System.Exception("MapGenerator に病院の部屋がありません。");

        hospital = (GameObject)Object.Instantiate(chip.chipPrefab, HospitalPosition, Quaternion.Euler(-90f, 0f, 0f));
        station = hospital.GetComponentInChildren<ScanStation>(true);
        if (station == null) throw new System.Exception("病院の部屋に ScanStation がありません。");

        VendingMachine[] machines = hospital.GetComponentsInChildren<VendingMachine>(true);
        if (machines.Length == 0) throw new System.Exception("病院の部屋に自販機がありません。");

        Bounds all = new Bounds();
        Vector3 front = Vector3.zero;
        for (int i = 0; i < machines.Length; i++)
        {
            Bounds b = BoundsOf(machines[i].gameObject);
            if (i == 0) all = b;
            else all.Encapsulate(b);

            Transform outlet = (Transform)GetField(machines[i], "outlet");
            if (outlet != null) front += outlet.forward;

            TMPro.TMP_Text price = (TMPro.TMP_Text)GetField(machines[i], "priceText");
            if (price == null || machines[i].Item == null) continue;
            price.text = PlayerUIController.FormatMoney(Mathf.RoundToInt(generator.ScaleToCurrentPrice(machines[i].Item.Amount)));
            price.ForceMeshUpdate(true, true);
        }
        front.y = 0f;
        shopCenter = all.center;
        shopFront = front.sqrMagnitude > 0.01f ? front.normalized : Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, shopFront);
        shopWidth = Mathf.Abs(side.x) * all.size.x + Mathf.Abs(side.z) * all.size.z;
        Summary += $" shop={machines.Length}台 width={shopWidth:F1} front={shopFront}";
    }

    private void ResetNewScenes()
    {
        if (bodyPanel != null) DrawBodyPanel(false, -1, 0f, false, false);
        if (gunModel != null) gunModel.SetActive(false);
        if (muzzleFlash != null) muzzleFlash.SetActive(false);
        foreach (Transform shard in shards) shard.gameObject.SetActive(false);
        if (orb != null) orb.SetActive(false);
        if (santa != null) santa.Tint(0f);
        if (hospital != null) hospital.SetActive(false);
    }

    // ═════════ 人体賭博 ═════════

    /// <summary>人体賭博の電子画面を、BodyBetPanel.Draw と同じ見た目にする（賭ける部位は右腕）</summary>
    private void DrawBodyPanel(bool choosing, int part, float progress, bool rolling, bool lost, float time = 0f)
    {
        object panel = bodyPanel;
        Color partColor = (Color)GetField(panel, "partColor");
        Color lostColor = (Color)GetField(panel, "lostColor");
        Color selectColor = (Color)GetField(panel, "selectColor");
        Color stakeColor = (Color)GetField(panel, "stakeColor");
        bool open = choosing || rolling;

        ((GameObject)GetField(panel, "idleGroup")).SetActive(!open);
        ((GameObject)GetField(panel, "selectGroup")).SetActive(open);

        RectTransform figure = (RectTransform)GetField(panel, "figure");
        if (figure != null) figure.anchoredPosition = new Vector2(open ? (float)GetField(panel, "figureSelectX") : 0f, figure.anchoredPosition.y);

        SetText(panel, "titleText", "人体賭博");
        TMPro.TMP_Text touch = (TMPro.TMP_Text)GetField(panel, "touchText");
        if (touch != null) touch.alpha = Mathf.Repeat(time, 1.2f) < 0.8f ? 1f : 0.15f;

        bool blink = Mathf.Repeat(time, 0.4f) < 0.24f;
        foreach (BodyBetPanel.PartView view in (BodyBetPanel.PartView[])GetField(panel, "parts"))
        {
            bool isArm = view.part == BodyPart.RightArm;
            bool isLost = isArm && lost;
            bool picked = open && (int)view.part == part;
            Color color = isLost ? lostColor : partColor;
            if (picked) color = rolling ? (blink ? stakeColor : stakeColor * 0.45f) : selectColor;
            color.a = 1f;
            if (view.image != null) view.image.color = color;
            if (view.cross != null) view.cross.SetActive(isLost);
        }

        bool hasPart = part >= 0;
        SetText(panel, "nameText", hasPart ? "右腕" : "部位を選択");
        SetText(panel, "priceText", hasPart ? "$" + Mathf.RoundToInt(generator.ScaleToCurrentPrice(3000)).ToString("N0") : "$---");
        SetText(panel, "betText", rolling ? "抽選中" : "賭ける");

        UnityEngine.UI.Image back = (UnityEngine.UI.Image)GetField(panel, "betBack");
        if (back != null)
        {
            Color color = rolling ? stakeColor * 0.6f : hasPart ? selectColor * 0.55f : lostColor;
            color.a = 1f;
            back.color = color;
        }
        UnityEngine.UI.Image fill = (UnityEngine.UI.Image)GetField(panel, "betFill");
        if (fill != null) fill.fillAmount = choosing ? Mathf.Clamp01(progress) : 0f;
        RectTransform close = (RectTransform)GetField(panel, "closeButton");
        if (close != null) close.gameObject.SetActive(choosing);

        Canvas.ForceUpdateCanvases();
    }

    private static void SetText(object panel, string field, string value)
    {
        TMPro.TMP_Text text = (TMPro.TMP_Text)GetField(panel, field);
        if (text == null) return;
        text.text = value;
        if (text.gameObject.activeInHierarchy) text.ForceMeshUpdate();
    }

    // パネルに寄る → 右腕を選ぶ → 押し続ける → 台が回る → 外れ → 右腕に×
    private void BodyBet(float s)
    {
        const float pick = 0.8f, holdFrom = 1.1f, roll = 2.1f, result = 3.9f;
        PVSlot slot = mapSlot ?? titleSlot;
        RectTransform rect = (RectTransform)bodyPanel.transform;
        Vector3 center = rect.TransformPoint(rect.rect.center);
        Vector3 face = -rect.forward;
        float height = rect.rect.height * rect.lossyScale.y;
        float near = height * 0.5f / Mathf.Tan(21f * Mathf.Deg2Rad) * 1.45f;

        bool rolling = s >= roll && s < result;
        bool lost = s >= result;
        DrawBodyPanel(s >= 0.5f && s < roll, s >= pick && s < result ? (int)BodyPart.RightArm : -1,
            (s - holdFrom) / (roll - holdFrom), rolling, lost, s);
        slot.Spin(s, roll + 0.1f, result, new[] { 0, 1, 2 });

        // 寄る → 引いて台全体 → もう一度寄る
        float wide = Smooth((s - roll) / 0.5f) * (1f - Smooth((s - result - 0.05f) / 0.35f));
        Vector3 whole = Vector3.Lerp(center, slot.ReelCenter, 0.55f);
        Vector3 aim = Vector3.Lerp(center, whole, wide);
        float distance = Mathf.Lerp(Mathf.Lerp(near * 1.5f, near, Smooth(s / 1.4f)), 2.1f, wide);
        Vector3 dir = Vector3.Slerp(face, slot.Front, wide);
        float shake = lost ? 0.02f * Mathf.Clamp01(1f - (s - result) / 0.7f) : 0f;
        Look(aim + dir * distance + Shake(s, shake), aim, 42f);

        RenderSettings.ambientLight = new Color(0.045f, 0.03f, 0.055f);
        Vector3 right = Vector3.Cross(Vector3.up, slot.Front);
        Point(lampA, slot.ReelCenter + slot.Front * 1.2f + right * 1.1f + Vector3.up * 0.7f, new Color(1f, 0.08f, 0.1f), (lost ? 6f : 2.2f) * Flicker(s, 9f), 5f);
        Point(lampB, slot.ReelCenter + slot.Front * 1.2f - right * 1.1f + Vector3.up * 0.4f, new Color(0.2f, 0.8f, 1f), 1.2f, 5f);

        ui.Fade(1f - Smooth(s / 0.3f));
        ui.Caption("金がないなら、体を賭けろ。", s, 0.3f, 3.5f);
        if (lost) ui.Flash(new Color(0.8f, 0f, 0f), 0.55f * Mathf.Clamp01(1f - (s - result) / 0.45f));
        if (s > 4.75f) ui.Fade((s - 4.75f) / 0.25f);
    }

    // ═════════ ショットガン ═════════

    // 近づくサンタ → 一発 → 崩れ落ちて弾ける → 落とし物。撃ったあとは、銃身を折って次の弾を込める
    private void Shotgun(float s)
    {
        const float fire = 2.0f, fall = fire + 0.05f, burst = fall + 1.2f;
        float d = shotStart + 1.2f - Smooth(s / fire) * 0.6f; // 少し後ずさる
        float distance = Mathf.Lerp(7.0f, 2.8f, Mathf.Min(s, fire) / fire);

        Vector3 eye = path.Point(d) + Vector3.up * 1.6f;
        Vector3 feet = path.Point(d + distance);
        Vector3 toEye = eye - feet;
        toEye.y = 0f;
        Quaternion facing = Quaternion.LookRotation(toEye.normalized);
        Vector3 chest = feet + Vector3.up * 1.2f;
        Vector3 aim = Vector3.Lerp(chest, feet + FallDirection(toEye) * 0.7f + Vector3.up * 0.55f, Smooth((s - fire - 0.25f) / 0.8f));

        float after = s - fire;
        float recoil = after >= 0f ? Mathf.Clamp01(1f - after * 4.5f) : 0f;
        float kick = recoil * recoil;
        Look(eye + Shake(s, 0.004f + 0.05f * kick), aim, 62f);

        // 敵：走ってくる → 撃たれて赤く光り、後ろへ倒れる → 点滅して弾ける
        if (s < fire)
        {
            santa.Show(feet, facing, PVActor.Run, s);
        }
        else if (s < burst)
        {
            float t = Mathf.Max(0f, s - fall);
            float k = Mathf.Pow(Mathf.Clamp01(t / 0.6f), 2.2f);
            float bounce = t > 0.6f && t < 0.85f ? Mathf.Sin((t - 0.6f) / 0.25f * Mathf.PI) : 0f;
            Vector3 axis = Vector3.Cross(Vector3.up, FallDirection(toEye));
            santa.Show(feet + Vector3.up * (0.35f * k + 0.08f * bounce), Quaternion.AngleAxis(86f * k - 8f * bounce, axis) * facing, PVActor.Idle, 0f);
            float flash = 1f - Mathf.Clamp01((after - 0.09f) / 0.28f);
            float blinkFrom = fall + 0.85f;
            if (s > blinkFrom) flash = Mathf.Repeat((s - blinkFrom) * 10f, 1f) < 0.5f ? 1f : 0.15f;
            santa.Tint(flash);
        }

        // 当たった瞬間と、弾けた瞬間の破片
        Vector3 hitPoint = chest + toEye.normalized * 0.25f;
        Vector3 body = feet + FallDirection(toEye) * 0.9f + Vector3.up * 0.45f;
        if (s >= fire && s < fire + 0.5f) Burst(hitPoint, after, 0.5f, 0, 16, 2.6f, 0.05f);
        if (s >= burst) Burst(body, s - burst, 0.9f, 0, shards.Count, 4.2f, 0.09f);

        if (s >= burst)
        {
            float w = s - burst;
            orb.SetActive(true);
            float y = Mathf.Lerp(0.75f, 0.2f, Mathf.Clamp01(w / 0.3f)) + (w > 0.3f ? Mathf.Abs(Mathf.Sin((w - 0.3f) * 8f)) * 0.12f * Mathf.Clamp01(1f - (w - 0.3f)) : 0f);
            orb.transform.position = new Vector3(body.x, feet.y + y, body.z);
        }

        // 手元の銃（ShotgunView と同じ反動と、銃身の折れ方）
        gunModel.SetActive(true);
        float recoilBack = (float)GetField(gunView, "recoilBack");
        float recoilUp = (float)GetField(gunView, "recoilUp");
        float openAngle = (float)GetField(gunView, "openAngle");
        float progress = (s - fire - 0.35f) / 1.4f;
        float opened = progress > 0f && progress < 1f ? Mathf.Clamp01(Mathf.Min(progress / 0.25f, (1f - progress) / 0.2f)) : 0f;
        float raise = 1f - Smooth(s / 0.45f);

        Transform held = gunView.transform;
        held.localPosition = gunRestPosition + new Vector3(-0.04f * opened, 0.03f * opened - 0.3f * raise, -recoilBack * kick);
        held.localRotation = Quaternion.Euler(-recoilUp * kick - 8f * opened + 30f * raise, -14f * opened, 18f * opened) * gunRestRotation;
        if (gunBarrels != null)
        {
            gunBarrels.localRotation = gunBarrelRest;
            Vector3 axis = gunBarrels.parent.InverseTransformDirection(held.right);
            gunBarrels.localRotation = Quaternion.AngleAxis(openAngle * opened, axis) * gunBarrelRest;
        }

        Vector3 muzzle = gunMuzzle != null ? gunMuzzle.position : held.position + cam.transform.forward * 0.6f;
        bool flashing = after >= 0f && after < 0.1f;
        muzzleFlash.SetActive(flashing);
        if (flashing)
        {
            muzzleFlash.transform.SetPositionAndRotation(muzzle + cam.transform.forward * 0.08f, cam.transform.rotation * Quaternion.Euler(0f, 0f, 17f));
            muzzleFlash.transform.localScale = Vector3.one * (1.2f - after * 5f);
        }

        Torch(0.7f);
        Point(lampA, feet + Vector3.up * 2.6f + toEye.normalized * 0.7f, new Color(1f, 0.05f, 0.03f), 13f * (0.65f + 0.35f * Mathf.Sin(s * 13f)), 9f);
        if (after >= 0f && after < 0.15f) Point(lampB, muzzle + cam.transform.forward * 0.4f, new Color(1f, 0.7f, 0.3f), 40f * (1f - after / 0.15f), 14f);
        else if (s >= burst) Point(lampB, body + Vector3.up * 0.5f + toEye.normalized * 0.3f, new Color(1f, 0.75f, 0.3f), Mathf.Lerp(30f, 2.5f, (s - burst) / 0.4f), 7f);
        PathLamps(d, true);

        ui.Fade(1f - Smooth(s / 0.25f));
        if (after >= 0f) ui.Flash(new Color(1f, 0.8f, 0.45f), 0.5f * Mathf.Clamp01(1f - after / 0.14f));
        ui.Caption("反撃の弾は、一発。", s, 0.35f, 3.9f);
        if (s > 4.3f) ui.Fade((s - 4.3f) / 0.2f);
    }

    // 当たった所が体の横寄りなので、斜め後ろへ倒れる（倒れる様子が見えるように）
    private static Vector3 FallDirection(Vector3 toEye) => Quaternion.Euler(0f, -60f, 0f) * -toEye.normalized;

    /// <summary>破片を、中心から決まった向きへ散らす（毎回同じ動き）</summary>
    private void Burst(Vector3 center, float age, float life, int from, int count, float speed, float size)
    {
        if (age >= life) return;
        for (int i = from; i < from + count && i < shards.Count; i++)
        {
            float a = i * 2.39996f;                 // 黄金角で、むらなく散らす
            float y = 1f - 2f * ((i * 0.618034f) % 1f);
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
            Vector3 direction = new Vector3(Mathf.Cos(a) * r, y * 0.7f + 0.35f, Mathf.Sin(a) * r);
            float v = speed * (0.45f + 0.55f * ((i * 0.37f) % 1f));
            shards[i].gameObject.SetActive(true);
            shards[i].position = center + direction * v * age + Vector3.down * 4.9f * age * age;
            shards[i].rotation = Quaternion.Euler(i * 47f + age * 600f, i * 83f + age * 400f, 0f);
            shards[i].localScale = Vector3.one * size * (1f - age / life);
        }
    }

    // ═════════ 病院とショップ ═════════

    // 手術（失った右腕と右脚が、上から組み立てられる）→ 自販機の並び
    private void Hospital(float s)
    {
        const float surgery = 2.6f, applyAt = 0.78f;
        hospital.SetActive(true);
        RenderSettings.ambientLight = new Color(0.07f, 0.09f, 0.09f);

        int code = BodyCode.Set(BodyCode.Set(0, BodyPart.RightArm, PartState.Lost), BodyPart.RightLeg, PartState.Lost);
        int mask = (1 << (int)BodyPart.RightArm) | (1 << (int)BodyPart.RightLeg);
        float progress = Mathf.Clamp01(Mathf.Lerp(0.06f, 1f, s / 2.5f));
        station.Show(ScanStation.Stage.Surgery, progress, applyAt, code, mask);

        if (s < surgery)
        {
            station.GetView(out Vector3 position, out Quaternion rotation, out float fov);
            cam.transform.SetPositionAndRotation(position + rotation * Vector3.forward * Mathf.Lerp(-0.5f, 0.4f, Smooth(s / surgery)), rotation);
            cam.fieldOfView = fov + 6f;
        }
        else
        {
            float k = Smooth((s - surgery) / 1.9f);
            Vector3 side = Vector3.Cross(Vector3.up, shopFront);
            float pan = Mathf.Lerp(-0.22f, 0.22f, k) * shopWidth;
            float back = Mathf.Clamp(shopWidth * 0.55f, 2.4f, 4.2f);
            Vector3 aim = shopCenter + side * pan * 0.7f;
            Look(shopCenter + shopFront * back + side * pan + Vector3.up * 0.35f, aim, 58f);
            Point(lampA, shopCenter + shopFront * 1.6f + Vector3.up * 1.6f, new Color(0.85f, 0.95f, 1f), 5f, 7f);
        }

        ui.Fade(1f - Smooth(s / 0.35f));
        if (s > surgery - 0.15f && s < surgery + 0.15f) ui.Fade(1f - Mathf.Abs(s - surgery) / 0.15f);
        ui.Caption("失った体は、買い戻せ。", s, 0.3f, 2.5f);
        ui.Caption("稼いで、装備を整えろ。", s, 2.8f, 4.4f);
        if (s > 4.3f) ui.Fade((s - 4.3f) / 0.2f);
    }
}
