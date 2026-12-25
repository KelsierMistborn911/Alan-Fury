using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Охотничьи тропы Воющей пущи и выход охотников по ним.
///
/// Тропа НЕ фиксированная: на каждый выход охотника строится новая.
///   1. Старт — ключевая точка: стык троп у границы пущи (узел WolfTrailNetwork, где граница между
///      внешними гексами (Border) встречается с внешним краем семёрки (OuterRing)). Таких точек 6.
///   2. Из ключевой точки тропа заходит в гекс снаружи пущи, который касается этой точки,
///      и дальше идёт через соседние гексы насквозь (центр гекса → середина общего ребра → центр
///      следующего), уходя от пущи. Шаг «вбок» вдоль границы пущи запрещён, два шага вбок подряд — тоже.
///   3. Сид тропы = сид региона (RegionLayout.Seed) + номер выхода (+ seedSalt) → при той же
///      последовательности выходов тропы повторяются, но каждый выход — своя тропа.
///
/// Охотник (WerewolfPackManager.Occupation.Hunter, WolfDuty спрашивает TryGetGoal):
///   идёт к ближайшей ключевой точке → по тропе наружу до последнего гекса → стоит restAtFarEnd с →
///   той же тропой обратно до ключевой точки → отдыхает restAtHome с → новый выход, новая тропа.
///
/// Патрульные тропы (WerewolfPackManager.PatrolPoint, WolfTrailNetwork) не меняются — только чтение.
/// Создаётся сам при загрузке сцены с LocationStream. Для гизмо в режиме редактирования —
/// меню Alan Fury → Охотничьи тропы → Добавить в сцену.
/// </summary>
public class HunterTrailNetwork : MonoBehaviour
{
    public enum PointKind { Key, HexCenter, EdgeCrossing, Path }

    public sealed class HunterTrail
    {
        public int id;
        public int seed;
        public int keyIndex;
        public Vector3 start;
        public readonly List<Vector2Int> hexes = new List<Vector2Int>();
        public readonly List<Vector3> points = new List<Vector3>();
        public readonly List<PointKind> kinds = new List<PointKind>();
        public float length;
        public Transform owner;
        public float endedAt = -1f;
    }

    sealed class Outing
    {
        public HunterTrail trail;
        public int index;        // точка, к которой охотник идёт сейчас
        public bool returning;   // false — наружу, true — обратно
        public float restUntil;
    }

    /// <summary>Глобальный выключатель гизмо (меню Alan Fury → Охотничьи тропы → Показывать гизмо).</summary>
    public static bool GizmosEnabled = true;
    /// <summary>Создавать автоматически при загрузке сцены с LocationStream.</summary>
    public static bool AutoCreate = true;

    public static HunterTrailNetwork Instance { get; private set; }

    [Header("Охотничья тропа")]
    [Tooltip("Минимум гексов снаружи пущи, через которые идёт тропа.")]
    [Min(1)] public int minHexes = 2;
    [Tooltip("Максимум гексов снаружи пущи.")]
    [Min(1)] public int maxHexes = 4;
    [Tooltip("Шанс шагнуть дальше от пущи, а не вбок (вбок — только не у самой границы и не два раза подряд).")]
    [Range(0f, 1f)] public float outwardBias = 0.7f;
    [Tooltip("Разброс точки в центре гекса (доля размера гекса).")]
    [Range(0f, 0.5f)] public float centerJitter = 0.25f;
    [Tooltip("Разброс места пересечения ребра (доля размера гекса).")]
    [Range(0f, 0.45f)] public float edgeJitter = 0.3f;
    [Tooltip("Шаг промежуточных точек вдоль тропы (м).")]
    public float pointSpacing = 25f;
    [Tooltip("Амплитуда извива поперёк тропы (м).")]
    public float meanderAmplitude = 10f;
    [Tooltip("Доп. соль сида (0 — только сид региона и номер выхода).")]
    public int seedSalt = 0;

    [Header("Выход охотников")]
    [Tooltip("Выключить — охотники ходят по-старому (случайный гекс второго ряда, WerewolfPackManager.HunterPoint).")]
    public bool useForHunters = true;
    [Tooltip("Точка тропы считается пройденной ближе этого (м). Не меньше 6 — так WolfDuty проверяет приход вдали.")]
    public float arriveRadius = 7f;
    [Tooltip("Сколько охотник стоит в дальнем конце тропы перед возвратом (с).")]
    public float restAtFarEnd = 6f;
    [Tooltip("Сколько охотник отдыхает в ключевой точке после возврата (с).")]
    public float restAtHome = 12f;

    [Header("Гизмо")]
    public bool drawGizmos = true;
    [Tooltip("Вне Play: показывать пример тропы из каждой ключевой точки.")]
    public bool previewInEditMode = true;
    [Tooltip("В Play: показывать пример тропы из каждой ключевой точки, пока нет ни одного выхода.")]
    public bool previewInPlayWhenIdle = true;
    public bool drawHexOutlines = true;
    [Tooltip("Сколько завершённых троп показывать бледно.")]
    [Min(0)] public int historyCount = 6;
    public Color outColor = new Color(1f, 0.45f, 0.05f, 0.95f);
    public Color returnColor = new Color(0.95f, 0.1f, 0.1f, 0.95f);
    public Color keyPointColor = new Color(1f, 0.05f, 0.05f, 1f);
    public Color previewColor = new Color(1f, 0.6f, 0.25f, 0.5f);
    public Color historyColor = new Color(0.7f, 0.35f, 0.2f, 0.35f);

    // ---------- данные ----------
    readonly List<Vector3> _keys = new List<Vector3>(6);
    readonly Dictionary<object, Outing> _outings = new Dictionary<object, Outing>();
    readonly Dictionary<object, float> _homeRest = new Dictionary<object, float>();
    readonly Dictionary<object, Vector3> _homePoint = new Dictionary<object, Vector3>();
    // выходы виртуальных охотников без тела (ключ VirtualId)
    readonly Dictionary<object, Outing> _vOutings = new Dictionary<object, Outing>();
    readonly List<HunterTrail> _history = new List<HunterTrail>();
    readonly List<HunterTrail> _preview = new List<HunterTrail>();
    readonly List<object> _tmp = new List<object>();

    int _cq, _cr;
    float _hexSize = 200f;
    Vector3 _center;
    int _keySeed = int.MinValue, _keyVersion = -1, _previewSalt = int.MinValue;
    bool _keysOk;
    int _outingCounter;
    float _nextPrune;

    LocationStream _stream;
    float _nextStreamFind;

    public IReadOnlyList<Vector3> KeyPoints => _keys;
    public int ActiveCount => _outings.Count;

    static readonly int[] _dq = { 1, 1, 0, -1, -1, 0 };
    static readonly int[] _dr = { 0, -1, -1, 0, 1, 1 };

    // ================= жизненный цикл =================

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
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
        if (FindObjectOfType<HunterTrailNetwork>() != null) return;
        if (FindObjectOfType<LocationStream>() == null) return; // тропы только в мире с гексами
        var go = new GameObject("HunterTrailNetwork");
        go.AddComponent<HunterTrailNetwork>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("HunterTrailNetwork: второй экземпляр на сцене — выключен.");
            enabled = false;
            return;
        }
        Instance = this;
    }

    void OnEnable()
    {
        if (Instance == null) Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Update()
    {
        if (Time.time < _nextPrune) return;
        _nextPrune = Time.time + 1f;
        PruneOutings();
    }

    /// <summary>Охотник перестал быть охотником или пропал — его выход заканчивается (тропа уходит в историю).</summary>
    void PruneOutings()
    {
        var pack = WerewolfPackManager.Instance;
        _tmp.Clear();
        foreach (var kv in _outings)
        {
            if (kv.Key is VirtualId) continue; // выход без тела: снимается, когда тропа закончена не будет — чистим ниже по возрасту
            var t = kv.Key as Transform;
            if (t == null || (pack != null && !pack.IsHunter(t))) _tmp.Add(kv.Key);
        }
        for (int i = 0; i < _tmp.Count; i++)
        {
            var t = _tmp[i];
            if (_outings.TryGetValue(t, out var o)) EndTrail(o.trail);
            _outings.Remove(t);
            _homeRest.Remove(t);
            _homePoint.Remove(t);
        }
        _tmp.Clear();
        foreach (var kv in _homeRest)
        {
            var t = kv.Key as Transform;
            if (t == null || (pack != null && !pack.IsHunter(t))) _tmp.Add(kv.Key);
        }
        for (int i = 0; i < _tmp.Count; i++) { _homeRest.Remove(_tmp[i]); _homePoint.Remove(_tmp[i]); }
    }

    // ================= выход охотника (вызывается из WolfDuty) =================

    /// <summary>
    /// Текущая цель охотника на охотничьей тропе. false — сети нет / выключена: WolfDuty ведёт охотника по-старому.
    /// Вызывать каждый кадр (или при приходе к цели): сам переключает точки, разворачивает на обратный путь,
    /// по возвращении даёт отдых и потом строит новую тропу.
    /// </summary>
    public static bool TryGetGoal(Transform wolf, out Vector3 goal)
    {
        goal = Vector3.zero;
        var net = Instance;
        if (net == null || !net.isActiveAndEnabled || !net.useForHunters || wolf == null) return false;
        return net.GoalFor(wolf, wolf.position, out goal);
    }

    /// <summary>
    /// Виртуальный охотник (режим Virtual: тело выключено, позиция — record.virtualPosition).
    /// Продвигает выход по охотничьей тропе на speed*dt: наружу, пауза на дальнем конце, обратно, отдых.
    /// Ключ выхода — Transform тела (он сохраняется у записи и когда тело выключено), поэтому после
    /// материализации волк продолжает тот же выход. hunterId — запасной стабильный ключ, если тела нет.
    /// false — сети нет или она выключена.
    /// </summary>
    public static bool AdvanceVirtualHunter(int hunterId, Transform body, ref Vector3 virtualPosition, float dt, float speed)
    {
        var net = Instance;
        if (net == null || !net.isActiveAndEnabled || !net.useForHunters) return false;
        object key = body != null ? (object)body : new VirtualId(hunterId);
        Vector3 pos = virtualPosition;
        if (!net.GoalFor(key, pos, out var goal)) return false;
        Vector3 to = goal - pos;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist > 0.05f)
        {
            float step = Mathf.Min(dist, Mathf.Max(0f, speed) * Mathf.Max(0f, dt));
            pos += to / dist * step;
        }
        virtualPosition = pos;
        return true;
    }

    sealed class VirtualId : System.IEquatable<VirtualId>
    {
        public readonly int id;
        public VirtualId(int id) { this.id = id; }
        public bool Equals(VirtualId o) => o != null && o.id == id;
        public override bool Equals(object o) => Equals(o as VirtualId);
        public override int GetHashCode() => id;
    }

    /// <summary>Ближайшая точка активной или недавно завершённой охотничьей тропы (для осмотра игроком).</summary>
    public struct HunterTrailSample
    {
        public Vector3 point;
        /// <summary>Направление вдоль тропы наружу (XZ, единичное).</summary>
        public Vector3 direction;
        public float distance;
        public bool active;
        public bool returning;
        /// <summary>Time.time завершения выхода; -1 для активного.</summary>
        public float endedAt;
    }

    public bool TryFindNearestTrail(Vector3 world, float maxDist, out HunterTrailSample sample)
    {
        sample = new HunterTrailSample { distance = float.MaxValue, endedAt = -1f };
        bool found = false;
        foreach (var kv in _outings)
        {
            var o = kv.Value;
            if (o == null || o.trail == null) continue;
            if (ConsiderTrail(o.trail, world, maxDist, true, o.returning, ref sample)) found = true;
        }
        foreach (var kv in _vOutings)
        {
            var o = kv.Value;
            if (o == null || o.trail == null) continue;
            if (ConsiderTrail(o.trail, world, maxDist, true, o.returning, ref sample)) found = true;
        }
        for (int i = 0; i < _history.Count; i++)
            if (ConsiderTrail(_history[i], world, maxDist, false, false, ref sample)) found = true;
        return found;
    }

    static bool ConsiderTrail(HunterTrail t, Vector3 world, float maxDist, bool active, bool returning, ref HunterTrailSample sample)
    {
        if (t == null || t.points.Count < 2) return false;
        bool better = false;
        for (int i = 0; i < t.points.Count - 1; i++)
        {
            Vector3 a = t.points[i], b = t.points[i + 1];
            float abx = b.x - a.x, abz = b.z - a.z;
            float ab2 = abx * abx + abz * abz;
            float u = ab2 < 0.0001f ? 0f : Mathf.Clamp01(((world.x - a.x) * abx + (world.z - a.z) * abz) / ab2);
            Vector3 q = new Vector3(a.x + abx * u, Mathf.Lerp(a.y, b.y, u), a.z + abz * u);
            float d = FlatDist(world, q);
            if (d > maxDist || d >= sample.distance) continue;
            Vector3 dir = new Vector3(abx, 0f, abz);
            if (dir.sqrMagnitude > 0.0001f) dir.Normalize(); else dir = Vector3.forward;
            sample.point = q;
            sample.direction = dir;
            sample.distance = d;
            sample.active = active;
            sample.returning = returning;
            sample.endedAt = active ? -1f : t.endedAt;
            better = true;
        }
        return better;
    }

    bool GoalFor(object wolf, Vector3 pos, out Vector3 goal)
    {
        goal = Vector3.zero;
        if (wolf == null) return false;
        if (!EnsureKeys()) return false;

        // отдых в ключевой точке после возврата
        if (_homeRest.TryGetValue(wolf, out float until))
        {
            if (Time.time < until)
            {
                goal = _homePoint.TryGetValue(wolf, out var hp) ? hp : pos;
                goal.y = pos.y;
                return true;
            }
            _homeRest.Remove(wolf);
            _homePoint.Remove(wolf);
        }

        if (!_outings.TryGetValue(wolf, out var o) || o.trail == null)
        {
            o = StartOuting(wolf, pos);
            if (o == null) return false;
            _outings[wolf] = o;
        }

        var pts = o.trail.points;
        if (Time.time >= o.restUntil && FlatDist(pos, pts[o.index]) <= Mathf.Max(1f, arriveRadius))
        {
            if (!o.returning)
            {
                if (o.index < pts.Count - 1) o.index++;
                else
                {
                    // дальний конец: постоять, потом обратно той же тропой
                    o.returning = true;
                    o.restUntil = Time.time + Mathf.Max(0f, restAtFarEnd);
                }
            }
            else
            {
                if (o.index > 0) o.index--;
                else
                {
                    // вернулся в ключевую точку — выход окончен
                    Vector3 home = pts[0];
                    EndTrail(o.trail);
                    _outings.Remove(wolf);
                    _homeRest[wolf] = Time.time + Mathf.Max(0f, restAtHome);
                    _homePoint[wolf] = home;
                    goal = home;
                    goal.y = pos.y;
                    return true;
                }
            }
        }

        goal = pts[o.index];
        goal.y = pos.y;
        return true;
    }

    Outing StartOuting(object wolf, Vector3 from)
    {
        if (_keys.Count == 0) return null;
        int seed;
        unchecked { seed = RegionLayout.Seed * 486187739 + (++_outingCounter) * 92821 + seedSalt * 7919 + 0x4B17; }

        // ближайшая ключевая точка (иногда вторая по близости — чтобы выходы не были все из одной)
        var rnd = new System.Random(seed);
        int best = 0, second = -1;
        float bd = float.MaxValue, sd = float.MaxValue;
        for (int i = 0; i < _keys.Count; i++)
        {
            float d = FlatDist(from, _keys[i]);
            if (d < bd) { sd = bd; second = best; bd = d; best = i; }
            else if (d < sd) { sd = d; second = i; }
        }
        int key = (second >= 0 && second != best && rnd.NextDouble() < 0.3) ? second : best;

        var trail = BuildTrail(key, seed, _outingCounter);
        if (trail == null || trail.points.Count < 2) return null;
        trail.owner = wolf as Transform;
        return new Outing { trail = trail, index = 0, returning = false, restUntil = 0f };
    }

    void EndTrail(HunterTrail t)
    {
        if (t == null) return;
        t.endedAt = Application.isPlaying ? Time.time : 0f;
        _history.Add(t);
        while (_history.Count > Mathf.Max(0, historyCount)) _history.RemoveAt(0);
    }

    // ================= ключевые точки =================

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

    WolfTrailNetwork Wolves()
    {
        var w = WolfTrailNetwork.Instance;
        if (w == null) w = FindObjectOfType<WolfTrailNetwork>();
        return w;
    }

    /// <summary>Собрать ключевые точки (стыки троп у границы). Перестраивает, если сеть волчьих троп изменилась.</summary>
    public bool EnsureKeys()
    {
        var net = Wolves();
        if (net != null && net.EnsureBuilt())
        {
            if (_keysOk && _keyVersion == net.Version && _keySeed == RegionLayout.Seed) return true;
            _keyVersion = net.Version;
            _keySeed = RegionLayout.Seed;
            _center = net.Center;
            _hexSize = net.HexSize;
            _cq = net.CenterHex.x;
            _cr = net.CenterHex.y;
            _keys.Clear();

            var border = new HashSet<int>();
            var outer = new HashSet<int>();
            var segs = net.Segments;
            for (int s = 0; s < segs.Count; s++)
            {
                var seg = segs[s];
                if (seg.points == null || seg.points.Length < 2) continue;
                int a = seg.points[0], b = seg.points[seg.points.Length - 1];
                if (seg.kind == WolfTrailNetwork.SegmentKind.Border) { border.Add(a); border.Add(b); }
                else if (seg.kind == WolfTrailNetwork.SegmentKind.OuterRing) { outer.Add(a); outer.Add(b); }
            }
            var nodes = net.Nodes;
            for (int k = 0; k < nodes.Count; k++)
            {
                int i = nodes[k];
                if (border.Contains(i) && outer.Contains(i)) _keys.Add(net.PointPos(i));
            }
            // часть сети выключена — берём концы границ у края семёрки
            if (_keys.Count == 0)
                for (int k = 0; k < nodes.Count; k++)
                {
                    int i = nodes[k];
                    if (border.Contains(i) && FlatDist(net.PointPos(i), _center) > _hexSize * 1.5f)
                        _keys.Add(net.PointPos(i));
                }
            if (_keys.Count == 0) FallbackKeys(false);
            _keysOk = _keys.Count > 0;
            return _keysOk;
        }

        // Нет WolfTrailNetwork — те же 6 точек формулой (углы центрального гекса ×2 от центра).
        if (RegionLayout.Seed == 0)
        {
            var stream = Stream;
            if (!Application.isPlaying && previewInEditMode && stream != null)
                RegionLayout.Build(stream.seed);
            if (RegionLayout.Seed == 0) return false;
        }
        if (_keysOk && _keyVersion == -2 && _keySeed == RegionLayout.Seed) return true;
        _keyVersion = -2;
        _keySeed = RegionLayout.Seed;
        FallbackKeys(true);
        _keysOk = _keys.Count > 0;
        return _keysOk;
    }

    void FallbackKeys(bool resolveCenter)
    {
        if (resolveCenter)
        {
            int hq = RegionLayout.Howling.x, hr = RegionLayout.Howling.y;
            if (hq == 0 && hr == 0) { hq = RegionHexMap.HowlingQ; hr = RegionHexMap.HowlingR; }
            var c = RegionLayout.CenterSmall(hq, hr);
            _cq = c.x; _cr = c.y;
            var stream = Stream;
            _hexSize = stream != null && stream.hexSize > 10f ? stream.hexSize
                     : HexSpawnRequest.HexWorldSize > 10f ? HexSpawnRequest.HexWorldSize : 200f;
            _center = WolfTrailNetwork.HexToWorld(_cq, _cr, _hexSize);
        }
        _keys.Clear();
        for (int i = 0; i < 6; i++)
        {
            var p = _center + Dir(30f + 60f * i) * (_hexSize * 2f);
            p.y = GroundY(p);
            _keys.Add(p);
        }
    }

    // ================= построение тропы =================

    static int HexDist(int q0, int r0, int q1, int r1)
    {
        int dq = q1 - q0, dr = r1 - r0;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
    }

    int DistFromPushcha(Vector2Int h) => HexDist(_cq, _cr, h.x, h.y);

    Vector3 HexCenter(Vector2Int h) => WolfTrailNetwork.HexToWorld(h.x, h.y, _hexSize);

    static Vector3 Dir(float deg)
    {
        float a = deg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Гекс за краем карты региона — туда тропа не идёт.</summary>
    static bool Blocked(Vector2Int h)
    {
        if (RegionLayout.Seed == 0) return false;
        var s = RegionLayout.SuperOf(h.x, h.y);
        return RegionLayout.IsEdgeHex(s.x, s.y);
    }

    float GroundY(Vector3 p)
    {
        var stream = Stream;
        if (stream == null) return 0f;
        if (Application.isPlaying) return stream.HeightAtWorld(p.x, p.z);
        return stream.transform.position.y + stream.forestBase;
    }

    /// <summary>Тропа из ключевой точки keyIndex через соседние гексы наружу. Детерминирована от seed.</summary>
    public HunterTrail BuildTrail(int keyIndex, int seed, int id)
    {
        if (keyIndex < 0 || keyIndex >= _keys.Count || _hexSize < 1f) return null;
        var rnd = new System.Random(seed);
        Vector3 key = _keys[keyIndex];

        // 1) первый гекс — снаружи пущи (кольцо 2), касается ключевой точки
        var first = new Vector2Int(int.MinValue, 0);
        float fd = float.MaxValue;
        for (int dq = -2; dq <= 2; dq++)
            for (int dr = -2; dr <= 2; dr++)
            {
                var h = new Vector2Int(_cq + dq, _cr + dr);
                if (DistFromPushcha(h) != 2) continue;
                float d = FlatDist(HexCenter(h), key);
                if (d < fd) { fd = d; first = h; }
            }
        if (first.x == int.MinValue || fd > _hexSize * 1.3f) return null;

        var trail = new HunterTrail { id = id, seed = seed, keyIndex = keyIndex, start = key };
        trail.hexes.Add(first);
        var visited = new HashSet<Vector2Int> { first };

        // 2) шаги в соседние гексы: дальше от пущи, иногда вбок (не у границы пущи и не два раза подряд)
        int lo = Mathf.Max(1, Mathf.Min(minHexes, maxHexes));
        int hi = Mathf.Max(lo, maxHexes);
        int want = rnd.Next(lo, hi + 1);
        var cur = first;
        bool lastSide = false;
        var outward = new List<Vector2Int>(3);
        var side = new List<Vector2Int>(2);
        while (trail.hexes.Count < want)
        {
            outward.Clear(); side.Clear();
            int dc = DistFromPushcha(cur);
            for (int d = 0; d < 6; d++)
            {
                var n = new Vector2Int(cur.x + _dq[d], cur.y + _dr[d]);
                if (visited.Contains(n) || Blocked(n)) continue;
                int dn = DistFromPushcha(n);
                if (dn == dc + 1) outward.Add(n);
                else if (dn == dc && dc >= 3 && !lastSide) side.Add(n);
            }
            Vector2Int next;
            bool goSide;
            if (outward.Count > 0 && (side.Count == 0 || rnd.NextDouble() < outwardBias))
            { next = outward[rnd.Next(outward.Count)]; goSide = false; }
            else if (side.Count > 0)
            { next = side[rnd.Next(side.Count)]; goSide = true; }
            else break;
            trail.hexes.Add(next);
            visited.Add(next);
            cur = next;
            lastSide = goSide;
        }

        // 3) опорные точки: ключевая → центр гекса → середина общего ребра → центр следующего …
        var anchors = new List<Vector3>(trail.hexes.Count * 2 + 1);
        var anchorKinds = new List<PointKind>(trail.hexes.Count * 2 + 1);
        anchors.Add(key); anchorKinds.Add(PointKind.Key);
        for (int i = 0; i < trail.hexes.Count; i++)
        {
            if (i > 0)
            {
                Vector3 a = HexCenter(trail.hexes[i - 1]), b = HexCenter(trail.hexes[i]);
                Vector3 mid = (a + b) * 0.5f;
                Vector3 along = b - a; along.y = 0f; along.Normalize();
                Vector3 edgeDir = new Vector3(-along.z, 0f, along.x); // вдоль ребра
                float j = ((float)rnd.NextDouble() * 2f - 1f) * edgeJitter * _hexSize;
                anchors.Add(mid + edgeDir * j); anchorKinds.Add(PointKind.EdgeCrossing);
            }
            Vector3 c = HexCenter(trail.hexes[i]);
            float ang = (float)rnd.NextDouble() * Mathf.PI * 2f;
            float rad = Mathf.Sqrt((float)rnd.NextDouble()) * centerJitter * _hexSize;
            c += new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * rad;
            anchors.Add(c); anchorKinds.Add(PointKind.HexCenter);
        }

        // 4) промежуточные точки с извивом (у опорных точек извив гаснет)
        float spacing = Mathf.Max(5f, pointSpacing);
        float ph = (float)rnd.NextDouble() * Mathf.PI * 2f;
        float wl = 60f + 40f * (float)rnd.NextDouble();
        trail.points.Add(Flat(anchors[0])); trail.kinds.Add(anchorKinds[0]);
        float total = 0f;
        for (int s = 0; s < anchors.Count - 1; s++)
        {
            Vector3 a = Flat(anchors[s]), b = Flat(anchors[s + 1]);
            Vector3 ab = b - a;
            float len = ab.magnitude;
            if (len < 0.5f) continue;
            Vector3 fwd = ab / len;
            Vector3 sideV = new Vector3(-fwd.z, 0f, fwd.x);
            int n = Mathf.Max(1, Mathf.RoundToInt(len / spacing));
            for (int k = 1; k < n; k++)
            {
                float along = len * k / n;
                float taper = Mathf.Sin(Mathf.PI * k / n);
                float off = Mathf.Sin((total + along) / wl * Mathf.PI * 2f + ph) * meanderAmplitude * taper;
                trail.points.Add(a + fwd * along + sideV * off);
                trail.kinds.Add(PointKind.Path);
            }
            trail.points.Add(b); trail.kinds.Add(anchorKinds[s + 1]);
            total += len;
        }
        for (int i = 0; i < trail.points.Count; i++)
        {
            var p = trail.points[i];
            p.y = GroundY(p);
            trail.points[i] = p;
        }
        trail.length = total;
        return trail;
    }

    static Vector3 Flat(Vector3 p) { p.y = 0f; return p; }

    /// <summary>Перестроить ключевые точки и примеры для гизмо (после смены параметров).</summary>
    public void Rebuild()
    {
        _keysOk = false;
        _keyVersion = -1;
        _previewSalt = int.MinValue;
        _preview.Clear();
        EnsureKeys();
    }

    // ================= гизмо =================

    void EnsurePreview()
    {
        int salt;
        unchecked { salt = RegionLayout.Seed * 31 + seedSalt * 17 + minHexes * 7 + maxHexes * 3 + _keys.Count + _keyVersion * 131; }
        if (_preview.Count > 0 && salt == _previewSalt) return;
        _previewSalt = salt;
        _preview.Clear();
        for (int k = 0; k < _keys.Count; k++)
        {
            int seed;
            unchecked { seed = RegionLayout.Seed * 486187739 + (k + 1) * 92821 + seedSalt * 7919 + 0x0E1D; }
            var t = BuildTrail(k, seed, -(k + 1));
            if (t != null) _preview.Add(t);
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !GizmosEnabled) return;
        if (!Application.isPlaying && !previewInEditMode) return;
        if (!EnsureKeys()) return;

        Vector3 up = Vector3.up * 0.6f;

        // ключевые точки — красные шары с кольцом
        for (int i = 0; i < _keys.Count; i++)
        {
            Gizmos.color = keyPointColor;
            Gizmos.DrawSphere(_keys[i] + up, 2.5f);
            Gizmos.DrawWireSphere(_keys[i] + up, 5f);
        }

        bool showPreview = !Application.isPlaying || (previewInPlayWhenIdle && _outings.Count == 0);
        if (showPreview)
        {
            EnsurePreview();
            for (int i = 0; i < _preview.Count; i++) DrawTrail(_preview[i], previewColor, up, false);
        }

        if (Application.isPlaying)
        {
            for (int i = 0; i < _history.Count; i++) DrawTrail(_history[i], historyColor, up, false);
            foreach (var kv in _outings)
            {
                var o = kv.Value;
                if (o == null || o.trail == null) continue;
                var col = o.returning ? returnColor : outColor;
                DrawTrail(o.trail, col, up, true);
                var kt = kv.Key as Transform;
                if (kt != null)
                {
                    // охотник → его текущая точка
                    Gizmos.color = col;
                    Vector3 w = kt.position + Vector3.up * 1.5f;
                    Gizmos.DrawLine(w, o.trail.points[o.index] + up);
                    Gizmos.DrawWireCube(w, Vector3.one * 2f);
                }
            }
        }
    }

    void DrawTrail(HunterTrail t, Color col, Vector3 up, bool active)
    {
        if (t == null || t.points.Count < 2) return;

        if (drawHexOutlines)
        {
            var hc = col; hc.a *= 0.25f;
            Gizmos.color = hc;
            for (int h = 0; h < t.hexes.Count; h++)
            {
                Vector3 c = HexCenter(t.hexes[h]);
                c.y = t.start.y + 0.3f;
                for (int k = 0; k < 6; k++)
                    Gizmos.DrawLine(c + Dir(30f + 60f * k) * _hexSize, c + Dir(30f + 60f * (k + 1)) * _hexSize);
            }
        }

        for (int i = 0; i < t.points.Count - 1; i++)
        {
            Gizmos.color = col;
            Gizmos.DrawLine(t.points[i] + up, t.points[i + 1] + up);
            if (active)
            {
                // двойная линия — активная тропа заметнее
                Gizmos.DrawLine(t.points[i] + up * 2f, t.points[i + 1] + up * 2f);
            }
        }
        for (int i = 1; i < t.points.Count; i++)
        {
            Gizmos.color = col;
            switch (t.kinds[i])
            {
                case PointKind.HexCenter: Gizmos.DrawSphere(t.points[i] + up, 1.6f); break;
                case PointKind.EdgeCrossing: Gizmos.DrawCube(t.points[i] + up, Vector3.one * 2.2f); break;
                default: Gizmos.DrawSphere(t.points[i] + up, 0.6f); break;
            }
        }
        // дальний конец тропы
        Gizmos.color = col;
        Gizmos.DrawWireSphere(t.points[t.points.Count - 1] + up, 4f);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (!drawGizmos || !GizmosEnabled || !_keysOk) return;
        var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel);
        style.normal.textColor = new Color(1f, 0.6f, 0.3f);
        for (int i = 0; i < _keys.Count; i++)
            UnityEditor.Handles.Label(_keys[i] + Vector3.up * 6f, "Ключ. точка " + (i + 1), style);
        if (Application.isPlaying)
            foreach (var kv in _outings)
            {
                var o = kv.Value;
                if (o == null || o.trail == null) continue;
                var p = o.trail.points[o.trail.points.Count - 1];
                var kt = kv.Key as Transform;
                string who = kt != null ? kt.name : "виртуальный";
                UnityEditor.Handles.Label(p + Vector3.up * 6f,
                    $"Охотник {who}: {(o.returning ? "обратно" : "наружу")}, {o.trail.hexes.Count} гекс., {o.trail.length:0} м", style);
            }
        else
            for (int i = 0; i < _preview.Count; i++)
            {
                var t = _preview[i];
                var p = t.points[t.points.Count - 1];
                UnityEditor.Handles.Label(p + Vector3.up * 6f, $"Пример: {t.hexes.Count} гекс., {t.length:0} м", style);
            }
    }

    void OnValidate()
    {
        _keysOk = false;
        _keyVersion = -1;
        _previewSalt = int.MinValue;
        _preview.Clear();
    }
#endif
}
