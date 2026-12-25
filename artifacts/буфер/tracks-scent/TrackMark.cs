using UnityEngine;

/// <summary>
/// Видимая метка маршрута (scent track mark) на земле.
/// Всегда видна. Над меткой — world-space иконка + TextMesh (билборд).
/// Близость игрока считается по дистанции (надёжнее триггера с CharacterController).
/// Осмотр: [E] / interactKey — текст расшифровывается из payload точки (TrackPoint.BuildInspectText).
/// Метка = одна точка логической цепочки (TrackChain) своего существа.
/// Уничтожается реестром, когда её точка истекла и срезана с хвоста цепочки.
/// Не является cue Investigate.
///
/// Конфликт: WitchLight.castKey тоже E — для тестов поставь interactKey = F.
/// </summary>
public class TrackMark : MonoBehaviour
{
    [Header("Данные")]
    public TrackPoint point;

    [Header("Осмотр")]
    [Tooltip("Клавиша осмотра. При конфликте с WitchLight — F.")]
    public KeyCode interactKey = KeyCode.E;
    [Tooltip("Радиус осмотра / показа подсказки (м).")]
    public float triggerRadius = 3.5f;
    [Tooltip("Высота иконки и подсказки над меткой (м).")]
    public float promptHeight = 3.6f;
    [Tooltip("Заглушка навыка осмотра 0..1.")]
    [Range(0f, 1f)]
    public float inspectSkillStub = 0.35f;

    [Header("Индикатор")]
    [Tooltip("Всегда показывать иконку над меткой (даже далеко).")]
    public bool alwaysShowIcon = true;
    [Tooltip("Масштаб TextMesh над меткой.")]
    public float labelScale = 0.045f;
    [Tooltip("Размер «пина»-иконки.")]
    public float iconSize = 0.28f;
    [Tooltip("Дальше этого расстояния (м) пин, подпись и линия гаснут. Земляное пятно остаётся.")]
    public float indicatorHideDistance = 7f;
    [Tooltip("Время затухания пина, подписи и линии при отдалении (с).")]
    public float fadeOutSeconds = 0.25f;

    [Header("Раскрытие цепочки")]
    [Tooltip("Сколько соседних меток цепочки раскрывать при осмотре — в каждую сторону (до разрыва).")]
    public int revealNeighbours = 2;
    [Tooltip("Сколько секунд раскрытые метки и линия остаются видимыми.")]
    public float revealSeconds = 30f;
    [Tooltip("Скорость плавного появления / затухания метки (с).")]
    public float fadeSeconds = 0.4f;

    [Header("Отладка")]
    public bool drawGizmos = true;

    private bool _playerInRange;
    private bool _showingResult;
    private string _inspectText = "";
    private float _resultUntil;
    private Transform _player;
    private TextMesh _label;
    private Transform _billboard;
    private Transform _iconPin;
    private float _nextPlayerSearch;

    // Приоритет [E]: раз в кадр выбирается одна ближайшая доступная метка.
    private static int _priorityFrame = -1;
    private static TrackMark _priorityMark;
    private static Transform _priorityPlayer;
    private static float _nextPriorityPlayerSearch;

    private sealed class SoftItem
    {
        public Renderer renderer;
        public Color baseColor;
        public Texture texture;
        public MaterialPropertyBlock block;
    }

    private readonly System.Collections.Generic.List<SoftItem> _soft = new System.Collections.Generic.List<SoftItem>(6);
    private MeshRenderer _labelRenderer;
    private MeshRenderer _shadowRenderer;
    private TextMesh _shadowMesh;
    private float _revealUntil = -1f;
    private float _alpha;
    private float _targetAlpha = 1f;
    private float _appliedAlpha = -1f;
    private float _indicatorAlpha;
    private float _indicatorTarget = 1f;
    private float _appliedIndicatorAlpha = -1f;
    private const float LabelAlpha = 0.92f;
    private const float ShadowAlpha = 0.5f;

    public TrackPoint Point => point;

    /// <summary>Цепочка, в которой стоит эта метка (null — одиночная метка).</summary>
    public TrackChain Chain { get; private set; }

    /// <summary>Индекс в цепочке (0 = хвост). -1, если вне цепочки.</summary>
    public int ChainIndex => Chain != null ? Chain.IndexOf(this) : -1;

    /// <summary>Следующая метка к голове цепочки (куда ушло существо).</summary>
    public TrackMark NextInChain => Chain != null ? Chain.NextTowardHead(this) : null;

    /// <summary>Предыдущая метка к хвосту цепочки.</summary>
    public TrackMark PrevInChain => Chain != null ? Chain.PrevTowardTail(this) : null;

    public void BindChain(TrackChain chain)
    {
        Chain = chain;
    }

    /// <summary>Метка раскрыта осмотром соседней (или своей) метки.</summary>
    public bool IsRevealed => Time.time < _revealUntil;

    /// <summary>Текущая плавная прозрачность 0..1 земляного пятна.</summary>
    public float CurrentAlpha => _alpha;

    /// <summary>Прозрачность пина, подписи и линии (гаснут дальше indicatorHideDistance).</summary>
    public float IndicatorAlpha => _indicatorAlpha;

    /// <summary>Метка заметно видна (по ней можно осматривать).</summary>
    public bool IsVisibleNow => _alpha > 0.15f;

    public void Reveal(float seconds)
    {
        _revealUntil = Mathf.Max(_revealUntil, Time.time + Mathf.Max(0f, seconds));
    }

    /// <summary>Целевая прозрачность (ставит TrackChainVisual); метка плавно к ней стремится.</summary>
    public void SetTargetAlpha(float a)
    {
        _targetAlpha = Mathf.Clamp01(a);
    }

    /// <summary>
    /// Подвесить рендерер на общий мягкий материал; цвет и альфа — через MaterialPropertyBlock.
    /// Рендереры только выключаются, GameObject метки не отключается (OnDisable снимает её с реестра).
    /// </summary>
    public void AddSoft(Renderer r, Color baseColor, Texture tex = null)
    {
        if (r == null) return;
        r.sharedMaterial = TrackSoft.Material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var it = new SoftItem { renderer = r, baseColor = baseColor, texture = tex, block = new MaterialPropertyBlock() };
        _soft.Add(it);
        ApplyItem(it, IsIndicatorItem(it) ? _indicatorAlpha : _alpha);
    }

    void ApplyItem(SoftItem it, float a)
    {
        if (it.renderer == null) return;
        it.renderer.enabled = a > 0.01f;
        var c = it.baseColor;
        c.a *= a;
        TrackSoft.Tint(it.block, c, it.texture);
        it.renderer.SetPropertyBlock(it.block);
    }

    bool IsIndicatorItem(SoftItem it)
    {
        if (it == null || it.renderer == null || _billboard == null) return false;
        return it.renderer.transform.IsChildOf(_billboard);
    }

    void ApplyAlpha(float a)
    {
        _appliedAlpha = a;
        for (int i = 0; i < _soft.Count; i++)
        {
            if (IsIndicatorItem(_soft[i])) continue;
            ApplyItem(_soft[i], a);
        }
    }

    void ApplyIndicatorAlpha(float a)
    {
        _appliedIndicatorAlpha = a;
        for (int i = 0; i < _soft.Count; i++)
        {
            if (!IsIndicatorItem(_soft[i])) continue;
            ApplyItem(_soft[i], a);
        }

        bool on = a > 0.01f;
        if (_label != null) _label.color = new Color(1f, 1f, 1f, LabelAlpha * a);
        if (_shadowMesh != null) _shadowMesh.color = new Color(0f, 0f, 0f, ShadowAlpha * a);
        if (_labelRenderer != null) _labelRenderer.enabled = on;
        if (_shadowRenderer != null) _shadowRenderer.enabled = on;
    }

    void UpdateFade()
    {
        _alpha = Mathf.MoveTowards(_alpha, _targetAlpha, Time.deltaTime / Mathf.Max(0.05f, fadeSeconds));
        if (!Mathf.Approximately(_alpha, _appliedAlpha))
            ApplyAlpha(_alpha);

        float indDur = _indicatorTarget < _indicatorAlpha
            ? Mathf.Max(0.05f, fadeOutSeconds)
            : Mathf.Max(0.05f, fadeSeconds);
        _indicatorAlpha = Mathf.MoveTowards(_indicatorAlpha, _indicatorTarget, Time.deltaTime / indDur);
        if (!Mathf.Approximately(_indicatorAlpha, _appliedIndicatorAlpha))
            ApplyIndicatorAlpha(_indicatorAlpha);
    }

    public void Init(TrackPoint data)
    {
        point = data;
        if (point != null)
            point.worldPos = transform.position;
        EnsureTrigger();
        EnsureWorldIndicator();
        TrackRegistry.Register(this);
        RefreshLabel(far: true);
    }

    void Awake()
    {
        EnsureTrigger();
        EnsureWorldIndicator();
    }

    void Start()
    {
        EnsureWorldIndicator();
        RefreshLabel(!_playerInRange);
    }

    void OnEnable()
    {
        TrackRegistry.Register(this);
    }

    void OnDisable()
    {
        TrackRegistry.Unregister(this);
    }

    void OnDestroy()
    {
        TrackRegistry.Unregister(this);
        if (Chain != null)
            Chain.DetachMark(this);
    }

    void EnsureTrigger()
    {
        var col = GetComponent<Collider>();
        if (col == null)
        {
            var sphere = gameObject.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = triggerRadius;
            col = sphere;
        }
        else
        {
            col.isTrigger = true;
            if (col is SphereCollider sc)
                sc.radius = triggerRadius;
        }
    }

    /// <summary>
    /// World-space пин + TextMesh — рендерится камерой сцены без Camera.main / OnGUI.
    /// </summary>
    void EnsureWorldIndicator()
    {
        if (_billboard != null) return;

        var root = new GameObject("TrackIndicator");
        root.transform.SetParent(transform, false);
        root.transform.localPosition = new Vector3(0f, promptHeight, 0f);
        _billboard = root.transform;

        // Мягкий пин: билборд-квад с радиальным градиентом (размытый край)
        var pin = GameObject.CreatePrimitive(PrimitiveType.Quad);
        pin.name = "IconPin";
        pin.transform.SetParent(_billboard, false);
        pin.transform.localPosition = Vector3.zero;
        pin.transform.localScale = Vector3.one * iconSize * 3.2f;
        Object.Destroy(pin.GetComponent<Collider>());
        AddSoft(pin.GetComponent<Renderer>(), new Color(1f, 0.85f, 0.2f, 0.95f), TrackSoft.Radial);
        _iconPin = pin.transform;

        // Ножка пина
        var stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stem.name = "IconStem";
        stem.transform.SetParent(_billboard, false);
        stem.transform.localPosition = new Vector3(0f, -promptHeight * 0.35f, 0f);
        stem.transform.localScale = new Vector3(0.04f, promptHeight * 0.35f, 0.04f);
        Object.Destroy(stem.GetComponent<Collider>());
        AddSoft(stem.GetComponent<Renderer>(), new Color(1f, 0.75f, 0.15f, 0.4f));

        // Подпись
        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(_billboard, false);
        labelGo.transform.localPosition = new Vector3(0f, iconSize * 1.2f, 0f);
        labelGo.transform.localScale = Vector3.one * labelScale;
        _label = labelGo.AddComponent<TextMesh>();
        _label.alignment = TextAlignment.Center;
        _label.anchor = TextAnchor.LowerCenter;
        _label.fontSize = 64;
        _label.characterSize = 1f;
        _label.color = new Color(1f, 1f, 1f, LabelAlpha * _alpha);
        _label.fontStyle = FontStyle.Bold;
        _labelRenderer = labelGo.GetComponent<MeshRenderer>();
        // Читаемость: лёгкая тень через второй TextMesh
        var shadowGo = new GameObject("LabelShadow");
        shadowGo.transform.SetParent(labelGo.transform, false);
        shadowGo.transform.localPosition = new Vector3(0.08f, -0.08f, 0.02f);
        var shadow = shadowGo.AddComponent<TextMesh>();
        shadow.alignment = TextAlignment.Center;
        shadow.anchor = TextAnchor.LowerCenter;
        shadow.fontSize = 64;
        shadow.characterSize = 1f;
        shadow.color = new Color(0f, 0f, 0f, ShadowAlpha * _alpha);
        shadow.fontStyle = FontStyle.Bold;
        shadow.text = "•";
        _shadowMesh = shadow;
        _shadowRenderer = shadowGo.GetComponent<MeshRenderer>();
        // храним тень как sibling data через name — обновим вместе с _label в RefreshLabel
        shadowGo.name = "LabelShadow";

        if (!alwaysShowIcon)
            _billboard.gameObject.SetActive(false);
    }

    void RefreshLabel(bool far)
    {
        if (_label == null) return;
        string text;
        if (_showingResult && !string.IsNullOrEmpty(_inspectText))
            text = _inspectText;
        else if (!far)
            text = $"[ {interactKey} ] Осмотреть";
        else
            text = "След";

        _label.text = text;
        var shadowTf = _label.transform.Find("LabelShadow");
        if (shadowTf != null)
        {
            var sh = shadowTf.GetComponent<TextMesh>();
            if (sh != null) sh.text = text;
        }

        if (_billboard != null)
            _billboard.gameObject.SetActive(alwaysShowIcon || !far || _showingResult);
    }

    void EnsurePlayer()
    {
        if (_player != null) return;
        if (Time.time < _nextPlayerSearch) return;
        _nextPlayerSearch = Time.time + 0.5f;

        var pm = FindObjectOfType<PlayerMovement3D>();
        if (pm != null) { _player = pm.transform; return; }
        var inv = FindObjectOfType<Inventory>();
        if (inv != null) { _player = inv.transform; return; }
        var tagged = GameObject.FindGameObjectWithTag("Player");
        if (tagged != null) _player = tagged.transform;
    }

    Camera ResolveCamera()
    {
        if (Camera.main != null) return Camera.main;
        return Camera.current != null ? Camera.current : FindObjectOfType<Camera>();
    }

    void LateUpdate()
    {
        EnsureWorldIndicator();
        EnsurePlayer();

        // Билборд: только yaw вокруг мирового Y, без pitch/roll.
        // Мировая ротация, чтобы родитель (пятно / направление следа) не наклонял пин и ножку.
        Camera cam = ResolveCamera();
        if (_billboard != null && cam != null)
        {
            Vector3 toCam = _billboard.position - cam.transform.position;
            toCam.y = 0f;
            if (toCam.sqrMagnitude > 0.0001f)
                _billboard.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
        }

        // Дистанция — основной сигнал близости (триггер может не сработать)
        bool near = false;
        float flatDist = 0f;
        if (_player != null)
        {
            Vector3 d = _player.position - transform.position;
            d.y = 0f;
            flatDist = d.magnitude;
            near = flatDist <= triggerRadius;
        }
        else
        {
            near = _playerInRange; // fallback на триггер
        }

        // Пин/подпись гаснут дальше indicatorHideDistance; земляное пятно не трогаем
        if (_player != null)
            _indicatorTarget = flatDist <= Mathf.Max(0.01f, indicatorHideDistance) ? 1f : 0f;
        else
            _indicatorTarget = 1f;

        UpdateFade();

        if (near != _playerInRange)
        {
            _playerInRange = near;
            if (!near) _showingResult = false;
        }

        if (_showingResult && Time.time > _resultUntil)
            _showingResult = false;

        RefreshLabel(!_playerInRange);
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<Inventory>() != null ||
            other.CompareTag("Player") ||
            other.GetComponentInParent<PlayerMovement3D>() != null)
        {
            _playerInRange = true;
            var pm = other.GetComponentInParent<PlayerMovement3D>();
            if (pm != null) _player = pm.transform;
            else if (other.CompareTag("Player")) _player = other.transform;
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (other.GetComponentInParent<Inventory>() != null ||
            other.CompareTag("Player") ||
            other.GetComponentInParent<PlayerMovement3D>() != null)
        {
            // Не сбрасываем сразу — LateUpdate по дистанции решит
        }
    }

    // ---------- приоритет клавиши взаимодействия ----------

    /// <summary>Ближайшая к игроку метка, которую можно осмотреть сейчас (null — такой нет). Считается один раз за кадр.</summary>
    public static TrackMark PriorityMark
    {
        get
        {
            RefreshPriority();
            return _priorityMark;
        }
    }

    /// <summary>Рядом с игроком есть метка следа, которую можно осмотреть — [E] принадлежит ей.</summary>
    public static bool HasPriorityInteract()
    {
        RefreshPriority();
        return _priorityMark != null;
    }

    /// <summary>То же, что <see cref="HasPriorityInteract"/>.</summary>
    public static bool HasPriorityTrackInRange() => HasPriorityInteract();

    static void RefreshPriority()
    {
        if (_priorityFrame == Time.frameCount) return;
        _priorityFrame = Time.frameCount;
        _priorityMark = null;

        Transform player = ResolvePriorityPlayer();
        if (player == null) return;

        var all = TrackRegistry.All;
        float bestD2 = float.PositiveInfinity;
        for (int i = 0; i < all.Count; i++)
        {
            var m = all[i];
            if (m == null || !m.isActiveAndEnabled || m.point == null || !m.IsVisibleNow) continue;
            Vector3 d = player.position - m.transform.position;
            d.y = 0f;
            float d2 = d.sqrMagnitude;
            float r = Mathf.Max(0.1f, m.triggerRadius);
            if (d2 > r * r || d2 >= bestD2) continue;
            bestD2 = d2;
            _priorityMark = m;
        }
    }

    static Transform ResolvePriorityPlayer()
    {
        if (_priorityPlayer != null) return _priorityPlayer;
        if (Time.time < _nextPriorityPlayerSearch) return null;
        _nextPriorityPlayerSearch = Time.time + 0.5f;

        var pm = FindObjectOfType<PlayerMovement3D>();
        if (pm != null) { _priorityPlayer = pm.transform; return _priorityPlayer; }
        var inv = FindObjectOfType<Inventory>();
        if (inv != null) { _priorityPlayer = inv.transform; return _priorityPlayer; }
        var tagged = GameObject.FindGameObjectWithTag("Player");
        if (tagged != null) _priorityPlayer = tagged.transform;
        return _priorityPlayer;
    }

    void Update()
    {
        if (!_playerInRange || point == null || !IsVisibleNow) return;

        if (Input.GetKeyDown(interactKey))
        {
            // Одно нажатие — только ближайшая метка
            RefreshPriority();
            if (_priorityMark != null && _priorityMark != this) return;

            // Расшифровка закодированной инфы точки в момент чтения (возраст — по spawnedAt)
            float quality = Mathf.Clamp01(point.strength * 0.65f + inspectSkillStub);
            _inspectText = point.BuildInspectText(quality);
            _showingResult = true;
            _resultUntil = Time.time + 6f;
            RefreshLabel(far: false);
            if (Chain != null)
                Chain.RevealAround(this, revealNeighbours, revealSeconds);
            else
                Reveal(revealSeconds);
        }
    }

    void OnGUI()
    {
        // Дубль подсказки на экране — если TextMesh плохо читается
        if (!_playerInRange || !IsVisibleNow) return;

        Camera cam = ResolveCamera();
        if (cam == null) return;

        Vector3 world = transform.position + Vector3.up * promptHeight;
        Vector3 screen = cam.WorldToScreenPoint(world);
        if (screen.z < 0f) return;

        float guiY = Screen.height - screen.y;
        var style = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 22,
            fontStyle = FontStyle.Bold
        };
        style.normal.textColor = Color.white;
        var shadow = new GUIStyle(style);
        shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);

        string text = (_showingResult && !string.IsNullOrEmpty(_inspectText))
            ? _inspectText
            : $"[ {interactKey} ] Осмотреть";

        if (_showingResult && !string.IsNullOrEmpty(_inspectText))
        {
            var body = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperCenter,
                fontSize = 16,
                wordWrap = true
            };
            body.normal.textColor = Color.white;
            float w = 340f;
            float h = 120f;
            GUI.Box(new Rect(screen.x - w * 0.5f, guiY - h - 12f, w, h), text, body);
        }
        else
        {
            GUI.Label(new Rect(screen.x - 110 + 2, guiY - 36 + 2, 220, 32), text, shadow);
            GUI.Label(new Rect(screen.x - 110, guiY - 36, 220, 32), text, style);
            // Крупный «маркер» над головой/меткой
            GUI.Label(new Rect(screen.x - 16 + 1, guiY - 64 + 1, 32, 32), "▼", shadow);
            GUI.Label(new Rect(screen.x - 16, guiY - 64, 32, 32), "▼", style);
        }
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (!drawGizmos) return;
        Gizmos.color = new Color(0.7f, 0.55f, 0.2f, 0.45f);
        Gizmos.DrawWireSphere(transform.position, triggerRadius);
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        Gizmos.DrawSphere(transform.position + Vector3.up * promptHeight, 0.12f);
        if (point != null)
        {
            Vector3 f = point.facing;
            f.y = 0f;
            if (f.sqrMagnitude > 0.0001f)
            {
                Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.8f);
                Gizmos.DrawRay(transform.position + Vector3.up * 0.1f, f.normalized * (0.8f + point.strength));
            }
        }
    }
#endif
}
