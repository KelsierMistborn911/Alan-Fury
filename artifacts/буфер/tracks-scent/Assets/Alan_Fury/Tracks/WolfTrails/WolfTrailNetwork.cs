using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Звериные тропы волков на территории Воющей пущи (семёрка малых гексов LocationStream:
/// центр = RegionLayout.CenterSmall(RegionLayout.Howling) + 6 соседей, как RegionLayout.IsHowlingArea).
///
/// Сеть строится детерминированно от сида региона (RegionLayout.Seed) и координат пущи,
/// как только территория сгенерирована (LocationStream.Begin → RegionLayout.Build). От игрока не зависит.
/// Участки (SegmentKind):
///   Spoke      — из центра семёрки в центры 6 соседних гексов (через середины рёбер центрального);
///   CenterRing — по контуру центрального гекса (6 углов + 6 середин рёбер);
///   OuterRing  — по внешнему краю внешних гексов (18 рёбер контура семёрки);
///   Border     — по границам между внешними гексами: от углов центрального гекса наружу до внешнего края.
/// Каждый участок — ломаная из контрольных точек (шаг controlSpacing) с извивом (meander),
/// ширина ~widthCells клеток (LocationStream.tileSize) с разбросом.
///
/// Тропа — НЕ дорога: в MapGrid / LocationStream.IsRoad ничего не пишется, растительность не вырубается,
/// отступов нет — тропа может идти через корни и деревья. Это только данные + отладочная гизмо.
///
/// Проход волков: раз в pollInterval читаются позиции волков (WerewolfPackManager.Wolves,
/// виртуальные волки стаи, все WerewolfLocomotion) — только чтение, поведение волков не меняется.
/// Точки, рядом с которыми волк прошёл в этой сессии, получают отметку времени (LastWolfPass).
///
/// Создаётся сам при загрузке сцены с LocationStream (объект «WolfTrailNetwork» + WolfTrailReader).
/// Для гизмо в режиме редактирования — меню Alan Fury → Звериные тропы → Добавить в сцену.
/// </summary>
public class WolfTrailNetwork : MonoBehaviour
{
    public enum SegmentKind { Spoke, CenterRing, OuterRing, Border }

    public sealed class Segment
    {
        public SegmentKind kind;
        public int index;
        /// <summary>Индексы точек по порядку (первая и последняя — узлы, общие с другими участками).</summary>
        public int[] points;
        public float length;
    }

    /// <summary>Глобальный выключатель гизмо (меню Alan Fury → Звериные тропы → Показывать гизмо).</summary>
    public static bool GizmosEnabled = true;
    /// <summary>Создавать сеть автоматически при загрузке сцены с LocationStream.</summary>
    public static bool AutoCreate = true;

    public static WolfTrailNetwork Instance { get; private set; }

    [Header("Состав сети")]
    public bool spokes = true;
    public bool centerRing = true;
    public bool outerRing = true;
    public bool borders = true;

    [Header("Форма")]
    [Tooltip("Средняя ширина тропы в клетках (LocationStream.tileSize).")]
    public float widthCells = 2f;
    [Tooltip("Разброс ширины ± доля (0.3 = ±30%).")]
    [Range(0f, 0.8f)] public float widthJitter = 0.3f;
    [Tooltip("Шаг контрольных точек вдоль тропы (м).")]
    public float controlSpacing = 10f;
    [Tooltip("Амплитуда извива поперёк тропы (м).")]
    public float meanderAmplitude = 7f;
    [Tooltip("Длина волны извива (м).")]
    public float meanderWavelength = 70f;
    [Tooltip("На скольких метрах от узла извив нарастает от 0 (чтобы участки сходились в узлах).")]
    public float meanderRamp = 18f;
    [Tooltip("Доля «слабых» отрезков (твёрдая земля, корни): их не видно без осмотра/поиска.")]
    [Range(0f, 0.9f)] public float faintShare = 0.35f;
    [Tooltip("Доп. соль сида (0 — только сид региона).")]
    public int seedSalt = 0;

    [Header("Проход волков (только чтение)")]
    public bool trackWolves = true;
    [Tooltip("Как часто читать позиции волков (с).")]
    public float pollInterval = 0.5f;
    [Tooltip("Волк засчитывается на точке, если ближе полуширины тропы + столько метров.")]
    public float passMargin = 3f;
    [Tooltip("Скачок позиции больше этого (м) не интерполируется (телепорт).")]
    public float maxInterpolate = 600f;

    [Header("Гизмо")]
    public bool drawGizmos = true;
    [Tooltip("Строить сеть для гизмо и в режиме редактирования (нужен LocationStream в сцене).")]
    public bool previewInEditMode = true;
    public bool drawControlPoints = true;
    public bool drawWidth = true;
    public bool drawNodes = true;
    [Tooltip("В Play Mode красить точки, где волк уже прошёл в этой сессии.")]
    public bool drawWolfPasses = true;
    public Color spokeColor = new Color(0.95f, 0.55f, 0.15f, 0.95f);
    public Color centerRingColor = new Color(0.95f, 0.85f, 0.2f, 0.95f);
    public Color outerRingColor = new Color(0.55f, 0.75f, 1f, 0.95f);
    public Color borderColor = new Color(0.85f, 0.45f, 0.95f, 0.95f);
    public Color passedColor = new Color(0.3f, 1f, 0.35f, 1f);

    // ---------- данные ----------
    readonly List<Vector3> _pos = new List<Vector3>(800);
    readonly List<float> _halfWidth = new List<float>(800);
    readonly List<bool> _faint = new List<bool>(800);
    readonly List<int> _segOf = new List<int>(800);
    readonly List<List<int>> _adj = new List<List<int>>(800);
    readonly List<Segment> _segments = new List<Segment>(64);
    readonly List<int> _nodes = new List<int>(48);
    readonly Dictionary<long, List<int>> _hash = new Dictionary<long, List<int>>(512);
    float[] _lastPass = new float[0];

    const float HashCell = 16f;

    bool _built;
    int _keySeed = int.MinValue, _keyQ, _keyR;
    float _keyHex, _keyTile;
    Vector3 _center;
    float _hexSize, _tileSize;
    int _cq, _cr;

    LocationStream _stream;
    float _nextStreamFind;

    /// <summary>Растёт при каждой перестройке сети (читатели сбрасывают своё состояние).</summary>
    public int Version { get; private set; }
    public bool IsBuilt => _built;
    public int PointCount => _pos.Count;
    public IReadOnlyList<Segment> Segments => _segments;
    public IReadOnlyList<int> Nodes => _nodes;
    public Vector3 Center => _center;
    public float HexSize => _hexSize;
    public float TileSize => _tileSize;
    public Vector2Int CenterHex => new Vector2Int(_cq, _cr);

    public Vector3 PointPos(int i) => _pos[i];
    public float HalfWidth(int i) => _halfWidth[i];
    public bool IsFaint(int i) => _faint[i];
    public int SegmentOf(int i) => _segOf[i];
    public IReadOnlyList<int> Neighbors(int i) => _adj[i];
    /// <summary>Time.time последнего прохода волка рядом с точкой в этой сессии; -1 — не проходил.</summary>
    public float LastWolfPass(int i) => (i >= 0 && i < _lastPass.Length) ? _lastPass[i] : -1f;

    // ================= жизненный цикл =================

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        _virtField = null;
        _virtFieldLooked = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        EnsureForScene();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => EnsureForScene();

    static void EnsureForScene()
    {
        if (!AutoCreate) return;
        if (FindObjectOfType<WolfTrailNetwork>() != null) return;
        if (FindObjectOfType<LocationStream>() == null) return; // тропы только в мире с гексами
        var go = new GameObject("WolfTrailNetwork");
        go.AddComponent<WolfTrailNetwork>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("WolfTrailNetwork: второй экземпляр на сцене — выключен.");
            enabled = false;
            return;
        }
        Instance = this;
        if (GetComponent<WolfTrailReader>() == null && FindObjectOfType<WolfTrailReader>() == null)
            gameObject.AddComponent<WolfTrailReader>();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    float _nextPoll;

    void Update()
    {
        EnsureBuilt();
        if (!_built || !trackWolves) return;
        if (Time.time < _nextPoll) return;
        _nextPoll = Time.time + Mathf.Max(0.1f, pollInterval);
        PollWolves();
    }

    // ================= построение =================

    LocationStream Stream
    {
        get
        {
            if (_stream == null && (!Application.isPlaying || Time.realtimeSinceStartup >= _nextStreamFind))
            {
                _nextStreamFind = Time.realtimeSinceStartup + 2f;
                _stream = FindObjectOfType<LocationStream>();
            }
            return _stream;
        }
    }

    /// <summary>Построить сеть, если территория уже сгенерирована и параметры изменились.</summary>
    public bool EnsureBuilt()
    {
        var stream = Stream;
        if (RegionLayout.Seed == 0)
        {
            // В редакторе (не Play) — та же раскладка, что построит LocationStream.Begin.
            if (!Application.isPlaying && previewInEditMode && stream != null)
                RegionLayout.Build(stream.seed);
            if (RegionLayout.Seed == 0) return _built;
        }

        int hq = RegionLayout.Howling.x, hr = RegionLayout.Howling.y;
        if (hq == 0 && hr == 0) { hq = RegionHexMap.HowlingQ; hr = RegionHexMap.HowlingR; }
        float hex = ResolveHexSize(stream);
        float tile = stream != null && stream.tileSize > 0.01f ? stream.tileSize : 4f;

        if (_built && _keySeed == RegionLayout.Seed && _keyQ == hq && _keyR == hr
            && Mathf.Approximately(_keyHex, hex) && Mathf.Approximately(_keyTile, tile))
            return true;

        _keySeed = RegionLayout.Seed;
        _keyQ = hq;
        _keyR = hr;
        _keyHex = hex;
        _keyTile = tile;
        Build(hq, hr, hex, tile, stream);
        return _built;
    }

    /// <summary>Перестроить принудительно (после смены параметров в инспекторе).</summary>
    public void Rebuild()
    {
        _built = false;
        _keySeed = int.MinValue;
        EnsureBuilt();
    }

    static float ResolveHexSize(LocationStream stream)
    {
        if (stream != null && stream.hexSize > 10f) return stream.hexSize;
        if (HexSpawnRequest.HexWorldSize > 10f) return HexSpawnRequest.HexWorldSize;
        var map = FindObjectOfType<RegionHexMap>();
        if (map != null && map.hexWorldSize > 10f) return map.hexWorldSize;
        return 200f;
    }

    /// <summary>Тот же axial pointy-top, что LocationStream.HexToWorld.</summary>
    public static Vector3 HexToWorld(int q, int r, float size)
    {
        float x = size * (Mathf.Sqrt(3f) * q + Mathf.Sqrt(3f) * 0.5f * r);
        float z = size * (1.5f * r);
        return new Vector3(x, 0f, z);
    }

    static Vector3 Dir(float deg)
    {
        float a = deg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
    }

    void Build(int howlQ, int howlR, float s, float tile, LocationStream stream)
    {
        _pos.Clear(); _halfWidth.Clear(); _faint.Clear(); _segOf.Clear(); _adj.Clear();
        _segments.Clear(); _nodes.Clear(); _hash.Clear();
        _built = false;

        var c = RegionLayout.CenterSmall(howlQ, howlR);
        _cq = c.x; _cr = c.y;
        _hexSize = s; _tileSize = tile;
        _center = HexToWorld(_cq, _cr, s);
        Vector3 C = _center;

        // Углы центрального гекса (как LocationStream.DrawHexBounds: 30° + 60°·i), середины рёбер,
        // центры соседей (через середину ребра), внешние концы границ между соседями.
        var K = new Vector3[6];
        var E = new Vector3[6];
        var N = new Vector3[6];
        var O = new Vector3[6];
        for (int i = 0; i < 6; i++) K[i] = C + Dir(30f + 60f * i) * s;
        for (int i = 0; i < 6; i++)
        {
            E[i] = (K[i] + K[(i + 1) % 6]) * 0.5f;
            N[i] = C + (E[i] - C) * 2f;
            O[i] = C + (K[i] - C) * 2f;
        }

        // Внешний контур семёрки: углы соседних гексов дальше 1.5·s от центра (18 штук), по углу.
        var ring = new List<Vector3>(18);
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
            {
                var p = N[i] + Dir(30f + 60f * j) * s;
                Vector3 d = p - C;
                if (d.magnitude < s * 1.5f) continue;
                bool dup = false;
                for (int k = 0; k < ring.Count; k++)
                    if ((ring[k] - p).sqrMagnitude < s * s * 0.0004f) { dup = true; break; }
                if (!dup) ring.Add(p);
            }
        ring.Sort((a, b) => Mathf.Atan2(a.z - C.z, a.x - C.x).CompareTo(Mathf.Atan2(b.z - C.z, b.x - C.x)));

        int seed = RegionLayout.Seed ^ (_cq * 73856093) ^ (_cr * 19349663) ^ (seedSalt * 83492791) ^ 0x7A11;

        // Узлы
        int nC = AddNode(C, stream);
        var nK = new int[6]; var nE = new int[6]; var nN = new int[6];
        for (int i = 0; i < 6; i++) nK[i] = AddNode(K[i], stream);
        for (int i = 0; i < 6; i++) nE[i] = AddNode(E[i], stream);
        for (int i = 0; i < 6; i++) nN[i] = AddNode(N[i], stream);
        var nRing = new int[ring.Count];
        for (int i = 0; i < ring.Count; i++) nRing[i] = AddNode(ring[i], stream);
        var nO = new int[6];
        for (int i = 0; i < 6; i++)
        {
            int best = 0; float bd = float.MaxValue;
            for (int k = 0; k < ring.Count; k++)
            {
                float dd = (ring[k] - O[i]).sqrMagnitude;
                if (dd < bd) { bd = dd; best = k; }
            }
            nO[i] = ring.Count > 0 ? nRing[best] : AddNode(O[i], stream);
        }

        int segIdx = 0;
        if (spokes)
            for (int i = 0; i < 6; i++)
            {
                AddSegment(SegmentKind.Spoke, segIdx++, nC, nE[i], seed, stream);
                AddSegment(SegmentKind.Spoke, segIdx++, nE[i], nN[i], seed, stream);
            }
        if (centerRing)
            for (int i = 0; i < 6; i++)
            {
                AddSegment(SegmentKind.CenterRing, segIdx++, nK[i], nE[i], seed, stream);
                AddSegment(SegmentKind.CenterRing, segIdx++, nE[i], nK[(i + 1) % 6], seed, stream);
            }
        if (borders)
            for (int i = 0; i < 6; i++)
                AddSegment(SegmentKind.Border, segIdx++, nK[i], nO[i], seed, stream);
        if (outerRing && ring.Count >= 3)
            for (int i = 0; i < ring.Count; i++)
                AddSegment(SegmentKind.OuterRing, segIdx++, nRing[i], nRing[(i + 1) % ring.Count], seed, stream);

        // Узлы без участков (часть сети выключена) оставляем — они просто не видны без соседей.
        _lastPass = new float[_pos.Count];
        for (int i = 0; i < _lastPass.Length; i++) _lastPass[i] = -1f;
        _lastWolfPos.Clear();

        for (int i = 0; i < _pos.Count; i++) HashAdd(i);

        _built = true;
        Version++;
        if (Application.isPlaying)
            Debug.Log($"[WolfTrails] Сеть троп Воющей пущи: центр гекс {_cq},{_cr}, участков {_segments.Count}, точек {_pos.Count}, " +
                      $"гекс {s:0} м, клетка {tile:0.##} м, ширина ~{widthCells:0.#} кл., контур {ring.Count} углов.");
    }

    int AddNode(Vector3 p, LocationStream stream)
    {
        int i = AddPoint(p, -1, HalfWidthAt(p, 0), false, stream);
        _nodes.Add(i);
        return i;
    }

    int AddPoint(Vector3 p, int seg, float halfWidth, bool faint, LocationStream stream)
    {
        p.y = GroundY(p, stream);
        _pos.Add(p);
        _halfWidth.Add(halfWidth);
        _faint.Add(faint);
        _segOf.Add(seg);
        _adj.Add(new List<int>(3));
        return _pos.Count - 1;
    }

    float GroundY(Vector3 p, LocationStream stream)
    {
        if (stream == null) return 0f;
        if (Application.isPlaying) return stream.HeightAtWorld(p.x, p.z);
        return stream.transform.position.y + stream.forestBase;
    }

    float HalfWidthAt(Vector3 p, int salt)
    {
        float n = Mathf.PerlinNoise(p.x * 0.031f + 17.3f + salt * 0.37f, p.z * 0.031f + 5.1f);
        float w = Mathf.Max(0.5f, widthCells) * _tileSize * (1f + widthJitter * (n * 2f - 1f));
        return Mathf.Max(0.5f, w * 0.5f);
    }

    void Link(int a, int b)
    {
        if (a == b) return;
        if (!_adj[a].Contains(b)) _adj[a].Add(b);
        if (!_adj[b].Contains(a)) _adj[b].Add(a);
    }

    void AddSegment(SegmentKind kind, int index, int nodeA, int nodeB, int seed, LocationStream stream)
    {
        Vector3 a = _pos[nodeA]; a.y = 0f;
        Vector3 b = _pos[nodeB]; b.y = 0f;
        Vector3 ab = b - a;
        float len = ab.magnitude;
        if (len < 0.5f) return;
        Vector3 fwd = ab / len;
        Vector3 side = new Vector3(-fwd.z, 0f, fwd.x);

        int segSeed;
        unchecked { segSeed = seed * 31 + (int)kind * 7919 + index * 104729; }
        var rnd = new System.Random(segSeed);
        float ph1 = (float)rnd.NextDouble() * Mathf.PI * 2f;
        float ph2 = (float)rnd.NextDouble() * Mathf.PI * 2f;
        float wl = Mathf.Max(10f, meanderWavelength) * (0.8f + 0.4f * (float)rnd.NextDouble());
        float faintOff = (float)rnd.NextDouble() * 100f;

        int n = Mathf.Max(2, Mathf.RoundToInt(len / Mathf.Max(2f, controlSpacing)));
        var seg = new Segment { kind = kind, index = index, points = new int[n + 1] };
        int segId = _segments.Count;
        seg.points[0] = nodeA;
        seg.points[n] = nodeB;

        float ramp = Mathf.Max(1f, meanderRamp);
        for (int k = 1; k < n; k++)
        {
            float t = k / (float)n;
            float along = t * len;
            float edge = Mathf.Min(along, len - along);
            float taper = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edge / ramp));
            float wave = Mathf.Sin(along / wl * Mathf.PI * 2f + ph1) * 0.65f
                       + Mathf.Sin(along / (wl * 0.43f) * Mathf.PI * 2f + ph2) * 0.35f;
            float jitter = ((float)rnd.NextDouble() - 0.5f) * 0.3f;
            float off = (wave + jitter) * meanderAmplitude * taper;
            Vector3 p = a + fwd * along + side * off;
            bool faint = Mathf.PerlinNoise(along * 0.025f + faintOff, faintOff * 0.5f) < faintShare;
            seg.points[k] = AddPoint(p, segId, HalfWidthAt(p, index), faint, stream);
        }

        float realLen = 0f;
        for (int k = 0; k < n; k++)
        {
            Link(seg.points[k], seg.points[k + 1]);
            Vector3 d = _pos[seg.points[k + 1]] - _pos[seg.points[k]];
            d.y = 0f;
            realLen += d.magnitude;
        }
        seg.length = realLen;
        _segments.Add(seg);
    }

    // ================= пространственный индекс и запросы =================

    static long HashKey(int x, int z) => ((long)x << 32) ^ (uint)z;

    void HashAdd(int i)
    {
        var p = _pos[i];
        long key = HashKey(Mathf.FloorToInt(p.x / HashCell), Mathf.FloorToInt(p.z / HashCell));
        if (!_hash.TryGetValue(key, out var list))
        {
            list = new List<int>(4);
            _hash[key] = list;
        }
        list.Add(i);
    }

    /// <summary>Точки сети в радиусе (по XZ).</summary>
    public void QueryPoints(Vector3 center, float radius, List<int> results)
    {
        if (results == null) return;
        if (!_built) return;
        int x0 = Mathf.FloorToInt((center.x - radius) / HashCell);
        int x1 = Mathf.FloorToInt((center.x + radius) / HashCell);
        int z0 = Mathf.FloorToInt((center.z - radius) / HashCell);
        int z1 = Mathf.FloorToInt((center.z + radius) / HashCell);
        float r2 = radius * radius;
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!_hash.TryGetValue(HashKey(x, z), out var list)) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    int i = list[k];
                    float dx = _pos[i].x - center.x, dz = _pos[i].z - center.z;
                    if (dx * dx + dz * dz <= r2) results.Add(i);
                }
            }
    }

    readonly List<int> _qBuf = new List<int>(32);

    /// <summary>
    /// Расстояние (XZ) от точки до осевой линии тропы в пределах maxDist.
    /// nearestPoint — ближайшая контрольная точка; halfWidth — полуширина там. float.MaxValue, если тропы рядом нет.
    /// </summary>
    public float DistanceToTrail(Vector3 world, float maxDist, out int nearestPoint, out float halfWidth)
    {
        nearestPoint = -1;
        halfWidth = 0f;
        if (!_built) return float.MaxValue;
        _qBuf.Clear();
        QueryPoints(world, maxDist + Mathf.Max(2f, controlSpacing), _qBuf);
        float best = float.MaxValue;
        float bestPt = float.MaxValue;
        for (int k = 0; k < _qBuf.Count; k++)
        {
            int i = _qBuf[k];
            float dp = FlatDist(world, _pos[i]);
            if (dp < bestPt) { bestPt = dp; nearestPoint = i; }
            var adj = _adj[i];
            for (int j = 0; j < adj.Count; j++)
            {
                float d = DistToSegmentXZ(world, _pos[i], _pos[adj[j]]);
                if (d < best) best = d;
            }
            if (dp < best) best = dp;
        }
        if (nearestPoint >= 0) halfWidth = _halfWidth[nearestPoint];
        return best <= maxDist ? best : float.MaxValue;
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static float DistToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
    {
        float abx = b.x - a.x, abz = b.z - a.z;
        float apx = p.x - a.x, apz = p.z - a.z;
        float ab2 = abx * abx + abz * abz;
        if (ab2 < 0.0001f) return Mathf.Sqrt(apx * apx + apz * apz);
        float t = Mathf.Clamp01((apx * abx + apz * abz) / ab2);
        float dx = p.x - (a.x + abx * t), dz = p.z - (a.z + abz * t);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    readonly Dictionary<int, float> _dist = new Dictionary<int, float>(64);
    readonly List<int> _open = new List<int>(64);

    /// <summary>
    /// Точки сети, до которых по тропе (по графу, в обе стороны и через развилки) не дальше maxDist от start.
    /// </summary>
    public void CollectAlong(int start, float maxDist, List<int> results)
    {
        if (results == null || !_built || start < 0 || start >= _pos.Count) return;
        _dist.Clear();
        _open.Clear();
        _dist[start] = 0f;
        _open.Add(start);
        while (_open.Count > 0)
        {
            int bi = 0;
            float bd = _dist[_open[0]];
            for (int k = 1; k < _open.Count; k++)
            {
                float d = _dist[_open[k]];
                if (d < bd) { bd = d; bi = k; }
            }
            int cur = _open[bi];
            _open.RemoveAt(bi);
            var adj = _adj[cur];
            for (int j = 0; j < adj.Count; j++)
            {
                int nb = adj[j];
                float nd = bd + FlatDist(_pos[cur], _pos[nb]);
                if (nd > maxDist) continue;
                if (_dist.TryGetValue(nb, out float old) && old <= nd) continue;
                _dist[nb] = nd;
                if (!_open.Contains(nb)) _open.Add(nb);
            }
        }
        foreach (var kv in _dist) results.Add(kv.Key);
    }

    /// <summary>Проходил ли волк в этой сессии хоть у одной из точек.</summary>
    public bool AnyWolfPassed(List<int> points)
    {
        if (points == null) return false;
        for (int k = 0; k < points.Count; k++)
            if (LastWolfPass(points[k]) >= 0f) return true;
        return false;
    }

    // ================= проход волков (только чтение) =================

    readonly Dictionary<object, Vector3> _lastWolfPos = new Dictionary<object, Vector3>(32);
    readonly HashSet<object> _seenWolves = new HashSet<object>();
    readonly List<object> _staleWolves = new List<object>(8);
    WerewolfLocomotion[] _locos = new WerewolfLocomotion[0];
    float _nextLocoFind;

    static System.Reflection.FieldInfo _virtField;
    static bool _virtFieldLooked;

    void PollWolves()
    {
        _seenWolves.Clear();

        var pm = WerewolfPackManager.Instance;
        if (pm != null)
        {
            var wolves = pm.Wolves;
            for (int i = 0; i < wolves.Count; i++)
            {
                var w = wolves[i];
                if (w == null) continue;
                var t = w.Transform;
                if (t == null || !t.gameObject.activeInHierarchy) continue;
                Report(t, t.position);
            }

            // Виртуальные (дематериализованные) волки стаи: приватный список менеджера, только чтение.
            if (!_virtFieldLooked)
            {
                _virtFieldLooked = true;
                _virtField = typeof(WerewolfPackManager).GetField("_virtualWolves",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (_virtField == null)
                    Debug.LogWarning("[WolfTrails] WerewolfPackManager._virtualWolves не найден — виртуальные волки не учитываются.");
            }
            if (_virtField != null)
            {
                var list = _virtField.GetValue(pm) as List<WerewolfPackManager.VirtualWolf>;
                if (list != null)
                    for (int i = 0; i < list.Count; i++)
                    {
                        var rec = list[i];
                        if (rec == null) continue;
                        if (rec.isMaterialized && rec.transform != null && rec.transform.gameObject.activeInHierarchy)
                            continue; // живое тело уже учтено выше / ниже
                        Report(rec, rec.virtualPosition);
                    }
            }
        }

        if (Time.time >= _nextLocoFind)
        {
            _nextLocoFind = Time.time + 3f;
            _locos = FindObjectsOfType<WerewolfLocomotion>();
        }
        for (int i = 0; i < _locos.Length; i++)
        {
            var l = _locos[i];
            if (l == null || !l.isActiveAndEnabled) continue;
            var t = l.transform;
            if (_seenWolves.Contains(t)) continue;
            Report(t, t.position);
        }

        // Забыть пропавших (уничтоженные / ушедшие в виртуальный режим получат новый ключ).
        _staleWolves.Clear();
        foreach (var kv in _lastWolfPos)
            if (!_seenWolves.Contains(kv.Key)) _staleWolves.Add(kv.Key);
        for (int i = 0; i < _staleWolves.Count; i++) _lastWolfPos.Remove(_staleWolves[i]);
    }

    void Report(object key, Vector3 pos)
    {
        if (key == null) return;
        _seenWolves.Add(key);
        bool had = _lastWolfPos.TryGetValue(key, out Vector3 last);
        _lastWolfPos[key] = pos;

        // Дальше 3 гексов от центра пущи — не наша сеть.
        float far = _hexSize * 3.2f;
        if (FlatDist(pos, _center) > far && (!had || FlatDist(last, _center) > far)) return;

        if (!had)
        {
            MarkNear(pos);
            return;
        }
        float d = FlatDist(last, pos);
        if (d < 0.25f) return;            // стоит на месте — уже отмечен
        if (d > maxInterpolate)
        {
            MarkNear(pos);
            return;
        }
        float step = Mathf.Max(2f, _tileSize * 1.5f);
        int n = Mathf.Max(1, Mathf.CeilToInt(d / step));
        for (int k = 1; k <= n; k++)
            MarkNear(Vector3.Lerp(last, pos, k / (float)n));
    }

    void MarkNear(Vector3 p)
    {
        _qBuf.Clear();
        float maxHalf = Mathf.Max(0.5f, widthCells) * _tileSize * 0.5f * (1f + widthJitter);
        QueryPoints(p, maxHalf + passMargin + controlSpacing * 0.5f, _qBuf);
        float now = Time.time;
        for (int k = 0; k < _qBuf.Count; k++)
        {
            int i = _qBuf[k];
            if (FlatDist(p, _pos[i]) <= _halfWidth[i] + passMargin + controlSpacing * 0.5f)
                _lastPass[i] = now;
        }
    }

    // ================= маршрут патруля по сети =================

    readonly List<Vector3>[] _patrolLoops = new List<Vector3>[6];
    int _patrolLoopVersion = -1;

    /// <summary>
    /// Точка кольца патруля внешнего гекса hexIndex (0..5) по контрольным точкам сети звериных троп
    /// (контур центрального гекса + границы + внешний край вокруг этого гекса, по углу).
    /// false — сеть не построена или кольцо не собралось: вызывающий берёт WerewolfPackManager.PatrolPoint.
    /// </summary>
    public bool TryGetPatrolPoint(int hexIndex, int pointIndex, out Vector3 point, out int count)
    {
        point = Vector3.zero;
        count = 0;
        if (!EnsureBuilt() || !_built) return false;
        EnsurePatrolLoops();
        int h = Mathf.Abs(hexIndex) % 6;
        var loop = _patrolLoops[h];
        if (loop == null || loop.Count < 3) return false;
        count = loop.Count;
        point = loop[Mathf.Abs(pointIndex) % count];
        return true;
    }

    /// <summary>Следующая точка кольца патруля по сети. false — сети/кольца нет.</summary>
    public bool TryNextPatrolIndex(int hexIndex, int pointIndex, out int next)
    {
        next = pointIndex;
        if (!TryGetPatrolPoint(hexIndex, pointIndex, out _, out int count) || count <= 0) return false;
        next = (Mathf.Abs(pointIndex) + 1) % count;
        return true;
    }

    void EnsurePatrolLoops()
    {
        if (_patrolLoopVersion == Version) return;
        _patrolLoopVersion = Version;
        // тот же порядок внешних гексов, что WerewolfPackManager._dq/_dr
        int[] dq = { 1, 1, 0, -1, -1, 0 };
        int[] dr = { 0, -1, -1, 0, 1, 1 };
        for (int h = 0; h < 6; h++)
        {
            if (_patrolLoops[h] == null) _patrolLoops[h] = new List<Vector3>(64);
            var loop = _patrolLoops[h];
            loop.Clear();
            Vector3 n = HexToWorld(_cq + dq[h], _cr + dr[h], _hexSize);
            float maxD = _hexSize * 1.08f;
            var idx = new List<int>();
            for (int s = 0; s < _segments.Count; s++)
            {
                var seg = _segments[s];
                if (seg.kind == SegmentKind.Spoke || seg.points == null) continue;
                for (int k = 0; k < seg.points.Length; k++)
                {
                    int pi = seg.points[k];
                    if (pi < 0 || pi >= _pos.Count) continue;
                    if (FlatDist(_pos[pi], n) > maxD) continue;
                    if (!idx.Contains(pi)) idx.Add(pi);
                }
            }
            idx.Sort((a, b) => Mathf.Atan2(_pos[a].z - n.z, _pos[a].x - n.x)
                .CompareTo(Mathf.Atan2(_pos[b].z - n.z, _pos[b].x - n.x)));
            for (int k = 0; k < idx.Count; k++)
            {
                Vector3 pt = _pos[idx[k]];
                if (loop.Count > 0 && FlatDist(loop[loop.Count - 1], pt) < 1.5f) continue;
                loop.Add(pt);
            }
            if (loop.Count > 2 && FlatDist(loop[0], loop[loop.Count - 1]) < 1.5f)
                loop.RemoveAt(loop.Count - 1);
        }
    }

    // ================= гизмо =================

    Color KindColor(SegmentKind k)
    {
        switch (k)
        {
            case SegmentKind.Spoke: return spokeColor;
            case SegmentKind.CenterRing: return centerRingColor;
            case SegmentKind.OuterRing: return outerRingColor;
            default: return borderColor;
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !GizmosEnabled) return;
        if (!Application.isPlaying && !previewInEditMode) return;
        EnsureBuilt();
        if (!_built) return;

        Vector3 up = Vector3.up * 0.4f;
        for (int s = 0; s < _segments.Count; s++)
        {
            var seg = _segments[s];
            var col = KindColor(seg.kind);
            for (int k = 0; k < seg.points.Length - 1; k++)
            {
                int a = seg.points[k], b = seg.points[k + 1];
                Vector3 pa = _pos[a] + up, pb = _pos[b] + up;
                Gizmos.color = col;
                Gizmos.DrawLine(pa, pb);

                if (drawWidth)
                {
                    Vector3 d = pb - pa; d.y = 0f;
                    if (d.sqrMagnitude > 0.0001f)
                    {
                        d.Normalize();
                        Vector3 side = new Vector3(-d.z, 0f, d.x);
                        var wc = col; wc.a *= 0.3f;
                        Gizmos.color = wc;
                        Gizmos.DrawLine(pa + side * _halfWidth[a], pb + side * _halfWidth[b]);
                        Gizmos.DrawLine(pa - side * _halfWidth[a], pb - side * _halfWidth[b]);
                    }
                }
            }
            if (drawControlPoints)
                for (int k = 1; k < seg.points.Length - 1; k++)
                {
                    int i = seg.points[k];
                    bool passed = Application.isPlaying && drawWolfPasses && LastWolfPass(i) >= 0f;
                    var pc = passed ? passedColor : col;
                    if (_faint[i]) pc.a *= 0.35f;
                    Gizmos.color = pc;
                    Gizmos.DrawSphere(_pos[i] + up, passed ? 1.1f : 0.7f);
                }
        }
        if (drawNodes)
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.9f);
            for (int k = 0; k < _nodes.Count; k++)
                Gizmos.DrawWireSphere(_pos[_nodes[k]] + up, 2.2f);
            if (_nodes.Count > 0)
            {
                Gizmos.color = new Color(1f, 0.2f, 0.15f, 0.9f);
                Gizmos.DrawWireSphere(_pos[_nodes[0]] + up, 4f); // центр семёрки
            }
        }
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (!drawGizmos || !GizmosEnabled || !_built) return;
        var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel);
        style.normal.textColor = new Color(1f, 0.9f, 0.6f);
        for (int s = 0; s < _segments.Count; s++)
        {
            var seg = _segments[s];
            int mid = seg.points[seg.points.Length / 2];
            UnityEditor.Handles.Label(_pos[mid] + Vector3.up * 3f, $"{seg.kind} #{seg.index} ({seg.length:0} м)", style);
        }
    }

    void OnValidate()
    {
        if (_built) { _built = false; _keySeed = int.MinValue; }
    }
#endif
}
