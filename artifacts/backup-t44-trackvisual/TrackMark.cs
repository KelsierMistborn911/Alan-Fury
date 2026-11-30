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

        // Яркий пин (всегда виден)
        var pin = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        pin.name = "IconPin";
        pin.transform.SetParent(_billboard, false);
        pin.transform.localPosition = Vector3.zero;
        pin.transform.localScale = Vector3.one * iconSize;
        Object.Destroy(pin.GetComponent<Collider>());
        var pr = pin.GetComponent<Renderer>();
        if (pr != null)
            pr.sharedMaterial = MakeUnlit(new Color(1f, 0.85f, 0.2f, 1f));
        _iconPin = pin.transform;

        // Ножка пина
        var stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stem.name = "IconStem";
        stem.transform.SetParent(_billboard, false);
        stem.transform.localPosition = new Vector3(0f, -promptHeight * 0.35f, 0f);
        stem.transform.localScale = new Vector3(0.04f, promptHeight * 0.35f, 0.04f);
        Object.Destroy(stem.GetComponent<Collider>());
        var sr = stem.GetComponent<Renderer>();
        if (sr != null)
            sr.sharedMaterial = MakeUnlit(new Color(1f, 0.75f, 0.15f, 1f));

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
        _label.color = Color.white;
        _label.fontStyle = FontStyle.Bold;
        // Читаемость: лёгкая тень через второй TextMesh
        var shadowGo = new GameObject("LabelShadow");
        shadowGo.transform.SetParent(labelGo.transform, false);
        shadowGo.transform.localPosition = new Vector3(0.08f, -0.08f, 0.02f);
        var shadow = shadowGo.AddComponent<TextMesh>();
        shadow.alignment = TextAlignment.Center;
        shadow.anchor = TextAnchor.LowerCenter;
        shadow.fontSize = 64;
        shadow.characterSize = 1f;
        shadow.color = new Color(0f, 0f, 0f, 0.85f);
        shadow.fontStyle = FontStyle.Bold;
        shadow.text = "•";
        // храним тень как sibling data через name — обновим вместе с _label в RefreshLabel
        shadowGo.name = "LabelShadow";

        if (!alwaysShowIcon)
            _billboard.gameObject.SetActive(false);
    }

    static Material MakeUnlit(Color color)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Standard");
        var mat = new Material(sh);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        mat.color = color;
        return mat;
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

        // Билборд к камере
        Camera cam = ResolveCamera();
        if (_billboard != null && cam != null)
        {
            Vector3 toCam = _billboard.position - cam.transform.position;
            if (toCam.sqrMagnitude > 0.0001f)
                _billboard.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
        }

        // Дистанция — основной сигнал близости (триггер может не сработать)
        bool near = false;
        if (_player != null)
        {
            Vector3 d = _player.position - transform.position;
            d.y = 0f;
            near = d.sqrMagnitude <= triggerRadius * triggerRadius;
        }
        else
        {
            near = _playerInRange; // fallback на триггер
        }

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

    void Update()
    {
        if (!_playerInRange || point == null) return;

        if (Input.GetKeyDown(interactKey))
        {
            // Расшифровка закодированной инфы точки в момент чтения (возраст — по spawnedAt)
            float quality = Mathf.Clamp01(point.strength * 0.65f + inspectSkillStub);
            _inspectText = point.BuildInspectText(quality);
            _showingResult = true;
            _resultUntil = Time.time + 6f;
            RefreshLabel(far: false);
        }
    }

    void OnGUI()
    {
        // Дубль подсказки на экране — если TextMesh плохо читается
        if (!_playerInRange) return;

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
