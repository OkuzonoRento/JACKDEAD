using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 銃を撃ったときの、銃口の光・煙・当たった所の火花と、銃声。
/// 部品はゲームシーンの「WorldEffects/GunEffects」に置いてあり（色や大きさは、その中の ParticleSystem で直せる）、
/// 撃った場所へ動かして使い回す。作るのは Editor の GunBuilder。
/// </summary>
public class GunEffects : MonoBehaviour
{
    private const float FlashSeconds = 0.09f;

    [SerializeField] private ParticleSystem flash;
    [SerializeField] private ParticleSystem smoke;
    [SerializeField] private ParticleSystem sparks;
    [SerializeField] private Light muzzleLight;
    [SerializeField, Min(0f)] private float lightIntensity = 14f;

    private float lit;

    public void Play(Vector3 muzzle, Vector3 forward, IList<(Vector3 point, Vector3 normal)> marks)
    {
        GameAudio.PlayAt(GameSound.Gunshot, muzzle, 1f, Random.Range(0.94f, 1.05f), 60f);

        Emit(flash, muzzle + forward * 0.06f, forward * 0.5f, 3);
        Emit(smoke, muzzle + forward * 0.12f, forward * 1.2f, 6);
        foreach ((Vector3 point, Vector3 normal) in marks)
            Emit(sparks, point + normal * 0.03f, normal * 2.2f, 5);

        if (muzzleLight == null) return;
        muzzleLight.transform.position = muzzle + forward * 0.15f;
        muzzleLight.intensity = lightIntensity;
        muzzleLight.enabled = true;
        lit = FlashSeconds;
    }

    private static void Emit(ParticleSystem system, Vector3 position, Vector3 velocity, int count)
    {
        if (system == null) return;
        for (int i = 0; i < count; i++)
        {
            ParticleSystem.EmitParams one = new ParticleSystem.EmitParams
            {
                position = position + Random.insideUnitSphere * 0.03f,
                velocity = velocity * Random.Range(0.4f, 1.3f) + Random.insideUnitSphere * (velocity.magnitude * 0.5f),
                applyShapeToPosition = false,
            };
            system.Emit(one, 1);
        }
    }

    private void Update()
    {
        if (lit <= 0f) return;
        lit -= Time.deltaTime;
        if (muzzleLight == null) return;
        muzzleLight.intensity = lightIntensity * Mathf.Clamp01(lit / FlashSeconds);
        if (lit <= 0f) muzzleLight.enabled = false;
    }
}
