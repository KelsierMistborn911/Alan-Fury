using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сеть троп оленьего стада: точки выпаса + мировые вейпоинты + штамп Road в MapGrid.
/// Тропы — физические клетки дороги (OccupancyFlags.Road), Pathfinder preferRoads их любит.
/// </summary>
public class DeerTrailNetwork : MonoBehaviour
{
    [Header("Ссылки")]
    [Tooltip("Сетка занятости. Пусто — FindObjectOfType один раз.")]
    public MapGrid mapGrid;
    [Tooltip("Pathfinder для NearestWalkable. Пусто — FindObjectOfType.")]
    public Pathfinder pathfinder;
    [Tooltip("Высоты для Y точек. Пусто — с pathfinder/mapGrid.")]
    public HeightMapGenerator heightSource;
    [Tooltip("Разметка зон (Clearing/Grove). Пусто — FindObjectOfType.")]
    public MapLayout mapLayout;
    [Tooltip("NaturePlacement: GetZone / ZoneAt через layout. Пусто — FindObjectOfType.")]
    public NaturePlacement naturePlacement;
    [Tooltip("Стрим зон (hex). Пусто — FindObjectOfType.")]
    public LocationStream locationStream;

    [Header("Точки выпаса")]
    [Tooltip("Сколько точек выпаса собрать (минимум 2 для тропы).")]
    public int targetGrazePoints = 4;
    [Tooltip("Мин. расстояние между точками выпаса (м).")]
    public float minGrazeSeparation = 35f;
    [Tooltip("Ширина штампа тропы в клетках (1 = одна клетка).")]
    public int trailWidthCells = 1;
    [Tooltip("Сколько промежуточных вейпоинтов на сегмент тропы (кроме концов).")]
    public int waypointsPerSegment = 3;

    [Header("Отладка")]
    public bool drawGizmos = true;
    public Color grazeGizmoColor = new Color(0.55f, 0.85f, 0.25f, 0.9f);
    public Color trailGizmoColor = new Color(0.55f, 0.4f, 0.2f, 0.85f);

    readonly List<Vector3> _grazePoints = new List<Vector3>(8);
    readonly List<Vector3> _waypoints = new List<Vector3>(32);
    readonly List<Vector2Int> _lineBuf = new List<Vector2Int>(128);
    readonly List<Vector3> _candidateBuf = new List<Vector3>(64);

    bool _built;
    bool _lookedUp;

    public bool IsBuilt => _built;
    public IReadOnlyList<Vector3> GrazePoints => _grazePoints;
    public IReadOnlyList<Vector3> Waypoints => _waypoints;
    public int GrazeCount => _grazePoints.Count;
    public int WaypointCount => _waypoints.Count;

    public void EnsureRefs()
    {
        if (_lookedUp) return;
        _lookedUp = true;
        if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
        if (heightSource == null)
        {
            if (pathfinder != null) heightSource = pathfinder.heightSource;
            if (heightSource == null && mapGrid != null) heightSource = mapGrid.heightSource;
            if (heightSource == null) heightSource = FindObjectOfType<HeightMapGenerator>();
        }
        if (mapLayout == null) mapLayout = FindObjectOfType<MapLayout>();
        if (naturePlacement == null) naturePlacement = FindObjectOfType<NaturePlacement>();
        if (locationStream == null) locationStream = FindObjectOfType<LocationStream>();
    }

    /// <summary>Собрать точки выпаса и штамповать тропы Road. Ждать MapGrid/Pathfinder.IsReady снаружи.</summary>
    public bool Build()
    {
        EnsureRefs();
        _grazePoints.Clear();
        _waypoints.Clear();
        _built = false;

        if (mapGrid == null || !mapGrid.IsReady)
        {
            Debug.LogWarning("[DeerTrailNetwork] MapGrid не готов — тропы не построены.");
            return false;
        }

        CollectGrazeCandidates(_candidateBuf);
        PickSpreadPoints(_candidateBuf, _grazePoints, targetGrazePoints, minGrazeSeparation);

        if (_grazePoints.Count < 2)
        {
            Debug.LogWarning("[DeerTrailNetwork] Мало точек выпаса (<2). Проверьте Clearing/Grove.");
            // Всё равно попробуем с тем что есть: одна точка = нет троп, но стадо может появиться.
            if (_grazePoints.Count == 0) return false;
            SnapGrazeToWalkable();
            _waypoints.Add(_grazePoints[0]);
            _built = true;
            return true;
        }

        SnapGrazeToWalkable();
        BuildWaypointLoop();
        StampAllTrailSegments();
        _built = true;
        return true;
    }

    void CollectGrazeCandidates(List<Vector3> dst)
    {
        dst.Clear();
        int w = mapGrid.Width;
        int d = mapGrid.Depth;
        float ts = mapGrid.TileSize;

        // Сначала Clearing, потом Grove — как в залоченном дизайне.
        CollectZoneCenters(dst, NaturePlacement.Zone.Clearing, w, d, ts, maxWanted: targetGrazePoints * 6);
        if (dst.Count < targetGrazePoints * 2)
            CollectZoneCenters(dst, NaturePlacement.Zone.Grove, w, d, ts, maxWanted: targetGrazePoints * 8);

        if (dst.Count == 0)
            FallbackGridSamples(dst, w, d, ts);
    }

    void CollectZoneCenters(List<Vector3> dst, NaturePlacement.Zone want, int w, int d, float ts, int maxWanted)
    {
        // Грубый сэмпл сетки: шаг ~8 клеток, чтобы не перебирать всё каждый раз при старте.
        int step = Mathf.Max(4, Mathf.RoundToInt(8f));
        int added = 0;
        for (int z = step; z < d - step && added < maxWanted; z += step)
        {
            for (int x = step; x < w - step && added < maxWanted; x += step)
            {
                if (ZoneAtCell(x, z) != want) continue;
                Vector3 world = mapGrid.CellCenterWorld(x, z);
                world.y = SampleY(world);
                dst.Add(world);
                added++;
            }
        }
    }

    NaturePlacement.Zone ZoneAtCell(int cx, int cz)
    {
        if (locationStream != null)
            return locationStream.ZoneAt(cx, cz);
        if (naturePlacement != null)
            return naturePlacement.GetZone(cx, cz);
        if (mapLayout != null)
            return mapLayout.GetZone(cx, cz);
        return NaturePlacement.Zone.None;
    }

    void FallbackGridSamples(List<Vector3> dst, int w, int d, float ts)
    {
        // Запасной вариант: несколько точек внутри карты по эллипсу.
        Vector3 origin = mapGrid.Origin;
        float cx = origin.x + w * ts * 0.5f;
        float cz = origin.z + d * ts * 0.5f;
        float rx = w * ts * 0.28f;
        float rz = d * ts * 0.28f;
        int n = Mathf.Max(3, targetGrazePoints);
        for (int i = 0; i < n; i++)
        {
            float a = (i / (float)n) * Mathf.PI * 2f;
            Vector3 p = new Vector3(cx + Mathf.Cos(a) * rx, 0f, cz + Mathf.Sin(a) * rz);
            p.y = SampleY(p);
            dst.Add(p);
        }
    }

    void PickSpreadPoints(List<Vector3> candidates, List<Vector3> picked, int want, float minSep)
    {
        picked.Clear();
        if (candidates.Count == 0) return;
        float minSepSqr = minSep * minSep;

        // Жадный отбор: первая — случайная, дальше максимально далеко от уже выбранных.
        int seed = candidates.Count * 17 + want * 31;
        int first = Mathf.Abs(seed) % candidates.Count;
        picked.Add(candidates[first]);

        while (picked.Count < want && picked.Count < candidates.Count)
        {
            int bestIdx = -1;
            float bestScore = -1f;
            for (int i = 0; i < candidates.Count; i++)
            {
                Vector3 c = candidates[i];
                float nearest = float.MaxValue;
                bool tooClose = false;
                for (int p = 0; p < picked.Count; p++)
                {
                    float s = FlatSqr(c, picked[p]);
                    if (s < minSepSqr) { tooClose = true; break; }
                    if (s < nearest) nearest = s;
                }
                if (tooClose) continue;
                if (nearest > bestScore)
                {
                    bestScore = nearest;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0) break;
            picked.Add(candidates[bestIdx]);
        }

        // Если разнести не вышло — добираем подряд.
        if (picked.Count < Mathf.Min(2, want))
        {
            for (int i = 0; i < candidates.Count && picked.Count < want; i++)
            {
                bool dup = false;
                for (int p = 0; p < picked.Count; p++)
                {
                    if (FlatSqr(candidates[i], picked[p]) < 1f) { dup = true; break; }
                }
                if (!dup) picked.Add(candidates[i]);
            }
        }
    }

    void SnapGrazeToWalkable()
    {
        if (pathfinder == null || !pathfinder.IsReady) return;
        for (int i = 0; i < _grazePoints.Count; i++)
        {
            Vector3 p = _grazePoints[i];
            if (!pathfinder.ContainsWorld(p)) continue;
            Vector3 n = pathfinder.NearestWalkableWorld(p, out bool found);
            if (found) _grazePoints[i] = n;
        }
    }

    void BuildWaypointLoop()
    {
        _waypoints.Clear();
        int n = _grazePoints.Count;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = _grazePoints[i];
            Vector3 b = _grazePoints[(i + 1) % n];
            _waypoints.Add(a);
            int mid = Mathf.Max(0, waypointsPerSegment);
            for (int m = 1; m <= mid; m++)
            {
                float t = m / (float)(mid + 1);
                Vector3 p = Vector3.Lerp(a, b, t);
                p.y = SampleY(p);
                if (pathfinder != null && pathfinder.IsReady && pathfinder.ContainsWorld(p))
                {
                    Vector3 snapped = pathfinder.NearestWalkableWorld(p, out bool found);
                    if (found) p = snapped;
                }
                _waypoints.Add(p);
            }
        }
    }

    void StampAllTrailSegments()
    {
        int n = _grazePoints.Count;
        for (int i = 0; i < n; i++)
            StampSegment(_grazePoints[i], _grazePoints[(i + 1) % n]);
    }

    /// <summary>Штамп Road-полилинии между двумя мировыми точками.</summary>
    public void StampSegment(Vector3 from, Vector3 to)
    {
        if (mapGrid == null || !mapGrid.IsReady) return;
        mapGrid.WorldToCell(from, out int x0, out int z0);
        mapGrid.WorldToCell(to, out int x1, out int z1);
        _lineBuf.Clear();
        MapGrid.SupercoverLine(x0, z0, x1, z1, _lineBuf);
        int size = Mathf.Max(1, trailWidthCells);
        for (int i = 0; i < _lineBuf.Count; i++)
        {
            Vector2Int c = _lineBuf[i];
            // При width=1 — одна клетка; иначе квадрат вокруг.
            if (size <= 1)
                mapGrid.Occupy(c.x, c.y, 1, 1, MapGrid.OccupancyFlags.Road, anchorCenter: true);
            else
                mapGrid.Occupy(c.x, c.y, size, size, MapGrid.OccupancyFlags.Road, anchorCenter: true);
        }
    }

    public Vector3 GetGraze(int index)
    {
        if (_grazePoints.Count == 0) return transform.position;
        int i = ((index % _grazePoints.Count) + _grazePoints.Count) % _grazePoints.Count;
        return _grazePoints[i];
    }

    public Vector3 GetWaypoint(int index)
    {
        if (_waypoints.Count == 0) return GetGraze(0);
        int i = ((index % _waypoints.Count) + _waypoints.Count) % _waypoints.Count;
        return _waypoints[i];
    }

    /// <summary>Индекс ближайшего вейпоинта тропы.</summary>
    public int NearestWaypointIndex(Vector3 world)
    {
        int best = 0;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < _waypoints.Count; i++)
        {
            float s = FlatSqr(world, _waypoints[i]);
            if (s < bestSqr) { bestSqr = s; best = i; }
        }
        return best;
    }

    /// <summary>Индекс ближайшей точки выпаса.</summary>
    public int NearestGrazeIndex(Vector3 world)
    {
        int best = 0;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < _grazePoints.Count; i++)
        {
            float s = FlatSqr(world, _grazePoints[i]);
            if (s < bestSqr) { bestSqr = s; best = i; }
        }
        return best;
    }

    /// <summary>Точка за краем карты (для ухода стада). directionXZ нормализуется в XZ.</summary>
    public Vector3 EdgeExitPoint(Vector3 from, Vector3 directionXZ, float beyondMeters = 40f)
    {
        EnsureRefs();
        Vector3 dir = directionXZ;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
        dir.Normalize();

        if (mapGrid == null || !mapGrid.IsReady)
            return from + dir * beyondMeters;

        Vector3 origin = mapGrid.Origin;
        float w = mapGrid.Width * mapGrid.TileSize;
        float d = mapGrid.Depth * mapGrid.TileSize;
        // Центр карты → от from наружу; если dir задан — используем его.
        Vector3 edge = from + dir * (Mathf.Max(w, d) * 0.55f + beyondMeters);
        edge.y = SampleY(from);
        return edge;
    }

    public float SampleY(Vector3 world)
    {
        if (heightSource != null && mapGrid != null && mapGrid.IsReady)
            return heightSource.GetHeightAtWorldPos(world, mapGrid.TileSize, mapGrid.Origin);
        if (heightSource != null)
            return heightSource.GetHeightAtWorldPos(world, 4f, Vector3.zero);
        return world.y;
    }

    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos) return;
        Gizmos.color = grazeGizmoColor;
        for (int i = 0; i < _grazePoints.Count; i++)
            Gizmos.DrawSphere(_grazePoints[i] + Vector3.up * 0.5f, 1.2f);
        Gizmos.color = trailGizmoColor;
        for (int i = 0; i < _waypoints.Count; i++)
        {
            Vector3 a = _waypoints[i] + Vector3.up * 0.3f;
            Vector3 b = _waypoints[(i + 1) % Mathf.Max(1, _waypoints.Count)] + Vector3.up * 0.3f;
            if (_waypoints.Count > 1) Gizmos.DrawLine(a, b);
            Gizmos.DrawWireSphere(a, 0.45f);
        }
    }
}
