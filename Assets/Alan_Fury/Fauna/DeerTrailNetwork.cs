using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Сеть троп оленьего стада: точки выпаса + мировые вейпоинты + штамп Road в MapGrid + видимая полоса тропы.
/// Работает как с Pathfinder (квадратная карта), так и в гекс-стриме (LocationStream + MapGrid.Streaming).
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

    [Header("Визуальная тропа на земле")]
    [Tooltip("Строить процедурную полосу вытоптанной земли вдоль тропы (без коллайдера и теней).")]
    public bool buildVisualTrail = true;
    [Tooltip("Ширина видимой звериной тропы (м).")]
    public float visualTrailWidth = 1.6f;
    [Tooltip("Смещение полосы тропы над землёй (м), чтобы не z-fight'ила.")]
    public float visualTrailYOffset = 0.06f;
    [Tooltip("Шаг дискретизации рельефа вдоль сегмента (м).")]
    public float visualSampleStep = 2.5f;
    [Tooltip("Цвет вытоптанной земли на тропе.")]
    public Color visualTrailColor = new Color(0.36f, 0.27f, 0.17f, 0.9f);

    [Header("Отладка")]
    public bool drawGizmos = true;
    public Color grazeGizmoColor = new Color(0.55f, 0.85f, 0.25f, 0.9f);
    public Color trailGizmoColor = new Color(0.55f, 0.4f, 0.2f, 0.85f);

    readonly List<Vector3> _grazePoints = new List<Vector3>(8);
    readonly List<Vector3> _waypoints = new List<Vector3>(32);
    readonly HashSet<int> _grazeWaypointIndices = new HashSet<int>();
    readonly List<Vector2Int> _lineBuf = new List<Vector2Int>(128);
    readonly List<Vector3> _candidateBuf = new List<Vector3>(128);

    bool _built;
    bool _lookedUp;
    int _lastStreamOx = int.MinValue;
    int _lastStreamOz = int.MinValue;
    bool _lastGridReady;

    GameObject _visualGo;
    Mesh _visualMesh;
    Material _visualMaterial;

    public bool IsBuilt => _built;
    public IReadOnlyList<Vector3> GrazePoints => _grazePoints;
    public IReadOnlyList<Vector3> Waypoints => _waypoints;
    public int GrazeCount => _grazePoints.Count;
    public int WaypointCount => _waypoints.Count;

    public bool IsGrazeWaypoint(int wpIndex)
    {
        if (_waypoints.Count == 0) return false;
        int i = ((wpIndex % _waypoints.Count) + _waypoints.Count) % _waypoints.Count;
        return _grazeWaypointIndices.Contains(i);
    }

    public void EnsureRefs()
    {
        if (_lookedUp && mapGrid != null && locationStream != null) return;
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

    void Update()
    {
        if (!_built || mapGrid == null || !mapGrid.IsReady) return;

        // В гекс-стриме MapGrid.UpdateStream пересоздаёт окно и обнуляет флаги.
        // Отслеживаем сдвиг окна и автоматически перештамповываем тропу.
        bool shifted = mapGrid.Streaming
            && (mapGrid.StreamOriginX != _lastStreamOx || mapGrid.StreamOriginZ != _lastStreamOz);
        if (shifted || !_lastGridReady)
        {
            _lastStreamOx = mapGrid.StreamOriginX;
            _lastStreamOz = mapGrid.StreamOriginZ;
            _lastGridReady = true;
            StampAllTrailSegments();
        }
    }

    void OnDestroy()
    {
        DestroyVisualTrail();
    }

    /// <summary>Собрать точки выпаса, построить вейпоинты, штамповать тропы и собрать визуальный меш.</summary>
    public bool Build()
    {
        EnsureRefs();
        _grazePoints.Clear();
        _waypoints.Clear();
        _grazeWaypointIndices.Clear();
        _built = false;

        if (mapGrid == null || !mapGrid.IsReady)
        {
            Debug.LogWarning("[DeerTrailNetwork] MapGrid не готов — тропы не построены.");
            return false;
        }

        CollectGrazeCandidates(_candidateBuf);
        PickSpreadPoints(_candidateBuf, _grazePoints, targetGrazePoints, minGrazeSeparation);

        // Гарантируем минимум 2 точки выпаса даже в однородном лесу.
        if (_grazePoints.Count < 2)
        {
            _candidateBuf.Clear();
            FallbackGridSamples(_candidateBuf, mapGrid.Width, mapGrid.Depth, mapGrid.TileSize);
            PickSpreadPoints(_candidateBuf, _grazePoints, Mathf.Max(2, targetGrazePoints), Mathf.Min(minGrazeSeparation, 20f));
        }

        if (_grazePoints.Count == 0)
        {
            Debug.LogWarning("[DeerTrailNetwork] Не удалось подобрать ни одной точки выпаса.");
            return false;
        }

        SnapGrazeToWalkable();

        if (_grazePoints.Count == 1)
        {
            _grazeWaypointIndices.Add(0);
            _waypoints.Add(_grazePoints[0]);
            _built = true;
            return true;
        }

        BuildWaypointLoop();
        StampAllTrailSegments();
        _lastStreamOx = mapGrid.StreamOriginX;
        _lastStreamOz = mapGrid.StreamOriginZ;
        _lastGridReady = true;

        if (buildVisualTrail)
            BuildVisualTrailMesh();
        else
            DestroyVisualTrail();

        _built = true;
        return true;
    }

    void CollectGrazeCandidates(List<Vector3> dst)
    {
        dst.Clear();
        int w = mapGrid.Width;
        int d = mapGrid.Depth;
        float ts = mapGrid.TileSize;

        // Сначала Clearing, потом Grove — равномерный сэмпл по всему активному окну.
        CollectZoneCenters(dst, NaturePlacement.Zone.Clearing, w, d);
        if (dst.Count < targetGrazePoints * 2)
            CollectZoneCenters(dst, NaturePlacement.Zone.Grove, w, d);
        if (dst.Count < targetGrazePoints)
            CollectZoneCenters(dst, NaturePlacement.Zone.ForestBorder, w, d);

        if (dst.Count < Mathf.Max(2, targetGrazePoints))
            FallbackGridSamples(dst, w, d, ts);
    }

    void CollectZoneCenters(List<Vector3> dst, NaturePlacement.Zone want, int w, int d)
    {
        // Равномерный шаг по всему окну (без обрыва в одном углу).
        int step = Mathf.Max(4, Mathf.Min(w, d) / 24);
        int margin = Mathf.Max(4, step);
        for (int z = margin; z < d - margin; z += step)
        {
            for (int x = margin; x < w - margin; x += step)
            {
                if (mapGrid.IsMoveBlocked(x, z)) continue;
                if (ZoneAtCell(x, z) != want) continue;
                Vector3 world = mapGrid.CellCenterWorld(x, z);
                world.y = SampleY(world);
                dst.Add(world);
            }
        }
    }

    NaturePlacement.Zone ZoneAtCell(int cx, int cz)
    {
        if (locationStream != null)
        {
            // LocationStream.ZoneAt ожидает абсолютные координаты клетки, а не локальные окна.
            int absX = mapGrid != null && mapGrid.Streaming ? mapGrid.StreamOriginX + cx : cx;
            int absZ = mapGrid != null && mapGrid.Streaming ? mapGrid.StreamOriginZ + cz : cz;
            return locationStream.ZoneAt(absX, absZ);
        }
        if (naturePlacement != null)
            return naturePlacement.GetZone(cx, cz);
        if (mapLayout != null)
            return mapLayout.GetZone(cx, cz);
        return NaturePlacement.Zone.None;
    }

    void FallbackGridSamples(List<Vector3> dst, int w, int d, float ts)
    {
        // Запасной вариант: кольцо точек вокруг игрока (если он в окне) или центра окна.
        Vector3 origin = mapGrid.Origin;
        float halfW = w * ts * 0.5f;
        float halfD = d * ts * 0.5f;
        float cx = origin.x + halfW;
        float cz = origin.z + halfD;

        Transform primary = PlayerRegistry.ResolvePrimary();
        if (primary != null && ContainsWorld(primary.position))
        {
            float pad = Mathf.Min(halfW, halfD) * 0.35f;
            cx = Mathf.Clamp(primary.position.x, origin.x + pad, origin.x + w * ts - pad);
            cz = Mathf.Clamp(primary.position.z, origin.z + pad, origin.z + d * ts - pad);
        }

        float radius = Mathf.Clamp(Mathf.Min(halfW, halfD) * 0.28f, 24f, 65f);
        int n = Mathf.Max(3, targetGrazePoints);
        for (int i = 0; i < n; i++)
        {
            float a = (i / (float)n) * Mathf.PI * 2f + 0.35f;
            Vector3 p = new Vector3(cx + Mathf.Cos(a) * radius, 0f, cz + Mathf.Sin(a) * radius);
            p = SnapOffBlockedCell(p);
            p.y = SampleY(p);
            dst.Add(p);
        }
    }

    void PickSpreadPoints(List<Vector3> candidates, List<Vector3> picked, int want, float minSep)
    {
        picked.Clear();
        if (candidates.Count == 0) return;
        float minSepSqr = minSep * minSep;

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
        bool pfReady = pathfinder != null && pathfinder.IsReady;
        for (int i = 0; i < _grazePoints.Count; i++)
        {
            Vector3 p = _grazePoints[i];
            if (pfReady && pathfinder.ContainsWorld(p))
            {
                Vector3 n = pathfinder.NearestWalkableWorld(p, out bool found);
                if (found) p = n;
            }
            else
            {
                p = SnapOffBlockedCell(p);
            }
            p.y = SampleY(p);
            _grazePoints[i] = p;
        }
    }

    Vector3 SnapOffBlockedCell(Vector3 world)
    {
        if (mapGrid == null || !mapGrid.IsReady) return world;
        mapGrid.WorldToCell(world, out int cx, out int cz);
        if (mapGrid.InBounds(cx, cz) && !mapGrid.IsMoveBlocked(cx, cz))
            return world;

        for (int r = 1; r <= 4; r++)
        {
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dz) != r) continue;
                    int nx = cx + dx;
                    int nz = cz + dz;
                    if (!mapGrid.InBounds(nx, nz)) continue;
                    if (!mapGrid.IsMoveBlocked(nx, nz))
                    {
                        Vector3 c = mapGrid.CellCenterWorld(nx, nz);
                        c.y = SampleY(c);
                        return c;
                    }
                }
            }
        }
        return world;
    }

    void BuildWaypointLoop()
    {
        _waypoints.Clear();
        _grazeWaypointIndices.Clear();
        int n = _grazePoints.Count;
        bool pfReady = pathfinder != null && pathfinder.IsReady;
        int mid = Mathf.Max(0, waypointsPerSegment);

        for (int i = 0; i < n; i++)
        {
            Vector3 a = _grazePoints[i];
            Vector3 b = _grazePoints[(i + 1) % n];

            _grazeWaypointIndices.Add(_waypoints.Count);
            _waypoints.Add(a);

            for (int m = 1; m <= mid; m++)
            {
                float t = m / (float)(mid + 1);
                Vector3 p = Vector3.Lerp(a, b, t);
                if (pfReady && pathfinder.ContainsWorld(p))
                {
                    Vector3 snapped = pathfinder.NearestWalkableWorld(p, out bool found);
                    if (found) p = snapped;
                }
                else
                {
                    p = SnapOffBlockedCell(p);
                }
                p.y = SampleY(p);
                _waypoints.Add(p);
            }
        }
    }

    /// <summary>Штампует все сегменты по фактическим вейпоинтам тропы.</summary>
    public void StampAllTrailSegments()
    {
        if (mapGrid == null || !mapGrid.IsReady) return;
        int n = _waypoints.Count;
        if (n < 2) return;
        for (int i = 0; i < n; i++)
            StampSegment(_waypoints[i], _waypoints[(i + 1) % n]);
    }

    /// <summary>Штамп Road-полилинии между двумя мировыми точками (только клетки внутри текущего окна).</summary>
    public void StampSegment(Vector3 from, Vector3 to)
    {
        if (mapGrid == null || !mapGrid.IsReady) return;
        mapGrid.WorldToCell(from, out int x0, out int z0);
        mapGrid.WorldToCell(to, out int x1, out int z1);

        int w = mapGrid.Width;
        int d = mapGrid.Depth;
        // Быстрое отсечение сегментов, целиком лежащих вне окна MapGrid.
        if ((x0 < 0 && x1 < 0) || (x0 >= w && x1 >= w)
            || (z0 < 0 && z1 < 0) || (z0 >= d && z1 >= d))
            return;

        _lineBuf.Clear();
        MapGrid.SupercoverLine(x0, z0, x1, z1, _lineBuf);
        int size = Mathf.Max(1, trailWidthCells);
        for (int i = 0; i < _lineBuf.Count; i++)
        {
            Vector2Int c = _lineBuf[i];
            if (!mapGrid.InBounds(c.x, c.y)) continue;
            if (size <= 1)
                mapGrid.Occupy(c.x, c.y, 1, 1, MapGrid.OccupancyFlags.Road, anchorCenter: true);
            else
                mapGrid.Occupy(c.x, c.y, size, size, MapGrid.OccupancyFlags.Road, anchorCenter: true);
        }
    }

    void BuildVisualTrailMesh()
    {
        DestroyVisualTrail();
        int n = _waypoints.Count;
        if (n < 2) return;

        // Дискретизируем замкнутый цикл вейпоинтов, чтобы лента повторяла рельеф.
        List<Vector3> pts = new List<Vector3>(n * 6);
        float step = Mathf.Max(0.75f, visualSampleStep);
        for (int i = 0; i < n; i++)
        {
            Vector3 a = _waypoints[i];
            Vector3 b = _waypoints[(i + 1) % n];
            float dist = Mathf.Sqrt(FlatSqr(a, b));
            int segs = Mathf.Max(1, Mathf.CeilToInt(dist / step));
            for (int s = 0; s < segs; s++)
            {
                float t = s / (float)segs;
                Vector3 p = Vector3.Lerp(a, b, t);
                p.y = SampleY(p) + visualTrailYOffset;
                pts.Add(p);
            }
        }

        int count = pts.Count;
        if (count < 3) return;

        float halfW = Mathf.Max(0.25f, visualTrailWidth * 0.5f);
        Vector3[] verts = new Vector3[(count + 1) * 2];
        Vector3[] norms = new Vector3[(count + 1) * 2];
        Vector2[] uvs = new Vector2[(count + 1) * 2];
        int[] tris = new int[count * 6];

        float accumLen = 0f;
        for (int i = 0; i <= count; i++)
        {
            int idx = i % count;
            Vector3 prev = pts[(idx - 1 + count) % count];
            Vector3 curr = pts[idx];
            Vector3 next = pts[(idx + 1) % count];

            if (i > 0)
                accumLen += Mathf.Sqrt(FlatSqr(prev, curr));

            Vector3 d1 = curr - prev; d1.y = 0f;
            Vector3 d2 = next - curr; d2.y = 0f;
            Vector3 tangent = Vector3.zero;
            if (d1.sqrMagnitude > 0.0001f) tangent += d1.normalized;
            if (d2.sqrMagnitude > 0.0001f) tangent += d2.normalized;
            if (tangent.sqrMagnitude < 0.0001f) tangent = Vector3.forward;
            else tangent.Normalize();

            Vector3 right = new Vector3(-tangent.z, 0f, tangent.x) * halfW;

            Vector3 leftPos = curr - right;
            Vector3 rightPos = curr + right;
            leftPos.y = SampleY(leftPos) + visualTrailYOffset;
            rightPos.y = SampleY(rightPos) + visualTrailYOffset;

            int v = i * 2;
            verts[v] = leftPos;
            verts[v + 1] = rightPos;
            norms[v] = Vector3.up;
            norms[v + 1] = Vector3.up;
            float vCoord = accumLen / Mathf.Max(1f, visualTrailWidth);
            uvs[v] = new Vector2(0f, vCoord);
            uvs[v + 1] = new Vector2(1f, vCoord);

            if (i < count)
            {
                int ti = i * 6;
                tris[ti] = v;
                tris[ti + 1] = v + 2;
                tris[ti + 2] = v + 1;
                tris[ti + 3] = v + 1;
                tris[ti + 4] = v + 2;
                tris[ti + 5] = v + 3;
            }
        }

        _visualMesh = new Mesh { name = "DeerTrailRibbon" };
        _visualMesh.vertices = verts;
        _visualMesh.normals = norms;
        _visualMesh.uv = uvs;
        _visualMesh.triangles = tris;
        _visualMesh.RecalculateBounds();

        _visualGo = new GameObject("DeerTrailMesh");
        _visualGo.transform.SetParent(transform, false);
        _visualGo.transform.position = Vector3.zero;
        _visualGo.transform.rotation = Quaternion.identity;
        _visualGo.transform.localScale = Vector3.one;

        MeshFilter mf = _visualGo.AddComponent<MeshFilter>();
        mf.sharedMesh = _visualMesh;

        MeshRenderer mr = _visualGo.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;

        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh != null)
        {
            _visualMaterial = new Material(sh) { name = "DeerTrailDirtMat" };
            if (_visualMaterial.HasProperty("_BaseColor")) _visualMaterial.SetColor("_BaseColor", visualTrailColor);
            if (_visualMaterial.HasProperty("_Color")) _visualMaterial.SetColor("_Color", visualTrailColor);
            if (_visualMaterial.HasProperty("_Smoothness")) _visualMaterial.SetFloat("_Smoothness", 0.08f);
            if (_visualMaterial.HasProperty("_Glossiness")) _visualMaterial.SetFloat("_Glossiness", 0.08f);
            mr.sharedMaterial = _visualMaterial;
        }
    }

    void DestroyVisualTrail()
    {
        if (_visualGo != null)
        {
            Destroy(_visualGo);
            _visualGo = null;
        }
        if (_visualMesh != null)
        {
            Destroy(_visualMesh);
            _visualMesh = null;
        }
        if (_visualMaterial != null)
        {
            Destroy(_visualMaterial);
            _visualMaterial = null;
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

    /// <summary>Находится ли мировая точка внутри активной карты / окна стрима.</summary>
    public bool ContainsWorld(Vector3 world)
    {
        if (pathfinder != null && pathfinder.IsReady)
            return pathfinder.ContainsWorld(world);
        if (mapGrid != null && mapGrid.IsReady)
        {
            mapGrid.WorldToCell(world, out int cx, out int cz);
            return mapGrid.InBounds(cx, cz);
        }
        return true;
    }

    public bool IsBlockedWorld(Vector3 world)
    {
        if (mapGrid != null && mapGrid.IsReady)
            return mapGrid.IsMoveBlockedWorld(world);
        return false;
    }

    /// <summary>Точка гарантированно за краем текущей карты/окна (для ухода стада).</summary>
    public Vector3 EdgeExitPoint(Vector3 from, Vector3 directionXZ, float beyondMeters = 40f)
    {
        EnsureRefs();
        Vector3 dir = directionXZ;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
        dir.Normalize();

        if (mapGrid == null || !mapGrid.IsReady)
        {
            Vector3 fallback = from + dir * Mathf.Max(40f, beyondMeters);
            fallback.y = SampleY(fallback);
            return fallback;
        }

        Vector3 origin = mapGrid.Origin;
        float minX = origin.x;
        float maxX = origin.x + mapGrid.Width * mapGrid.TileSize;
        float minZ = origin.z;
        float maxZ = origin.z + mapGrid.Depth * mapGrid.TileSize;

        // Точное пересечение луча (from + t * dir) с границами активного окна.
        float distToEdge = float.MaxValue;
        if (Mathf.Abs(dir.x) > 0.0001f)
        {
            float tx = (dir.x > 0f ? (maxX - from.x) : (minX - from.x)) / dir.x;
            if (tx >= 0f && tx < distToEdge) distToEdge = tx;
        }
        if (Mathf.Abs(dir.z) > 0.0001f)
        {
            float tz = (dir.z > 0f ? (maxZ - from.z) : (minZ - from.z)) / dir.z;
            if (tz >= 0f && tz < distToEdge) distToEdge = tz;
        }
        if (distToEdge == float.MaxValue || distToEdge < 0f)
            distToEdge = 0f;

        Vector3 edge = from + dir * (distToEdge + Mathf.Max(15f, beyondMeters));
        edge.y = SampleY(edge);
        return edge;
    }

    public float SampleY(Vector3 world)
    {
        if (locationStream != null && locationStream.driveWorld)
            return locationStream.HeightAtWorld(world.x, world.z);
        if (mapGrid != null && mapGrid.IsReady && mapGrid.streamGround != null)
        {
            float ts = mapGrid.TileSize > 0.001f ? mapGrid.TileSize : 4f;
            int ax = Mathf.FloorToInt(world.x / ts);
            int az = Mathf.FloorToInt(world.z / ts);
            return mapGrid.streamGround.Height(ax, az);
        }
        if (heightSource != null && heightSource.isGenerated)
        {
            float ts = (mapGrid != null && mapGrid.IsReady) ? mapGrid.TileSize : 4f;
            Vector3 orig = (mapGrid != null && mapGrid.IsReady) ? mapGrid.Origin : Vector3.zero;
            return heightSource.GetHeightAtWorldPos(world, ts, orig);
        }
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
