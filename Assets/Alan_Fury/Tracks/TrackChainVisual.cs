using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Менеджер визуала цепочек следов (один на сцену, создаётся из TrackFactory.Spawn).
/// 5–10 Гц (tickInterval):
///  • в длинной цепочке (> nearestVisible меток) видны только ближайшие к игроку метки;
///    остальные скрыты, пока не раскрыты осмотром (TrackMark.IsRevealed);
///  • у каждой метки целевая альфа = видимость × затухание по дистанции (fadeStart..fadeEnd)
///    × затухание вне поля зрения (PlayerVision.IsPointVisible → outOfVisionAlpha).
/// Мягкие линии (LineRenderer, Catmull-Rom) строятся только через подряд раскрытые метки,
/// отрезки рвутся на breakBefore и на нераскрытых метках. Перестройка — по TrackChain.Version
/// и по смене набора раскрытых меток. Метки только гасятся (рендереры), GameObject не отключается.
/// </summary>
public class TrackChainVisual : MonoBehaviour
{
    [Header("Видимость цепочки")]
    [Tooltip("Сколько ближайших к игроку меток цепочки видно без осмотра. Цепочки не длиннее — видны целиком.")]
    public int nearestVisible = 2;
    [Tooltip("Период пересчёта видимости (с), ~8 Гц.")]
    public float tickInterval = 0.12f;

    [Header("Мягкая линия")]
    public float lineWidth = 0.22f;
    [Tooltip("Подъём линии над меткой (м).")]
    public float lineHeight = 0.15f;
    [Range(1, 12)]
    public int subdivisions = 7;
    public Color lineColor = new Color(0.82f, 0.7f, 0.38f, 0.6f);
    [Tooltip("Лежит на земле (грань вверх), иначе билборд к камере.")]
    public bool lineFlat = true;
    public float lineFadeSeconds = 0.25f;

    [Header("Блюр / затухание")]
    public float fadeStart = 25f;
    public float fadeEnd = 45f;
    [Tooltip("Дополнительно гасить метки вне поля зрения (PlayerVision).")]
    public bool useVision = true;
    [Range(0f, 1f)]
    public float outOfVisionAlpha = 0.35f;
    [Tooltip("Ближе этого расстояния (м) зрение не проверяется — метку можно осмотреть.")]
    public float nearSkipVision = 6f;

    sealed class LineSlot
    {
        public GameObject go;
        public LineRenderer lr;
        public readonly List<TrackMark> marks = new List<TrackMark>(8);
        public MaterialPropertyBlock block = new MaterialPropertyBlock();
        public bool active;
        public float alpha;
        public float applied = -1f;
    }

    sealed class ChainState
    {
        public GameObject root;
        public readonly List<LineSlot> slots = new List<LineSlot>(2);
        public int version = -1;
        public int sig;
    }

    static TrackChainVisual _instance;

    readonly Dictionary<TrackChain, ChainState> _states = new Dictionary<TrackChain, ChainState>(8);
    readonly List<TrackChain> _chains = new List<TrackChain>(8);
    readonly HashSet<TrackChain> _seen = new HashSet<TrackChain>();
    readonly List<TrackChain> _stale = new List<TrackChain>(4);
    readonly List<int> _near = new List<int>(4);
    readonly List<TrackMark> _run = new List<TrackMark>(16);

    Transform _player;
    PlayerVision _vision;
    bool _hasPlayer;
    float _nextFind;
    float _nextVisionFind;
    float _nextTick;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        _instance = null;
    }

    public static void EnsureInstance()
    {
        if (_instance != null) return;
        var found = FindObjectOfType<TrackChainVisual>();
        if (found != null) { _instance = found; return; }
        var go = new GameObject("TrackChainVisual");
        _instance = go.AddComponent<TrackChainVisual>();
    }

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
    }

    void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    void Update()
    {
        if (Time.time < _nextTick) return;
        _nextTick = Time.time + Mathf.Max(0.05f, tickInterval);
        Tick();
    }

    void LateUpdate()
    {
        float step = Time.deltaTime / Mathf.Max(0.05f, lineFadeSeconds);
        foreach (var st in _states.Values)
        {
            for (int s = 0; s < st.slots.Count; s++)
            {
                var slot = st.slots[s];
                float target = 0f;
                if (slot.active)
                {
                    float sum = 0f;
                    int c = 0;
                    for (int i = 0; i < slot.marks.Count; i++)
                    {
                        var m = slot.marks[i];
                        if (m == null) continue;
                        sum += m.IndicatorAlpha;
                        c++;
                    }
                    if (c > 0) target = sum / c;
                }
                slot.alpha = Mathf.MoveTowards(slot.alpha, target, step);
                if (!Mathf.Approximately(slot.alpha, slot.applied))
                    ApplySlot(slot);
            }
        }
    }

    void ApplySlot(LineSlot slot)
    {
        slot.applied = slot.alpha;
        if (slot.lr == null) return;
        slot.lr.enabled = slot.alpha > 0.01f;
        TrackSoft.Tint(slot.block, new Color(1f, 1f, 1f, slot.alpha), null);
        slot.lr.SetPropertyBlock(slot.block);
    }

    // ---------- тик ----------

    void ResolveRefs()
    {
        if (_player == null && Time.time >= _nextFind)
        {
            _nextFind = Time.time + 1f;
            var pm = FindObjectOfType<PlayerMovement3D>();
            if (pm != null) _player = pm.transform;
            else
            {
                var tagged = GameObject.FindGameObjectWithTag("Player");
                if (tagged != null) _player = tagged.transform;
            }
        }
        if (_vision == null && useVision && Time.time >= _nextVisionFind)
        {
            _nextVisionFind = Time.time + 1f;
            _vision = FindObjectOfType<PlayerVision>();
        }
        _hasPlayer = _player != null;
    }

    void Tick()
    {
        ResolveRefs();

        TrackRegistry.CopyChains(_chains);
        _seen.Clear();
        for (int c = 0; c < _chains.Count; c++)
        {
            var chain = _chains[c];
            if (chain == null || chain.IsEmpty) continue;
            _seen.Add(chain);
            UpdateChain(chain);
        }

        var all = TrackRegistry.All;
        for (int i = 0; i < all.Count; i++)
        {
            var m = all[i];
            if (m == null || m.Chain != null) continue;
            m.SetTargetAlpha(AlphaFactor(m));
        }

        _stale.Clear();
        foreach (var kv in _states)
            if (!_seen.Contains(kv.Key)) _stale.Add(kv.Key);
        for (int i = 0; i < _stale.Count; i++)
        {
            var st = _states[_stale[i]];
            if (st.root != null) Destroy(st.root);
            _states.Remove(_stale[i]);
        }
    }

    void UpdateChain(TrackChain chain)
    {
        var marks = chain.Marks;
        int n = marks.Count;
        bool gate = _hasPlayer && nearestVisible > 0 && n > nearestVisible;
        _near.Clear();
        if (gate) PickNearest(marks, n);

        int sig = 17;
        for (int i = 0; i < n; i++)
        {
            var m = marks[i];
            if (m == null) { sig = unchecked(sig * 31 + 3); continue; }
            bool rev = m.IsRevealed;
            bool shown = !gate || rev || _near.Contains(i);
            m.SetTargetAlpha(shown ? AlphaFactor(m) : 0f);
            sig = unchecked(sig * 31 + (rev ? m.GetInstanceID() : 0));
        }

        if (!_states.TryGetValue(chain, out var st))
        {
            st = new ChainState();
            _states[chain] = st;
        }
        if (st.version != chain.Version || st.sig != sig)
        {
            st.version = chain.Version;
            st.sig = sig;
            Rebuild(chain, st);
        }
    }

    void PickNearest(IReadOnlyList<TrackMark> marks, int n)
    {
        int k = Mathf.Min(nearestVisible, n);
        Vector3 pp = _player.position;
        for (int c = 0; c < k; c++)
        {
            int best = -1;
            float bd = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var m = marks[i];
                if (m == null || _near.Contains(i)) continue;
                Vector3 d = m.transform.position - pp;
                d.y = 0f;
                float s = d.sqrMagnitude;
                if (s < bd) { bd = s; best = i; }
            }
            if (best < 0) break;
            _near.Add(best);
        }
    }

    float AlphaFactor(TrackMark m)
    {
        if (!_hasPlayer) return 1f;
        Vector3 pos = m.transform.position;
        Vector3 d = pos - _player.position;
        d.y = 0f;
        float dist = d.magnitude;
        float t = Mathf.Clamp01((fadeEnd - dist) / Mathf.Max(0.01f, fadeEnd - fadeStart));
        float f = t * t * (3f - 2f * t);
        if (f <= 0f) return 0f;
        if (useVision && _vision != null && dist > nearSkipVision && !_vision.IsPointVisible(pos))
            f *= outOfVisionAlpha;
        return f;
    }

    // ---------- линии ----------

    void Rebuild(TrackChain chain, ChainState st)
    {
        var marks = chain.Marks;
        var pts = chain.Points;
        int n = marks.Count;
        int used = 0;
        _run.Clear();
        for (int i = 0; i < n; i++)
        {
            var m = marks[i];
            var p = pts[i];
            bool rev = m != null && m.IsRevealed;
            bool brk = p == null || p.breakBefore;
            if (_run.Count > 0 && (brk || !rev))
            {
                if (_run.Count >= 2) FillSlot(st, used++, _run);
                _run.Clear();
            }
            if (rev) _run.Add(m);
        }
        if (_run.Count >= 2) FillSlot(st, used++, _run);
        _run.Clear();

        for (int i = used; i < st.slots.Count; i++)
            st.slots[i].active = false;
    }

    void FillSlot(ChainState st, int idx, List<TrackMark> run)
    {
        if (st.root == null)
        {
            st.root = new GameObject("TrackChainLines");
            st.root.transform.SetParent(transform, false);
        }
        while (st.slots.Count <= idx)
            st.slots.Add(CreateSlot(st));

        var slot = st.slots[idx];
        slot.active = true;
        slot.marks.Clear();
        slot.marks.AddRange(run);

        var lr = slot.lr;
        // Плоско на земле (TransformZ), без наклона к камере (View).
        lr.alignment = lineFlat ? LineAlignment.TransformZ : LineAlignment.View;
        lr.widthMultiplier = lineWidth;
        lr.colorGradient = MakeGradient();

        int segs = run.Count - 1;
        int sub = Mathf.Max(1, subdivisions);
        var arr = new Vector3[segs * sub + 1];
        Vector3 up = Vector3.up * lineHeight;
        for (int s = 0; s < segs; s++)
        {
            Vector3 p0 = run[Mathf.Max(s - 1, 0)].transform.position + up;
            Vector3 p1 = run[s].transform.position + up;
            Vector3 p2 = run[s + 1].transform.position + up;
            Vector3 p3 = run[Mathf.Min(s + 2, run.Count - 1)].transform.position + up;
            for (int k = 0; k < sub; k++)
                arr[s * sub + k] = CatmullRom(p0, p1, p2, p3, k / (float)sub);
        }
        arr[arr.Length - 1] = run[run.Count - 1].transform.position + up;
        lr.positionCount = arr.Length;
        lr.SetPositions(arr);
    }

    LineSlot CreateSlot(ChainState st)
    {
        var go = new GameObject("TrackLine");
        go.transform.SetParent(st.root.transform, false);
        if (lineFlat) go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = TrackSoft.LineMaterial;
        lr.useWorldSpace = true;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 3;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.35f), new Keyframe(0.2f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.35f));
        lr.enabled = false;
        return new LineSlot { go = go, lr = lr };
    }

    Gradient MakeGradient()
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(lineColor, 0f), new GradientColorKey(lineColor, 1f) },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(lineColor.a, 0.2f),
                new GradientAlphaKey(lineColor.a, 0.8f),
                new GradientAlphaKey(0f, 1f)
            });
        return g;
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (2f * p1 + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }
}

/// <summary>
/// Общие мягкие материалы и текстуры следов: unlit + alpha, радиальный градиент для пина и пятна,
/// поперечный градиент для линии. Цвет и альфа задаются через MaterialPropertyBlock — без аллокаций материалов.
/// </summary>
public static class TrackSoft
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");

    static Material _mat;
    static Material _lineMat;
    static Texture2D _radial;
    static Texture2D _lineTex;

    /// <summary>Прозрачный unlit без отсечения граней — для пина, ножки, пятна на земле.</summary>
    public static Material Material
    {
        get
        {
            if (_mat != null) return _mat;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            bool urp = sh != null;
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            if (sh == null) sh = Shader.Find("Standard");
            _mat = new Material(sh) { name = "TrackSoft" };
            if (urp)
            {
                _mat.SetFloat("_Surface", 1f);
                _mat.SetFloat("_Blend", 0f);
                _mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (_mat.HasProperty("_SrcBlendAlpha")) _mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                if (_mat.HasProperty("_DstBlendAlpha")) _mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _mat.SetFloat("_ZWrite", 0f);
                _mat.SetFloat("_Cull", 0f);
                _mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _mat.SetOverrideTag("RenderType", "Transparent");
                _mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            _mat.renderQueue = 3000;
            return _mat;
        }
    }

    /// <summary>Материал линии: Sprites/Default учитывает цвет вершин (градиент альфы по длине).</summary>
    public static Material LineMaterial
    {
        get
        {
            if (_lineMat != null) return _lineMat;
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            _lineMat = new Material(sh) { name = "TrackSoftLine" };
            var tex = LineTex;
            if (_lineMat.HasProperty(MainTexId)) _lineMat.SetTexture(MainTexId, tex);
            if (_lineMat.HasProperty(BaseMapId)) _lineMat.SetTexture(BaseMapId, tex);
            _lineMat.renderQueue = 3000;
            return _lineMat;
        }
    }

    /// <summary>Радиальный градиент: яркое ядро и размытый край.</summary>
    public static Texture2D Radial
    {
        get
        {
            if (_radial != null) return _radial;
            const int size = 64;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TrackSoftRadial" };
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            var px = new Color32[size * size];
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 1.6f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            t.SetPixels32(px);
            t.Apply(false, true);
            _radial = t;
            return _radial;
        }
    }

    /// <summary>Поперечный градиент линии: центр плотный, края размыты.</summary>
    static Texture2D LineTex
    {
        get
        {
            if (_lineTex != null) return _lineTex;
            const int w = 4, h = 32;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "TrackSoftLine" };
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float a = Mathf.Pow(Mathf.Sin(Mathf.PI * (y + 0.5f) / h), 1.5f);
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            _lineTex = t;
            return _lineTex;
        }
    }

    public static void Tint(MaterialPropertyBlock block, Color color, Texture tex)
    {
        block.SetColor(BaseColorId, color);
        block.SetColor(ColorId, color);
        if (tex != null)
        {
            block.SetTexture(BaseMapId, tex);
            block.SetTexture(MainTexId, tex);
        }
    }
}
