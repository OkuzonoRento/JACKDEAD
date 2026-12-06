using System;
using UnityEngine;

/// <summary>
/// PV の音を、すべて計算で作る（素材の音声ファイルは使わない）。時刻は PVDirector の場面とそろえている。
/// 戻り値は、左右が交互に並んだステレオの波形。
/// </summary>
public static class PVAudio
{
    public const int SampleRate = 48000;

    /// <summary>全体の音量（0.5 で約 -6dB）</summary>
    private const float Master = 0.45f;

    private static float[] mix;
    private static System.Random random;

    public static float[] Build(float length)
    {
        mix = new float[Mathf.RoundToInt(length * SampleRate) * 2];
        random = new System.Random(1234);

        // 低いうなり（場面ごとに強さを変える）
        Drone(0f, 8f, 55f, 0.11f);
        Drone(8f, 18f, 49f, 0.13f);
        Drone(18f, 31f, 55f, 0.07f);
        Drone(31f, 34f, 41f, 0.12f);
        Drone(40.5f, 45f, 41f, 0.1f);
        Drone(45f, 49.5f, 49f, 0.09f);
        Drone(49.5f, 54f, 44f, 0.1f);
        Drone(54f, 55.75f, 37f, 0.08f);
        Drone(57f, 64f, 55f, 0.10f);

        // 0–4.5秒：リール
        ReelRoll(0.6f, 3.4f);
        Thunk(2.1f); Thunk(2.75f); Thunk(3.4f);
        Boom(1.9f, 0.35f);

        // 4.5–8秒：部屋が組み上がる音
        for (int i = 0; i < 16; i++) Impact(4.65f + i * 0.135f, 0.22f + i * 0.008f, 70f + i * 5f);
        Boom(6.9f, 0.5f);
        Riser(6.75f, 8f, 0.16f);

        // 8–11秒：到着
        Boom(8f, 0.55f);
        Bell(8.55f, 220f, 0.12f, 2.5f);

        // 11–18秒：足音と、拾う音
        for (float t = 11.2f; t < 15f; t += 0.5f) Step(t, 0.28f);
        for (float t = 15.1f; t < 16.4f; t += 0.55f) Step(t, 0.18f);
        for (float t = 11f; t < 18f; t += 1.25f) Bass(t, 55f, 0.14f);
        Blip(16.7f, 660f, 0.12f);
        Coin(17.1f, 0.35f);

        // 18–26秒：スロット（ゲームで鳴る音と同じ。時刻は PVDirector.Gamble と SlotWinEffects に合わせる）
        Game(SlotSynth.Sound.Start, 18f);
        Game(SlotSynth.Sound.Lever, 18.35f);
        Game(SlotSynth.Sound.SpinLoop, 18.35f, 0f, 0.5f, 2.65f);
        for (int i = 0; i < 3; i++) Game(SlotSynth.Sound.ReelStop, 19.7f + i * 0.65f, -i);
        Game(SlotSynth.Sound.Blip, 20.35f, -7f, 0.55f);
        Game(SlotSynth.Sound.Blip, 21.0f, -3f, 0.55f);
        float[] notes = { -5f, -4f, -2f };
        for (int i = 0; i < 3; i++) Game(SlotSynth.Sound.Blip, 21.18f + i * 0.27f, notes[i]);
        Game(SlotSynth.Sound.Blip, 21.99f, 3f);
        Game(SlotSynth.Sound.Blip, 22.26f, 4f);
        for (float t = 0f; t < 1.3f; t += Mathf.Lerp(0.075f, 0.035f, t / 1.3f))
            Game(SlotSynth.Sound.Tick, 22.53f + t, Mathf.Lerp(-3f, 12f, t / 1.3f), 0.55f);
        Game(SlotSynth.Sound.Payout, 23.83f, 0f, 0.45f);
        Game(SlotSynth.Sound.Slam, 23.83f);
        Game(SlotSynth.Sound.Jackpot, 23.83f, 0f, 0.8f, 0f, 26.0f);
        for (int i = 0; i < 14; i++) Game(SlotSynth.Sound.Coin, 24.3f + i * 0.11f, (i * 5) % 7 - 3, 0.3f);

        // 26–31秒：人体賭博（選ぶ → 押し続ける → 回る → 外れ）
        Real(GameSound.UiClick, 26.5f, 0.7f);
        Real(GameSound.UiHover, 26.8f, 0.9f);
        for (int i = 0; i < 6; i++) Blip(27.1f + i * 0.17f, 300f + i * 70f, 0.1f + i * 0.012f);
        Riser(27.1f, 28.1f, 0.14f);
        Game(SlotSynth.Sound.Lever, 28.1f);
        Game(SlotSynth.Sound.SpinLoop, 28.2f, -3f, 0.5f, 1.2f);
        for (int i = 0; i < 3; i++) Game(SlotSynth.Sound.ReelStop, 28.6f + i * 0.65f, -3f - i);
        for (float t = 28.2f; t < 29.8f; t += 0.55f) Heart(t, 0.45f);
        Stinger(29.9f, 0.4f);
        Boom(29.9f, 0.6f);

        // 31–34秒：静寂と心音
        for (float t = 31.3f; t < 33.8f; t += 0.9f) Heart(t, 0.5f);
        Noise(32.25f, 0.25f, 0.18f, 0.35f);
        Riser(32.9f, 34f, 0.28f);

        // 34–40.5秒：追跡と爆発（36.9 でサンタが立ち止まり、37.05 から振りかぶって、37.75 に投げる）
        Stinger(34f, 0.35f);
        for (float t = 34f; t < 38.6f; t += 0.375f) Impact(t, 0.38f, 60f);
        for (float t = 34f; t < 36.9f; t += 0.31f) Step(t, 0.22f);
        for (float t = 37.1f; t < 38.6f; t += 0.5f) Step(t, 0.16f);
        Riser(37.05f, 37.75f, 0.2f);
        Whoosh(37.7f, 0.45f);
        for (float t = 34f; t < 38.6f; t += 0.75f) Bass(t, t < 36f ? 73.4f : 77.8f, 0.2f);
        for (float t = 34f; t < 38.6f; t += 0.55f) Heart(t, 0.28f);
        Riser(37.1f, 38.6f, 0.25f);
        Explosion(38.6f, 0.95f);
        Ring(38.8f, 1.6f, 0.07f);

        // 40.5–45秒：ショットガン（42.5 に撃つ。43.75 に弾ける）
        for (float t = 40.6f; t < 42.4f; t += 0.36f) Real(GameSound.EnemyStep1, t, 0.7f);
        Real(GameSound.Bells, 40.7f, 0.35f);
        Riser(41.2f, 42.45f, 0.18f);
        Real(GameSound.Gunshot, 42.5f, 1f);
        Boom(42.5f, 0.5f);
        Real(GameSound.EnemyGrunt, 42.55f, 0.8f);
        Real(GameSound.ReloadOpen, 42.95f, 0.8f);
        Real(GameSound.ImpactWood, 43.15f, 0.9f);
        Real(GameSound.Explosion, 43.75f, 0.45f);
        Real(GameSound.Bells, 43.75f, 0.6f);
        Coin(44.1f, 0.3f);
        Real(GameSound.ReloadClose, 44.0f, 0.8f);

        // 45–49.5秒：仲間
        for (float t = 45f; t < 47.7f; t += 0.36f) Impact(t, 0.25f, 65f);
        for (float t = 45f; t < 47.7f; t += 0.23f) Step(t, 0.14f);
        for (float t = 45f; t < 47.7f; t += 0.72f) Bass(t, 65.4f, 0.18f);
        Whoosh(46.4f, 0.4f);
        foreach (float t in new[] { 46.5f, 46.85f, 47.12f, 47.33f, 47.49f, 47.61f }) Blip(t, 1320f, 0.14f); // 箱の点滅
        Explosion(47.7f, 0.7f);

        // 49.5–54秒：病院（手術）とショップ
        Real(GameSound.SurgeryAssemble, 49.55f, 0.9f);
        Real(GameSound.SurgeryDone, 51.4f, 0.9f);
        Real(GameSound.Vend, 52.35f, 0.9f);
        Coin(53.2f, 0.25f);

        // 54–57秒：静けさ → 捕まる
        for (float t = 54.0f; t < 54.9f; t += 0.55f) Step(t, 0.22f);
        Heart(54.0f, 0.4f); Heart(54.75f, 0.5f);
        Stinger(55.25f, 0.75f);
        Explosion(55.25f, 0.5f);
        Boom(56.2f, 0.6f);

        // 57–64秒：タイトル（58.3 / 58.95 / 59.6 に止まり、60.3 にロゴ）
        ReelRoll(57.35f, 59.6f);
        Thunk(58.3f); Thunk(58.95f); Thunk(59.6f);
        Coin(59.65f, 0.25f);
        Boom(60.3f, 0.85f);
        float[] chord = { 110f, 164.8f, 220f, 261.6f, 329.6f };
        foreach (float f in chord) Bell(60.35f, f, 0.1f, 3.5f);
        Coin(61.8f, 0.18f);

        Finish(length);
        return mix;
    }

    // ───────── 音の部品 ─────────

    private delegate float Wave(float time);

    /// <summary>start から seconds 秒の間、wave の値を足す。pan は -1（左）〜 1（右）</summary>
    private static void Add(float start, float seconds, Wave wave, float pan = 0f)
    {
        int first = Mathf.RoundToInt(start * SampleRate);
        int count = Mathf.RoundToInt(seconds * SampleRate);
        float left = Mathf.Min(1f, 1f - pan), right = Mathf.Min(1f, 1f + pan);
        for (int i = 0; i < count; i++)
        {
            int n = (first + i) * 2;
            if (n < 0 || n + 1 >= mix.Length) continue;
            float v = wave(i / (float)SampleRate);
            mix[n] += v * left;
            mix[n + 1] += v * right;
        }
    }

    /// <summary>ゲームの効果音（SlotWinSounds）を重ねる。semitones で高さを変える。loopSeconds が 0 より大きければ、その長さだけ繰り返す。cut で打ち切る</summary>
    private static void Game(SlotSynth.Sound sound, float start, float semitones = 0f, float volume = 0.7f, float loopSeconds = 0f, float cut = 0f)
    {
        AudioClip clip = SlotWinSounds.Get(sound);
        float[] data = new float[clip.samples * clip.channels];
        clip.GetData(data, 0);
        int channels = clip.channels;
        double rate = clip.frequency * Math.Pow(2.0, semitones / 12.0);
        float length = loopSeconds > 0f ? loopSeconds : (float)(clip.samples / rate);
        if (cut > 0f) length = Mathf.Min(length, cut - start);
        float total = length;
        Add(start, total, t =>
        {
            int i = (int)(t * rate);
            if (loopSeconds > 0f) i %= clip.samples;
            if (i >= clip.samples) return 0f;
            return data[i * channels] * volume * Mathf.Min(1f, (total - t) / 0.05f);
        });
    }

    /// <summary>ゲームの効果音（GameSynth が計算で作るもの）を重ねる</summary>
    private static void Real(GameSound sound, float start, float volume)
    {
        float[] data = GameSynth.Build(sound);
        Add(start, data.Length / (float)GameSynth.SampleRate, t =>
        {
            int i = (int)(t * GameSynth.SampleRate);
            return i < data.Length ? data[i] * volume * 0.7f : 0f;
        });
    }

    private static float Sin(float frequency, float time) { return Mathf.Sin((float)(2.0 * Math.PI * ((double)frequency * time % 1.0))); }
    private static float White() { return (float)(random.NextDouble() * 2.0 - 1.0); }

    /// <summary>高い音を削った雑音（smooth が小さいほど、こもる）</summary>
    private static Wave LowNoise(float smooth)
    {
        float last = 0f;
        return _ => { last += (White() - last) * smooth; return last; };
    }

    private static void Drone(float start, float end, float f, float volume)
    {
        float length = end - start;
        Wave wind = LowNoise(0.012f);
        Add(start, length, t =>
        {
            float env = Mathf.Min(1f, t / 0.8f) * Mathf.Min(1f, (length - t) / 0.5f);
            float swell = 0.8f + 0.2f * Sin(0.23f, t);
            return env * swell * volume * (Sin(f, t) + 0.6f * Sin(f * 1.007f, t) + 0.35f * Sin(f * 1.498f, t) + 0.15f * Sin(f * 2.01f, t) + wind(t) * 1.6f);
        });
    }

    private static void Boom(float start, float volume)
    {
        Wave n = LowNoise(0.03f);
        Add(start, 1.8f, t => volume * Mathf.Exp(-t * 2.6f) * (Mathf.Sin(2f * Mathf.PI * (34f * t + 40f * (1f - Mathf.Exp(-t * 9f)) / 9f)) + n(t) * 0.8f));
    }

    private static void Impact(float start, float volume, float f)
    {
        Wave n = LowNoise(0.15f);
        Add(start, 0.3f, t => volume * Mathf.Exp(-t * 16f) * (Sin(f * (1f + Mathf.Exp(-t * 30f)), t) + n(t) * 0.6f));
    }

    private static void Thunk(float start)
    {
        Wave n = LowNoise(0.35f);
        Add(start, 0.25f, t => 0.4f * Mathf.Exp(-t * 24f) * (Sin(130f, t) + n(t)));
        Add(start, 0.12f, t => 0.1f * Mathf.Exp(-t * 40f) * Sin(1900f, t));
    }

    private static void ReelRoll(float start, float end)
    {
        float t = start;
        int i = 0;
        while (t < end)
        {
            float progress = (t - start) / (end - start);
            Add(t, 0.04f, x => 0.12f * Mathf.Exp(-x * 120f) * (Sin(2400f, x) + White() * 0.5f), (i % 2 == 0) ? -0.25f : 0.25f);
            t += Mathf.Lerp(0.065f, 0.2f, progress * progress * progress);
            i++;
        }
    }

    private static void Step(float start, float volume)
    {
        Wave n = LowNoise(0.09f);
        Add(start, 0.16f, t => volume * 2.2f * Mathf.Exp(-t * 34f) * n(t), (float)(random.NextDouble() * 0.5 - 0.25));
    }

    private static void Noise(float start, float seconds, float volume, float smooth)
    {
        Wave n = LowNoise(smooth);
        Add(start, seconds, t => volume * n(t) * (random.NextDouble() < 0.7 ? 1f : 0f));
    }

    /// <summary>物が風を切る音</summary>
    private static void Whoosh(float start, float volume)
    {
        const float length = 0.45f;
        float last = 0f;
        Add(start, length, t =>
        {
            float swell = Mathf.Sin(Mathf.PI * t / length);
            last += (White() - last) * Mathf.Lerp(0.03f, 0.3f, swell);
            return volume * swell * swell * last * 2.2f;
        });
    }

    private static void Bass(float start, float f, float volume)
    {
        Add(start, 0.6f, t => volume * Mathf.Min(1f, t * 80f) * Mathf.Exp(-t * 5f) * (Sin(f, t) + 0.4f * Sin(f * 2f, t) + 0.2f * Sin(f * 3f, t)));
    }

    private static void Bell(float start, float f, float volume, float seconds)
    {
        Add(start, seconds, t => volume * Mathf.Min(1f, t * 200f) * Mathf.Exp(-t * 3.2f / seconds * 1.6f) * (Sin(f, t) + 0.35f * Sin(f * 2.001f, t) + 0.12f * Sin(f * 3.01f, t)));
    }

    private static void Blip(float start, float f, float volume)
    {
        Add(start, 0.1f, t => volume * Mathf.Exp(-t * 28f) * Sin(f, t));
    }

    private static void Coin(float start, float volume)
    {
        float pan = (float)(random.NextDouble() - 0.5);
        float f = 1750f + (float)random.NextDouble() * 500f;
        Add(start, 0.07f, t => volume * Mathf.Exp(-t * 35f) * Sin(f, t), pan);
        Add(start + 0.055f, 0.35f, t => volume * Mathf.Exp(-t * 11f) * Sin(f * 1.335f, t), pan);
    }

    private static void Heart(float start, float volume)
    {
        Add(start, 0.2f, t => volume * Mathf.Exp(-t * 22f) * Sin(52f, t));
        Add(start + 0.22f, 0.2f, t => volume * 0.7f * Mathf.Exp(-t * 24f) * Sin(46f, t));
    }

    private static void Riser(float start, float end, float volume)
    {
        float length = end - start;
        float last = 0f;
        Add(start, length, t =>
        {
            float k = t / length;
            last += (White() - last) * Mathf.Lerp(0.01f, 0.35f, k * k);
            float tone = Mathf.Sin(2f * Mathf.PI * (160f * t + 320f * t * t / length));
            return volume * k * k * (last * 1.4f + tone * 0.35f) * Mathf.Min(1f, (length - t) / 0.03f);
        });
    }

    private static void Stinger(float start, float volume)
    {
        float[] notes = { 233.1f, 246.9f, 329.6f, 349.2f, 698.5f, 739.9f };
        Add(start, 1.5f, t =>
        {
            float sum = 0f;
            foreach (float f in notes) sum += 2f * ((f * t) % 1f) - 1f; // のこぎり波
            return volume * 0.28f * Mathf.Exp(-t * 2.4f) * (sum + White() * Mathf.Exp(-t * 14f) * 2f);
        });
    }

    private static void Explosion(float start, float volume)
    {
        Wave low = LowNoise(0.025f);
        Wave high = LowNoise(0.4f);
        Add(start, 2.2f, t => volume * (low(t) * 3.2f * Mathf.Exp(-t * 2.2f) + high(t) * Mathf.Exp(-t * 9f) + Sin(38f, t) * Mathf.Exp(-t * 3f)));
    }

    private static void Ring(float start, float seconds, float volume)
    {
        Add(start, seconds, t => volume * Mathf.Min(1f, t * 4f) * Mathf.Min(1f, (seconds - t) * 2f) * Sin(3150f, t));
    }

    /// <summary>大きすぎる所をなだらかに抑えて、最後を消していく</summary>
    private static void Finish(float length)
    {
        for (int i = 0; i < mix.Length; i++)
        {
            float t = (i / 2) / (float)SampleRate;
            float fade = Mathf.Clamp01((length - t) / 0.8f) * Mathf.Clamp01(t / 0.2f);
            mix[i] = (float)Math.Tanh(mix[i] * 1.1f) * 0.92f * Master * fade;
        }
    }
}
