using System;
using TMPro;
using UnityEngine;

/// <summary>
/// 観戦している間だけ、画面の部品（ゲージ・持ち物・名前と重量）の位置と大きさを、観戦用の配置に変える。
/// 観戦が終わると、元の配置に戻す。中身（観戦先の値）は、それぞれの部品がいつも通り表示する。
/// 観戦用の位置と大きさは、シーンの PlayerStatusUI に付いているこの一覧で直せる。
/// </summary>
public class SpectatorLayout : MonoBehaviour
{
    [Serializable]
    public class Item
    {
        public RectTransform target;
        [Tooltip("基準にする画面の位置（左下が 0,0、右上が 1,1）")]
        public Vector2 anchor;
        public Vector2 pivot;
        public Vector2 position;
        public Vector2 size;
        [Min(0.1f)] public float scale = 1f;
        [Tooltip("文字の部品で、そろえ方も変える")]
        public bool changeAlignment;
        public TextAlignmentOptions alignment = TextAlignmentOptions.Center;

        // 元の配置
        [NonSerialized] public Vector2 homeAnchorMin, homeAnchorMax, homePivot, homePosition, homeSize;
        [NonSerialized] public Vector3 homeScale;
        [NonSerialized] public TextAlignmentOptions homeAlignment;
    }

    public Item[] items;

    private bool applied;

    private void LateUpdate()
    {
        bool spectating = RemotePlayerSync.SpectatedClientId >= 0;
        if (spectating == applied) return;
        applied = spectating;

        foreach (Item item in items)
        {
            if (item == null || item.target == null) continue;
            if (spectating) Apply(item);
            else Restore(item);
        }
    }

    private static void Apply(Item item)
    {
        RectTransform t = item.target;
        item.homeAnchorMin = t.anchorMin;
        item.homeAnchorMax = t.anchorMax;
        item.homePivot = t.pivot;
        item.homePosition = t.anchoredPosition;
        item.homeSize = t.sizeDelta;
        item.homeScale = t.localScale;

        t.anchorMin = t.anchorMax = item.anchor;
        t.pivot = item.pivot;
        t.sizeDelta = item.size;
        t.anchoredPosition = item.position;
        t.localScale = new Vector3(item.scale, item.scale, 1f);

        if (item.changeAlignment && t.TryGetComponent(out TMP_Text text))
        {
            item.homeAlignment = text.alignment;
            text.alignment = item.alignment;
        }
    }

    private static void Restore(Item item)
    {
        RectTransform t = item.target;
        t.anchorMin = item.homeAnchorMin;
        t.anchorMax = item.homeAnchorMax;
        t.pivot = item.homePivot;
        t.sizeDelta = item.homeSize;
        t.anchoredPosition = item.homePosition;
        t.localScale = item.homeScale;

        if (item.changeAlignment && t.TryGetComponent(out TMP_Text text)) text.alignment = item.homeAlignment;
    }
}
