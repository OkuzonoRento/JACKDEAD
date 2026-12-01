using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// タイトルの「チュートリアル」から入る練習の状態。進行は TutorialController。
/// チュートリアル中の決まり:
/// ・セーブは読み書きしない（死亡による削除もしない）
/// ・敵は出ない。落とし穴のある部屋は使わず、スクラップも自動では置かない（練習用の物は、拾う案内で目の前に出す）
/// ・スロットは最初から1台置く。スロットの案内まで回せず、回すと必ず当たる
/// ・投げてもアイテムの値段は下がらない。正気度は減らない
/// ・倒れても（落下しても）ゲームオーバーにせず、トラックへ戻る
/// ・出発レバーは、スロットで当たるまで引けない。引くと次のステージへは進まず、チュートリアルが終わる
/// タイトルへ戻ると解除する。
/// </summary>
public static class TutorialMode
{
    public static bool IsActive { get; private set; }

    private static PlayerDataAsset usedData; // チュートリアルで書き換えた進行データ（終わったら空に戻す）

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsActive = false;
        usedData = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    /// <summary>チュートリアルを始める準備（このあと、呼んだ側がゲームシーンを読み込む）</summary>
    public static void Begin()
    {
        NetworkSession net = NetworkSession.Instance;
        if (net != null && net.IsOnline) net.LeaveRoom();

        SaveSystem.IsMultiplayerMode = false;
        SaveSystem.ClearCurrentData(); // メモリ上を「セーブなし」にする（ファイルは触らない）
        IsActive = true;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == NetworkSession.TitleSceneName)
        {
            // 練習で拾った物などを、進行データに残さない
            if (IsActive) Clear(usedData);
            usedData = null;
            IsActive = false;
            return;
        }
        if (!IsActive || scene.name != NetworkSession.GameSceneName) return;

        // 前のゲームの所持金・持ち物・レベルを残さない（各スクリプトの Start より前）
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (player == null || player.PlayerData == null) return;

        usedData = player.PlayerData;
        Clear(usedData);

        MapGenerator map = Object.FindAnyObjectByType<MapGenerator>();
        if (map != null) map.SetStartLevel(1);
    }

    private static void Clear(PlayerDataAsset data)
    {
        if (data == null) return;
        data.PlayerMoney = 0;
        data.CurrentStageLevel = 1;
        data.TotalRepaidDebt = 0;
        data.Inventory = new ItemDataAsset[3];
        data.InventoryValues = new int[3];
        data.Body = 0;
    }
}
