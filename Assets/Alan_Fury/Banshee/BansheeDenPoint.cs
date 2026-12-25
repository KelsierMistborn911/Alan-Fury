using UnityEngine;

/// <summary>
/// Маркер территории баньши — один гекс местности (аналог WolfDenPoint для стаи).
/// Привязывается к RegionLayout.BansheeHex (или к customHex) и при наличии bansheePrefab
/// спавнит баньши в безопасной точке внутри гекса через SpawnSafety.
/// </summary>
public class BansheeDenPoint : MonoBehaviour
{
    public static BansheeDenPoint Instance { get; private set; }

    [Header("Территория (один гекс)")]
    [Tooltip("Брать гекс автоматически из RegionLayout.BansheeHex.")]
    public bool useRegionLayoutHex = true;
    [Tooltip("Свой гекс (q, r), если useRegionLayoutHex выключен.")]
    public Vector2Int customHex;
    [Tooltip("Сторона гекса (м), если в сцене нет LocationStream.")]
    public float hexSideFallback = 200f;
    [Tooltip("Небольшой буфер (м) за границей гекса для агро и преследования.")]
    public float aggroMargin = 20f;
    [Tooltip("Отступ внутрь от границы гекса для точек патруля (м).")]
    public float patrolInset = 18f;

    [Header("Спавн баньши (опционально)")]
    [Tooltip("Если задан — баньши заспавнится автоматически на Start внутри гекса.")]
    public GameObject bansheePrefab;
    public float spawnOffsetMin = 6f;
    public float spawnOffsetMax = 28f;
    public int seed = 0;

    public Vector2Int HexCoords { get; private set; }
    public Vector3 HexCenter { get; private set; }
    public float HexSide { get; private set; } = 200f;
    public Vector3 Position => transform.position;

    /// <summary>Внутренний радиус (апофема) гекса: side * sqrt(3) / 2.</summary>
    public float HexApothem => HexSide * 0.8660254f;
    public float PatrolRadius => Mathf.Max(12f, HexApothem - patrolInset);
    public float AggroRadius => HexApothem + Mathf.Max(0f, aggroMargin);

    LocationStream _stream;
    bool _initialized;
    GameObject _spawned;

    void Awake()
    {
        if (Instance == null) Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        ResolveHex();
        if (bansheePrefab != null && _spawned == null)
            SpawnBanshee();
    }

    public void ResolveHex()
    {
        if (_initialized) return;
        _initialized = true;

        _stream = FindObjectOfType<LocationStream>();
        HexSide = _stream != null && _stream.hexSize > 1f ? _stream.hexSize : hexSideFallback;

        if (useRegionLayoutHex)
        {
            if (RegionLayout.Seed == 0)
            {
                int layoutSeed = _stream != null ? _stream.seed : 42;
                RegionLayout.Build(layoutSeed);
            }
            HexCoords = RegionLayout.BansheeHex;
        }
        else
        {
            HexCoords = customHex;
        }

        Vector3 center = HexToWorld(HexCoords.x, HexCoords.y);
        center.y = SampleGroundY(center.x, center.z, center.y);
        HexCenter = center;

        var rnd = seed != 0 ? new System.Random(seed) : new System.Random();
        float ang = (float)rnd.NextDouble() * Mathf.PI * 2f;
        float dist = Mathf.Lerp(spawnOffsetMin, Mathf.Min(spawnOffsetMax, PatrolRadius * 0.5f), (float)rnd.NextDouble());
        Vector3 pos = HexCenter + new Vector3(Mathf.Cos(ang) * dist, 0f, Mathf.Sin(ang) * dist);
        pos.y = SampleGroundY(pos.x, pos.z, HexCenter.y);
        transform.position = pos;

        Debug.Log($"BansheeDenPoint: территория гекс ({HexCoords.x},{HexCoords.y}), центр {HexCenter}, точка {pos}");
    }

    public GameObject SpawnBanshee()
    {
        if (bansheePrefab == null) return null;
        ResolveHex();

        Vector3 spawnPos = SpawnSafety.ClearPosFor(bansheePrefab, transform.position, 8f);
        spawnPos.y = SampleGroundY(spawnPos.x, spawnPos.z, transform.position.y);

        _spawned = Instantiate(bansheePrefab, spawnPos, Quaternion.identity);
        _spawned.name = bansheePrefab.name;

        var brain = _spawned.GetComponent<BansheeBrain>();
        if (brain != null)
            brain.den = this;

        return _spawned;
    }

    /// <summary>Точная проверка принадлежности мировых координат одному гексу баньши.</summary>
    public bool IsInsideHex(Vector3 worldPos)
    {
        if (!_initialized) ResolveHex();
        Vector2Int h = WorldToHex(worldPos);
        return h == HexCoords;
    }

    /// <summary>Внутри одного гекса баньши + небольшой радиус-буфер.</summary>
    public bool IsInsideTerritory(Vector3 worldPos, float extraMargin = 0f)
    {
        if (!_initialized) ResolveHex();
        if (WorldToHex(worldPos) == HexCoords) return true;

        float dx = worldPos.x - HexCenter.x;
        float dz = worldPos.z - HexCenter.z;
        float limit = HexApothem + Mathf.Max(0f, aggroMargin + extraMargin);
        return dx * dx + dz * dz <= limit * limit;
    }

    /// <summary>Выбирает наземную точку патруля внутри единственного гекса.</summary>
    public Vector3 PickPatrolPoint(System.Random rng = null)
    {
        if (!_initialized) ResolveHex();
        float maxR = PatrolRadius;

        for (int attempt = 0; attempt < 8; attempt++)
        {
            float ang = rng != null ? (float)rng.NextDouble() * Mathf.PI * 2f : Random.value * Mathf.PI * 2f;
            float t = rng != null ? (float)rng.NextDouble() : Random.value;
            float dist = Mathf.Sqrt(t) * maxR;
            Vector3 p = HexCenter + new Vector3(Mathf.Cos(ang) * dist, 0f, Mathf.Sin(ang) * dist);
            if (WorldToHex(p) == HexCoords)
            {
                p.y = SampleGroundY(p.x, p.z, HexCenter.y);
                return p;
            }
        }

        Vector3 fallback = HexCenter;
        fallback.y = SampleGroundY(fallback.x, fallback.z, HexCenter.y);
        return fallback;
    }

    public Vector3 HexToWorld(int q, int r)
    {
        if (_stream != null) return _stream.HexToWorld(q, r);
        float x = HexSide * (Mathf.Sqrt(3f) * q + Mathf.Sqrt(3f) * 0.5f * r);
        float z = HexSide * (1.5f * r);
        return new Vector3(x, 0f, z);
    }

    public Vector2Int WorldToHex(Vector3 world)
    {
        if (_stream != null) return _stream.WorldToHex(world);
        float q = (Mathf.Sqrt(3f) / 3f * world.x - 1f / 3f * world.z) / HexSide;
        float r = (2f / 3f * world.z) / HexSide;
        return HexRound(q, r);
    }

    public float SampleGroundY(float wx, float wz, float fallbackY)
    {
        if (_stream != null)
            return _stream.HeightAtWorld(wx, wz);

        if (Physics.Raycast(new Vector3(wx, fallbackY + 40f, wz), Vector3.down, out var hit, 120f))
            return hit.point.y;

        return fallbackY;
    }

    static Vector2Int HexRound(float q, float r)
    {
        float s = -q - r;
        int rq = Mathf.RoundToInt(q);
        int rr = Mathf.RoundToInt(r);
        int rs = Mathf.RoundToInt(s);
        float qd = Mathf.Abs(rq - q);
        float rd = Mathf.Abs(rr - r);
        float sd = Mathf.Abs(rs - s);
        if (qd > rd && qd > sd) rq = -rr - rs;
        else if (rd > sd) rr = -rq - rs;
        return new Vector2Int(rq, rr);
    }

    void OnDrawGizmosSelected()
    {
        Vector3 c = _initialized ? HexCenter : transform.position;
        float side = _initialized ? HexSide : hexSideFallback;

        // Граница одного гекса (фиолетовая)
        Gizmos.color = new Color(0.65f, 0.35f, 0.95f, 0.9f);
        Vector3 prev = c;
        for (int i = 0; i <= 6; i++)
        {
            float a = i * Mathf.PI * 2f / 6f + Mathf.PI / 6f;
            Vector3 p = c + new Vector3(Mathf.Cos(a) * side, 0.35f, Mathf.Sin(a) * side);
            if (i > 0) Gizmos.DrawLine(prev, p);
            prev = p;
        }

        // Круг патруля
        Gizmos.color = new Color(0.35f, 0.85f, 1f, 0.55f);
        DrawCircle(c + Vector3.up * 0.35f, Mathf.Max(12f, side * 0.8660254f - patrolInset), 36);

        // Круг агро (гекс + буфер)
        Gizmos.color = new Color(1f, 0.4f, 0.25f, 0.55f);
        DrawCircle(c + Vector3.up * 0.35f, side * 0.8660254f + Mathf.Max(0f, aggroMargin), 36);
    }

    static void DrawCircle(Vector3 center, float radius, int segs)
    {
        Vector3 prev = center + new Vector3(radius, 0f, 0f);
        for (int i = 1; i <= segs; i++)
        {
            float a = i * Mathf.PI * 2f / segs;
            Vector3 p = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
    }
}
