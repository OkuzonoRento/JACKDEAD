using System;
using UnityEngine;

/// <summary>
/// 自分の体の状態（人体賭博で失った部位）と、そのデバフ。ゲームシーンの Player に付いていて、強さは Inspector で直せる。
/// ・腕：失うと持ち物の枠が1つ減り、スクラップを拾うのが遅くなる。直しても、拾う・操作するのが少し遅い
/// ・脚：失うと足が遅くなり、走るとスタミナが多く減る。直しても、スタミナが少し多く減り、足音が大きい
/// ・目：失うと画面の半分（両目なら全部）が見えず、正気度が速く減る。直しても、遠くが見えにくく、正気度が少し速く減る
/// ・耳：失うと音の届く距離が縮み（両耳なら無音）、正気度が速く減る。直しても、音の距離が少し短く、正気度が少し速く減る
/// 状態は PlayerData とセーブに残り、ステージを越えて続く（全滅すると元に戻る）。
/// </summary>
public class PlayerBody : MonoBehaviour
{
    [Header("腕")]
    [SerializeField, Min(1f), Tooltip("腕を失っている間の、スクラップを拾う長押し時間の倍率（中）")] private float armLostPickupScale = 1.6f;
    [SerializeField, Min(1f), Tooltip("直した腕が残っているときの、拾う・操作する長押し時間の倍率（小）")] private float armRepairedScale = 1.25f;

    [Header("脚")]
    [SerializeField, Range(0.1f, 1f), Tooltip("片脚を失ったときの、移動の速さの倍率（小）")] private float oneLegSpeed = 0.85f;
    [SerializeField, Range(0.1f, 1f), Tooltip("両脚を失ったときの、移動の速さの倍率（中）")] private float twoLegsSpeed = 0.65f;
    [SerializeField, Min(1f), Tooltip("脚を失っている間の、ダッシュのスタミナ消費の倍率（中）")] private float legLostStamina = 1.5f;
    [SerializeField, Min(1f), Tooltip("直した脚があるときの、スタミナ消費の倍率（小）")] private float legRepairedStamina = 1.2f;
    [SerializeField, Min(1f), Tooltip("直した脚があるときの、走る音が敵に届く距離の倍率（小）")] private float legRepairedSprintNoise = 1.25f;
    [SerializeField, Min(0f), Tooltip("直した脚があるときの、歩く音が敵に届く距離（m。ふだんは無音）")] private float legRepairedWalkNoise = 5f;

    [Header("目・耳：正気度の減る速さ（目と耳は足し合わせる）")]
    [SerializeField, Min(0f), Tooltip("片方を失ったときの上乗せ（小。0.15 = 15% 速い）")] private float oneLostSanity = 0.15f;
    [SerializeField, Min(0f), Tooltip("両方を失ったときの上乗せ（中）")] private float twoLostSanity = 0.35f;
    [SerializeField, Min(0f), Tooltip("直した部位があるときの上乗せ（小）")] private float repairedSanity = 0.1f;

    [Header("目：直したあとの見える距離")]
    [SerializeField, Min(1f), Tooltip("暗くかすみ始める距離（m）")] private float repairedViewStart = 8f;
    [SerializeField, Min(2f), Tooltip("真っ暗になる距離（m）")] private float repairedViewEnd = 32f;

    [Header("耳：音の届く距離の倍率")]
    [SerializeField, Range(0.05f, 1f), Tooltip("片耳を失ったとき（小）")] private float oneEarRange = 0.65f;
    [SerializeField, Range(0.05f, 1f), Tooltip("直した耳があるとき（小）")] private float repairedEarRange = 0.85f;

    private static PlayerBody local;

    /// <summary>体の状態（BodyCode の形）</summary>
    public int Code { get; private set; }

    /// <summary>体の状態が変わった</summary>
    public event Action Changed;

    public static PlayerBody Local
    {
        get
        {
            if (local == null) local = FindAnyObjectByType<PlayerBody>();
            return local;
        }
    }

    /// <summary>画面に映している人の体（観戦中は相手の体。同じ映像になるように）</summary>
    public static int ViewedCode
    {
        get
        {
            long spectated = RemotePlayerSync.SpectatedClientId;
            if (spectated >= 0)
            {
                return RemotePlayerSync.Instance != null &&
                       RemotePlayerSync.Instance.TryGetStatus((ulong)spectated, out RemotePlayerSync.PlayerStatus status)
                    ? status.body : 0;
            }
            return Local != null ? Local.Code : 0;
        }
    }

    public PartState Get(BodyPart part) => BodyCode.Get(Code, part);

    public void SetCode(int code)
    {
        if (Code == code) return;
        Code = code;
        Changed?.Invoke();
        ProximityVoice.ApplyOutputVolume(); // 耳の状態は、仲間の声の大きさにも効く
    }

    /// <summary>部位を失う</summary>
    public void Lose(BodyPart part)
    {
        SetCode(BodyCode.Set(Code, part, PartState.Lost));
        Debug.Log($"[体] {part} を失いました。");
    }

    /// <summary>失った部位を直す（病院）。後遺症は残る</summary>
    public void Repair(BodyPart part)
    {
        if (Get(part) == PartState.Lost) SetCode(BodyCode.Set(Code, part, PartState.Repaired));
    }

    private int Lost(BodyPart right, BodyPart left) => BodyCode.Count(Code, right, left, PartState.Lost);
    private bool Repaired(BodyPart right, BodyPart left) => BodyCode.Count(Code, right, left, PartState.Repaired) > 0;

    // ───────── 腕 ─────────

    /// <summary>使える持ち物の枠の数（腕を失うごとに1つ減る）</summary>
    public int UsableSlots => UsableSlotsFor(Code);

    public static int UsableSlotsFor(int code) => 3 - BodyCode.Count(code, BodyPart.RightArm, BodyPart.LeftArm, PartState.Lost);

    /// <summary>スクラップを拾う長押し時間の倍率</summary>
    public float PickupHoldScale => Lost(BodyPart.RightArm, BodyPart.LeftArm) > 0 ? armLostPickupScale
        : Repaired(BodyPart.RightArm, BodyPart.LeftArm) ? armRepairedScale : 1f;

    /// <summary>拾う以外の操作（レバー・ボタン）の長押し時間の倍率</summary>
    public float OperateHoldScale => Repaired(BodyPart.RightArm, BodyPart.LeftArm) ? armRepairedScale : 1f;

    // ───────── 脚 ─────────

    public float SpeedScale
    {
        get
        {
            int lost = Lost(BodyPart.RightLeg, BodyPart.LeftLeg);
            return lost >= 2 ? twoLegsSpeed : lost == 1 ? oneLegSpeed : 1f;
        }
    }

    public float StaminaDrainScale => Lost(BodyPart.RightLeg, BodyPart.LeftLeg) > 0 ? legLostStamina
        : Repaired(BodyPart.RightLeg, BodyPart.LeftLeg) ? legRepairedStamina : 1f;

    /// <summary>その体の人の足音が、敵に届く距離（m）。直した脚があると大きくなる。他の人の足音にも使う</summary>
    public float StepNoise(int code, float baseLoudness, bool walking)
    {
        if (BodyCode.Count(code, BodyPart.RightLeg, BodyPart.LeftLeg, PartState.Repaired) == 0) return baseLoudness;
        if (walking) return Mathf.Max(baseLoudness, legRepairedWalkNoise);
        return baseLoudness * legRepairedSprintNoise;
    }

    // ───────── 目・耳 ─────────

    public float SanityDrainScale => 1f + SanityAdd(BodyPart.RightEye, BodyPart.LeftEye) + SanityAdd(BodyPart.RightEar, BodyPart.LeftEar);

    private float SanityAdd(BodyPart right, BodyPart left)
    {
        int lost = Lost(right, left);
        if (lost >= 2) return twoLostSanity;
        if (lost == 1) return oneLostSanity;
        return Repaired(right, left) ? repairedSanity : 0f;
    }

    private bool fogApplied;
    private bool savedFog;
    private FogMode savedFogMode;
    private Color savedFogColor;
    private float savedFogStart, savedFogEnd;
    private bool soundTouched;

    /// <summary>自分の耳で聞こえる距離の倍率</summary>
    public static float HearingRange => local != null ? local.OwnHearingRange : 1f;

    private float OwnHearingRange => Lost(BodyPart.RightEar, BodyPart.LeftEar) == 1 ? oneEarRange
        : Repaired(BodyPart.RightEar, BodyPart.LeftEar) ? repairedEarRange : 1f;

    /// <summary>両耳を失っていて、何も聞こえない</summary>
    public static bool Silent => local != null && local.Lost(BodyPart.RightEar, BodyPart.LeftEar) >= 2;

    private void Awake()
    {
        local = this;
    }

    private void LateUpdate()
    {
        ApplyHearing();
        ApplyViewDistance(BodyCode.Count(ViewedCode, BodyPart.RightEye, BodyPart.LeftEye, PartState.Repaired) > 0);
    }

    // 両耳がなければ全部の音を消す。戻ったら、設定の音量へ戻す
    private void ApplyHearing()
    {
        bool silent = Lost(BodyPart.RightEar, BodyPart.LeftEar) >= 2;
        if (silent)
        {
            AudioListener.volume = 0f;
            soundTouched = true;
        }
        else if (soundTouched)
        {
            soundTouched = false;
            GameSettingsRuntime.ApplyMasterVolume(SettingsManager.MasterVolume);
        }
    }

    // 直した目は、遠くが暗くかすむ
    private void ApplyViewDistance(bool hazy)
    {
        if (hazy == fogApplied) return;
        fogApplied = hazy;
        if (hazy)
        {
            savedFog = RenderSettings.fog;
            savedFogMode = RenderSettings.fogMode;
            savedFogColor = RenderSettings.fogColor;
            savedFogStart = RenderSettings.fogStartDistance;
            savedFogEnd = RenderSettings.fogEndDistance;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Color.black;
            RenderSettings.fogStartDistance = repairedViewStart;
            RenderSettings.fogEndDistance = repairedViewEnd;
        }
        else
        {
            RenderSettings.fog = savedFog;
            RenderSettings.fogMode = savedFogMode;
            RenderSettings.fogColor = savedFogColor;
            RenderSettings.fogStartDistance = savedFogStart;
            RenderSettings.fogEndDistance = savedFogEnd;
        }
    }

    private void OnDestroy()
    {
        ApplyViewDistance(false);
        if (soundTouched) GameSettingsRuntime.ApplyMasterVolume(SettingsManager.MasterVolume);
        if (local == this) local = null;
        ProximityVoice.ApplyOutputVolume(); // ゲーム画面を出たら、仲間の声の大きさを戻す
    }
}
