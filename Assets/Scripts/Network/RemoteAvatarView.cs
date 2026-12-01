using TMPro;
using UnityEngine;

/// <summary>
/// 他のプレイヤー1人ぶんの姿。ゲームシーンの「RemotePlayers」に、あらかじめ人数ぶん置いてある。
/// 誰かが入ると RemotePlayerSync が空いている物を表示して使い、抜けると隠して戻す。
/// 見た目（体・目印・名前の文字）は、この下の子を直せば変えられる。体の色だけは、入った人の番号で決まる。
/// </summary>
public class RemoteAvatarView : MonoBehaviour
{
    [Tooltip("体（カプセル）。位置・向き・しゃがみは、これを動かす")]
    public GameObject body;
    public Renderer bodyRenderer;
    public TextMeshPro nameLabel;
    [Tooltip("手に持っているアイテムを飾る位置")]
    public Transform handAnchor;
    [Tooltip("その人の懐中電灯。設定は、自分の懐中電灯から写す")]
    public Light flashlight;

    /// <summary>だれかが使っている</summary>
    public bool InUse { get; set; }
}
