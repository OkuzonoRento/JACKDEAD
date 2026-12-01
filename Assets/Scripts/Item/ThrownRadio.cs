using UnityEngine;

/// <summary>
/// 投げたラジオ：拾うまで鳴り続けて、音を聞いた敵を引き寄せる（敵の出直しは早めない）。トラックの中では鳴らない。
/// 投げたときに全員の画面で付く。敵を動かすのはホストだけなので、引き寄せるのもホストの画面で決まる。
/// </summary>
public class ThrownRadio : MonoBehaviour
{
    private const float NoiseLoudness = 22f; // 敵に聞こえる距離（m）
    private const float NoiseInterval = 1f;
    private const float HearRange = 26f;     // 人に聞こえる距離（m）
    private const float Volume = 0.75f;

    private AudioSource source;
    private DisplayTextManager truck;
    private float noiseTimer = 0.4f; // 投げてから、少しして鳴り出す

    public static void Attach(GameObject radio)
    {
        if (radio.GetComponent<ThrownRadio>() == null) radio.AddComponent<ThrownRadio>();
    }

    /// <summary>鳴っている（トラックの中では false）</summary>
    public bool IsPlaying => source != null && source.isPlaying;

    public void Stop()
    {
        if (source != null)
        {
            source.Stop();
            Destroy(source);
        }
        enabled = false;
        Destroy(this);
    }

    private void Start()
    {
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 2f;
        source.dopplerLevel = 0f;
        source.clip = GameAudio.Clip(GameSound.RadioTune);
    }

    private void Update()
    {
        if (source == null) return;
        if (truck == null) truck = FindAnyObjectByType<DisplayTextManager>();
        bool quiet = truck != null && truck.IsInsideTruck(transform.position);

        GameAudio audio = GameAudio.Instance;
        source.maxDistance = HearRange * PlayerBody.HearingRange; // 耳を失う（直す）と、聞こえる距離が縮む
        source.volume = Volume * SettingsManager.SeVolume * (audio != null ? audio.effectVolume : 1f);

        if (quiet)
        {
            if (source.isPlaying) source.Stop();
            return;
        }

        noiseTimer -= Time.deltaTime;
        if (noiseTimer > 0f) return;
        noiseTimer = NoiseInterval;

        if (!source.isPlaying) source.Play();
        EnemyNoise.Lure(transform.position, NoiseLoudness);
    }
}
