using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Игровая сторона звериных троп (WolfTrailNetwork) — по образцу следов TrackMark / TrackChainVisual:
/// контрольные точки тропы видны мягкими пятнами (следы когтей, клочья чёрной шерсти),
/// раскрытые точки соединяются мягкой линией (TrackSoft, Catmull-Rom).
///
/// • Рядом (noticeRadius) видны только «заметные» точки; «слабые» (WolfTrailNetwork.faintShare) — только раскрытые.
/// • [E] «Читать след» у видимой точки (interactRadius): текст «Звериная тропа / Следы когтей / Чёрная жёсткая шерсть»,
///   + «Следу больше дня», если в этой сессии ни один волк не проходил этот участок (±freeRevealDistance).
///   Раскрывает тропу в обе стороны (и через развилки) на freeRevealDistance; проверка (trackingSkill)
///   при успехе раскрывает дальше — до checkRevealDistance. Результат проверки точки запоминается.
/// • Если игрок на тропе, но видимой точки рядом нет (след потерян) — [E] «Искать след»:
///   без анимации, на месте, полоска прогресса searchSeconds (как в Project Zomboid). Сдвинулся — поиск прерван.
///   В конце — проверка: успех раскрывает тропу вокруг на searchRevealDistance, провал — «След не найден».
/// Логику волков не трогает. Создаётся вместе с WolfTrailNetwork.
/// Конфликт клавиш как у TrackMark: WitchLight.castKey тоже E — при тестах можно поставить interactKey = F
/// (но F — парирование в CombatController3D).
/// </summary>
public class WolfTrailReader : MonoBehaviour
{
    [Header("Осмотр")]
    public KeyCode interactKey = KeyCode.E;
    [Tooltip("Радиус, в котором видимую точку тропы можно читать (м).")]
    public float interactRadius = 3.5f;
    [Tooltip("Стоя на тропе, читать можно видимую точку не дальше этого (м) — точки идут через ~10 м.")]
    public float onTrailReadRadius = 8f;
    [Tooltip("Без осмотра видны заметные точки ближе этого (м).")]
    public float noticeRadius = 7f;
    [Tooltip("«Искать след» доступно, если игрок не дальше полуширины тропы + столько метров от её оси.")]
    public float searchMargin = 3f;
    [Tooltip("Сколько секунд держится текст осмотра.")]
    public float resultSeconds = 6f;

    [Header("Раскрытие")]
    [Tooltip("Чтение раскрывает тропу в обе стороны на столько метров без проверки.")]
    public float freeRevealDistance = 30f;
    [Tooltip("При успешной проверке — дальше, до столько метров в обе стороны.")]
    public float checkRevealDistance = 90f;
    [Tooltip("Успешный поиск раскрывает вокруг найденной точки (м).")]
    public float searchRevealDistance = 30f;
    [Tooltip("Сколько секунд раскрытые точки и линия остаются видимыми.")]
    public float revealSeconds = 60f;

    [Header("Проверка (заглушка навыка, как TrackMark.inspectSkillStub)")]
    [Range(0f, 1f)] public float trackingSkill = 0.35f;
    [Tooltip("Бонус, если волки проходили участок в этой сессии (свежий след).")]
    [Range(0f, 1f)] public float freshBonus = 0.25f;
    [Tooltip("Бонус к поиску (игрок тратит время).")]
    [Range(0f, 1f)] public float searchBonus = 0.15f;
    [Tooltip("Штраф, если точка «слабая» (корни, твёрдая земля).")]
    [Range(0f, 1f)] public float faintPenalty = 0.1f;

    [Header("Поиск (полоска)")]
    public float searchSeconds = 3f;
    [Tooltip("Сдвиг игрока больше этого (м) прерывает поиск.")]
    public float searchCancelMove = 0.6f;
    [Tooltip("Пауза после неудачного поиска (с).")]
    public float searchCooldown = 1f;

    [Header("Визуал")]
    public float viewRadius = 50f;
    public float fadeStart = 25f;
    public float fadeEnd = 45f;
    public int maxSpots = 120;
    public float spotSize = 1.3f;
    public Color spotColor = new Color(0.45f, 0.45f, 0.5f, 0.75f);   // как волчьи метки TrackFactory
    public Color clawColor = new Color(0.12f, 0.1f, 0.08f, 0.85f);
    public Color furColor = new Color(0.05f, 0.05f, 0.06f, 0.9f);
    public float lineWidth = 0.3f;
    public float lineHeight = 0.15f;
    [Range(1, 12)] public int lineSubdivisions = 5;
    public Color lineColor = new Color(0.82f, 0.7f, 0.38f, 0.6f);    // как TrackChainVisual.lineColor
    [Tooltip("Период пересчёта видимости (с).")]
    public float tickInterval = 0.12f;
    [Tooltip("Высота подписи над точкой (м).")]
    public float promptHeight = 2.2f;

    enum Mode { None, Read, Search }

    sealed class Spot
    {
        public GameObject go;
        public readonly List<Renderer> rends = new List<Renderer>(5);
        public readonly List<Color> colors = new List<Color>(5);
        public readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        public int point = -1;
        public float applied = -1f;
    }

    readonly List<Spot> _spots = new List<Spot>(64);
    readonly List<LineRenderer> _lines = new List<LineRenderer>(16);
    readonly List<int> _query = new List<int>(128);
    readonly List<int> _visible = new List<int>(128);
    readonly List<float> _visibleAlpha = new List<float>(128);
    readonly List<int> _tmp = new List<int>(64);
    readonly List<Vector3> _linePts = new List<Vector3>(64);
    readonly HashSet<int> _segsNear = new HashSet<int>();

    WolfTrailNetwork _net;
    int _netVersion = -1;
    float[] _revealUntil = new float[0];
    sbyte[] _check = new sbyte[0];   // 0 — не проверяли, 1 — успех, -1 — провал
    Transform _root;
    Transform _player;
    float _nextPlayerSearch;
    float _nextTick;
    int _lineSig = int.MinValue;

    Mode _mode;
    int _target = -1;
    bool _searching;
    float _searchStart;
    Vector3 _searchFrom;
    int _searchPoint = -1;
    float _cooldownUntil;

    string _resultText;
    float _resultUntil;
    Vector3 _resultAnchor;

    // ================= цикл =================

    void Update()
    {
        if (_net == null) _net = WolfTrailNetwork.Instance;
        if (_net == null || !_net.IsBuilt)
        {
            HideAll();
            // звериных троп нет — охотничьи всё равно можно осмотреть
            EnsurePlayer();
            if (_player == null) return;
            TickHunter();
            HandleInput();
            return;
        }
        if (_net.Version != _netVersion) ResetState();
        EnsurePlayer();
        if (_player == null) { HideAll(); return; }

        if (Time.time >= _nextTick)
        {
            _nextTick = Time.time + Mathf.Max(0.03f, tickInterval);
            Tick();
        }

        HandleInput();
    }

    void ResetState()
    {
        _netVersion = _net.Version;
        _revealUntil = new float[_net.PointCount];
        _check = new sbyte[_net.PointCount];
        _searching = false;
        _target = -1;
        _mode = Mode.None;
        _lineSig = int.MinValue;
        HideAll();
    }

    void EnsurePlayer()
    {
        if (_player != null && _player.gameObject.activeInHierarchy) return;
        _player = null;
        if (Time.time < _nextPlayerSearch) return;
        _nextPlayerSearch = Time.time + 0.5f;
        var pm = FindObjectOfType<PlayerMovement3D>();
        if (pm != null) { _player = pm.transform; return; }
        var tagged = GameObject.FindGameObjectWithTag("Player");
        if (tagged != null) _player = tagged.transform;
    }

    bool IsRevealed(int i) => i >= 0 && i < _revealUntil.Length && Time.time < _revealUntil[i];

    void Reveal(List<int> pts)
    {
        float until = Time.time + Mathf.Max(1f, revealSeconds);
        for (int k = 0; k < pts.Count; k++)
        {
            int i = pts[k];
            if (i >= 0 && i < _revealUntil.Length && _revealUntil[i] < until) _revealUntil[i] = until;
        }
        _lineSig = int.MinValue;
    }

    // ================= видимость, визуал, цель =================

    void Tick()
    {
        Vector3 pp = _player.position;
        _query.Clear();
        _net.QueryPoints(pp, viewRadius, _query);

        _visible.Clear();
        _visibleAlpha.Clear();
        _segsNear.Clear();
        int bestRead = -1;
        float bestReadD = float.MaxValue;   // ближайшая видимая точка
        int sig = 17;

        // ближние раньше дальних — при нехватке пятен остаются ближние
        _query.Sort((a, b) => FlatDist(_net.PointPos(a), pp).CompareTo(FlatDist(_net.PointPos(b), pp)));

        for (int k = 0; k < _query.Count; k++)
        {
            int i = _query[k];
            float d = FlatDist(_net.PointPos(i), pp);
            bool revealed = IsRevealed(i);
            bool noticed = !_net.IsFaint(i) && d <= noticeRadius;
            if (!revealed && !noticed) continue;

            float a = 1f - Mathf.InverseLerp(fadeStart, Mathf.Max(fadeStart + 0.1f, fadeEnd), d);
            if (!revealed) a *= Mathf.Lerp(1f, 0.45f, d / Mathf.Max(0.1f, noticeRadius));
            if (a <= 0.01f) continue;

            if (_visible.Count < maxSpots)
            {
                _visible.Add(i);
                _visibleAlpha.Add(a);
            }
            if (revealed)
            {
                int seg = _net.SegmentOf(i);
                if (seg >= 0) _segsNear.Add(seg);
                else
                    foreach (int nb in _net.Neighbors(i))
                        if (_net.SegmentOf(nb) >= 0) _segsNear.Add(_net.SegmentOf(nb));
                unchecked { sig = sig * 31 + i; }
            }
            if (d < bestReadD)
            {
                bestReadD = d;
                bestRead = i;
            }
        }

        TickHunter();

        ApplySpots();
        if (sig != _lineSig)
        {
            _lineSig = sig;
            RebuildLines();
        }

        // Цель: читать видимую точку рядом, иначе — искать, если стоим на тропе (след потерян).
        float dist = _net.DistanceToTrail(pp, 40f, out int nearest, out float half);
        bool onTrail = nearest >= 0 && dist <= half + searchMargin;
        if (bestRead >= 0 && (bestReadD <= interactRadius || (onTrail && bestReadD <= onTrailReadRadius)))
        {
            _mode = Mode.Read;
            _target = bestRead;
        }
        else if (onTrail)
        {
            _mode = Mode.Search;
            _target = nearest;
        }
        else
        {
            _mode = Mode.None;
            _target = -1;
        }
    }

    void ApplySpots()
    {
        if (_root == null)
        {
            var go = new GameObject("WolfTrailMarks");
            go.transform.SetParent(transform, false);
            _root = go.transform;
        }
        while (_spots.Count < _visible.Count) _spots.Add(CreateSpot());

        for (int k = 0; k < _spots.Count; k++)
        {
            var s = _spots[k];
            if (k >= _visible.Count)
            {
                if (s.go.activeSelf) s.go.SetActive(false);
                s.point = -1;
                continue;
            }
            int i = _visible[k];
            if (!s.go.activeSelf) s.go.SetActive(true);
            if (s.point != i)
            {
                s.point = i;
                PlaceSpot(s, i);
                s.applied = -1f;
            }
            float a = _visibleAlpha[k];
            if (!Mathf.Approximately(a, s.applied))
            {
                s.applied = a;
                for (int r = 0; r < s.rends.Count; r++)
                {
                    var c = s.colors[r];
                    c.a *= a;
                    TrackSoft.Tint(s.block, c, r == 0 ? TrackSoft.Radial : Texture2D.whiteTexture);
                    s.rends[r].SetPropertyBlock(s.block);
                }
            }
        }
    }

    Spot CreateSpot()
    {
        var s = new Spot();
        s.go = new GameObject("WolfTrailMark");
        s.go.transform.SetParent(_root, false);

        // мягкое пятно примятой земли
        AddPart(s, PrimitiveType.Quad, "Spot", new Vector3(0f, 0.06f, 0f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(spotSize, spotSize * 1.4f, 1f), spotColor);
        // три борозды когтей
        for (int c = 0; c < 3; c++)
            AddPart(s, PrimitiveType.Quad, "Claw", new Vector3((c - 1) * 0.12f, 0.07f, 0.1f), Quaternion.Euler(90f, (c - 1) * 6f, 0f),
                new Vector3(0.04f, 0.45f, 1f), clawColor);
        // клок чёрной жёсткой шерсти
        AddPart(s, PrimitiveType.Cube, "Fur", new Vector3(0.35f, 0.08f, -0.25f), Quaternion.Euler(15f, 40f, 8f),
            new Vector3(0.16f, 0.05f, 0.1f), furColor);
        s.go.SetActive(false);
        return s;
    }

    static void AddPart(Spot s, PrimitiveType type, string name, Vector3 lp, Quaternion lr, Vector3 ls, Color c)
    {
        var p = GameObject.CreatePrimitive(type);
        p.name = name;
        p.transform.SetParent(s.go.transform, false);
        p.transform.localPosition = lp;
        p.transform.localRotation = lr;
        p.transform.localScale = ls;
        var col = p.GetComponent<Collider>();
        if (col != null) Destroy(col);
        var r = p.GetComponent<Renderer>();
        r.sharedMaterial = TrackSoft.Material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        s.rends.Add(r);
        s.colors.Add(c);
    }

    void PlaceSpot(Spot s, int i)
    {
        Vector3 p = _net.PointPos(i);
        Vector3 dir = Vector3.forward;
        var adj = _net.Neighbors(i);
        if (adj.Count > 0)
        {
            Vector3 a = _net.PointPos(adj[0]);
            Vector3 b = adj.Count > 1 ? _net.PointPos(adj[1]) : p;
            dir = adj.Count > 1 ? (a - b) : (a - p);
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector3.forward;
        }
        s.go.transform.position = p;
        s.go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
        // клок шерсти не на каждой точке (детерминированно)
        if (s.rends.Count > 4) s.rends[4].gameObject.SetActive((i * 7 + 3) % 3 == 0);
    }

    void RebuildLines()
    {
        int used = 0;
        Vector3 up = Vector3.up * lineHeight;
        var segs = _net.Segments;
        foreach (int si in _segsNear)
        {
            if (si < 0 || si >= segs.Count) continue;
            var pts = segs[si].points;
            int k = 0;
            while (k < pts.Length)
            {
                while (k < pts.Length && !IsRevealed(pts[k])) k++;
                int start = k;
                while (k < pts.Length && IsRevealed(pts[k])) k++;
                int count = k - start;
                if (count < 2) continue;

                _linePts.Clear();
                int sub = Mathf.Max(1, lineSubdivisions);
                for (int j = start; j < start + count - 1; j++)
                {
                    Vector3 p0 = _net.PointPos(pts[Mathf.Max(j - 1, start)]) + up;
                    Vector3 p1 = _net.PointPos(pts[j]) + up;
                    Vector3 p2 = _net.PointPos(pts[j + 1]) + up;
                    Vector3 p3 = _net.PointPos(pts[Mathf.Min(j + 2, start + count - 1)]) + up;
                    for (int t = 0; t < sub; t++)
                        _linePts.Add(CatmullRom(p0, p1, p2, p3, t / (float)sub));
                }
                _linePts.Add(_net.PointPos(pts[start + count - 1]) + up);

                if (used >= _lines.Count) _lines.Add(CreateLine());
                var lr = _lines[used++];
                lr.positionCount = _linePts.Count;
                for (int j = 0; j < _linePts.Count; j++) lr.SetPosition(j, _linePts[j]);
                lr.startColor = lineColor;
                lr.endColor = lineColor;
                lr.enabled = true;
            }
        }
        for (int k = used; k < _lines.Count; k++) _lines[k].enabled = false;
    }

    LineRenderer CreateLine()
    {
        if (_root == null)
        {
            var g = new GameObject("WolfTrailMarks");
            g.transform.SetParent(transform, false);
            _root = g.transform;
        }
        var go = new GameObject("WolfTrailLine");
        go.transform.SetParent(_root, false);
        go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f); // плоско на земле, как TrackChainVisual.lineFlat
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = TrackSoft.LineMaterial;
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.TransformZ;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 3;
        lr.widthMultiplier = lineWidth;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    void HideAll()
    {
        for (int k = 0; k < _spots.Count; k++)
            if (_spots[k].go != null && _spots[k].go.activeSelf)
            {
                _spots[k].go.SetActive(false);
                _spots[k].point = -1;
            }
        for (int k = 0; k < _lines.Count; k++)
            if (_lines[k] != null) _lines[k].enabled = false;
        _mode = Mode.None;
        _target = -1;
        _searching = false;
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }


    // ================= охотничьи тропы =================

    [Header("Охотничьи тропы")]
    [Tooltip("Осмотр охотничьих троп (активных и недавно завершённых).")]
    public bool inspectHunterTrails = true;
    [Tooltip("Охотничью тропу можно осмотреть не дальше этого от её линии (м).")]
    public float hunterInspectRadius = 6f;

    bool _hunterNear;
    HunterTrailNetwork.HunterTrailSample _hunterHit;

    /// <summary>Охотничья тропа рядом — только если звериная тропа сейчас не предлагает чтение/поиск.</summary>
    void TickHunter()
    {
        _hunterNear = false;
        if (!inspectHunterTrails || _player == null || _mode != Mode.None) return;
        var hn = HunterTrailNetwork.Instance;
        if (hn == null || !hn.isActiveAndEnabled) return;
        if (hn.TryFindNearestTrail(_player.position, Mathf.Max(1f, hunterInspectRadius), out _hunterHit))
            _hunterNear = true;
    }

    void ReadHunter()
    {
        var sb = new System.Text.StringBuilder(128);
        sb.Append("Охотничья тропа\nСледы волчьих лап уходят ");
        Vector3 d = _hunterHit.direction;
        sb.Append(Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0f ? "на восток" : "на запад") : (d.z > 0f ? "на север" : "на юг"));
        if (_hunterHit.active)
        {
            sb.Append(_hunterHit.returning ? "\nОхотник уже возвращается" : "\nОхотник прошёл недавно");
        }
        else if (_hunterHit.endedAt >= 0f)
        {
            float age = Mathf.Max(0f, Time.time - _hunterHit.endedAt);
            if (age <= 180f) sb.Append("\nСлед свежий");
            else if (age <= 900f) sb.Append("\nСлед недавний");
            else sb.Append("\nСлед оставлен раньше в этой сессии");
        }
        _resultText = sb.ToString();
        _resultUntil = Time.time + Mathf.Max(1f, resultSeconds);
        _resultAnchor = _hunterHit.point;
    }

    string FreshnessLine(List<int> pts)
    {
        float last = -1f;
        if (pts != null)
            for (int k = 0; k < pts.Count; k++)
            {
                float t = _net.LastWolfPass(pts[k]);
                if (t > last) last = t;
            }
        if (last >= 0f)
        {
            float age = Mathf.Max(0f, Time.time - last);
            if (age <= 180f) return "Свежий след";
            if (age <= 900f) return "Недавний след";
            int mins = Mathf.Max(1, Mathf.RoundToInt(age / 60f));
            return "Волки проходили здесь в этой сессии, около " + mins + " мин назад";
        }
        if (Time.timeSinceLevelLoad < 86400f)
            return "Свежих проходов волков за эту сессию нет";
        return "Следу больше дня";
    }

    // ================= ввод: читать / искать =================

    void HandleInput()
    {
        if (_searching)
        {
            if (FlatDist(_player.position, _searchFrom) > searchCancelMove || Input.GetKeyDown(KeyCode.Escape))
            {
                _searching = false;
                GameMessages.Subtitle("Поиск прерван");
                return;
            }
            if (Time.time - _searchStart >= Mathf.Max(0.1f, searchSeconds))
            {
                _searching = false;
                FinishSearch();
            }
            return;
        }

        if (!Input.GetKeyDown(interactKey)) return;
        if (TrackMark.HasPriorityInteract()) return; // рядом обычная метка TrackMark — пусть её осматривают

        if (_mode == Mode.Read && _target >= 0)
            Read(_target);
        else if (_mode == Mode.None && _hunterNear)
            ReadHunter();
        else if (_mode == Mode.Search && _target >= 0 && Time.time >= _cooldownUntil)
        {
            _searching = true;
            _searchStart = Time.time;
            _searchFrom = _player.position;
            _searchPoint = _target;
            _resultUntil = 0f;
        }
    }


    float Chance(bool fresh, bool faint, float bonus)
    {
        float c = trackingSkill + bonus + (fresh ? freshBonus : 0f) - (faint ? faintPenalty : 0f);
        return Mathf.Clamp(c, 0.05f, 0.95f);
    }

    void Read(int i)
    {
        _tmp.Clear();
        _net.CollectAlong(i, freeRevealDistance, _tmp);
        bool fresh = _net.AnyWolfPassed(_tmp);
        string freshness = FreshnessLine(_tmp);
        Reveal(_tmp);

        if (_check[i] == 0)
            _check[i] = (sbyte)(Random.value < Chance(fresh, _net.IsFaint(i), 0f) ? 1 : -1);
        bool further = _check[i] > 0;
        if (further)
        {
            _tmp.Clear();
            _net.CollectAlong(i, checkRevealDistance, _tmp);
            Reveal(_tmp);
        }

        var sb = new System.Text.StringBuilder(128);
        sb.Append("Звериная тропа\nСледы когтей\nЧёрная жёсткая шерсть");
        sb.Append('\n').Append(freshness);
        sb.Append(further ? "\nТропа читается дальше" : "\nДальше след не разобрать");
        _resultText = sb.ToString();
        _resultUntil = Time.time + Mathf.Max(1f, resultSeconds);
        _resultAnchor = _net.PointPos(i);
        _nextTick = 0f;
    }

    void FinishSearch()
    {
        int i = _searchPoint;
        if (i < 0 || i >= _check.Length) return;
        _tmp.Clear();
        _net.CollectAlong(i, searchRevealDistance, _tmp);
        bool fresh = _net.AnyWolfPassed(_tmp);
        if (Random.value < Chance(fresh, _net.IsFaint(i), searchBonus))
        {
            Reveal(_tmp);
            for (int k = 0; k < _tmp.Count; k++) _check[_tmp[k]] = 0; // найденный участок можно читать заново
            GameMessages.Subtitle("След найден");
        }
        else
        {
            _cooldownUntil = Time.time + Mathf.Max(0f, searchCooldown);
            GameMessages.Subtitle("След не найден");
        }
        _nextTick = 0f;
    }

    // ================= экран =================

    Camera Cam()
    {
        if (Camera.main != null) return Camera.main;
        return FindObjectOfType<Camera>();
    }

    void OnGUI()
    {
        if (_player == null) return;
        bool netOk = _net != null && _net.IsBuilt;
        if (!netOk && !_hunterNear && !(Time.time < _resultUntil)) return;
        Camera cam = Cam();
        if (cam == null) return;

        var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 22, fontStyle = FontStyle.Bold };
        style.normal.textColor = Color.white;
        var shadow = new GUIStyle(style);
        shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);

        if (_searching)
        {
            Vector3 sp = cam.WorldToScreenPoint(_player.position + Vector3.up * promptHeight);
            if (sp.z < 0f) return;
            float y = Screen.height - sp.y;
            float w = 180f, h = 14f;
            float t = Mathf.Clamp01((Time.time - _searchStart) / Mathf.Max(0.1f, searchSeconds));
            var bg = new Rect(sp.x - w * 0.5f, y - h * 0.5f, w, h);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(bg.x - 2f, bg.y - 2f, bg.width + 4f, bg.height + 4f), Texture2D.whiteTexture);
            GUI.color = new Color(0.25f, 0.25f, 0.25f, 0.9f);
            GUI.DrawTexture(bg, Texture2D.whiteTexture);
            GUI.color = new Color(0.95f, 0.8f, 0.25f, 0.95f);
            GUI.DrawTexture(new Rect(bg.x, bg.y, bg.width * t, bg.height), Texture2D.whiteTexture);
            GUI.color = old;
            var r = new Rect(sp.x - 120f, y - 44f, 240f, 28f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), "Ищу след…", shadow);
            GUI.Label(r, "Ищу след…", style);
            return;
        }

        if (Time.time < _resultUntil && !string.IsNullOrEmpty(_resultText))
        {
            Vector3 sp = cam.WorldToScreenPoint(_resultAnchor + Vector3.up * promptHeight);
            if (sp.z >= 0f)
            {
                var body = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperCenter, fontSize = 16, wordWrap = true };
                body.normal.textColor = Color.white;
                float w = 340f, h = 130f;
                GUI.Box(new Rect(sp.x - w * 0.5f, Screen.height - sp.y - h - 12f, w, h), _resultText, body);
                return;
            }
        }

        if (_mode == Mode.None || _target < 0 || !netOk)
        {
            if (_mode == Mode.None && _hunterNear)
            {
                Vector3 hs = cam.WorldToScreenPoint(_hunterHit.point + Vector3.up * promptHeight);
                if (hs.z < 0f) return;
                string ht = $"[ {interactKey} ] Осмотреть охотничью тропу";
                float hy = Screen.height - hs.y;
                GUI.Label(new Rect(hs.x - 180f + 2f, hy - 36f + 2f, 360f, 32f), ht, shadow);
                GUI.Label(new Rect(hs.x - 180f, hy - 36f, 360f, 32f), ht, style);
            }
            return;
        }
        if (_mode == Mode.Search && Time.time < _cooldownUntil) return;
        Vector3 anchor = _mode == Mode.Read ? _net.PointPos(_target) : _player.position;
        Vector3 s = cam.WorldToScreenPoint(anchor + Vector3.up * promptHeight);
        if (s.z < 0f) return;
        string text = _mode == Mode.Read ? $"[ {interactKey} ] Читать след" : $"[ {interactKey} ] Искать след";
        float gy = Screen.height - s.y;
        GUI.Label(new Rect(s.x - 140f + 2f, gy - 36f + 2f, 280f, 32f), text, shadow);
        GUI.Label(new Rect(s.x - 140f, gy - 36f, 280f, 32f), text, style);
    }

    void OnDestroy()
    {
        if (_root != null) Destroy(_root.gameObject);
    }
}
