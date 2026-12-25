using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

/// <summary>
/// Поле травы чанками секторов, как NaturePlacement.
/// Меш сектора — только допущенные клетки + материал Dynamic Grass FX / Nature/GrassField.
/// Не слой NaturePlacement.Grass и не SpriteVegetationPlacer.
/// </summary>
public class GrassField : MonoBehaviour
{
    [Header("Источники")]
    public HeightMapGenerator heightSource;
    public ChunkedTerrainBuilder terrainBuilder;
    public MapGrid mapGrid;
    public NaturePlacement naturePlacement;

    [Header("Материал пакета")]
    [Tooltip("Материал из Dynamic Grass FX после Import.")]
    public Material grassMaterial;

    [Header("Поверхность")]
    public float heightOffset = 0.03f;
    public int skipBorderCells = 2;
    [Tooltip("Пропуск клетки, если размах высот углов больше этого (м).")]
    public float maxSlope = 1.6f;
    [Header("Полоски")]
    [Tooltip("Сколько пучков на клетку. Пучок = 6–8 полосок рядом.")]
    [Range(1, 32)] public int stripsPerCell = 8;
    public float stripWidth = 0.18f;
    public float stripHeight = 0.62f;
    [Tooltip("Две травинки в одной точке, зазор между ними (м).")]
    public float pairGap = 0.06f;

    [Header("Плотность / вид (пишется в материал)")]
    [Tooltip("Густота в центре открытого поля.")]
    [Range(1f, 32f)] public float centerBlades = 12f;
    [Tooltip("Густота сразу за кругом кроны.")]
    [Range(0f, 16f)] public float edgeBlades = 3f;
    [Tooltip("Радиус без травы вокруг ствола (м).")]
    public float trunkRadius = 5.2f;
    [Tooltip("За сколько метров густота доходит до центра поля.")]
    public float fadeMeters = 18f;
    public float bladeHeight = 0.85f;
    public float bladeWidth = 0.09f;
    public float windStrength = 0.14f;
    public float windSpeed = 0.35f;
    [Range(1f, 1.3f)] public float screenPad = 1.05f;

    [Header("Игрок")]
    public Transform player;
    [Tooltip("Трава ближе деревьев: геометрия-шейдер на 55м слишком тяжёлый.")]
    public float drawRadius = 28f;
    public bool matchTreeRadius = false;
    public NatureRenderer natureRenderer;
    public float pushRadius = 1.35f;
    public float pushStrength = 1.05f;
    public float recoverSeconds = 1.35f;
    public float minForwardSpeed = 1.2f;
    [Range(0f, 1f)] public float forwardDot = 0.25f;

    [Header("Отладка")]
    public bool verboseLogs = false;

    [Header("Стриминг")]
    [Tooltip("Как NatureRenderer.streamCheckEveryNFrames.")]
    public int streamCheckEveryNFrames = 45;
    [Tooltip("За сколько метров дальше drawRadius держать сектор.")]
    public float unloadExtra = 25f;
    [Header("Запекание (бюджет на кадр)")]
    [Tooltip("Максимум секторов, которые ЗАКАНЧИВАЮТ запекаться за кадр. 0 — без ограничения.")]
    public int sectorsPerFrame = 1;
    [Tooltip("Бюджет времени запекания травы за кадр, мс (Stopwatch). Сектор печётся по колонкам и дописывается в следующих кадрах. 0 — без ограничения.")]
    public float bakeBudgetMs = 4f;
    [Tooltip("Пока есть непропечённые секторы — проверять стриминг каждые N кадров (1 = каждый кадр).")]
    public int busyCheckEveryNFrames = 1;
    [Tooltip("Высота травы: один Raycast на клетку (в центре) вместо Raycast на каждую точку. Поверхность клетки плоская, поэтому результат тот же. " +
             "false — брать Height клетки без физики (быстрее, но не учитывает CleanSmallTerraces: трава может висеть/тонуть на мелких террасах).")]
    public bool useRaycastHeight = true;

    [Header("Отступ от тени / деревьев")]
    [Tooltip("Круг вокруг якоря дерева, не вырез клетки.")]
    public bool useTreeCircles = true;

    [Header("Вырезы")]
    public bool skipWater = true;
    public float waterLevel = 0f;
    public bool skipRoads = true;
    [Tooltip("Клетка с флагом Tree в MapGrid. Сектор деревьев должен быть уже загружен.")]
    public bool skipUnderTrees = true;

    [Header("Зоны (слот травы из Forest / NaturePlacement)")]
    public bool useForestSlots = true;
    [Tooltip("Запас, если Forest ещё нет.")]
    public bool growInGrove = true;
    public bool growInForest = true;
    public bool growInThicket = true;
    public bool growInClearing = true;
    [Range(0f, 1f)] public float densityGrove = 0.9f;
    [Range(0f, 1f)] public float densityForest = 0.75f;
    [Range(0f, 1f)] public float densityThicket = 0.55f;
    [Tooltip("Доля клеток зоны, которым вообще даём траву. Меньше — реже пятна.")]
    [Range(0.05f, 1f)] public float cellKeep = 0.98f;
    public float patchNoiseScale = 0.07f;
    public Vector2 patchOffset = new Vector2(41.2f, 8.7f);
    [Range(0f, 1f)] public float underTreeMult = 0.45f;
    [Range(2f, 32f)] public float pixelSteps = 6f;
    [Range(2f, 64f)] public float colorLevels = 16f;

    [Header("Рендер")]
    public ShadowCastingMode shadowCasting = ShadowCastingMode.Off;
    public bool receiveShadows = true;

    public bool IsBuilt => _sectors.Count > 0;

    private class SectorMesh
    {
        public Mesh mesh;
        public GameObject go;
        public MeshRenderer renderer;
        public int treeStamp;
    }

    private Transform _root;
    private readonly Dictionary<Vector2Int, SectorMesh> _sectors = new Dictionary<Vector2Int, SectorMesh>();
    private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>();
    private readonly List<Vector2Int> _toUnload = new List<Vector2Int>();
    private readonly List<Vector2> _sectorTrees = new List<Vector2>(64);
    private MaterialPropertyBlock _block;
    private const int StampCount = 8;
    private readonly Vector4[] _stamps = new Vector4[StampCount];
    private readonly Vector4[] _dirs = new Vector4[StampCount];
    private readonly float[] _stampBorn = new float[StampCount];
    private int _stampWrite;
    private Vector3 _lastPlayerPos;
    private bool _hasLastPlayer;
    private float _nextStampTime;
    private int _w, _d, _border, _div, _sectorSize;
    private float _ts;
    private Vector3 _origin;
    private bool _prepared;
    private bool _stream;
    private ICellGround _ground;
    private readonly List<Vector3> _verts = new List<Vector3>(4096);
    private readonly List<int> _tris = new List<int>(4096);
    private readonly List<Vector2> _uvs = new List<Vector2>(4096);
    private readonly List<Vector2> _tuft = new List<Vector2>(4096);
    private readonly List<Color> _cols = new List<Color>(4096);

    // ---- запекание по кадрам и кэш клеток ----
    private readonly System.Diagnostics.Stopwatch _sw = new System.Diagnostics.Stopwatch();
    private bool _busy;
    private bool _jobActive;
    private int _jSx, _jSz, _jStamp, _jX0, _jZ0, _jX1, _jZ1, _jSide, _jNx, _jNz, _jIx, _jSteps, _jRays, _jMapOx, _jMapOz;
    private float _jStep, _jJitter, _jMapX0, _jMapZ0;
    private double _jMs;
    private Matrix4x4 _worldToRoot = Matrix4x4.identity;
    // кэш по клеткам сектора + бордюр 1 клетка (для EdgeSoft). Заполняется лениво, живёт одну запечку.
    private bool _cActive;
    private int _cDim, _cX0, _cZ0;
    private byte[] _cAccept;   // 0 — не считали, 1 — нет, 2 — да
    private float[] _cOpen;    // NaN — не считали
    private float[] _cGround;  // NaN — не считали
    private int _terrainMask;

    private void Start()
    {
        TryPrepare();
    }

    [ContextMenu("Build")]
    public void Build()
    {
        if (!TryPrepare())
        {
            Debug.LogError("GrassField: HeightMap не готов.");
            return;
        }
        if (grassMaterial == null)
        {
            Debug.LogWarning("GrassField: нет grassMaterial — импортируйте Dynamic Grass FX и перетащите материал.");
            return;
        }
        UpdateStreaming(true);
    }

    [ContextMenu("Clear")]
    public void Clear()
    {
        AbortJob();
        _busy = false;
        _toUnload.Clear();
        foreach (var key in _sectors.Keys)
            _toUnload.Add(key);
        for (int i = 0; i < _toUnload.Count; i++)
            UnloadSector(_toUnload[i]);
        _sectors.Clear();
        _renderers.Clear();

        if (_root != null)
        {
            if (Application.isPlaying) Destroy(_root.gameObject);
            else DestroyImmediate(_root.gameObject);
            _root = null;
        }

        var leftover = transform.Find("GrassFields");
        if (leftover != null)
        {
            if (Application.isPlaying) Destroy(leftover.gameObject);
            else DestroyImmediate(leftover.gameObject);
        }

        _prepared = false;
    }

    private void LateUpdate()
    {
        if (!_prepared && !TryPrepare()) return;
        if (grassMaterial == null) return;

        ResolvePlayer();
        int every = _busy ? Mathf.Max(1, busyCheckEveryNFrames) : Mathf.Max(1, streamCheckEveryNFrames);
        if (Time.frameCount % every == 0)
            UpdateStreaming();

        if (_renderers.Count == 0) return;
        TickStamps();
        if ((Time.frameCount % 12) != 0) return;
        FillBlock();
        for (int i = 0; i < _renderers.Count; i++)
        {
            if (_renderers[i] != null)
                _renderers[i].SetPropertyBlock(_block);
        }
    }

    private bool TryPrepare()
    {
        if (_prepared) return true;
        if (heightSource == null) heightSource = GetComponent<HeightMapGenerator>();
        if (terrainBuilder == null) terrainBuilder = GetComponent<ChunkedTerrainBuilder>();
        if (mapGrid == null) mapGrid = GetComponent<MapGrid>();
        if (naturePlacement == null) naturePlacement = GetComponent<NaturePlacement>();
        if (natureRenderer == null) natureRenderer = GetComponent<NatureRenderer>();
        if (naturePlacement != null && naturePlacement.streamGround != null)
            _ground = naturePlacement.streamGround;
        else if (heightSource != null)
            _ground = heightSource.streamGround;
        _stream = _ground != null;
        if (!_stream && (heightSource == null || !heightSource.isGenerated)) return false;

        _ts = terrainBuilder != null ? terrainBuilder.tileSize : 4f;
        if (_stream)
        {
            _origin = _ground.CellOrigin;
            _w = int.MaxValue / 4;
            _d = int.MaxValue / 4;
            _border = 0;
        }
        else
        {
            _w = heightSource.width;
            _d = heightSource.depth;
            _origin = new Vector3(-_w * _ts * 0.5f, 0f, -_d * _ts * 0.5f);
            _border = Mathf.Max(0, skipBorderCells);
        }
        _border = _stream ? 0 : Mathf.Max(0, skipBorderCells);
        _sectorSize = naturePlacement != null ? Mathf.Max(1, naturePlacement.sectorSize) : 16;
        stripWidth = 0.09f;
        stripHeight = 0.62f;
        stripsPerCell = 24;
        pushStrength = 0.4f;
        cellKeep = 0.98f;
        EnsureMaterial();
        EnsureRoot();
        _terrainMask = 0;
        _prepared = true;
        return true;
    }

    void EnsureMaterial()
    {
        if (grassMaterial != null && grassMaterial.shader != null && grassMaterial.shader.name == "Nature/GrassStrip")
            return;
        var sh = Shader.Find("Nature/GrassStrip");
        if (sh == null) return;
        grassMaterial = new Material(sh) { name = "GrassStrip" };
        var px = Shader.Find("ProPixelizer/SRP/PixelizedWithOutline");
        if (px != null && grassMaterial.HasProperty("_PixelSize"))
            grassMaterial.SetFloat("_PixelSize", 2f);
    }

    private void UpdateStreaming()
    {
        UpdateStreaming(false);
    }

    /// <param name="sync">true — без бюджета (меню Build): запечь все недостающие секторы сразу.</param>
    private void UpdateStreaming(bool sync)
    {
        _busy = false;
        if (!_prepared || grassMaterial == null) return;
        ResolvePlayer();
        if (player == null) return;

        if (naturePlacement != null && naturePlacement.IsReady)
            naturePlacement.UpdateStreaming(player.position);

        float sectorWorld = Mathf.Max(0.01f, _sectorSize * _ts);
        int pcx, pcz;
        float ppx, ppz; // игрок в системе координат сетки секторов (для приоритета)
        if (_stream)
        {
            ppx = player.position.x;
            ppz = player.position.z;
        }
        else
        {
            Vector3 playerLocal = terrainBuilder != null
                ? terrainBuilder.WorldToMapLocal(player.position)
                : player.position;
            ppx = playerLocal.x - _origin.x;
            ppz = playerLocal.z - _origin.z;
        }
        pcx = Mathf.FloorToInt(ppx / sectorWorld);
        pcz = Mathf.FloorToInt(ppz / sectorWorld);

        if (matchTreeRadius && natureRenderer != null)
            drawRadius = natureRenderer.drawRadius;
        float loadMeters = Mathf.Max(drawRadius, 16f);
        int loadR = Mathf.Max(1, Mathf.CeilToInt(loadMeters / sectorWorld));
        int unloadR = Mathf.Max(loadR + 1, Mathf.CeilToInt((loadMeters + unloadExtra) / sectorWorld));

        // Сектор, который печётся прямо сейчас, ушёл из окна загрузки — бросаем (ничего не утекает: меш ещё не создан).
        if (_jobActive && (Mathf.Abs(_jSx - pcx) > loadR || Mathf.Abs(_jSz - pcz) > loadR))
            AbortJob();

        _toUnload.Clear();
        foreach (var key in _sectors.Keys)
        {
            if (Mathf.Abs(key.x - pcx) > unloadR || Mathf.Abs(key.y - pcz) > unloadR)
                _toUnload.Add(key);
        }
        for (int i = 0; i < _toUnload.Count; i++)
            UnloadSector(_toUnload[i]);

        // Запекание: не больше sectorsPerFrame секторов и bakeBudgetMs за кадр, сначала свой сектор, потом ближайшие.
        var sw = _sw;
        sw.Restart();
        double budget = (sync || bakeBudgetMs <= 0f) ? double.MaxValue : bakeBudgetMs;
        int maxDone = (sync || sectorsPerFrame <= 0) ? int.MaxValue : sectorsPerFrame;
        int done = 0;
        while (true)
        {
            if (!_jobActive && !BeginNextSector(pcx, pcz, loadR, ppx, ppz, sectorWorld))
                return; // очередь пуста — _busy = false
            if (StepJob(sw, budget))
            {
                done++;
                if (done >= maxDone || sw.Elapsed.TotalMilliseconds >= budget) break;
            }
            else break;
        }
        _busy = true; // что-то могло остаться — следующая проверка уточнит
    }

    /// <summary>Выбирает ближайший сектор без травы (или с устаревшим штампом деревьев) и начинает его запекать.</summary>
    private bool BeginNextSector(int pcx, int pcz, int loadR, float ppx, float ppz, float sectorWorld)
    {
        bool found = false;
        int bsx = 0, bsz = 0, bstamp = 0, bd2 = 0;
        float bdm = 0f;
        for (int sx = pcx - loadR; sx <= pcx + loadR; sx++)
        {
            for (int sz = pcz - loadR; sz <= pcz + loadR; sz++)
            {
                if (!_stream && (sx < 0 || sz < 0 || sx * _sectorSize >= _w || sz * _sectorSize >= _d)) continue;
                var key = new Vector2Int(sx, sz);
                int stamp = TreeStamp(sx, sz);
                if (_sectors.TryGetValue(key, out var existing) && existing.treeStamp == stamp) continue;
                int dx = sx - pcx, dz = sz - pcz;
                int d2 = dx * dx + dz * dz;
                float cx = (sx + 0.5f) * sectorWorld - ppx;
                float cz = (sz + 0.5f) * sectorWorld - ppz;
                float dm = cx * cx + cz * cz;
                if (!found || d2 < bd2 || (d2 == bd2 && dm < bdm))
                {
                    found = true; bsx = sx; bsz = sz; bstamp = stamp; bd2 = d2; bdm = dm;
                }
            }
        }
        if (!found) return false;
        BeginJob(bsx, bsz, bstamp);
        return true;
    }

    private void BeginJob(int sx, int sz, int treeStamp)
    {
        _jobActive = true;
        _jSx = sx; _jSz = sz; _jStamp = treeStamp;
        _jX0 = sx * _sectorSize;
        _jZ0 = sz * _sectorSize;
        _jX1 = _stream ? _jX0 + _sectorSize : Mathf.Min(_w, _jX0 + _sectorSize);
        _jZ1 = _stream ? _jZ0 + _sectorSize : Mathf.Min(_d, _jZ0 + _sectorSize);
        CollectSectorTrees(_jX0, _jZ0, _jX1, _jZ1);

        _verts.Clear();
        _tris.Clear();
        _uvs.Clear();
        _tuft.Clear();
        _cols.Clear();

        // непрерывная сетка на весь сектор: шаг от stripsPerCell, точки только в клетках с травой
        _jSide = Mathf.Max(2, Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(1, stripsPerCell))));
        _jStep = _ts / _jSide;
        _jJitter = _jStep * 0.28f;
        _jMapX0 = _origin.x + _jX0 * _ts;
        _jMapZ0 = _origin.z + _jZ0 * _ts;
        _jNx = Mathf.CeilToInt((_jX1 - _jX0) * _jSide);
        _jNz = Mathf.CeilToInt((_jZ1 - _jZ0) * _jSide);
        _jIx = 0;
        _jMs = 0.0;
        _jSteps = 0;
        _jRays = 0;
        if (mapGrid != null && mapGrid.IsReady && mapGrid.Streaming)
        {
            _jMapOx = mapGrid.StreamOriginX;
            _jMapOz = mapGrid.StreamOriginZ;
        }
        else
        {
            _jMapOx = 0;
            _jMapOz = 0;
        }
        PrepareCellCache(_jX0 - 1, _jZ0 - 1);
    }

    private void AbortJob()
    {
        _jobActive = false;
        _cActive = false;
    }

    private void PrepareCellCache(int x0, int z0)
    {
        int dim = _sectorSize + 2;
        if (_cAccept == null || _cDim != dim)
        {
            _cDim = dim;
            _cAccept = new byte[dim * dim];
            _cOpen = new float[dim * dim];
            _cGround = new float[dim * dim];
        }
        System.Array.Clear(_cAccept, 0, _cAccept.Length);
        for (int i = 0; i < _cOpen.Length; i++)
        {
            _cOpen[i] = float.NaN;
            _cGround[i] = float.NaN;
        }
        _cX0 = x0;
        _cZ0 = z0;
        _cActive = true;
    }

    /// <summary>Печёт колонки сектора, пока не вышел бюджет. true — сектор готов (меш создан).</summary>
    private bool StepJob(System.Diagnostics.Stopwatch sw, double budgetMs)
    {
        // MapGrid пересоздали со сдвигом — флаги Tree в кэше устарели, начинаем сектор заново.
        if (mapGrid != null && mapGrid.IsReady && mapGrid.Streaming
            && (mapGrid.StreamOriginX != _jMapOx || mapGrid.StreamOriginZ != _jMapOz))
            BeginJob(_jSx, _jSz, _jStamp);

        double s0 = sw.Elapsed.TotalMilliseconds;
        _worldToRoot = _root != null ? _root.worldToLocalMatrix : Matrix4x4.identity;
        while (_jIx < _jNx)
        {
            BakeColumn(_jIx);
            _jIx++;
            if (sw.Elapsed.TotalMilliseconds >= budgetMs) break;
        }
        double s1 = sw.Elapsed.TotalMilliseconds;
        _jMs += s1 - s0;
        _jSteps++;
        if (_jIx < _jNx) return false;
        if (s1 >= budgetMs) return false; // меш соберём в следующем кадре
        FinishJob();
        return true;
    }

    private void BakeColumn(int ix)
    {
        int sx = _jSx, sz = _jSz;
        int x0 = _jX0, z0 = _jZ0, x1 = _jX1, z1 = _jZ1;
        float step = _jStep, jitter = _jJitter;
        for (int iz = 0; iz < _jNz; iz++)
        {
            float jx = (Hash01(sx, sz, ix, iz) - 0.5f) * 2f * jitter;
            float jz = (Hash01(sx, sz, ix + 17, iz + 11) - 0.5f) * 2f * jitter;
            float px = _jMapX0 + (ix + 0.5f) * step + jx;
            float pz = _jMapZ0 + (iz + 0.5f) * step + jz;

            int x = Mathf.FloorToInt((px - _origin.x) / _ts);
            int z = Mathf.FloorToInt((pz - _origin.z) / _ts);
            if (x < x0 || x >= x1 || z < z0 || z >= z1) continue;
            if (!_stream && (x < _border || z < _border || x >= _w - _border || z >= _d - _border))
                continue;
            if (!AcceptCell(x, z)) continue;

            // мягкий край только внутри клетки зоны травы
            float edge = EdgeSoft(x, z, px, pz);
            if (edge < 0.08f) continue;

            float open = OpenAt(px, pz) * CellOpen(x, z) * edge;
            if (open < 0.05f) continue;
            // реже только совсем у дерева / края, не везде
            if (open < 0.85f && Hash01(x, z, ix, iz + 77) > open) continue;

            float yBase = CellGroundY(x, z, px, pz) + heightOffset;
            float h = stripHeight * Mathf.Lerp(0.7f, 1.25f, Hash01(x, z, ix, 21));
            Vector3 c0 = WorldOf(px, 0f, pz);
            var center = new Vector2(c0.x, c0.z);
            int bunch = 6 + (int)(Hash01(x, z, ix, iz) * 3f);
            for (int b = 0; b < bunch; b++)
            {
                float ang = Hash01(x, z, ix, 30 + b) * 6.283185f;
                float rad = 0.08f + Hash01(x, z, ix, 40 + b) * 0.24f;
                float ox = Mathf.Cos(ang) * rad;
                float oz = Mathf.Sin(ang) * rad;
                float bh = h * Mathf.Lerp(0.88f, 1.05f, Hash01(x, z, ix, 50 + b));
                float tone = open * Mathf.Lerp(0.86f, 1.12f, Hash01(x, z, ix, 60 + b));
                EmitStrip(px + ox, yBase, pz + oz, bh, tone, center);
            }
        }
    }

    private void FinishJob()
    {
        int sx = _jSx, sz = _jSz;
        // старая версия сектора (другой штамп деревьев) убирается только сейчас — без «дыры» в траве на время запекания
        UnloadSector(new Vector2Int(sx, sz));

        var entry = new SectorMesh { treeStamp = _jStamp };
        if (_verts.Count > 0)
        {
            var mesh = new Mesh();
            mesh.name = "GrassField_" + sx + "_" + sz;
            mesh.indexFormat = _verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_verts);
            mesh.SetTriangles(_tris, 0);
            mesh.SetUVs(0, _uvs);
            mesh.SetUVs(1, _tuft);
            mesh.SetColors(_cols);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(mesh.name);
            go.transform.SetParent(_root, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = grassMaterial;
            mr.shadowCastingMode = shadowCasting;
            mr.receiveShadows = receiveShadows;
            if (_block != null) mr.SetPropertyBlock(_block);
            _renderers.Add(mr);

            entry.mesh = mesh;
            entry.go = go;
            entry.renderer = mr;
        }
        _sectors[new Vector2Int(sx, sz)] = entry;
        if (verboseLogs)
            Debug.Log($"[AF.Load] GrassField.BakeSector {sx},{sz} cpu={_jMs:0.0}ms steps={_jSteps} rays={_jRays} verts={_verts.Count}");
        _jobActive = false;
        _cActive = false;
    }

    void EmitStrip(float x, float y, float z, float h, float shade, Vector2 center)
    {
        int i = _verts.Count;
        var col = new Color(shade, shade, shade, 1f);
        Vector3 vb = ToMesh(x, y, z);
        Vector3 vt = ToMesh(x, y + h, z);
        _verts.Add(vb);
        _verts.Add(vb);
        _verts.Add(vt);
        _verts.Add(vt);
        _uvs.Add(new Vector2(0f, 0f));
        _uvs.Add(new Vector2(1f, 0f));
        _uvs.Add(new Vector2(1f, 1f));
        _uvs.Add(new Vector2(0f, 1f));
        _tuft.Add(center);
        _tuft.Add(center);
        _tuft.Add(center);
        _tuft.Add(center);
        _cols.Add(col);
        _cols.Add(col);
        _cols.Add(col);
        _cols.Add(col);
        _tris.Add(i); _tris.Add(i + 2); _tris.Add(i + 1);
        _tris.Add(i); _tris.Add(i + 3); _tris.Add(i + 2);
    }

    private void UnloadSector(Vector2Int key)
    {
        if (!_sectors.TryGetValue(key, out var s)) return;
        if (s.renderer != null) _renderers.Remove(s.renderer);
        if (s.go != null)
        {
            if (Application.isPlaying) Destroy(s.go);
            else DestroyImmediate(s.go);
        }
        if (s.mesh != null)
        {
            if (Application.isPlaying) Destroy(s.mesh);
            else DestroyImmediate(s.mesh);
        }
        _sectors.Remove(key);
    }

    private int TreeStamp(int sx, int sz)
    {
        if (!useTreeCircles || mapGrid == null || !mapGrid.IsReady) return 0;
        int x0 = sx * _sectorSize;
        int z0 = sz * _sectorSize;
        int margin = Mathf.CeilToInt((trunkRadius + fadeMeters) / Mathf.Max(0.01f, _ts));
        int xa = _stream ? x0 - margin : Mathf.Max(0, x0 - margin);
        int za = _stream ? z0 - margin : Mathf.Max(0, z0 - margin);
        int xb = _stream ? x0 + _sectorSize + margin : Mathf.Min(_w - 1, x0 + _sectorSize + margin);
        int zb = _stream ? z0 + _sectorSize + margin : Mathf.Min(_d - 1, z0 + _sectorSize + margin);
        int n = 0;
        for (int x = xa; x <= xb; x++)
            for (int z = za; z <= zb; z++)
                if (CellHasTree(x, z))
                    n++;
        return n;
    }

    private void CollectSectorTrees(int x0, int z0, int x1, int z1)
    {
        _sectorTrees.Clear();
        if (!useTreeCircles) return;

        float margin = trunkRadius + fadeMeters;
        if (naturePlacement != null && naturePlacement.IsReady && naturePlacement.allVariants != null)
        {
            float sectorWorld = Mathf.Max(0.01f, _sectorSize * _ts);
            int ms = Mathf.CeilToInt(margin / sectorWorld);
            int sx0 = x0 / _sectorSize - ms;
            int sz0 = z0 / _sectorSize - ms;
            int sx1 = (x1 - 1) / _sectorSize + ms;
            int sz1 = (z1 - 1) / _sectorSize + ms;
            var variants = naturePlacement.allVariants;
            var layers = naturePlacement.variantLayer;
            for (int vi = 0; vi < variants.Count; vi++)
            {
                if (layers == null || vi >= layers.Count || !layers[vi].IsTree) continue;
                var lists = variants[vi].sectorLists;
                if (lists == null) continue;
                for (int sx = sx0; sx <= sx1; sx++)
                {
                    for (int sz = sz0; sz <= sz1; sz++)
                    {
                        if (!lists.TryGetValue(new Vector2Int(sx, sz), out var list) || list == null) continue;
                        for (int i = 0; i < list.Count; i++)
                        {
                            Vector3 p = list[i].GetColumn(3);
                            _sectorTrees.Add(new Vector2(p.x, p.z));
                        }
                    }
                }
            }
        }

        if (_sectorTrees.Count > 0 || mapGrid == null || !mapGrid.IsReady) return;
        int m = Mathf.CeilToInt(margin / Mathf.Max(0.01f, _ts));
        int xa = _stream ? x0 - m : Mathf.Max(0, x0 - m);
        int za = _stream ? z0 - m : Mathf.Max(0, z0 - m);
        int xb = _stream ? x1 + m : Mathf.Min(_w - 1, x1 + m);
        int zb = _stream ? z1 + m : Mathf.Min(_d - 1, z1 + m);
        for (int x = xa; x <= xb; x++)
        {
            for (int z = za; z <= zb; z++)
            {
                if (!CellHasTree(x, z)) continue;
                Vector3 w = WorldOf(_origin.x + (x + 0.5f) * _ts, 0f, _origin.z + (z + 0.5f) * _ts);
                _sectorTrees.Add(new Vector2(w.x, w.z));
            }
        }
    }

    private float OpenAt(float mapX, float mapZ)
    {
        if (!useTreeCircles || _sectorTrees.Count == 0) return 1f;
        Vector3 w = WorldOf(mapX, 0f, mapZ);
        float best = float.MaxValue;
        for (int i = 0; i < _sectorTrees.Count; i++)
        {
            float dx = w.x - _sectorTrees[i].x;
            float dz = w.z - _sectorTrees[i].y;
            float d2 = dx * dx + dz * dz;
            if (d2 < best) best = d2;
        }
        float dist = Mathf.Sqrt(best);
        // мягкий спад: у корней почти нет, дальше гуще. Без жёсткого круга и без чёрного цвета.
        float inner = 1.5f;
        float fade = Mathf.Max(10f, fadeMeters);
        return Mathf.Clamp01((dist - inner) / fade);
    }

    private Vector3 WorldOf(float x, float y, float z)
    {
        if (_stream) return new Vector3(x, y, z);
        return terrainBuilder != null
            ? terrainBuilder.MapLocalToWorld(new Vector3(x, y, z))
            : new Vector3(x, y, z);
    }

    private void ResolvePlayer()
    {
        if (natureRenderer == null) natureRenderer = GetComponent<NatureRenderer>();
        if (natureRenderer != null && natureRenderer.player != null)
        {
            player = natureRenderer.player;
            return;
        }
        if (player != null) return;
        player = PlayerRegistry.ResolvePrimary();
    }

    private void TickStamps()
    {
        float now = Time.time;
        float rec = Mathf.Max(0.05f, recoverSeconds);
        if (player == null)
        {
            _hasLastPlayer = false;
            return;
        }

        Vector3 pos = player.position;
        if (_hasLastPlayer)
        {
            Vector3 delta = pos - _lastPlayerPos;
            delta.y = 0f;
            float speed = delta.magnitude / Mathf.Max(Time.deltaTime, 0.0001f);
            Vector3 face = player.forward; face.y = 0f;
            if (face.sqrMagnitude < 0.001f) face = delta;
            face.Normalize();
            bool forward = speed >= minForwardSpeed && Vector3.Dot(delta.normalized, face) >= forwardDot;
            if (forward && now >= _nextStampTime)
            {
                _stamps[_stampWrite] = new Vector4(pos.x, pos.y, pos.z, 1f);
                _dirs[_stampWrite] = new Vector4(face.x, 0f, face.z, 0f);
                _stampBorn[_stampWrite] = now;
                _stampWrite = (_stampWrite + 1) % StampCount;
                _nextStampTime = now + 0.08f;
            }
        }
        _lastPlayerPos = pos;
        _hasLastPlayer = true;

        for (int i = 0; i < StampCount; i++)
        {
            float age = now - _stampBorn[i];
            float w = (_stampBorn[i] <= 0f) ? 0f : 1f - Mathf.Clamp01(age / rec);
            w = w * w;
            var s = _stamps[i];
            s.w = w;
            _stamps[i] = s;
        }
    }

    private void FillBlock()
    {
        if (_block == null) _block = new MaterialPropertyBlock();
        _block.SetFloat("_CenterDensity", centerBlades);
        _block.SetFloat("_EdgeDensity", edgeBlades);
        _block.SetFloat("_BladeHeight", bladeHeight);
        _block.SetFloat("_BladeWidth", bladeWidth);
        _block.SetFloat("_ScreenPad", screenPad);
        _block.SetFloat("_Width", stripWidth);
        _block.SetColor("_Color", new Color(0.42f, 0.46f, 0.28f, 1f));
        _block.SetColor("_TipColor", new Color(0.34f, 0.40f, 0.22f, 1f));
        _block.SetFloat("_Brightness", 0.78f);
        _block.SetFloat("_WindStrength", windStrength);
        _block.SetFloat("_WindSpeed", windSpeed);
        _block.SetFloat("_PushRadius", pushRadius);
        _block.SetFloat("_PushStrength", pushStrength);
        _block.SetFloat("_PixelSteps", pixelSteps);
        _block.SetFloat("_ColorLevels", colorLevels);
        if (matchTreeRadius)
        {
            if (natureRenderer == null) natureRenderer = GetComponent<NatureRenderer>();
            if (natureRenderer != null) drawRadius = natureRenderer.drawRadius;
        }
        ResolvePlayer();
        Vector3 p;
        if (player != null) p = player.position;
        else if (Camera.main != null) p = Camera.main.transform.position;
        else p = Vector3.zero;
        _block.SetVector("_PlayerPos", p);
        _block.SetFloat("_DrawRadius", Mathf.Max(drawRadius, 16f));
        _block.SetVectorArray("_PushStamps", _stamps);
        _block.SetVectorArray("_PushDirs", _dirs);
    }

    /// <summary>1 внутри зоны травы, мягкий спад к краю клетки, если сосед без травы. За границу не выходит.</summary>
    private float EdgeSoft(int x, int z, float px, float pz)
    {
        if (!AcceptCell(x, z)) return 0f;
        float fx = (px - (_origin.x + x * _ts)) / _ts;
        float fz = (pz - (_origin.z + z * _ts)) / _ts;
        fx = Mathf.Clamp01(fx);
        fz = Mathf.Clamp01(fz);

        bool nL = AcceptCell(x - 1, z);
        bool nR = AcceptCell(x + 1, z);
        bool nD = AcceptCell(x, z - 1);
        bool nU = AcceptCell(x, z + 1);

        float soft = 1f;
        if (!nL && fx < 0.35f) soft = Mathf.Min(soft, fx / 0.35f);
        if (!nR && fx > 0.65f) soft = Mathf.Min(soft, (1f - fx) / 0.35f);
        if (!nD && fz < 0.35f) soft = Mathf.Min(soft, fz / 0.35f);
        if (!nU && fz > 0.65f) soft = Mathf.Min(soft, (1f - fz) / 0.35f);
        if (!nL && !nD && fx < 0.4f && fz < 0.4f) soft *= Mathf.Clamp01((fx + fz) * 1.4f);
        if (!nR && !nD && fx > 0.6f && fz < 0.4f) soft *= Mathf.Clamp01((1f - fx + fz) * 1.4f);
        if (!nL && !nU && fx < 0.4f && fz > 0.6f) soft *= Mathf.Clamp01((fx + 1f - fz) * 1.4f);
        if (!nR && !nU && fx > 0.6f && fz > 0.6f) soft *= Mathf.Clamp01((1f - fx + 1f - fz) * 1.4f);
        return soft;
    }

    /// <summary>d — расстояние от точки до края без травы (доля клетки), along — положение вдоль этого края.</summary>
    private float Tear(float d, float along, int x, int z, int side, float cellK)
    {
        // край режется на 5 зубцов, у каждого своя глубина откуса
        int seg = Mathf.Min(4, Mathf.FloorToInt(along * 5f));
        float bite = Mathf.Min(0.6f, (0.06f + 0.4f * Hash01(x, z, 200 + side * 7, seg)) * cellK);
        if (d < bite) return 0f;            // откушено: пусто
        if (d < bite + 0.12f) return 0.35f; // рваная бахрома: редко
        return 1f;
    }

    /// <summary>Допуск клетки. Зависит только от клетки (x, z), не от точки внутри неё, поэтому кэшируется на время запечки.</summary>
    private bool AcceptCell(int x, int z)
    {
        if (_cActive)
        {
            int ix = x - _cX0, iz = z - _cZ0;
            if ((uint)ix < (uint)_cDim && (uint)iz < (uint)_cDim)
            {
                int i = iz * _cDim + ix;
                byte v = _cAccept[i];
                if (v == 0)
                {
                    v = AcceptCellRaw(x, z) ? (byte)2 : (byte)1;
                    _cAccept[i] = v;
                }
                return v == 2;
            }
        }
        return AcceptCellRaw(x, z);
    }

    private bool AcceptCellRaw(int x, int z)
    {
        float h = CellHeight(x, z);
        if (skipWater && h <= waterLevel) return false;

        if (_stream && _ground != null)
        {
            if (skipRoads && _ground.IsRoad(x, z)) return false;
        }
        else if (mapGrid != null && mapGrid.IsReady)
        {
            if (skipRoads && mapGrid.HasFlag(x, z, MapGrid.OccupancyFlags.Road))
                return false;
        }

        var zone = ResolveZone(x, z);
        float dens = GrassDensity(zone);
        if (dens <= 0.0001f) return false;
        if (Hash01(x, z, 71, 19) > dens * cellKeep) return false;
        return true;
    }

    /// <summary>
    /// Высота земли под точкой. Поток: поверхность клетки плоская (все 4 угла одной высоты), поэтому берём один Raycast
    /// в центре клетки на всю клетку (он видит меш чанка уже после CleanSmallTerraces — как и раньше, но не на каждую точку).
    /// Не поток (старая карта): как раньше, Raycast на точку.
    /// </summary>
    private float CellGroundY(int x, int z, float px, float pz)
    {
        if (!_stream) return GroundY(px, pz);
        if (_cActive)
        {
            int ix = x - _cX0, iz = z - _cZ0;
            if ((uint)ix < (uint)_cDim && (uint)iz < (uint)_cDim)
            {
                int i = iz * _cDim + ix;
                float g = _cGround[i];
                if (float.IsNaN(g))
                {
                    g = CellSurfaceY(x, z);
                    _cGround[i] = g;
                }
                return g;
            }
        }
        return CellSurfaceY(x, z);
    }

    private float CellSurfaceY(int x, int z)
    {
        if (useRaycastHeight)
        {
            var origin = new Vector3(_origin.x + (x + 0.5f) * _ts, 800f, _origin.z + (z + 0.5f) * _ts);
            _jRays++;
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1600f, TerrainMask()))
                return hit.point.y;
        }
        return CellHeight(x, z);
    }

    float GroundY(float wx, float wz)
    {
        var origin = new Vector3(wx, 800f, wz);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1600f, TerrainMask()))
            return hit.point.y;
        return CellHeight(Mathf.FloorToInt(wx / _ts), Mathf.FloorToInt(wz / _ts));
    }

    int TerrainMask()
    {
        if (_terrainMask != 0) return _terrainMask;
        int m = LayerMask.GetMask("Terrain");
        _terrainMask = m != 0 ? m : ~0;
        return _terrainMask;
    }


    float CellHeight(int x, int z)
    {
        if (_stream && _ground != null) return _ground.Height(x, z);
        if (heightSource == null) return 0f;
        if (!_stream)
        {
            x = Mathf.Clamp(x, 0, Mathf.Max(0, _w - 1));
            z = Mathf.Clamp(z, 0, Mathf.Max(0, _d - 1));
        }
        return heightSource.GetHeight(x, z);
    }

    /// <summary>Открытость клетки: зона из слота Forest, пятна, мало под деревом. Зависит только от клетки — кэшируется на время запечки.</summary>
    float CellOpen(int x, int z)
    {
        if (_cActive)
        {
            int ix = x - _cX0, iz = z - _cZ0;
            if ((uint)ix < (uint)_cDim && (uint)iz < (uint)_cDim)
            {
                int i = iz * _cDim + ix;
                float v = _cOpen[i];
                if (float.IsNaN(v))
                {
                    v = CellOpenRaw(x, z);
                    _cOpen[i] = v;
                }
                return v;
            }
        }
        return CellOpenRaw(x, z);
    }

    float CellOpenRaw(int x, int z)
    {
        float patch = Mathf.PerlinNoise(
            (x + patchOffset.x) * patchNoiseScale,
            (z + patchOffset.y) * patchNoiseScale);
        float open = Mathf.Lerp(0.7f, 1.15f, patch);
        if (CellHasTree(x, z)) open *= underTreeMult;
        return Mathf.Clamp01(open);
    }

    bool CellHasTree(int x, int z)
    {
        if (mapGrid == null || !mapGrid.IsReady) return false;
        int lx = x, lz = z;
        if (mapGrid.Streaming)
        {
            lx = x - mapGrid.StreamOriginX;
            lz = z - mapGrid.StreamOriginZ;
        }
        return mapGrid.HasFlag(lx, lz, MapGrid.OccupancyFlags.Tree);
    }

    private float GrassDensity(NaturePlacement.Zone zone)
    {
        if (useForestSlots && naturePlacement != null && naturePlacement.forest != null)
            return naturePlacement.forest.DensityFor(zone, NaturePlacement.LayerKind.Grass);
        switch (zone)
        {
            case NaturePlacement.Zone.Grove: return growInGrove ? densityGrove : 0f;
            case NaturePlacement.Zone.Forest: return growInForest ? densityForest : 0f;
            case NaturePlacement.Zone.Thicket: return growInThicket ? densityThicket : 0f;
            case NaturePlacement.Zone.DarkForest:
                return growInThicket || growInForest ? Mathf.Lerp(densityThicket, densityForest, 0.5f) : 0f;
            case NaturePlacement.Zone.Clearing: return growInClearing ? densityGrove : 0f;
            case NaturePlacement.Zone.ForestBorder:
                return naturePlacement != null && naturePlacement.forest != null
                    ? naturePlacement.forest.DensityFor(zone, NaturePlacement.LayerKind.Grass)
                    : densityForest * 0.6f;
            default: return 0f;
        }
    }

    private NaturePlacement.Zone ResolveZone(int x, int z)
    {
        if (_stream && _ground != null) return _ground.ZoneAt(x, z);
        if (naturePlacement == null) naturePlacement = GetComponent<NaturePlacement>();
        if (naturePlacement != null) return naturePlacement.GetZone(x, z);
        return NaturePlacement.Zone.Forest;
    }

    private static Color Oc(float o)
    {
        o = Mathf.Clamp01(o);
        return new Color(o, o, o, 1f);
    }

    private static float Hlerp(float h00, float h10, float h01, float h11, float u, float v)
    {
        float a = Mathf.Lerp(h00, h10, u);
        float b = Mathf.Lerp(h01, h11, u);
        return Mathf.Lerp(a, b, v);
    }

    private static float Hash01(int x, int z, int a, int b)
    {
        uint h = (uint)(x * 374761393 + z * 668265263 + a * 1274126177 + b);
        h = (h ^ (h >> 13)) * 1274126177u;
        return (h ^ (h >> 16)) * (1f / 4294967295f);
    }

    private void EnsureRoot()
    {
        var existing = transform.Find("GrassFields");
        if (existing != null)
            _root = existing;
        else
        {
            var go = new GameObject("GrassFields");
            go.transform.SetParent(transform, false);
            _root = go.transform;
        }
        _root.localPosition = Vector3.zero;
        _root.localRotation = Quaternion.identity;
        _root.localScale = Vector3.one;
    }

    private Vector3 ToMesh(float x, float y, float z)
    {
        Vector3 world = WorldOf(x, y, z);
        // _worldToRoot считается раз за шаг запекания (то же, что _root.InverseTransformPoint, но без вызова в движок на каждую вершину)
        return _worldToRoot.MultiplyPoint3x4(world);
    }
}
