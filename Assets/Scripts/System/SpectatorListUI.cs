using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 観戦している人の名前の一覧（画面の左下）。倒れて観戦している人の画面にだけ出る。見出しや印は付けず、名前だけを並べる。
/// 部品はシーンに置いてあり（PlayerStatusUI の子「SpectatorList」）、見た目や位置はそこで直せる。人数が増えると上へ伸びる。
/// 作り直すときは メニュー JackDead/Game/観戦者の一覧をシーンに作成。
/// </summary>
public class SpectatorListUI : MonoBehaviour
{
    public CanvasGroup group;
    public TextMeshProUGUI namesText;

    private const float RefreshInterval = 0.2f;

    private PlayerController player;
    private float timer;
    private readonly List<ulong> ids = new List<ulong>();
    private readonly List<string> names = new List<string>();

    private void Awake()
    {
        Show(false);
    }

    private void Update()
    {
        if (player == null) player = FindAnyObjectByType<PlayerController>();
        if (player == null || !player.IsSpectating)
        {
            Show(false);
            timer = 0f;
            return;
        }

        timer -= Time.unscaledDeltaTime;
        if (timer > 0f) return;
        timer = RefreshInterval;

        Collect();
        if (namesText != null) namesText.text = string.Join("\n", names);
        Show(true);
    }

    /// <summary>観戦している（倒れている）人の名前。自分が先頭で、ほかは席の番号順</summary>
    private void Collect()
    {
        names.Clear();
        string mine = NetworkSession.Instance != null ? NetworkSession.Instance.LocalPlayerName : "Player";
        names.Add(mine + Localization.T("（あなた）", " (YOU)"));

        if (RemotePlayerSync.Instance == null) return;
        NetworkManager net = NetworkManager.Singleton;
        RemotePlayerSync.Instance.GetRemoteIds(ids);
        foreach (ulong id in ids)
        {
            if (net != null && id == net.LocalClientId) continue;
            if (GameplaySync.IsDead(id)) names.Add(RemotePlayerSync.Instance.GetAvatarName(id));
        }
    }

    private void Show(bool visible)
    {
        if (group != null) group.alpha = visible ? 1f : 0f;
    }
}
