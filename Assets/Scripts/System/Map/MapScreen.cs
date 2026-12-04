using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 手に持つ携帯端末の地図。Tab（コントローラーはセレクト）を押している間だけ出る。出している間も歩ける。
/// ・まだ入っていない部屋は黒いマップチップ。入ると、その部屋の詳しい見取り図（壁・家具・落とし穴）になる
/// ・自分がいつも画面の中心で、向いている方が上（地図の側が回る）。観戦中は、見ている相手が中心
/// ・仲間が入った部屋・見つけた物も同じように描かれる（見た本人が全員へ配る）。自分と仲間の位置（丸）、
///   トラック、トラックまでの道しるべ、スロット、一度見つけたスクラップ（黄色の点）を出す。敵は出ない
/// ・病院では出ない
/// 部品はゲームシーンの PlayerStatusUI の子「MapUI」に置いてある（作るのは Editor の MapScreenBuilder）。
/// </summary>
public class MapScreen : MonoBehaviour
{
    [System.Serializable]
    public class RoomView
    {
        public RectTransform root;
        public GameObject unknown;       // まだ入っていない部屋（黒いマップチップ）
        public GameObject known;         // 入った部屋
        public RawImage plan;            // 詳しい見取り図
        public RectTransform[] blocks;   // 先に部屋がない出入口を塞ぐ線（上・下・左・右）
    }

    [Header("部品")]
    [SerializeField] private RectTransform device;
    [Tooltip("地図が見える画面の枠")]
    [SerializeField] private RectTransform view;
    [SerializeField] private RectTransform content;
    [SerializeField] private TMP_Text stageText;
    [SerializeField] private RoomView[] rooms;
    [SerializeField] private Image[] players;
    [Tooltip("トラックと玄関前の通路の見取り図（1マス分）")]
    [SerializeField] private RectTransform truck;
    [SerializeField] private RawImage truckPlan;
    [SerializeField] private RectTransform[] trail;
    [SerializeField] private RectTransform[] loot;
    [SerializeField] private RectTransform[] slotMarks;

    [Header("見え方")]
    [SerializeField, Tooltip("部屋1つの大きさ（画面の画素）。マップの広さに関係なく、いつもこの大きさ")]
    private float cellSize = 170f;
    [SerializeField] private Color selfColor = new Color(0.2f, 0.62f, 1f);
    [SerializeField] private Color friendColor = new Color(0.95f, 0.38f, 0.9f);
    [SerializeField, Min(0.01f), Tooltip("端末が出入りする時間（秒）")]
    private float slideSeconds = 0.16f;

    [Header("探索")]
    [SerializeField, Min(1f), Tooltip("スクラップを見つけたことになる距離（m）")]
    private float findDistance = 14f;
    [SerializeField, Range(10f, 80f), Tooltip("見ている向きから、この角度（度）の中なら見つけたことになる")]
    private float findAngle = 42f;

    private const float ExploreInterval = 0.25f;

    private static MapScreen open;

    /// <summary>自分が地図を見ている（銃は撃てない・下の表示は隠す）</summary>
    public static bool IsOpen => open != null;

    private MapGenerator map;
    private PlayerController player;
    private PlayerMovement movement;
    private DisplayTextManager truckBoard;
    private InputAction mapAction;
    private int generation = -1;
    private float exploreTimer;
    private float shown;          // 0 = しまっている、1 = 出ている
    private Vector2 shownPosition;

    private readonly HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
    private readonly HashSet<Item> found = new HashSet<Item>();
    private readonly HashSet<int> foundIds = new HashSet<int>(); // 見つけた物のID（仲間から届いた分も入る）
    private int stage = -1;
    private readonly List<(int stage, string text)> early = new List<(int, string)>(); // 先の日から先に届いた分
    private readonly StringBuilder news = new StringBuilder();
    private readonly Dictionary<Vector2Int, MapGenerator.GeneratedRoom> grid = new Dictionary<Vector2Int, MapGenerator.GeneratedRoom>();

    /// <summary>地図を見ている人（自分か仲間）</summary>
    private struct Viewer
    {
        public Vector3 position;
        public Vector3 eye;
        public Vector3 forward;
        public float yaw;
        public bool self;
        public long seat; // 仲間の席番号（自分は -1）
    }

    private readonly List<Viewer> viewers = new List<Viewer>();
    private readonly List<ulong> remoteIds = new List<ulong>();

    private static readonly Vector2Int[] Steps = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

    public bool IsVisited(Vector2Int gridPos) => visited.Contains(gridPos);
    public int VisitedCount => visited.Count;
    public int FoundCount => found.Count;

    /// <summary>仲間が見たもの（入った部屋と、見つけた物）。形は「R x,y」「I ID」を ; で並べたもの</summary>
    public void Receive(int fromStage, string text)
    {
        if (!FindParts() || string.IsNullOrEmpty(text)) return;
        SyncGeneration();
        if (fromStage > map.CurrentStageLevel) early.Add((fromStage, text)); // 自分の画面がまだ次の日になっていない
        else if (fromStage == map.CurrentStageLevel) Apply(text);
    }

    private void Apply(string text)
    {
        foreach (string entry in text.Split(';'))
        {
            if (entry.Length < 2) continue;
            string[] numbers = entry.Substring(1).Split(',');
            if (entry[0] == 'R' && numbers.Length == 2 && int.TryParse(numbers[0], out int x) && int.TryParse(numbers[1], out int y))
                visited.Add(new Vector2Int(x, y));
            else if (entry[0] == 'I' && int.TryParse(numbers[0], out int id)) foundIds.Add(id);
        }
    }

    private void SyncGeneration()
    {
        if (generation == map.GenerationId) return;
        // 次の日：探索は最初から
        generation = map.GenerationId;
        visited.Clear();
        found.Clear();
        foundIds.Clear();
        exploreTimer = 0f;
        stage = map.CurrentStageLevel;
        for (int i = early.Count - 1; i >= 0; i--)
        {
            if (early[i].stage > stage) continue;
            if (early[i].stage == stage) Apply(early[i].text);
            early.RemoveAt(i);
        }
    }

    private void Awake()
    {
        if (device != null)
        {
            shownPosition = device.anchoredPosition;
            device.gameObject.SetActive(false);
        }
    }

    private void OnDisable()
    {
        if (open == this) open = null;
    }

    private bool FindParts()
    {
        if (map == null) map = FindAnyObjectByType<MapGenerator>();
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                movement = player.GetComponent<PlayerMovement>();
                InputActionMap actions = player.PlayerInputActionsAsset != null ? player.PlayerInputActionsAsset.FindActionMap("Player") : null;
                mapAction = actions?.FindAction("Map");
            }
        }
        return map != null && player != null && movement != null;
    }

    private void Update()
    {
        if (!FindParts()) return;

        SyncGeneration();

        exploreTimer -= Time.deltaTime;
        if (exploreTimer <= 0f)
        {
            exploreTimer = ExploreInterval;
            Explore();
        }

        bool want = mapAction != null && mapAction.IsPressed() && CanShow();
        if (want && open != this)
        {
            open = this;
            GameAudio.Play(GameSound.UiClick, 0.7f);
        }
        else if (!want && open == this) open = null;

        Slide(want);
        if (shown > 0f) Draw();
    }

    private bool CanShow()
    {
        return !PauseMenu.IsOpen && !WorldScreen.BlocksInput && !map.IsHospital && !player.IsInvulnerable() &&
               (!player.IsDown || player.IsSpectating) && !movement.IsControlLocked;
    }

    private void Slide(bool want)
    {
        if (device == null) return;
        shown = Mathf.MoveTowards(shown, want ? 1f : 0f, Time.unscaledDeltaTime / slideSeconds);
        bool active = shown > 0f;
        if (device.gameObject.activeSelf != active) device.gameObject.SetActive(active);
        float k = 1f - (1f - shown) * (1f - shown);
        device.anchoredPosition = shownPosition + Vector2.down * (900f * (1f - k));
    }

    // ───────── 探索 ─────────

    private void CollectViewers()
    {
        viewers.Clear();
        if (!player.IsDown)
        {
            Camera cam = Camera.main;
            viewers.Add(new Viewer
            {
                position = player.transform.position,
                eye = cam != null ? cam.transform.position : player.transform.position + Vector3.up * 0.7f,
                forward = cam != null ? cam.transform.forward : player.transform.forward,
                yaw = player.transform.eulerAngles.y,
                self = true,
                seat = -1,
            });
        }

        RemotePlayerSync sync = RemotePlayerSync.Instance;
        if (sync == null) return;
        sync.GetAliveRemoteIds(remoteIds);
        foreach (ulong id in remoteIds)
        {
            if (!sync.TryGetBodyPosition(id, out Vector3 position)) continue;
            bool hasEye = sync.TryGetAvatarView(id, out Vector3 eye, out Quaternion rotation, out _);
            Vector3 forward = hasEye ? rotation * Vector3.forward : Vector3.forward;
            viewers.Add(new Viewer
            {
                position = position,
                eye = hasEye ? eye : position + Vector3.up * 0.7f,
                forward = forward,
                yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg,
                seat = (long)id,
            });
        }
    }

    // 調べるのは自分が見ている分だけ。仲間の分は、仲間の画面から届く
    private void Explore()
    {
        if (map.IsHospital) return;
        CollectViewers();
        List<MapGenerator.GeneratedRoom> list = map.GetSpawnedRooms();
        news.Length = 0;

        int mine = viewers.FindIndex(v => v.self);
        Viewer viewer = mine >= 0 ? viewers[mine] : default;
        if (mine >= 0)
        {
            MapGenerator.GeneratedRoom room = RoomAt(list, viewer.position);
            if (room != null && visited.Add(room.gridPos))
                news.Append('R').Append(room.gridPos.x).Append(',').Append(room.gridPos.y).Append(';');
        }

        found.RemoveWhere(item => item == null);
        float limit = Mathf.Cos(findAngle * Mathf.Deg2Rad);
        foreach (Item item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (found.Contains(item) || !IsLoot(item)) continue;
            if (item.NetId != 0 && foundIds.Contains(item.NetId)) // 仲間が見つけた物
            {
                found.Add(item);
                continue;
            }
            if (mine < 0) continue;

            Collider body = item.GetComponentInChildren<Collider>();
            Vector3 target = body != null ? body.bounds.center : item.transform.position + Vector3.up * 0.1f;
            Vector3 to = target - viewer.eye;
            float distance = to.magnitude;
            if (distance > findDistance || Vector3.Dot(to / Mathf.Max(0.001f, distance), viewer.forward) < limit) continue;
            // 壁や家具にさえぎられていれば、見えていない
            if (Physics.Linecast(viewer.eye, target, out RaycastHit hit, ~(1 << 2), QueryTriggerInteraction.Ignore) &&
                hit.collider.GetComponentInParent<Item>() != item && hit.collider.GetComponentInParent<PlayerController>() == null) continue;
            found.Add(item);
            if (item.NetId != 0 && foundIds.Add(item.NetId)) news.Append('I').Append(item.NetId).Append(';');
        }

        if (news.Length > 0) GameplaySync.NotifyMapDiscover(map.CurrentStageLevel, news.ToString());
    }

    // 地図に出す物：売れる物（装備と爆弾は出さない。手に持っている見た目は子になっているので数えない）
    private static bool IsLoot(Item item) =>
        item.ItemData != null && !item.ItemData.IsEquipment && !item.ItemData.IsBomb && item.isActiveAndEnabled;

    private MapGenerator.GeneratedRoom RoomAt(List<MapGenerator.GeneratedRoom> list, Vector3 position)
    {
        float half = map.TileSize * 0.5f;
        foreach (MapGenerator.GeneratedRoom room in list)
        {
            if (Mathf.Abs(position.x - room.worldPos.x) <= half && Mathf.Abs(position.z - room.worldPos.z) <= half) return room;
        }
        return null;
    }

    // ───────── 表示 ─────────

    private void Draw()
    {
        List<MapGenerator.GeneratedRoom> list = map.GetSpawnedRooms();
        if (list.Count == 0 || content == null || view == null) return;
        CollectViewers();

        // 中心にする人：自分。観戦中は、見ている相手
        long watching = player.IsSpectating ? RemotePlayerSync.SpectatedClientId : -1;
        Viewer focus = default;
        bool hasFocus = false;
        foreach (Viewer viewer in viewers)
        {
            if (player.IsSpectating ? viewer.seat != watching : !viewer.self) continue;
            focus = viewer;
            hasFocus = true;
        }

        if (truckBoard == null) truckBoard = FindAnyObjectByType<DisplayTextManager>();
        bool hasTruck = truckBoard != null && map.GetBusGridPos().HasValue;
        Vector3 truckPosition = hasTruck ? truckBoard.CargoPoint(0.5f, 0.5f) : Vector3.zero;

        float tile = map.TileSize;
        grid.Clear();
        foreach (MapGenerator.GeneratedRoom room in list) grid[room.gridPos] = room;

        // 中心の人をいつも画面の真ん中に置き、向いている方が上になるように地図を回す
        float cell = cellSize;
        float scale = cell / tile; // 1m の画素数
        Vector3 center = hasFocus ? focus.position : player.transform.position;
        float yaw = hasFocus ? focus.yaw : player.transform.eulerAngles.y;
        Quaternion turn = Quaternion.Euler(0f, 0f, yaw);
        Quaternion upright = Quaternion.Inverse(turn); // 地図が回っても、字や印は立てたままにする

        Vector2 Spot(Vector3 world) => new Vector2(world.x, world.z) * scale;

        content.localRotation = turn;
        content.anchoredPosition = -(Vector2)(turn * (Vector3)Spot(center));

        // 部屋
        for (int i = 0; i < rooms.Length; i++)
        {
            RoomView slot = rooms[i];
            bool used = i < list.Count;
            SetActive(slot.root.gameObject, used);
            if (!used) continue;

            MapGenerator.GeneratedRoom room = list[i];
            bool known = visited.Contains(room.gridPos);
            slot.root.anchoredPosition = Spot(room.worldPos);
            slot.root.sizeDelta = new Vector2(cell, cell);
            SetActive(slot.unknown, !known);
            SetActive(slot.known, known);
            if (!known) continue;

            Texture2D texture = room.chipData != null ? room.chipData.plan : null;
            slot.plan.enabled = texture != null;
            slot.plan.texture = texture;
            // 部屋は上から見て時計回りに回して置くので、図も同じ向きに回す
            slot.plan.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -room.rotationAngle);

            for (int d = 0; d < slot.blocks.Length && d < Steps.Length; d++)
            {
                bool door = d == 0 ? room.topDoor : d == 1 ? room.bottomDoor : d == 2 ? room.leftDoor : room.rightDoor;
                bool toTruck = hasTruck && room.gridPos == map.GetBusGridPos().Value && d == map.GetBusDirection();
                bool blocked = door && !grid.ContainsKey(room.gridPos + Steps[d]) && !toTruck;
                RectTransform bar = slot.blocks[d];
                SetActive(bar.gameObject, blocked);
                if (!blocked) continue;
                float width = cell * 0.22f, thick = Mathf.Max(4f, cell * 0.035f);
                bar.sizeDelta = d < 2 ? new Vector2(width, thick) : new Vector2(thick, width);
                bar.anchoredPosition = (Vector2)Steps[d] * (cell * 0.5f - thick);
            }
        }

        // トラックと通路：置いてあるマスに、置いた向きで図を重ねる（部屋に入っていなくても出す）
        Transform bus = map.SpawnedBus;
        SetActive(truck.gameObject, hasTruck && bus != null);
        if (hasTruck && bus != null)
        {
            truck.anchoredPosition = Spot(bus.position);
            truck.sizeDelta = new Vector2(cell, cell);
            truck.localRotation = Quaternion.Euler(0f, 0f, -bus.eulerAngles.y);
        }

        // スロット（入った部屋にある台）
        List<GameObject> machines = map.GetSpawnedSlots();
        int marked = 0;
        foreach (GameObject machine in machines)
        {
            if (marked >= slotMarks.Length) break;
            if (machine == null || !machine.activeInHierarchy) continue;
            MapGenerator.GeneratedRoom room = RoomAt(list, machine.transform.position);
            if (room == null || !visited.Contains(room.gridPos)) continue;
            slotMarks[marked].anchoredPosition = Spot(machine.transform.position);
            slotMarks[marked].localRotation = upright;
            SetActive(slotMarks[marked].gameObject, true);
            marked++;
        }
        for (int i = marked; i < slotMarks.Length; i++) SetActive(slotMarks[i].gameObject, false);

        // 見つけたスクラップ
        int dots = 0;
        foreach (Item item in found)
        {
            if (dots >= loot.Length) break;
            if (item == null || !item.isActiveAndEnabled) continue;
            Vector3 position = item.transform.position;
            if (truckBoard != null && truckBoard.IsInsideTruck(position)) continue;
            MapGenerator.GeneratedRoom room = RoomAt(list, position);
            if (room == null || !visited.Contains(room.gridPos)) continue;
            loot[dots].anchoredPosition = Spot(position);
            SetActive(loot[dots].gameObject, true);
            dots++;
        }
        for (int i = dots; i < loot.Length; i++) SetActive(loot[i].gameObject, false);

        DrawTrail(list, hasTruck, center, truckPosition, Spot);

        // 自分と仲間
        int marks = 0;
        foreach (Viewer viewer in viewers)
        {
            if (marks >= players.Length) break;
            Image mark = players[marks++];
            SetActive(mark.gameObject, true);
            bool main = hasFocus && viewer.seat == focus.seat;
            mark.rectTransform.anchoredPosition = Spot(viewer.position);
            mark.color = main ? selfColor : friendColor;
        }
        for (int i = marks; i < players.Length; i++) SetActive(players[i].gameObject, false);
        // 中心の人は、いちばん手前に
        for (int i = 0; i < marks && i < viewers.Count; i++)
            if (hasFocus && viewers[i].seat == focus.seat) players[i].transform.SetAsLastSibling();

        if (stageText != null) stageText.text = Localization.T($"{map.CurrentStageLevel}日目", $"DAY {map.CurrentStageLevel}");
    }

    // トラックまでの道しるべ：部屋の出入口をたどる点の列
    private void DrawTrail(List<MapGenerator.GeneratedRoom> list, bool shownTrail, Vector3 from, Vector3 to, System.Func<Vector3, Vector2> spot)
    {
        int used = 0;
        MapGenerator.GeneratedRoom start = shownTrail ? RoomAt(list, from) : null;
        if (start != null)
        {
            Vector2Int goal = map.GetBusGridPos().Value;
            // 通ったことのある部屋だけでたどれなければ、全部の部屋でたどる
            List<Vector2Int> path = FindPath(start.gridPos, goal, true) ?? FindPath(start.gridPos, goal, false);
            if (path != null)
            {
                List<Vector2> points = new List<Vector2> { spot(from) };
                for (int i = 1; i < path.Count; i++) points.Add(spot(grid[path[i]].worldPos));
                points.Add(spot(to));

                const float Gap = 18f;
                float skip = Gap * 1.6f; // 自分の丸の近くは空ける
                for (int i = 1; i < points.Count && used < trail.Length; i++)
                {
                    Vector2 a = points[i - 1], b = points[i];
                    float length = Vector2.Distance(a, b);
                    for (float at = skip; at < length && used < trail.Length; at += Gap)
                    {
                        trail[used].anchoredPosition = Vector2.Lerp(a, b, at / length);
                        SetActive(trail[used].gameObject, true);
                        used++;
                    }
                    skip = Mathf.Repeat(skip - length, Gap);
                }
            }
        }
        for (int i = used; i < trail.Length; i++) SetActive(trail[i].gameObject, false);
    }

    private List<Vector2Int> FindPath(Vector2Int start, Vector2Int goal, bool onlyVisited)
    {
        Dictionary<Vector2Int, Vector2Int> previous = new Dictionary<Vector2Int, Vector2Int> { { start, start } };
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            Vector2Int at = queue.Dequeue();
            if (at == goal)
            {
                List<Vector2Int> path = new List<Vector2Int> { at };
                while (at != start)
                {
                    at = previous[at];
                    path.Insert(0, at);
                }
                return path;
            }
            MapGenerator.GeneratedRoom room = grid[at];
            for (int d = 0; d < Steps.Length; d++)
            {
                Vector2Int next = at + Steps[d];
                bool door = d == 0 ? room.topDoor : d == 1 ? room.bottomDoor : d == 2 ? room.leftDoor : room.rightDoor;
                if (!door || previous.ContainsKey(next) || !grid.TryGetValue(next, out MapGenerator.GeneratedRoom other)) continue;
                bool back = d == 0 ? other.bottomDoor : d == 1 ? other.topDoor : d == 2 ? other.rightDoor : other.leftDoor;
                if (!back || (onlyVisited && !visited.Contains(next) && next != goal)) continue;
                previous[next] = at;
                queue.Enqueue(next);
            }
        }
        return null;
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active) target.SetActive(active);
    }
}
