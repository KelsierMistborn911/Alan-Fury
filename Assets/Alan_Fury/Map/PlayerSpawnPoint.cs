using UnityEngine;

/// <summary>
/// Спавн на дороге. Каждый вызов, включая повторный: спрятать, луч, потом тело, потом спад.
/// </summary>
[DefaultExecutionOrder(-50)]
public class PlayerSpawnPoint : MonoBehaviour
{
    public float randomRadius = 1.5f;
    public bool snapToRoad = true;
    public float groundProbe = 120f;
    [Tooltip("Корень дороги, если есть. Иначе ищется объект с Road / дорог в имени.")]
    public Transform roadRoot;
    [Tooltip("Игрок на сцене. Пусто — ищется по тегу Player или по имени.")]
    public Transform player;
    public bool playOnStart = true;
    [Header("Не в деревьях")]
    [Tooltip("Перед постановкой проверять клетку (MapGrid, ствол) и коллайдеры (Trees/Default); занято — ближайшее свободное место.")]
    public bool avoidTrees = true;
    [Tooltip("Насколько далеко искать свободное место от точки спавна, м.")]
    public float treeSearchRadius = 8f;

    public static bool TryGetSpawnPose(out Vector3 position, out Quaternion rotation)
    {
        return TryGetSpawnPose(out position, out rotation, null);
    }

    public static bool TryGetSpawnPose(out Vector3 position, out Quaternion rotation, Transform actor)
    {
        var point = First();
        if (point == null)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            return false;
        }

        point.Spawn(actor, out position, out rotation);
        return true;
    }

    public static void Respawn(Transform actor)
    {
        var point = First();
        if (point == null || actor == null) return;
        point.Spawn(actor, out _, out _);
    }

    void Awake()
    {
        if (player == null)
            player = FindPlayer();
        var arrival = GetComponent<SpawnArrivalLight>();
        if (arrival != null && player != null)
            arrival.Arm(player);
    }

    void Start()
    {
        if (!playOnStart) return;
        // Пришли с карты региона — центр гекса ставит LocationStream. Дорогу не трогать.
        HexSpawnRequest.TryRestore();
        if (HexSpawnRequest.HasRequest)
        {
            playOnStart = false;
            enabled = false;
            return;
        }
        Spawn(player, out _, out _);
    }

    public void Spawn(Transform actor, out Vector3 position, out Quaternion rotation)
    {
        // Запрос с RegionMap — сажаем в центр выбранного гекса, дорога не участвует.
        HexSpawnRequest.TryRestore();
        if (HexSpawnRequest.HasRequest)
        {
            var center = HexSpawnRequest.WorldCenter();
            Vector3 hexPos = Ground(new Vector3(center.x, center.y + 20f, center.z));
            if (hexPos.y < 0.5f) hexPos.y = center.y + 1.5f;
            hexPos = ClearOfTrees(actor, hexPos);
            position = hexPos;
            rotation = actor != null ? actor.rotation : transform.rotation;
            if (actor != null)
                Plant(actor, hexPos, rotation);

            var hexArrival = GetComponent<SpawnArrivalLight>();
            if (hexArrival != null)
            {
                hexArrival.playOnStart = false;
                if (actor != null) hexArrival.Arm(actor);
                hexArrival.Play(hexPos);
            }
            return;
        }
        Vector3 pos = transform.position;
        if (randomRadius > 0.01f)
        {
            Vector2 xz = Random.insideUnitCircle * randomRadius;
            pos.x += xz.x;
            pos.z += xz.y;
        }

        pos = snapToRoad ? Snap(pos) : Ground(pos);
        pos = ClearOfTrees(actor, pos);
        position = pos;
        rotation = transform.rotation;
        transform.position = pos;

        if (actor != null)
            Plant(actor, pos, rotation);

        var arrival = GetComponent<SpawnArrivalLight>();
        if (arrival == null)
            arrival = gameObject.AddComponent<SpawnArrivalLight>();
        arrival.playOnStart = false;
        if (actor != null)
            arrival.Arm(actor);
        arrival.Play(pos);
    }

    static PlayerSpawnPoint First()
    {
        var points = FindObjectsOfType<PlayerSpawnPoint>();
        if (points == null || points.Length == 0) return null;
        return points[0];
    }

    static Transform FindPlayer()
    {
        var tagged = GameObject.FindGameObjectWithTag("Player");
        if (tagged != null) return tagged.transform;
        var all = FindObjectsOfType<Transform>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == "Player") return all[i];
        }
        return null;
    }

    Vector3 Snap(Vector3 from)
    {
        Renderer best = null;
        float bestSq = float.PositiveInfinity;
        var rends = roadRoot != null
            ? roadRoot.GetComponentsInChildren<Renderer>(true)
            : FindObjectsOfType<Renderer>();
        for (int i = 0; i < rends.Length; i++)
        {
            var r = rends[i];
            if (r == null || !IsRoad(r.transform)) continue;
            Vector3 c = r.bounds.ClosestPoint(from);
            float sq = (c - from).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = r;
            }
        }

        if (best == null)
            return Ground(from);

        Vector3 onRoad = best.bounds.ClosestPoint(from);
        return Ground(new Vector3(onRoad.x, best.bounds.max.y + 2f, onRoad.z));
    }

    static bool IsRoad(Transform t)
    {
        while (t != null)
        {
            string n = t.name;
            if (n.IndexOf("road", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("дорог", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            t = t.parent;
        }
        return false;
    }

    Vector3 Ground(Vector3 xz)
    {
        Vector3 origin = new Vector3(xz.x, xz.y + groundProbe, xz.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, groundProbe * 2f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * 0.05f;
        return xz;
    }

    // Не ставить в ствол/коллайдер дерева: ближайшее свободное место (SpawnSafety, кольца до treeSearchRadius).
    Vector3 ClearOfTrees(Transform actor, Vector3 pos)
    {
        if (!avoidTrees) return pos;
        Vector3 safe = SpawnSafety.ClearPosFor(actor != null ? actor.gameObject : null, pos, treeSearchRadius, actor);
        if (!SpawnSafety.LastFound)
            Debug.LogWarning("PlayerSpawnPoint: свободного места в " + treeSearchRadius + " м не нашлось — спавн в исходной точке.", this);
        else if ((safe - pos).sqrMagnitude > 0.01f)
            Debug.Log("PlayerSpawnPoint: точка спавна в дереве/коллайдере, сдвинута на " + Vector3.Distance(safe, pos).ToString("0.0") + " м.", this);
        return safe;
    }

    void Plant(Transform actor, Vector3 pos, Quaternion rot)
    {
        var cc = actor.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        actor.SetPositionAndRotation(pos, rot);
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.9f, 0.4f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, Mathf.Max(0.35f, randomRadius));
        Gizmos.DrawLine(transform.position, transform.position + transform.forward * 1.5f);
    }
#endif
}

