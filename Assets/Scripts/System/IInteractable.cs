using UnityEngine;

public interface IInteractable
{
    // 視点を合わせたときにUIに表示するプロンプト名
    string GetInteractPrompt();

    // 長押しが必要な時間（クリックですぐ反応なら 0f や短めの時間）
    float GetHoldTime();

    // Fキー長押しが完了した（または押された）ときに実行される処理
    void OnInteract();

    // 条件付きでインタラクトできるかどうか
    bool CanInteract();
}

/// <summary>左クリックでも、長押しなしですぐ操作できるもの（人体賭博のパネル）が追加で持つ</summary>
public interface IClickInteractable { }

/// <summary>長押ししている間に、対象を動かしたいもの（出発レバー）が追加で持つ</summary>
public interface IHoldFeedback
{
    /// <summary>長押し中に毎フレーム呼ばれる（0〜1）。離すと呼ばれなくなる</summary>
    void OnHoldProgress(float progress);

    /// <summary>条件を満たしていないのに、操作しようとした</summary>
    void OnHoldDenied();
}