using UnityEngine;

/// <summary>
/// Отсечение следов по зоне игрока: обрабатываем только существ в текущем гексе игрока
/// и соседних. Остальных игнорируем (не копим путь, не спавним, волк не сканирует).
///
/// Режим Hex (основной): если на сцене есть LocationStream — тот же axial pointy-top гекс,
///   что LocationStream.WorldToHex (размер = LocationStream.hexSize). Зона = гекс игрока
///   + 6 соседей (axial-дистанция ≤ hexRadius, по умолчанию 1).
/// Режим Grid (fallback): LocationStream нет, MapGrid готов — клетка MapGrid (cx, cz),
///   соседи по Чебышёву ≤ gridRadius (по умолчанию 1: сама клетка + 8 соседей).
/// Fail-safe: нет игрока или нет ни гекса, ни готового MapGrid — зона пустая, ничего не спавним.
///
/// Состояние игрока кэшируется на кадр — проверка дешёвая для всех TrailSpawner.
/// </summary>
public static class TrackHexCulling
{
    public enum Mode { None, Hex, Grid }

    /// <summary>Радиус зоны в гексах (1 = свой гекс + 6 соседних).</summary>
    public static int hexRadius = 1;

    /// <summary>Радиус зоны в клетках MapGrid для fallback (1 = 3×3).</summary>
    public static int gridRadius = 1;

    /// <summary>Выключить отсечение (отладка). По умолчанию включено.</summary>
    public static bool enabled = true;

    static int _frame = -1;
    static Mode _mode = Mode.None;
    static Transform _player;
    static LocationStream _stream;
    static MapGrid _grid;
    static float _nextSearch;
    static int _pq, _pr;   // гекс игрока
    static int _pcx, _pcz; // клетка игрока

    public static Mode CurrentMode { get { Refresh(); return _mode; } }
    public static Transform Player { get { Refresh(); return _player; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        _frame = -1;
        _mode = Mode.None;
        _player = null;
        _stream = null;
        _grid = null;
        _nextSearch = 0f;
    }

    /// <summary>Гекс / клетка игрока для отладки.</summary>
    public static bool TryGetPlayerZone(out Mode mode, out int a, out int b)
    {
        Refresh();
        mode = _mode;
        a = _mode == Mode.Hex ? _pq : _pcx;
        b = _mode == Mode.Hex ? _pr : _pcz;
        return _mode != Mode.None;
    }

    /// <summary>Точка в зоне игрока (его гекс + соседи)?</summary>
    public static bool IsInActiveArea(Vector3 world)
    {
        if (!enabled) return true;
        Refresh();
        switch (_mode)
        {
            case Mode.Hex:
            {
                WorldToHex(world, _stream.hexSize, out int q, out int r);
                return HexDistance(q, r, _pq, _pr) <= Mathf.Max(0, hexRadius);
            }
            case Mode.Grid:
            {
                _grid.WorldToCell(world, out int cx, out int cz);
                int dx = Mathf.Abs(cx - _pcx);
                int dz = Mathf.Abs(cz - _pcz);
                return Mathf.Max(dx, dz) <= Mathf.Max(0, gridRadius);
            }
            default:
                return false; // fail-safe: не следим за всей картой
        }
    }

    /// <summary>Гекс точки (если режим Hex доступен).</summary>
    public static bool TryWorldToHex(Vector3 world, out int q, out int r)
    {
        Refresh();
        q = r = 0;
        if (_stream == null || _stream.hexSize <= 1f) return false;
        WorldToHex(world, _stream.hexSize, out q, out r);
        return true;
    }

    static void Refresh()
    {
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;

        ResolveRefs();

        _mode = Mode.None;
        if (_player == null) return;
        Vector3 p = _player.position;

        if (_stream != null && _stream.isActiveAndEnabled && _stream.hexSize > 1f)
        {
            WorldToHex(p, _stream.hexSize, out _pq, out _pr);
            _mode = Mode.Hex;
            return;
        }

        if (_grid != null && _grid.IsReady)
        {
            _grid.WorldToCell(p, out _pcx, out _pcz);
            _mode = Mode.Grid;
        }
    }

    static void ResolveRefs()
    {
        bool missing = _player == null || _stream == null || _grid == null || !_grid.IsReady;
        if (!missing) return;
        if (Time.unscaledTime < _nextSearch) return;
        _nextSearch = Time.unscaledTime + 0.5f;

        if (_player == null)
        {
            _player = PlayerRegistry.ResolvePrimary();
            if (_player == null)
            {
                var pm = Object.FindObjectOfType<PlayerMovement3D>();
                if (pm != null) _player = pm.transform;
            }
        }
        if (_stream == null)
            _stream = Object.FindObjectOfType<LocationStream>();
        if (_grid == null || !_grid.IsReady)
        {
            var g = Object.FindObjectOfType<MapGrid>();
            if (g != null) _grid = g;
        }
    }

    // Та же формула, что LocationStream.WorldToHex (axial, pointy-top, origin = 0)
    public static void WorldToHex(Vector3 world, float hexSize, out int q, out int r)
    {
        float fq = (Mathf.Sqrt(3f) / 3f * world.x - 1f / 3f * world.z) / hexSize;
        float fr = (2f / 3f * world.z) / hexSize;
        HexRound(fq, fr, out q, out r);
    }

    static void HexRound(float q, float r, out int outQ, out int outR)
    {
        float s = -q - r;
        int rq = Mathf.RoundToInt(q);
        int rr = Mathf.RoundToInt(r);
        int rs = Mathf.RoundToInt(s);
        float qDiff = Mathf.Abs(rq - q);
        float rDiff = Mathf.Abs(rr - r);
        float sDiff = Mathf.Abs(rs - s);
        if (qDiff > rDiff && qDiff > sDiff) rq = -rr - rs;
        else if (rDiff > sDiff) rr = -rq - rs;
        outQ = rq;
        outR = rr;
    }

    /// <summary>Axial-дистанция; 1 = один из 6 соседей (dq/dr как LocationStream.HexNeighbor).</summary>
    public static int HexDistance(int q0, int r0, int q1, int r1)
    {
        int dq = q0 - q1;
        int dr = r0 - r1;
        int ds = -dq - dr;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(ds)) / 2;
    }
}
