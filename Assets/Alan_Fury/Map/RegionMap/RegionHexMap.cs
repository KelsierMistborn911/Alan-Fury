using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Регион-карта: большой гекс из объёмных гексов без просветов.
/// Орбитальная камера (мягкое вращение, Q/E, без лимита отдаления).
/// Плавный и слабый фокус на выбранном гексе. Лесные высоты с шагом.
/// Один гекс — «Воющая пуща» (маркер для зоны волков).
/// Кнопка «Переместиться» → основная сцена, спавн в выбранном гексе.
/// Типы — один файл HexTypes. На гекс не пишется.
/// Сначала линия дороги, потом префаб типа (HexContent).
/// </summary>
public class RegionHexMap : MonoBehaviour
{
    [Header("Сетка")]
    public int radius = 9;
    public float hexSize = 2f;
    public float heightStep = 0.25f;
    public float forestBase = 2.2f;
    public float forestVariation = 0.35f;
    public int seed = 42;

    [Header("Вид")]
    public Material hexMaterial;
    public Color selectedColor = new Color(1f, 0.55f, 0.15f, 1f);
    public Color nearFaceTint = new Color(1.25f, 1.2f, 1.05f, 1f);
    public Color howlingColor = new Color(0.35f, 0.25f, 0.45f, 1f);

    [Header("Камера")]
    public float orbitDistance = 32f;
    public float orbitHeight = 16f;
    public float focusDistance = 14f;
    public float rotateSpeed = 0.08f;
    public float zoomSpeed = 5f;
    public float minDist = 5f;
    public float focusLerp = 1.4f;
    public float keyRotateSpeed = 28f;

    [Header("Переход")]
    public string mainSceneName = "DEMKA";
    public float hexWorldSize = 200f;
    [Tooltip("Строить сетку при запуске сцены RegionMap.")]
    public bool generateOnStart = true;
    [Tooltip("При старте брать новый случайный сид.")]
    public bool randomMapOnStart = false;

    [Header("Типы гексов")]
    [Tooltip("Один файл со всеми типами. Alan Fury → Create Hex Types.")]
    public HexTypes hexTypesAsset;
    [Tooltip("Отступ объектов гекса (ёлки, дома) от края ленты дороги, в мире.")]
    public float contentRoadMargin = 0.12f;
    [Tooltip("Свободный круг вокруг маркера места в центре гекса (деревня, храм, пуща…), в мире.")]
    public float contentMarkerClear = 0.4f;
    [Tooltip("Кусты, камни и бурелом добавляются кодом при построении карты (Play / Построить сетку), меню Create Hex Types не нужно. " +
             "Если в префабе гекса уже есть слоты «кусты» / «камни» / «бурелом» — дублей нет. Болото без записи в HexTypes получает камни тоже кодом.")]
    public bool autoExtras = true;

    [Header("Поверхность гексов (шум и бленд)")]
    [Tooltip("Лёгкий шум цвета, тон по типу и мягкий бленд к соседям по краю. false — цвета как раньше (плоские пятна).")]
    public bool softSurface = true;
    [Tooltip("Шум яркости гекса (±доля). Perlin по (q, r) плюс немного хеша. 0 — выключено.")]
    [Range(0f, 0.3f)] public float surfaceNoise = 0.10f;
    [Tooltip("Шум тепла: красный ↑ / синий ↓ или наоборот (±доля).")]
    [Range(0f, 0.2f)] public float surfaceWarmth = 0.05f;
    [Tooltip("Масштаб Perlin по гексам: меньше = плавнее, крупнее пятна.")]
    public float surfaceNoiseScale = 0.35f;
    [Tooltip("Сила тона по типу: чаща холоднее и темнее, роща теплее и светлее, поляна светлее, болото синее, деревня коричневее. 0 — без тона, 1 — по умолчанию.")]
    [Range(0f, 1.5f)] public float typeToneStrength = 1f;
    [Tooltip("Край гекса (шесть призм вокруг центра) смешивается со средним цветом соседей на эту долю. Воющая пуща не смешивается.")]
    [Range(0f, 1f)] public float edgeBlend = 0.35f;
    [Tooltip("Вариация внутри гекса: призмы края чередуются темнее / светлее на ±эту долю.")]
    [Range(0f, 0.2f)] public float innerVariation = 0.05f;

    private readonly List<HexCell> _cells = new List<HexCell>(256);
    private HexCell _selected;
    private HexCell _howling;
    private Camera _cam;
    private Light _sun;

    private float _yaw = 20f;
    private float _pitch = 35f;
    private float _dist;
    private Vector3 _lookAt;
    private Vector3 _orbitLookAt;
    private bool _focused;
    private Vector3 _focusPoint;

    public class HexCell
    {
        public int q;
        public int r;
        public float height;
        public GameObject go;
        public Material mat;
        public Color baseColor;
        public Vector3[] sideNormals;
        public string kind = "лес";
        public bool road;
        public Vector3 roadDir = Vector3.forward;
        public List<GameObject> subs = new List<GameObject>();
        public Material centerMat;
        // Мягкая поверхность: общие материалы края гекса (A/B чередуются по призмам), цвет края = бленд с соседями.
        public Material edgeMat;
        public Material edgeMatB;
        public Color edgeColor;
        public int centerSmallQ;
        public int centerSmallR;
    }

    HexCell _village;
    HexCell _temple;
    HexCell _cemetery;
    HexCell _swamp;
    readonly List<HexCell> _road = new List<HexCell>();

    // Малые призмы (sub_sq_sr, N=7 на региональный гекс): ключ — малые axial-координаты.
    readonly Dictionary<Vector2Int, GameObject> _smallCells = new Dictionary<Vector2Int, GameObject>(1400);
    Dictionary<Vector2Int, HexCell> _groups;
    // Цепочка малых гексов, по центрам которых идёт лента дороги (деревня → храм).
    readonly List<Vector2Int> _roadSmall = new List<Vector2Int>();

    [Header("Дорога")]
    [Tooltip("Ширина ленты дороги в долях малого гекса. Было 0.85 (≈0.57 при hexSize=2), стало вдвое тоньше.")]
    public float roadWidthSmall = 0.425f;
    [Tooltip("Подъём ленты над верхом малой призмы.")]
    public float roadLift = 0.03f;

    void Start()
    {
        string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        bool isRegionScene = scene.IndexOf("Region", System.StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isRegionScene)
        {
            enabled = false;
            return;
        }
        if (!generateOnStart) return;

        EnsureCamera();
        EnsureLight();
        _dist = orbitDistance;
        _lookAt = Vector3.zero;
        _orbitLookAt = Vector3.zero;

        if (randomMapOnStart)
            seed = UnityEngine.Random.Range(1, 999999);

        Generate();
        UpdateCameraImmediate();
    }

    [ContextMenu("Построить сетку")]
    public void BuildNowMenu() => BuildNow(false);

    [ContextMenu("Случайная карта")]
    public void BuildRandomMenu() => BuildNow(true);

    /// <summary>Явный вызов: построить (или перестроить) сетку.</summary>
    public void BuildNow(bool newRandomSeed = false)
    {
        if (newRandomSeed)
            seed = UnityEngine.Random.Range(1, 999999);
        EnsureCamera();
        EnsureLight();
        Generate();
        UpdateCameraImmediate();
    }

    void Update()
    {
        HandleInput();
        UpdateCamera();
        UpdateNearFaces();
    }

    void HandleInput()
    {
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (_selected != null) MoveToSelected();
        }

        if (Input.GetKeyDown(KeyCode.Escape))
            Deselect();

        if (Input.GetKey(KeyCode.Q)) _yaw -= keyRotateSpeed * Time.deltaTime;
        if (Input.GetKey(KeyCode.E)) _yaw += keyRotateSpeed * Time.deltaTime;

        if (Input.GetMouseButton(1) || Input.GetMouseButton(2))
        {
            _yaw += Input.GetAxis("Mouse X") * rotateSpeed * 80f;
            _pitch -= Input.GetAxis("Mouse Y") * rotateSpeed * 80f;
            _pitch = Mathf.Clamp(_pitch, 6f, 78f);
        }

        float scroll = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(scroll) > 0.001f)
        {
            _dist -= scroll * zoomSpeed * (_focused ? 10f : 14f);
            if (_dist < minDist) _dist = minDist;
        }

        if (_selected != null && Input.GetMouseButtonUp(0) && MouseOver(ButtonRect()))
        {
            _debug = "кнопка нажата";
            Debug.Log("RegionHexMap: клик Переместиться");
            MoveToSelected();
            return;
        }

        if (Input.GetMouseButtonDown(0) && _cam != null && !MouseOverInfo())
        {
            var ray = _cam.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out var hit, 400f))
            {
                var cell = FindCellFromHit(hit.collider.gameObject);
                if (cell != null)
                {
                    if (_selected == cell)
                        Deselect();
                    else
                        Select(cell);
                    return;
                }
            }
            if (_focused) Deselect();
        }
    }

    string _debug = "ожидание";

    static Rect StatusRect() => new Rect(16, 16, 420, 28);
    static Rect PanelRect() => new Rect(16, 52, 300, 220);
    static Rect ButtonRect() => new Rect(28, 228, 276, 32);

    bool MouseOver(Rect r)
    {
        Vector2 m = Input.mousePosition;
        m.y = Screen.height - m.y;
        return r.Contains(m);
    }

    bool MouseOverInfo()
    {
        return MouseOver(StatusRect()) || MouseOver(PanelRect()) || MouseOver(ButtonRect());
    }

    void OnGUI()
    {
        GUI.Box(StatusRect(), _debug);

        if (_selected == null) return;
        var r = PanelRect();
        GUI.Box(r, "");

        float y = r.y + 8;
        string name = _selected == _howling
            ? RegionLayout.VegetationKindAt(_selected.q, _selected.r) + " (" + _selected.kind + ")"
            : _selected.kind;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Гекс   q = {_selected.q}    r = {_selected.r}"); y += 20;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Тип    {name}"); y += 20;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Высота {_selected.height:0.0}"); y += 20;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), _focused ? "фокус" : "орбита"); y += 20;
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 20), $"Сцена  {mainSceneName}"); y += 20;
        string point = SpecificPointName(_selected);
        GUI.Label(new Rect(r.x + 10, y, r.width - 20, 36), string.IsNullOrEmpty(point)
            ? "Спавн  центр района"
            : $"Спавн  {point}\n(или центр, если точки нет)");

        var btn = ButtonRect();
        bool over = MouseOver(btn);
        var prev = GUI.color;
        if (over) GUI.color = new Color(1f, 0.85f, 0.4f);
        if (GUI.Button(btn, "Переместиться"))
        {
            _debug = "кнопка нажата";
            Debug.Log("RegionHexMap: клик Переместиться (GUI)");
            MoveToSelected();
        }
        GUI.color = prev;
    }

    static string SpecificPointName(HexCell cell)
    {
        if (cell == null) return null;
        string k = cell.kind;
        if (k == "лес" || k == "роща" || k == "чаща" || k == "поляна" || k == "темный лес") return null;
        return k;
    }

    bool _moving;

    void MoveToSelected()
    {
        if (_moving || _selected == null)
        {
            if (_selected == null) Debug.LogWarning("RegionHexMap: гекс не выбран");
            return;
        }
        _moving = true;
        string point = SpecificPointName(_selected);
        var c = RegionLayout.CenterSmall(_selected.q, _selected.r);
        HexSpawnRequest.Set(c.x, c.y, _selected.height, seed, hexWorldSize, point);
        string scene = mainSceneName;
        if (string.IsNullOrEmpty(scene) || !Application.CanStreamedLevelBeLoaded(scene))
        {
            if (Application.CanStreamedLevelBeLoaded("DEMKA"))
                scene = "DEMKA";
            else
            {
                _moving = false;
                Debug.LogError($"RegionHexMap: не могу загрузить «{mainSceneName}». " +
                               "В инспекторе Main Scene Name поставь DEMKA. Сцена уже есть в Build Settings.");
                return;
            }
        }
        Debug.Log($"RegionHexMap: переход в {scene}, гекс {_selected.q},{_selected.r} ({_selected.kind}), точка={(point ?? "центр")}");
        SceneManager.LoadScene(scene);
    }

    public void Generate()
    {
        Clear();
        RegionLayout.RegionRadius = radius;
        var rnd = new System.Random(seed);

        CreateSmallFieldAndGroup(rnd);

        if (_cells.Count > 0)
        {
            var c = _cells[_cells.Count / 2];
            _orbitLookAt = c.go.transform.position;
            _orbitLookAt.y = 0f;
            _lookAt = _orbitLookAt;
        }
        PlaceSitesAndRoad();
    }

    void CreateSmallFieldAndGroup(System.Random rnd)
    {
        float small = hexSize / 3f;
        int span = radius * 2 + 2;
        var fieldObj = new GameObject("HexField");
        fieldObj.transform.SetParent(transform, false);

        var groups = new Dictionary<Vector2Int, HexCell>();

        for (int sq = -span; sq <= span; sq++)
        {
            int r1 = Mathf.Max(-span, -sq - span);
            int r2 = Mathf.Min(span, -sq + span);
            for (int sr = r1; sr <= r2; sr++)
            {
                // Родитель по решётке плотности 1/7 (N=7, i=2, j=1)
                float fQ = (3f * sq + sr) / 7f;
                float fR = (-sq + 2f * sr) / 7f;
                int Q = Mathf.RoundToInt(fQ);
                int R = Mathf.RoundToInt(fR);

                var key = new Vector2Int(Q, R);
                if (!groups.TryGetValue(key, out var cell))
                {
                    cell = CreateHex(Q, R, rnd, small);
                    groups[key] = cell;
                    _cells.Add(cell);
                }

                float x = small * (Mathf.Sqrt(3f) * sq + Mathf.Sqrt(3f) * 0.5f * sr);
                float z = small * (1.5f * sr);
                float yJitter = ((sq * 13 + sr * 7) & 3) * 0.002f;

                var child = new GameObject($"sub_{sq}_{sr}");
                child.transform.SetParent(fieldObj.transform, false);
                child.transform.position = new Vector3(x, cell.height * 0.5f + yJitter, z);

                var mf = child.AddComponent<MeshFilter>();
                var mr = child.AddComponent<MeshRenderer>();
                var mc = child.AddComponent<MeshCollider>();
                var mesh = HexMesh.Prism(small * 1.0f, cell.height);
                mf.sharedMesh = mesh;
                mc.sharedMesh = mesh;
                mc.enabled = true;

                // Центр группы — тот, чьи координаты совпадают с центром клетки
                bool isCenter = (sq == cell.centerSmallQ && sr == cell.centerSmallR);
                mr.sharedMaterial = cell.mat;

                var tag = child.AddComponent<HexSubTag>();
                tag.parentCell = cell;
                tag.smallQ = sq;
                tag.smallR = sr;
                tag.isCenter = isCenter;
                cell.subs.Add(child);
                _smallCells[new Vector2Int(sq, sr)] = child;
            }
        }

        _groups = groups;
        SmoothEdgeHeights(groups, small);
    }

    void SmoothEdgeHeights(Dictionary<Vector2Int, HexCell> groups, float small)
    {
        const float maxDelta = 0.35f;
        foreach (var cell in _cells)
        {
            if (cell.subs == null) continue;
            for (int i = 0; i < cell.subs.Count; i++)
            {
                var ch = cell.subs[i];
                if (ch == null) continue;
                var tag = ch.GetComponent<HexSubTag>();
                if (tag == null || tag.isCenter) continue;

                int dq = tag.smallQ - cell.centerSmallQ;
                int dr = tag.smallR - cell.centerSmallR;
                if (dq == 0 && dr == 0) continue;

                // Ближайшая соседняя клетка в этом направлении
                var neighKey = new Vector2Int(cell.q + dq, cell.r + dr);
                if (!groups.TryGetValue(neighKey, out var neigh) || neigh == null) continue;

                float ownH = cell.height;
                float neighH = neigh.height;
                float blended = Mathf.Lerp(ownH, neighH, 0.45f);
                float limited = Mathf.Clamp(blended, ownH - maxDelta, ownH + maxDelta);

                var pos = ch.transform.position;
                pos.y = limited * 0.5f;
                ch.transform.position = pos;

                var mf = ch.GetComponent<MeshFilter>();
                var mc = ch.GetComponent<MeshCollider>();
                if (mf != null)
                {
                    var mesh = HexMesh.Prism(small * 1.0f, limited);
                    mf.sharedMesh = mesh;
                    if (mc != null) mc.sharedMesh = mesh;
                }
            }
        }
    }

    HexCell CreateHex(int q, int r, System.Random rnd, float small)
    {
        // Единая детерминированная высота по координатам (q, r) — синхронно с LocationStream.HexHeight.
        float h = RegionLayout.HexBaseHeight(seed, q, r, forestBase, forestVariation, heightStep);

        // Позиция клетки — в центре её семёрки
        var cs = RegionLayout.CenterSmall(q, r);
        int cq = cs.x;
        int cr = cs.y;
        var pos = AxialToWorldScaled(cq, cr, small);
        pos.y = h * 0.5f;

        var go = new GameObject($"Hex_{q}_{r}");
        go.transform.SetParent(transform, false);
        go.transform.position = pos;

        var mat = hexMaterial != null ? new Material(hexMaterial) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
        if (mat.shader == null || mat.shader.name.Contains("Error"))
            mat = new Material(Shader.Find("Standard"));

        var col = Color.HSVToRGB(Mathf.Repeat(q * 0.04f + r * 0.06f + 0.35f, 1f), 0.28f, 0.55f);
        mat.color = col;

        var mc = go.AddComponent<MeshCollider>();
        var mesh = HexMesh.Prism(small * 2.5f, h);
        mc.sharedMesh = mesh;

        var cell = new HexCell
        {
            q = q,
            r = r,
            height = h,
            go = go,
            mat = mat,
            baseColor = col,
            sideNormals = BuildSideNormals(go.transform),
            centerSmallQ = cq,
            centerSmallR = cr
        };
        return cell;
    }

    static Vector3 AxialToWorldScaled(int q, int r, float size)
    {
        float x = size * (Mathf.Sqrt(3f) * q + Mathf.Sqrt(3f) * 0.5f * r);
        float z = size * (1.5f * r);
        return new Vector3(x, 0f, z);
    }

    void BlendBorders()
    {
        float ideal = hexSize / 3f;
        float smallSize = ideal * 1.06f;
        float maxShift = ideal * 0.06f;
        int[] dq = { 0, 1, 1, 0, -1, -1, 0 };
        int[] dr = { 0, 0, -1, -1, 0, 1, 1 };

        for (int ci = 0; ci < _cells.Count; ci++)
        {
            var cell = _cells[ci];
            if (cell.go == null) continue;
            for (int dir = 1; dir < 7; dir++)
            {
                int nq = cell.q + dq[dir];
                int nr = cell.r + dr[dir];
                var neigh = FindCell(nq, nr);
                if (neigh == null) continue;
                float dh = neigh.height - cell.height;
                if (Mathf.Abs(dh) < 0.02f) continue;

                string name = $"sub_{dq[dir]}_{dr[dir]}";
                var child = cell.go.transform.Find(name);
                if (child == null) continue;

                var dirOff = AxialToWorld(dq[dir], dr[dir]);
                dirOff *= (ideal / hexSize);
                if (dirOff.sqrMagnitude < 0.0001f) continue;
                var dirN = dirOff.normalized;

                float shift = Mathf.Clamp(Mathf.Abs(dh) * 0.15f, 0f, maxShift);
                var lp = child.localPosition;
                lp.x += dirN.x * shift;
                lp.z += dirN.z * shift;

                float blendH = Mathf.Lerp(cell.height, neigh.height, 0.5f);
                var mesh = HexMesh.Prism(smallSize, blendH);
                var mf = child.GetComponent<MeshFilter>();
                var mc = child.GetComponent<MeshCollider>();
                if (mf != null) mf.sharedMesh = mesh;
                if (mc != null) mc.sharedMesh = mesh;

                lp.y = (blendH - cell.height) * 0.5f;
                child.localPosition = lp;
            }
        }
    }

    void PlaceSitesAndRoad()
    {
        RegionLayout.Build(seed);

        _village = FindCell(RegionLayout.Village.x, RegionLayout.Village.y);
        _temple = FindCell(RegionLayout.Temple.x, RegionLayout.Temple.y);
        _cemetery = FindCell(RegionLayout.Cemetery.x, RegionLayout.Cemetery.y);
        _swamp = FindCell(RegionLayout.Swamp.x, RegionLayout.Swamp.y);

        LevelRoadHexes();
        PaintSite(_village, "населенный пункт", new Color(0.75f, 0.62f, 0.35f), PrimitiveType.Cube);
        PaintSite(_temple, "старый храм", new Color(0.85f, 0.82f, 0.7f), PrimitiveType.Cylinder);
        PaintSite(_cemetery, "погост", new Color(0.55f, 0.55f, 0.6f), PrimitiveType.Cube);
        PaintSite(_swamp, "болото", new Color(0.25f, 0.38f, 0.28f), PrimitiveType.Sphere);

        PlaceHowlingNearRoad();
        PaintZones();
        ApplySurfaceVariation(); // после покраски зон и мест: шум, тон по типу, бленд к соседям
        DrawRoadRibbon();
        AddSiteLabels();
        ApplyHexTypes();
    }

    void PaintZones()
    {
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            if (c.kind != "лес") continue;
            var z = RegionLayout.ZoneForHex(c.q, c.r);
            Color col;
            switch (z)
            {
                case NaturePlacement.Zone.Grove: col = new Color(0.55f, 0.72f, 0.38f); c.kind = "роща"; break;
                case NaturePlacement.Zone.Thicket: col = new Color(0.18f, 0.32f, 0.16f); c.kind = "чаща"; break;
                case NaturePlacement.Zone.DarkForest: col = new Color(0.16f, 0.26f, 0.2f); c.kind = "темный лес"; break;
                case NaturePlacement.Zone.Clearing: col = new Color(0.62f, 0.64f, 0.38f); c.kind = "поляна"; break;
                default: col = new Color(0.28f, 0.48f, 0.26f); break;
            }
            c.baseColor = col;
            if (c.mat != null) c.mat.color = col;
            if (c.centerMat != null) c.centerMat.color = Color.Lerp(col, Color.white, 0.35f);
        }
    }

    // ---- Мягкая поверхность: шум цвета гекса, тон по типу, бленд края к соседям ----
    // Высоты, SmoothEdgeHeights и PaintZones не трогаются: всё идёт ПОСЛЕ покраски, меняется только baseColor и материалы призм.
    // Материалов на гекс 3 (центр / край A / край B), общие для призм гекса — не по материалу на призму.

    static readonly int[] NbQ = { 1, 1, 0, -1, -1, 0 };
    static readonly int[] NbR = { 0, -1, -1, 0, 1, 1 };

    static float HexHash01(int q, int r, int s)
    {
        unchecked
        {
            uint h = (uint)(q * 374761393 + r * 668265263 + s * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) * (1f / 4294967295f);
        }
    }

    /// <summary>Множитель цвета по типу гекса (до typeToneStrength). Воющая пуща, храм, погост — без тона.</summary>
    static Color TypeTone(string kind)
    {
        switch (kind)
        {
            case "чаща": return new Color(0.86f, 0.95f, 1.06f);            // холоднее и темнее
            case "темный лес": return new Color(0.92f, 0.97f, 1.04f);       // чуть холоднее
            case "роща": return new Color(1.10f, 1.06f, 0.90f);             // теплее и светлее
            case "поляна": return new Color(1.20f, 1.15f, 1.00f);           // ещё светлее
            case "болото": return new Color(0.88f, 1.00f, 1.20f);           // синеватое
            case "населенный пункт": return new Color(1.08f, 0.97f, 0.84f); // коричневатое
            default: return Color.white;
        }
    }

    void ApplySurfaceVariation()
    {
        if (!softSurface) return;
        float s = Mathf.Max(0.01f, surfaceNoiseScale);
        float off = 40f + (seed % 1000) * 0.173f;

        // 1) шум и тон по типу -> baseColor (Воющая пуща остаётся как есть)
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            if (c == null || c == _howling) continue;
            float n = Mathf.PerlinNoise((c.q + 30) * s + off, (c.r + 30) * s + off);
            float h = HexHash01(c.q, c.r, seed);
            float b = ((n * 0.75f + h * 0.25f) - 0.5f) * 2f * surfaceNoise;
            float w = (Mathf.PerlinNoise((c.q + 30) * s + off + 91.7f, (c.r + 30) * s + off + 17.3f) - 0.5f) * 2f * surfaceWarmth;
            var tone = TypeTone(c.kind);
            float k = typeToneStrength;
            var col = c.baseColor;
            col.r *= (1f + (tone.r - 1f) * k) * (1f + b + w);
            col.g *= (1f + (tone.g - 1f) * k) * (1f + b);
            col.b *= (1f + (tone.b - 1f) * k) * (1f + b - w);
            col.r = Mathf.Clamp01(col.r); col.g = Mathf.Clamp01(col.g); col.b = Mathf.Clamp01(col.b);
            c.baseColor = col;
            if (c.mat != null) c.mat.color = col;
            if (c.centerMat != null) c.centerMat.color = Color.Lerp(col, Color.white, 0.35f);
        }

        // 2) цвет края = бленд к среднему соседей (по уже готовым baseColor; Воющая пуща в среднее не входит)
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            if (c == null || c.mat == null) continue;
            c.edgeColor = c.baseColor;
            if (c == _howling) continue; // без своих материалов края: вид пущи прежний
            Color sum = Color.black; int cnt = 0;
            if (_groups != null)
            {
                for (int d = 0; d < 6; d++)
                {
                    if (!_groups.TryGetValue(new Vector2Int(c.q + NbQ[d], c.r + NbR[d]), out var nb) || nb == null || nb == _howling) continue;
                    sum += nb.baseColor; cnt++;
                }
            }
            if (cnt > 0) c.edgeColor = Color.Lerp(c.baseColor, sum / cnt, edgeBlend);
            c.edgeColor.a = 1f;

            if (c.edgeMat == null) c.edgeMat = new Material(c.mat) { name = c.mat.name + "_edgeA" };
            if (c.edgeMatB == null) c.edgeMatB = new Material(c.mat) { name = c.mat.name + "_edgeB" };
            ApplyEdgeColors(c, Color.white, false);
            AssignPrismMaterials(c);
        }
    }

    Material PrismMaterial(HexCell cell, HexSubTag tag)
    {
        if (cell.edgeMat == null || tag == null || tag.isCenter) return cell.mat;
        unchecked
        {
            int h = tag.smallQ * 73856093 ^ tag.smallR * 19349663;
            h ^= h >> 13;
            return (h & 1) == 0 ? cell.edgeMat : cell.edgeMatB;
        }
    }

    void AssignPrismMaterials(HexCell cell)
    {
        if (cell == null || cell.subs == null) return;
        for (int i = 0; i < cell.subs.Count; i++)
        {
            var ch = cell.subs[i];
            if (ch == null) continue;
            var mr = ch.GetComponent<MeshRenderer>();
            if (mr == null) continue;
            mr.sharedMaterial = PrismMaterial(cell, ch.GetComponent<HexSubTag>());
        }
    }

    /// <summary>Цвета материалов края (A чуть темнее, B чуть светлее). Выбранный гекс — selectedColor, как раньше у всего гекса.</summary>
    void ApplyEdgeColors(HexCell cell, Color tint, bool sel)
    {
        if (cell == null || cell.edgeMat == null) return;
        Color e = sel ? selectedColor : cell.edgeColor;
        float v = sel ? 0f : innerVariation;
        cell.edgeMat.color = Scale(e, 1f - v) * tint;
        if (cell.edgeMatB != null) cell.edgeMatB.color = Scale(e, 1f + v) * tint;
    }

    static Color Scale(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }

    void PaintSite(HexCell cell, string kind, Color color, PrimitiveType marker)
    {
        if (cell == null) return;
        cell.kind = kind;
        cell.baseColor = color;
        if (cell.mat != null) cell.mat.color = color;
        if (cell.centerMat != null) cell.centerMat.color = Color.Lerp(color, Color.white, 0.35f);
        var m = GameObject.CreatePrimitive(marker);
        m.name = kind;
        m.transform.SetParent(cell.go.transform, false);
        m.transform.localPosition = new Vector3(0f, cell.height * 0.5f + 0.55f, 0f);
        m.transform.localScale = marker == PrimitiveType.Cube
            ? new Vector3(0.45f, 0.7f, 0.45f)
            : new Vector3(0.4f, 0.5f, 0.4f);
        var mr = m.GetComponent<MeshRenderer>();
        if (mr != null) mr.material.color = color * 1.15f;
        var col = m.GetComponent<Collider>();
        if (col != null) Destroy(col);
    }

    void LevelRoadHexes()
    {
        _road.Clear();
        if (_village == null || _temple == null) return;

        // Road membership is independent of vegetation kind, shared with the world layout.
        var path = new List<Vector2Int> { RegionLayout.Village };
        path.AddRange(RegionLayout.Road);
        path.Add(RegionLayout.Temple);
        float sum = 0f;
        int count = 0;
        foreach (var p in path)
        {
            var cell = FindCell(p.x, p.y);
            if (cell == null) continue;
            sum += cell.height;
            count++;
        }
        if (count == 0) return;
        float roadH = Mathf.Max(heightStep, Mathf.Round((sum / count) / heightStep) * heightStep);
        foreach (var p in path)
        {
            var cell = FindCell(p.x, p.y);
            if (cell == null) continue;
            SetHexHeight(cell, roadH);
            cell.road = true;
            cell.roadDir = _temple.go.transform.position - _village.go.transform.position;
            _road.Add(cell);
        }
        // Выровненные дорожные гексы снова мягко стыкуем с соседями (как при постройке поля).
        if (_groups != null) SmoothEdgeHeights(_groups, hexSize / 3f);
    }

    HexCell FindCellBySmall(int sq, int sr)
    {
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            if (c.subs == null) continue;
            for (int k = 0; k < c.subs.Count; k++)
            {
                var tag = c.subs[k] != null ? c.subs[k].GetComponent<HexSubTag>() : null;
                if (tag != null && tag.smallQ == sq && tag.smallR == sr) return c;
            }
        }
        return null;
    }

    void SetHexHeight(HexCell cell, float h)
    {
        cell.height = h;
        var p = cell.go.transform.position;
        p.y = h * 0.5f;
        cell.go.transform.position = p;
        float small = hexSize / 3f;
        // Видимые призмы — малые гексы в HexField (cell.subs), не дети cell.go.
        // Раньше выравнивались только дети cell.go (их нет), призмы оставались на старой высоте,
        // и лента на cell.height проваливалась в более высокие малые гексы.
        for (int i = 0; i < cell.subs.Count; i++)
        {
            var ch = cell.subs[i];
            if (ch == null) continue;
            var mf = ch.GetComponent<MeshFilter>();
            var mc = ch.GetComponent<MeshCollider>();
            if (mf == null) continue;
            var mesh = HexMesh.Prism(small * 1.0f, h);
            mf.sharedMesh = mesh;
            if (mc != null) mc.sharedMesh = mesh;
            var tag = ch.GetComponent<HexSubTag>();
            float yJitter = tag != null ? ((tag.smallQ * 13 + tag.smallR * 7) & 3) * 0.002f : 0f;
            var lp = ch.transform.position;
            lp.y = h * 0.5f + yJitter;
            ch.transform.position = lp;
        }
        var bc = cell.go.GetComponent<MeshCollider>();
        if (bc != null) bc.sharedMesh = HexMesh.Prism(small * 2.5f, h);
        cell.sideNormals = BuildSideNormals(cell.go.transform);
    }

    static readonly int[] SmallDq = { 1, 1, 0, -1, -1, 0 };
    static readonly int[] SmallDr = { 0, -1, -1, 0, 1, 1 };

    /// <summary>
    /// Лента дороги по цепочке соседних МАЛЫХ гексов (призм, N=7 на региональный гекс):
    /// центр малого гекса → центр соседнего малого гекса. Не по центрам больших гексов
    /// и не вдоль стыков больших. Высота — верх реальной призмы под каждой точкой.
    /// </summary>
    void DrawRoadRibbon()
    {
        if (_village == null || _temple == null) return;
        float small = hexSize / 3f;
        BuildRoadSmallChain();
        if (_roadSmall.Count < 2) return;

        var points = new List<Vector3>(_roadSmall.Count * 2);
        for (int i = 0; i < _roadSmall.Count; i++)
        {
            var key = _roadSmall[i];
            float top = SmallTop(key);
            var c = SmallCenter(key.x, key.y, small);
            c.y = top + roadLift;
            points.Add(transform.InverseTransformPoint(c));
            if (i + 1 < _roadSmall.Count)
            {
                // На общей грани двух малых гексов — по более высокой призме: лента не уходит под соседа.
                var next = _roadSmall[i + 1];
                var e = (c + SmallCenter(next.x, next.y, small)) * 0.5f;
                e.y = Mathf.Max(top, SmallTop(next)) + roadLift;
                points.Add(transform.InverseTransformPoint(e));
            }
        }

        var go = new GameObject("Road");
        go.transform.SetParent(transform, false);
        var mf = go.AddComponent<MeshFilter>();
        var mr = go.AddComponent<MeshRenderer>();
        mf.sharedMesh = RibbonMesh(points, small * roadWidthSmall);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var mat = hexMaterial != null ? new Material(hexMaterial) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
        if (mat.shader == null || mat.shader.name.Contains("Error"))
            mat = new Material(Shader.Find("Standard"));
        mat.color = new Color(0.45f, 0.36f, 0.22f);
        mr.sharedMaterial = mat;
    }

    Vector3 SmallCenter(int sq, int sr, float small)
    {
        var go = _smallCells.TryGetValue(new Vector2Int(sq, sr), out var g) ? g : null;
        if (go != null) { var p = go.transform.position; p.y = 0f; return p; }
        return AxialToWorldScaled(sq, sr, small); // призмы ставятся в мировых координатах поля
    }

    /// <summary>Верх реальной малой призмы в мире (меш + позиция), после выравнивания и сглаживания.</summary>
    float SmallTop(Vector2Int key)
    {
        if (_smallCells.TryGetValue(key, out var go) && go != null)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                return go.transform.TransformPoint(new Vector3(0f, mf.sharedMesh.bounds.max.y, 0f)).y;
            return go.transform.position.y;
        }
        return 0f;
    }

    HexCell ParentOfSmall(Vector2Int key)
    {
        if (_smallCells.TryGetValue(key, out var go) && go != null)
        {
            var tag = go.GetComponent<HexSubTag>();
            if (tag != null) return tag.parentCell;
        }
        return null;
    }

    /// <summary>
    /// Для каждой пары соседних дорожных региональных гексов — кратчайший путь по соседним малым гексам
    /// от центрального малого одного до центрального малого другого (A*). Шаг внутри пары — 1,
    /// выход в чужой большой гекс — дорого; малые гексы, у которых соседи из третьего большого гекса
    /// (стык трёх больших), и отход от оси центр→центр — штраф. Так лента идёт центр→центр
    /// малых гексов поперёк стыка больших, а не вдоль него.
    /// </summary>
    void BuildRoadSmallChain()
    {
        _roadSmall.Clear();
        if (_road.Count == 0) return;
        float small = hexSize / 3f;
        var start = new Vector2Int(_road[0].centerSmallQ, _road[0].centerSmallR);
        _roadSmall.Add(start);
        for (int i = 0; i + 1 < _road.Count; i++)
        {
            var a = _road[i];
            var b = _road[i + 1];
            var from = new Vector2Int(a.centerSmallQ, a.centerSmallR);
            var to = new Vector2Int(b.centerSmallQ, b.centerSmallR);
            var seg = SmallPath(from, to, a, b, small);
            for (int k = 1; k < seg.Count; k++)
                if (_roadSmall[_roadSmall.Count - 1] != seg[k]) _roadSmall.Add(seg[k]);
        }
    }

    List<Vector2Int> SmallPath(Vector2Int from, Vector2Int to, HexCell a, HexCell b, float small)
    {
        var result = new List<Vector2Int>();
        if (!_smallCells.ContainsKey(from) || !_smallCells.ContainsKey(to))
        {
            result.Add(from);
            result.Add(to);
            return result;
        }
        var axisA = AxialToWorldScaled(from.x, from.y, 1f);
        var axisB = AxialToWorldScaled(to.x, to.y, 1f);
        var open = new List<Vector2Int> { from };
        var g = new Dictionary<Vector2Int, float> { [from] = 0f };
        var came = new Dictionary<Vector2Int, Vector2Int>();
        var closed = new HashSet<Vector2Int>();
        int guard = 4000;
        while (open.Count > 0 && guard-- > 0)
        {
            int bi = 0;
            float bf = float.MaxValue;
            for (int i = 0; i < open.Count; i++)
            {
                var o = open[i];
                float f = g[o] + HexDist(o.x, o.y, to.x, to.y);
                if (f < bf - 1e-5f || (Mathf.Abs(f - bf) <= 1e-5f && (o.x < open[bi].x || (o.x == open[bi].x && o.y < open[bi].y))))
                {
                    bf = f;
                    bi = i;
                }
            }
            var cur = open[bi];
            open.RemoveAt(bi);
            if (cur == to) break;
            if (!closed.Add(cur)) continue;
            for (int d = 0; d < 6; d++)
            {
                var n = new Vector2Int(cur.x + SmallDq[d], cur.y + SmallDr[d]);
                if (!_smallCells.ContainsKey(n) || closed.Contains(n)) continue;
                var owner = ParentOfSmall(n);
                float step = 1f;
                if (owner != a && owner != b) step += 3f;               // чужой большой гекс — объезд дорогой ценой
                if (IsTripleJoint(n, a, b)) step += 0.6f;               // угол трёх больших гексов
                var w = AxialToWorldScaled(n.x, n.y, 1f);
                step += 0.35f * DistToSegmentXZ(w, axisA, axisB);       // держимся оси центр→центр
                float ng = g[cur] + step;
                if (g.TryGetValue(n, out var old) && old <= ng) continue;
                g[n] = ng;
                came[n] = cur;
                open.Add(n);
            }
        }
        if (!came.ContainsKey(to))
        {
            result.Add(from);
            result.Add(to);
            return result;
        }
        var c = to;
        result.Add(c);
        while (c != from)
        {
            c = came[c];
            result.Add(c);
        }
        result.Reverse();
        return result;
    }

    bool IsTripleJoint(Vector2Int key, HexCell a, HexCell b)
    {
        for (int d = 0; d < 6; d++)
        {
            var o = ParentOfSmall(new Vector2Int(key.x + SmallDq[d], key.y + SmallDr[d]));
            if (o != null && o != a && o != b) return true;
        }
        return false;
    }

    static float DistToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
    {
        float abx = b.x - a.x, abz = b.z - a.z;
        float apx = p.x - a.x, apz = p.z - a.z;
        float ab2 = abx * abx + abz * abz;
        float t = ab2 > 1e-6f ? Mathf.Clamp01((apx * abx + apz * abz) / ab2) : 0f;
        float dx = p.x - (a.x + abx * t), dz = p.z - (a.z + abz * t);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static Mesh RibbonMesh(List<Vector3> line, float width)
    {
        int n = line.Count;
        if (n < 2) return new Mesh();
        var mesh = new Mesh();
        mesh.name = "RoadRibbon";
        var verts = new Vector3[n * 2];
        var tris = new int[(n - 1) * 6];
        float half = width * 0.5f;
        Vector3 prevSide = Vector3.right;
        for (int i = 0; i < n; i++)
        {
            var prev = line[Mathf.Max(0, i - 1)];
            var next = line[Mathf.Min(n - 1, i + 1)];
            var tan = next - prev;
            tan.y = 0f;
            if (tan.sqrMagnitude < 0.0001f) tan = Vector3.forward;
            tan.Normalize();
            var side = new Vector3(-tan.z, 0f, tan.x);
            if (Vector3.Dot(side, prevSide) < 0f) side = -side;
            prevSide = side;
            var p = line[i];
            verts[i * 2] = p - side * half;
            verts[i * 2 + 1] = p + side * half;
        }
        int ti = 0;
        for (int i = 0; i < n - 1; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
            tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
        }
        mesh.vertices = verts;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    void AddSiteLabels()
    {
        AddLabel(_village, "населенный пункт");
        AddLabel(_temple, "храм");
        AddLabel(_howling, "Воющая пуща");
    }

    void AddLabel(HexCell cell, string text)
    {
        if (cell == null || cell.go == null) return;
        var go = new GameObject("Label_" + text);
        go.transform.SetParent(cell.go.transform, false);
        go.transform.localPosition = new Vector3(0f, cell.height * 0.5f + 1.6f, 0f);
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.fontSize = 48;
        tm.characterSize = 0.12f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(1f, 0.95f, 0.75f);
        tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (tm.font == null) tm.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    void PlaceHowlingNearRoad()
    {
        var pick = FindCell(RegionLayout.Howling.x, RegionLayout.Howling.y);
        if (pick == null) pick = FindCell(2, -1);
        if (pick == null) return;

        pick.kind = "Воющая пуща";
        pick.baseColor = howlingColor;
        if (pick.mat != null) pick.mat.color = howlingColor;
        if (pick.centerMat != null) pick.centerMat.color = Color.Lerp(howlingColor, Color.white, 0.35f);
        _howling = pick;
        CreateHowlingMarker(pick.go.transform, pick.height);
        HowlingQ = pick.q;
        HowlingR = pick.r;
    }

    public static int HowlingQ = 2;
    public static int HowlingR = -1;

    HexCell FindCell(int q, int r)
    {
        for (int i = 0; i < _cells.Count; i++)
            if (_cells[i].q == q && _cells[i].r == r) return _cells[i];
        return null;
    }

    void AddCenterLabel(Transform parent, int q, int r, float height)
    {
        var go = new GameObject("label");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, height * 0.5f + 0.15f, 0f);
        var tm = go.AddComponent<TextMesh>();
        tm.text = $"({q},{r})";
        tm.fontSize = 24;
        tm.characterSize = 0.08f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(0.15f, 0.15f, 0.2f, 1f);
        tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (tm.font == null) tm.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null) mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    HexCell FindCellFromHit(GameObject hitGo)
    {
        if (hitGo == null) return null;
        var tag = hitGo.GetComponent<HexSubTag>();
        if (tag != null && tag.parentCell != null) return tag.parentCell;

        var go = hitGo;
        while (go != null)
        {
            for (int i = 0; i < _cells.Count; i++)
                if (_cells[i].go == go) return _cells[i];
            if (go.transform.parent == null) break;
            go = go.transform.parent.gameObject;
        }
        return null;
    }

    void ApplyHexTypes()
    {
        // Ссылка в сцене не задана — берём файл, который создаёт Alan Fury → Create Hex Types
        // (Assets/Alan_Fury/Map/HexTypes/Resources/HexTypes.asset). Сцену не трогаем.
        var types = hexTypesAsset != null ? hexTypesAsset : Resources.Load<HexTypes>("HexTypes");
        if (types == null) return;
        BuildRoadWorldLine();
        if (autoExtras) EnsureExtras(types);
        for (int i = 0; i < _cells.Count; i++)
            ApplyType(types, _cells[i]);
    }

    // Лента дороги в мире (центры малых гексов цепочки), для отступа объектов гекса.
    readonly List<Vector3> _roadWorld = new List<Vector3>();

    void BuildRoadWorldLine()
    {
        _roadWorld.Clear();
        float small = hexSize / 3f;
        for (int i = 0; i < _roadSmall.Count; i++)
            _roadWorld.Add(SmallCenter(_roadSmall[i].x, _roadSmall[i].y, small));
    }

    bool NearRoad(Vector3 w)
    {
        if (_roadWorld.Count == 0) return false;
        float limit = (hexSize / 3f) * roadWidthSmall * 0.5f + contentRoadMargin;
        if (_roadWorld.Count == 1)
            return DistToSegmentXZ(w, _roadWorld[0], _roadWorld[0]) < limit;
        for (int i = 0; i + 1 < _roadWorld.Count; i++)
            if (DistToSegmentXZ(w, _roadWorld[i], _roadWorld[i + 1]) < limit) return true;
        return false;
    }

    bool HasCenterMarker(HexCell cell)
        => cell == _village || cell == _temple || cell == _cemetery || cell == _swamp || cell == _howling;

    /// <summary>Верх реальной малой призмы под мировой точкой (после выравнивания и сглаживания краёв).</summary>
    float GroundTopAt(Vector3 w, float fallback)
    {
        var key = SmallKeyAt(w);
        return _smallCells.ContainsKey(key) ? SmallTop(key) : fallback;
    }

    /// <summary>Малый гекс (axial) под мировой точкой — обратное к AxialToWorldScaled(sq, sr, hexSize/3).</summary>
    Vector2Int SmallKeyAt(Vector3 w)
    {
        float small = hexSize / 3f;
        float q = (Mathf.Sqrt(3f) / 3f * w.x - w.z / 3f) / small;
        float r = (2f / 3f * w.z) / small;
        return HexRound(q, r);
    }

    void ApplyType(HexTypes types, HexCell cell)
    {
        if (cell == null || cell.go == null) return;
        var entry = types.Find(cell.kind);
        HexContent content = null;
        if (entry != null && entry.hexPrefab != null)
        {
            var inst = Instantiate(entry.hexPrefab, cell.go.transform);
            inst.name = cell.kind;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            if (entry.hideBase)
            {
                var mr = cell.go.GetComponent<MeshRenderer>();
                if (mr != null) mr.enabled = false;
            }
            content = inst.GetComponent<HexContent>();
        }
        else if (autoExtras && cell.kind == "болото")
        {
            // Записи в HexTypes нет: пустой контейнер с HexContent только для камней (вид и высоту гекса не меняет).
            var go = new GameObject(cell.kind);
            go.transform.SetParent(cell.go.transform, false);
            content = go.AddComponent<HexContent>();
            content.kind = cell.kind;
            content.minSpacing = 0.14f;
            content.places = new List<HexPlace>();
        }
        if (content != null && autoExtras) AddExtraPlaces(content, cell.kind);
        if (content != null)
        {
            var center = cell.go.transform.position;
            bool marker = HasCenterMarker(cell);
            float fallbackTop = cell.height;
            content.Generate(SeedFor(cell.q, cell.r), hexSize, cell.height * 0.5f, cell.road, cell.roadDir,
                w => GroundTopAt(w, fallbackTop),
                w =>
                {
                    // Только на своих малых призмах: не на соседнем гексе и не за краем поля.
                    if (ParentOfSmall(SmallKeyAt(w)) != cell) return true;
                    if (NearRoad(w)) return true;
                    if (!marker) return false;
                    float dx = w.x - center.x, dz = w.z - center.z;
                    return dx * dx + dz * dz < contentMarkerClear * contentMarkerClear;
                });
        }
    }

    // ---- Кусты, камни, бурелом кодом (без меню Create Hex Types и без AssetDatabase — работает и в билде) ----
    // Слоты добавляются ПОСЛЕ существующих (ёлки, трава, дома), поэтому их раскладка не меняется.
    // Те же числа, что в HexTypesSetup. Если слот с такой подписью уже есть в префабе гекса — не добавляем (нет дублей).

    GameObject _extraRoot;
    readonly List<Material> _extraMats = new List<Material>(3);
    GameObject _xBush, _xRockRound, _xRockBlock, _xWindfall;

    /// <summary>Материал, как у ёлок (тот же шейдер ProPixelizer): первый рендерер префаба из HexTypes, иначе материал карты, иначе null.</summary>
    Material ExtraTemplateMaterial(HexTypes types)
    {
        if (types != null && types.types != null)
        {
            for (int i = 0; i < types.types.Count; i++)
            {
                var e = types.types[i];
                if (e == null || e.hexPrefab == null) continue;
                var hc = e.hexPrefab.GetComponent<HexContent>();
                if (hc == null || hc.places == null) continue;
                for (int k = 0; k < hc.places.Count; k++)
                {
                    var pl = hc.places[k];
                    if (pl == null || pl.prefab == null) continue;
                    var r = pl.prefab.GetComponentInChildren<Renderer>(true);
                    if (r != null && r.sharedMaterial != null) return r.sharedMaterial;
                }
            }
        }
        return hexMaterial;
    }

    Material MakeExtraMaterial(Material template, string name, Color color)
    {
        Material m;
        if (template != null) m = new Material(template);
        else
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            m = new Material(sh);
        }
        m.name = name;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (m.HasProperty("_ID")) m.SetFloat("_ID", 2f); // отдельный ID обводки ProPixelizer, как у ёлок
        m.enableInstancing = true;
        _extraMats.Add(m);
        return m;
    }

    GameObject MakeExtraProp(string name, PrimitiveType shape, Vector3 scale, Vector3 pos, Vector3 euler, Material mat)
    {
        var root = new GameObject(name);
        root.transform.SetParent(_extraRoot.transform, false);
        var prim = GameObject.CreatePrimitive(shape); // общий встроенный меш
        prim.name = "Mesh";
        prim.transform.SetParent(root.transform, false);
        prim.transform.localScale = scale;
        prim.transform.localPosition = pos;
        prim.transform.localEulerAngles = euler;
        prim.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var col = prim.GetComponent<Collider>();
        if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
        return root;
    }

    /// <summary>Шаблоны объектов (в неактивном корне — не рисуются, клоны активны) и три общих материала с GPU Instancing.</summary>
    void EnsureExtras(HexTypes types)
    {
        if (_extraRoot != null) return;
        _extraRoot = new GameObject("ExtraTemplates");
        _extraRoot.transform.SetParent(transform, false);
        _extraRoot.SetActive(false);

        var tpl = ExtraTemplateMaterial(types);
        var bushMat = MakeExtraMaterial(tpl, "Bush_rt", new Color(0.10f, 0.30f, 0.12f));
        var rockMat = MakeExtraMaterial(tpl, "Rock_rt", new Color(0.46f, 0.47f, 0.50f));
        var logMat = MakeExtraMaterial(tpl, "Windfall_rt", new Color(0.33f, 0.22f, 0.13f));
        _xBush = MakeExtraProp("Bush", PrimitiveType.Sphere, new Vector3(0.30f, 0.20f, 0.30f), new Vector3(0f, 0.07f, 0f), Vector3.zero, bushMat);
        _xRockRound = MakeExtraProp("Rock_Round", PrimitiveType.Sphere, new Vector3(0.17f, 0.11f, 0.15f), new Vector3(0f, 0.035f, 0f), Vector3.zero, rockMat);
        _xRockBlock = MakeExtraProp("Rock_Block", PrimitiveType.Cube, new Vector3(0.15f, 0.10f, 0.12f), new Vector3(0f, 0.04f, 0f), new Vector3(0f, 25f, 4f), rockMat);
        _xWindfall = MakeExtraProp("Windfall", PrimitiveType.Cylinder, new Vector3(0.055f, 0.17f, 0.055f), new Vector3(0f, 0.03f, 0f), new Vector3(0f, 0f, 90f), logMat);
    }

    void DestroyExtras()
    {
        if (_extraRoot != null)
        {
            if (Application.isPlaying) Destroy(_extraRoot); else DestroyImmediate(_extraRoot);
            _extraRoot = null;
        }
        for (int i = 0; i < _extraMats.Count; i++)
        {
            if (_extraMats[i] == null) continue;
            if (Application.isPlaying) Destroy(_extraMats[i]); else DestroyImmediate(_extraMats[i]);
        }
        _extraMats.Clear();
        _xBush = _xRockRound = _xRockBlock = _xWindfall = null;
    }

    static bool HasLabel(List<HexPlace> places, string label)
    {
        if (places == null) return false;
        for (int i = 0; i < places.Count; i++)
            if (places[i] != null && places[i].label == label) return true;
        return false;
    }

    static HexPlace ExtraPlace(string label, GameObject prefab, int min, int max, float minS, float maxS, float minR, float maxR)
    {
        return new HexPlace { label = label, prefab = prefab, flat = true, minCount = min, maxCount = max, minScale = minS, maxScale = maxS, minRadius = minR, maxRadius = maxR };
    }

    /// <summary>Кусты 6–10 (чаща, темный лес, пуща), 2–4 (лес), 0–1 (роща). Камни: чаща/пуща 1–3, болото 2–4, лес/темный лес 0–1. Бурелом 1–2: чаща, темный лес.</summary>
    void AddExtraPlaces(HexContent c, string kind)
    {
        if (c == null || _xBush == null) return;
        if (c.places == null) c.places = new List<HexPlace>();
        var list = c.places;
        bool bushes = !HasLabel(list, "кусты"), rocks = !HasLabel(list, "камни"), logs = !HasLabel(list, "бурелом");
        switch (kind)
        {
            case "чаща":
                if (bushes) list.Add(ExtraPlace("кусты", _xBush, 6, 10, 0.8f, 1.25f, 0.04f, 0.7f));
                if (rocks)
                {
                    list.Add(ExtraPlace("камни", _xRockRound, 1, 2, 0.8f, 1.3f, 0.04f, 0.7f));
                    list.Add(ExtraPlace("камни", _xRockBlock, 0, 1, 0.8f, 1.3f, 0.04f, 0.7f));
                }
                if (logs) list.Add(ExtraPlace("бурелом", _xWindfall, 1, 2, 0.85f, 1.2f, 0.1f, 0.7f));
                break;
            case "темный лес":
                if (bushes) list.Add(ExtraPlace("кусты", _xBush, 6, 10, 0.8f, 1.25f, 0.04f, 0.7f));
                if (logs) list.Add(ExtraPlace("бурелом", _xWindfall, 1, 2, 0.85f, 1.2f, 0.1f, 0.7f));
                if (rocks) list.Add(ExtraPlace("камни", _xRockRound, 0, 1, 0.8f, 1.3f, 0.04f, 0.7f));
                break;
            case "Воющая пуща":
                if (bushes) list.Add(ExtraPlace("кусты", _xBush, 6, 10, 0.8f, 1.25f, 0.2f, 0.7f));
                if (rocks)
                {
                    list.Add(ExtraPlace("камни", _xRockRound, 1, 2, 0.8f, 1.3f, 0.2f, 0.7f));
                    list.Add(ExtraPlace("камни", _xRockBlock, 0, 1, 0.8f, 1.3f, 0.2f, 0.7f));
                }
                break;
            case "лес":
                if (bushes) list.Add(ExtraPlace("кусты", _xBush, 2, 4, 0.8f, 1.25f, 0.05f, 0.68f));
                if (rocks) list.Add(ExtraPlace("камни", _xRockRound, 0, 1, 0.8f, 1.3f, 0.05f, 0.68f));
                break;
            case "роща":
                if (bushes) list.Add(ExtraPlace("кусты", _xBush, 0, 1, 0.8f, 1.2f, 0.08f, 0.65f));
                break;
            case "болото":
                if (rocks)
                {
                    list.Add(ExtraPlace("камни", _xRockRound, 1, 2, 0.8f, 1.3f, 0.15f, 0.75f));
                    list.Add(ExtraPlace("камни", _xRockBlock, 1, 2, 0.8f, 1.3f, 0.15f, 0.75f));
                }
                break;
        }
    }

    static List<Vector2Int> HexLine(int q0, int r0, int q1, int r1)
    {
        var list = new List<Vector2Int>();
        int n = HexDist(q0, r0, q1, r1);
        if (n == 0) { list.Add(new Vector2Int(q0, r0)); return list; }
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            float q = Mathf.Lerp(q0, q1, t);
            float r = Mathf.Lerp(r0, r1, t);
            var c = HexRound(q, r);
            if (list.Count == 0 || list[list.Count - 1] != c)
                list.Add(c);
        }
        return list;
    }

    static int HexDist(int q0, int r0, int q1, int r1)
    {
        int dq = q1 - q0;
        int dr = r1 - r0;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
    }

    static Vector2Int HexRound(float q, float r)
    {
        float s = -q - r;
        int rq = Mathf.RoundToInt(q);
        int rr = Mathf.RoundToInt(r);
        int rs = Mathf.RoundToInt(s);
        float qd = Mathf.Abs(rq - q);
        float rd = Mathf.Abs(rr - r);
        float sd = Mathf.Abs(rs - s);
        if (qd > rd && qd > sd) rq = -rr - rs;
        else if (rd > sd) rr = -rq - rs;
        return new Vector2Int(rq, rr);
    }

    static Vector2Int HexNeighbor(int q, int r, int dir)
    {
        int[] dq = { 1, 1, 0, -1, -1, 0 };
        int[] dr = { 0, -1, -1, 0, 1, 1 };
        return new Vector2Int(q + dq[dir], r + dr[dir]);
    }

    void CreateHowlingMarker(Transform parent, float hexHeight)
    {
        var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        marker.name = "Воющая пуща";
        marker.transform.SetParent(parent, false);
        marker.transform.localPosition = new Vector3(0f, hexHeight * 0.5f + 0.6f, 0f);
        marker.transform.localScale = new Vector3(0.35f, 0.8f, 0.35f);
        var m = marker.GetComponent<MeshRenderer>().material;
        m.color = new Color(0.7f, 0.55f, 0.9f);
        Destroy(marker.GetComponent<Collider>());
    }

    void Select(HexCell cell)
    {
        if (_selected != null && _selected.mat != null)
            _selected.mat.color = _selected.baseColor;
        if (_selected != null && _selected.centerMat != null)
            _selected.centerMat.color = Color.Lerp(_selected.baseColor, Color.white, 0.35f);

        ApplyEdgeColors(_selected, Color.white, false);
        _selected = cell;
        if (cell.mat != null)
            cell.mat.color = selectedColor;
        if (cell.centerMat != null)
            cell.centerMat.color = selectedColor;
        ApplyEdgeColors(cell, Color.white, true);
        _focused = true;
        _focusPoint = cell.go.transform.position;
        _focusPoint.y += 1.2f;
        _dist = Mathf.Lerp(_dist, focusDistance, 0.35f);
        RefreshSubHexes(cell);
    }

    void Deselect()
    {
        if (_selected != null && _selected.mat != null)
            _selected.mat.color = _selected.baseColor;
        if (_selected != null && _selected.centerMat != null)
            _selected.centerMat.color = Color.Lerp(_selected.baseColor, Color.white, 0.35f);
        ApplyEdgeColors(_selected, Color.white, false);
        var prev = _selected;
        _selected = null;
        _focused = false;
        _dist = orbitDistance;
        if (prev != null) RefreshSubHexes(prev);
    }

    void RefreshSubHexes(HexCell cell)
    {
        if (cell == null) return;
        bool sel = (cell == _selected);
        Color ring = sel ? selectedColor : cell.baseColor;
        Color center = sel ? selectedColor : Color.Lerp(cell.baseColor, Color.white, 0.35f);
        if (cell.mat != null) cell.mat.color = ring;
        if (cell.centerMat != null) cell.centerMat.color = center;
        ApplyEdgeColors(cell, Color.white, sel);

        for (int i = 0; i < cell.subs.Count; i++)
        {
            var ch = cell.subs[i];
            if (ch == null) continue;
            var mr = ch.GetComponent<MeshRenderer>();
            if (mr == null) continue;
            bool isCenter = ch.name.Contains($"_{cell.q * 3}_{cell.r * 3}");
            mr.sharedMaterial = cell.edgeMat != null
                ? PrismMaterial(cell, ch.GetComponent<HexSubTag>())
                : (isCenter && cell.centerMat != null ? cell.centerMat : cell.mat);
        }
    }

    void UpdateCamera()
    {
        Vector3 targetLook = _focused ? _focusPoint : _orbitLookAt;
        _lookAt = Vector3.Lerp(_lookAt, targetLook, Time.deltaTime * focusLerp);

        float targetDist = _focused ? Mathf.Lerp(_dist, focusDistance, 0.25f) : _dist;
        _dist = Mathf.Lerp(_dist, targetDist, Time.deltaTime * focusLerp * 0.45f);

        UpdateCameraImmediate();
    }

    void UpdateCameraImmediate()
    {
        if (_cam == null) return;
        var rot = Quaternion.Euler(_pitch, _yaw, 0f);
        var offset = rot * new Vector3(0f, 0f, -_dist);
        _cam.transform.position = _lookAt + offset + Vector3.up * (_focused ? 1.5f : orbitHeight * 0.15f);
        _cam.transform.LookAt(_lookAt);
    }

    void UpdateNearFaces()
    {
        if (_cam == null) return;
        var camPos = _cam.transform.position;
        foreach (var cell in _cells)
        {
            if (cell.mat == null || cell.sideNormals == null) continue;
            float best = -1f;
            for (int i = 0; i < 6; i++)
            {
                float d = Vector3.Dot(cell.sideNormals[i], (camPos - cell.go.transform.position).normalized);
                if (d > best) best = d;
            }
            var tint = Color.Lerp(Color.white, nearFaceTint, Mathf.Clamp01(best * 1.4f));
            bool sel = (cell == _selected);
            var ringBase = sel ? selectedColor : cell.baseColor;
            var centerBase = sel ? selectedColor : Color.Lerp(cell.baseColor, Color.white, 0.35f);
            cell.mat.color = ringBase * tint;
            if (cell.centerMat != null) cell.centerMat.color = centerBase * tint;
            ApplyEdgeColors(cell, tint, sel);
        }
    }

    void EnsureCamera()
    {
        _cam = Camera.main;
        if (_cam == null)
        {
            var go = new GameObject("RegionCamera");
            _cam = go.AddComponent<Camera>();
            _cam.tag = "MainCamera";
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.12f, 0.14f, 0.16f);
        }
    }

    void EnsureLight()
    {
        _sun = FindObjectOfType<Light>();
        if (_sun == null)
        {
            var go = new GameObject("RegionSun");
            _sun = go.AddComponent<Light>();
            _sun.type = LightType.Directional;
            _sun.intensity = 1.1f;
            _sun.color = new Color(1f, 0.96f, 0.9f);
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }

    void Clear()
    {
        var old = transform.Find("Road");
        if (old != null)
        {
            if (Application.isPlaying) Destroy(old.gameObject);
            else DestroyImmediate(old.gameObject);
        }
        var oldField = transform.Find("HexField");
        if (oldField != null)
        {
            if (Application.isPlaying) Destroy(oldField.gameObject);
            else DestroyImmediate(oldField.gameObject);
        }
        foreach (var c in _cells)
        {
            if (c.go != null) Destroy(c.go);
            if (c.edgeMat != null) { if (Application.isPlaying) Destroy(c.edgeMat); else DestroyImmediate(c.edgeMat); }
            if (c.edgeMatB != null) { if (Application.isPlaying) Destroy(c.edgeMatB); else DestroyImmediate(c.edgeMatB); }
        }
        _cells.Clear();
        _road.Clear();
        _smallCells.Clear();
        _roadSmall.Clear();
        _roadWorld.Clear();
        _groups = null;
        DestroyExtras();
        _selected = null;
        _howling = null;
        _village = null;
        _temple = null;
        _cemetery = null;
        _swamp = null;
        _focused = false;
    }

    Vector3 AxialToWorld(int q, int r)
    {
        float x = hexSize * (Mathf.Sqrt(3f) * q + Mathf.Sqrt(3f) * 0.5f * r);
        float z = hexSize * (1.5f * r);
        return new Vector3(x, 0f, z);
    }

    int SeedFor(int q, int r)
    {
        unchecked { return seed ^ (q * 73856093) ^ (r * 19349663); }
    }

    static Vector3[] BuildSideNormals(Transform t)
    {
        var n = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI * 2f / 6f + Mathf.PI / 6f;
            n[i] = t.TransformDirection(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
        }
        return n;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (_cells == null || _cells.Count == 0) return;
        float smallR = hexSize / 3f;
        var wire = new Color(1f, 1f, 1f, 0.55f);
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            if (c.go == null) continue;
            var p = c.go.transform.position;
            p.y += c.height * 0.5f + 0.4f;
            UnityEditor.Handles.Label(p, $"{c.q},{c.r}");

            // обводка всех маленьких гексов, из которых собран регион
            var t = c.go.transform;
            for (int k = 0; k < t.childCount; k++)
            {
                var ch = t.GetChild(k);
                if (ch == null || !ch.name.StartsWith("sub_")) continue;
                DrawHexWire(ch.position, smallR, wire);
            }
        }
    }

    void DrawHexWire(Vector3 center, float radius, Color color)
    {
        UnityEditor.Handles.color = color;
        Vector3 prev = center;
        for (int i = 0; i <= 6; i++)
        {
            float a = i * Mathf.PI * 2f / 6f + Mathf.PI / 6f;
            var pt = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            if (i > 0) UnityEditor.Handles.DrawLine(prev, pt);
            prev = pt;
        }
    }
#endif

    void OnDestroy() => Clear();
}

public class HexSubTag : MonoBehaviour
{
    public RegionHexMap.HexCell parentCell;
    public int smallQ;
    public int smallR;
    public bool isCenter;
}

/// <summary>
/// Раскладка региона от сида. Одна и та же в RegionMap и в основной сцене.
/// </summary>
public static class RegionLayout
{
    public static int Seed;
    public static Vector2Int Village;
    public static Vector2Int Temple;
    public static Vector2Int Cemetery;
    public static Vector2Int Swamp;
    public static Vector2Int Howling;
    /// <summary>Единственный маленький гекс местности (q,r) — территория баньши.</summary>
    public static Vector2Int BansheeHex;
    /// <summary>Региональный супер-гекс, содержащий BansheeHex.</summary>
    public static Vector2Int BansheeSuper;
    public static readonly List<Vector2Int> Road = new List<Vector2Int>();

    static readonly HashSet<Vector2Int> _roadGroves = new HashSet<Vector2Int>();
    public const float RoadNeighborGroveChance = 0.8f;

    static List<Vector3> _roadLine;
    static float _roadLineSize = -1f;

    /// <summary>Детерминированный сид гекса (q, r), общий для RegionHexMap и LocationStream.</summary>
    public static int HexSeed(int seed, int q, int r)
    {
        unchecked { return seed ^ (q * 73856093) ^ (r * 19349663); }
    }

    /// <summary>
    /// Базовая высота гекса (q, r) — единая формула для региональной карты и локального стриминга.
    /// На региональной карте поверх базовой высоты применяются SmoothEdgeHeights и LevelRoadHexes
    /// (визуальное сглаживание стыков и дороги), а на местности — плавный бленд соседних гексов
    /// (LocationStream.HeightAtWorld).
    /// </summary>
    public static float HexBaseHeight(int seed, int q, int r, float forestBase, float forestVariation, float heightStep)
    {
        var rnd = new System.Random(HexSeed(seed, q, r));
        float raw = forestBase + ((float)rnd.NextDouble() - 0.5f) * forestVariation;
        return Mathf.Max(heightStep, Mathf.Round(raw / heightStep) * heightStep);
    }

    /// <summary>Радиус карты региона (RegionHexMap.radius). Поле малых гексов: span = radius*2+2.</summary>
    public static int RegionRadius = 9;
    static readonly Dictionary<Vector2Int, int> _regionSubs = new Dictionary<Vector2Int, int>(256);
    static readonly HashSet<Vector2Int> _edgeHexes = new HashSet<Vector2Int>();
    static int _edgeForRadius = int.MinValue;

    public static void Build(int seed)
    {
        Seed = seed;
        BuildEdge();
        var rnd = new System.Random(seed);
        int shift = rnd.Next(-2, 3);
        Village = new Vector2Int(-4 + shift, 2);
        Temple = new Vector2Int(5 + shift, -3);
        Cemetery = new Vector2Int(-1 + shift, -2);
        Swamp = new Vector2Int(3 + shift, 3);

        Road.Clear();
        var path = HexLine(Village.x, Village.y, Temple.x, Temple.y);
        for (int i = 0; i < path.Count; i++)
        {
            var p = path[i];
            if (p == Village || p == Temple || p == Cemetery || p == Swamp) continue;
            Road.Add(p);
        }

        Howling = new Vector2Int(2, -1);
        for (int i = 0; i < Road.Count; i++)
        {
            bool found = false;
            for (int d = 0; d < 6; d++)
            {
                var n = HexNeighbor(Road[i].x, Road[i].y, d);
                if (n == Village || n == Temple || n == Cemetery || n == Swamp) continue;
                if (Road.Contains(n)) continue;
                Howling = n;
                found = true;
                break;
            }
            if (found) break;
        }
        RegionHexMap.HowlingQ = Howling.x;
        RegionHexMap.HowlingR = Howling.y;

        // Roll once per distinct adjacent hex, never once per touching road segment.
        // Use the regional RNG after site placement so all existing site coordinates stay unchanged.
        _roadGroves.Clear();
        var considered = new HashSet<Vector2Int>();
        foreach (var p in Road)
        {
            if (!IsSite(p) && BaseZoneForHex(p.x, p.y) == NaturePlacement.Zone.Forest)
                _roadGroves.Add(p);
        }
        foreach (var p in Road)
            for (int d = 0; d < 6; d++)
            {
                var n = HexNeighbor(p.x, p.y, d);
                if (Road.Contains(n) || IsSite(n) || !considered.Add(n)) continue;
                if (BaseZoneForHex(n.x, n.y) != NaturePlacement.Zone.Forest) continue;
                if (rnd.NextDouble() < RoadNeighborGroveChance) _roadGroves.Add(n);
            }

        BansheeHex = PickBansheeHex();
        BansheeSuper = SuperOf(BansheeHex.x, BansheeHex.y);

        _roadLine = null;
        _roadLineSize = -1f;
    }

    static Vector2Int PickBansheeHex()
    {
        var hc = CenterSmall(Howling.x, Howling.y);
        for (int radius = 2; radius <= 3; radius++)
        {
            for (int dq = -radius; dq <= radius; dq++)
            for (int dr = -radius; dr <= radius; dr++)
            {
                int q = hc.x + dq;
                int r = hc.y + dr;
                if (HexDist(hc.x, hc.y, q, r) != radius) continue;
                if (IsHowlingArea(q, r)) continue;
                var s = SuperOf(q, r);
                if (IsSite(s) || Road.Contains(s) || IsEdgeHex(s.x, s.y)) continue;
                return new Vector2Int(q, r);
            }
        }
        return new Vector2Int(hc.x + 2, hc.y);
    }

    /// <summary>Извилистая лента деревня→храм в мировых (или визуальных) координатах. Один и тот же путь на карте региона и на местности.</summary>
    public static List<Vector3> RoadLine(float hexSize, bool scaled = false)
    {
        if (Seed == 0 || hexSize < 1f) return _roadLine ?? new List<Vector3>();
        float keySize = scaled ? -hexSize : hexSize;
        if (_roadLine != null && Mathf.Approximately(_roadLineSize, keySize))
            return _roadLine;
        _roadLine = BuildRoadLine(hexSize, scaled);
        _roadLineSize = keySize;
        return _roadLine;
    }

    static List<Vector3> BuildRoadLine(float hexSize, bool scaled = false)
    {
        List<Vector2Int> path;
        if (scaled)
        {
            var a = CenterSmall(Village.x, Village.y);
            var b = CenterSmall(Temple.x, Temple.y);
            path = HexLine(a.x, a.y, b.x, b.y);
        }
        else
            path = HexLine(Village.x, Village.y, Temple.x, Temple.y);
        var knots = new List<Vector3>(path.Count);
        for (int i = 0; i < path.Count; i++)
        {
            var p = path[i];
            float x = hexSize * (Mathf.Sqrt(3f) * p.x + Mathf.Sqrt(3f) * 0.5f * p.y);
            float z = hexSize * (1.5f * p.y);
            knots.Add(new Vector3(x, 0f, z));
        }
        if (knots.Count < 2) return knots;
        return Winding(knots, Seed, hexSize);
    }

    static List<Vector3> Winding(List<Vector3> knots, int roadSeed, float hexSize)
    {
        var rnd = new System.Random(roadSeed ^ 0x51A7);
        var line = new List<Vector3>(knots.Count * 6);
        int n = knots.Count;
        const int steps = 6;
        for (int i = 0; i < n - 1; i++)
        {
            var p0 = knots[Mathf.Max(0, i - 1)];
            var p1 = knots[i];
            var p2 = knots[i + 1];
            var p3 = knots[Mathf.Min(n - 1, i + 2)];
            for (int s = 0; s < steps; s++)
            {
                float t = s / (float)steps;
                var p = Catmull(p0, p1, p2, p3, t);
                var tan = Catmull(p0, p1, p2, p3, Mathf.Min(1f, t + 0.05f)) - p;
                tan.y = 0f;
                if (tan.sqrMagnitude < 0.0001f) tan = p2 - p1;
                tan.Normalize();
                var side = new Vector3(-tan.z, 0f, tan.x);
                float wave = Mathf.Sin((i + t) * 1.6f) * hexSize * 0.22f;
                wave += ((float)rnd.NextDouble() - 0.5f) * hexSize * 0.1f;
                line.Add(p + side * wave);
            }
        }
        line.Add(knots[n - 1]);
        return line;
    }

    static Vector3 Catmull(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (
            2f * p1 +
            (-p0 + p2) * t +
            (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
            (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    /// <summary>
    /// Края карты региона: те же семёрки малых гексов, что строит RegionHexMap (N=7, span = radius*2+2).
    /// Край = неполный гекс (меньше 7 малых) или гекс, у которого хоть один сосед отсутствует или неполный.
    /// При radius=9: 199 гексов, из них 84 краевых (48 полных + 36 обрезков). Не зависит от сида.
    /// </summary>
    static void BuildEdge()
    {
        int radius = Mathf.Max(1, RegionRadius);
        if (_edgeForRadius == radius && _regionSubs.Count > 0) return;
        _edgeForRadius = radius;
        _regionSubs.Clear();
        _edgeHexes.Clear();
        int span = radius * 2 + 2;
        for (int sq = -span; sq <= span; sq++)
        {
            int r1 = Mathf.Max(-span, -sq - span);
            int r2 = Mathf.Min(span, -sq + span);
            for (int sr = r1; sr <= r2; sr++)
            {
                var key = new Vector2Int(Mathf.RoundToInt((3f * sq + sr) / 7f), Mathf.RoundToInt((-sq + 2f * sr) / 7f));
                _regionSubs.TryGetValue(key, out int c);
                _regionSubs[key] = c + 1;
            }
        }
        foreach (var kv in _regionSubs)
        {
            bool edge = kv.Value < 7;
            for (int d = 0; d < 6 && !edge; d++)
            {
                var n = HexNeighbor(kv.Key.x, kv.Key.y, d);
                if (!_regionSubs.TryGetValue(n, out int nc) || nc < 7) edge = true;
            }
            if (edge) _edgeHexes.Add(kv.Key);
        }
    }

    /// <summary>Региональный гекс на краю карты (или за её пределами).</summary>
    public static bool IsEdgeHex(int q, int r)
    {
        var p = new Vector2Int(q, r);
        if (_regionSubs.Count == 0) BuildEdge();
        return _edgeHexes.Contains(p) || !_regionSubs.ContainsKey(p);
    }

    public static int EdgeHexCount => _edgeHexes.Count;

    public static bool IsRoadHex(int q, int r)
    {
        var p = new Vector2Int(q, r);
        return Road.Contains(p);
    }

    public static string KindAt(int q, int r)
    {
        var p = new Vector2Int(q, r);
        if (p == Village) return "населенный пункт";
        if (p == Temple) return "старый храм";
        if (p == Cemetery) return "погост";
        if (p == Swamp) return "болото";
        if (p == Howling) return "Воющая пуща";
        switch (ZoneForHex(q, r))
        {
            case NaturePlacement.Zone.Grove: return "роща";
            case NaturePlacement.Zone.Thicket: return "чаща";
            case NaturePlacement.Zone.DarkForest: return "темный лес";
            case NaturePlacement.Zone.Clearing: return "поляна";
            default: return "лес";
        }
    }

    /// <summary>Тип растительности гекса без названия места (для Воющей пущи — «темный лес»).</summary>
    public static string VegetationKindAt(int q, int r)
    {
        switch (ZoneForHex(q, r))
        {
            case NaturePlacement.Zone.Grove: return "роща";
            case NaturePlacement.Zone.Thicket: return "чаща";
            case NaturePlacement.Zone.DarkForest: return "темный лес";
            case NaturePlacement.Zone.Clearing: return "поляна";
            default: return "лес";
        }
    }

    public const int SuperScale = 3;

    /// <summary>Центр семёрки маленьких гексов для большого (q,r). Один источник для карты, местности и патруля.</summary>
    public static Vector2Int CenterSmall(int q, int r)
    {
        return new Vector2Int(2 * q - r, q + 3 * r);
    }

    /// <summary>Большой гекс, в семёрку которого входит маленький (q,r). Обратное к CenterSmall (решётка 1/7, как в CreateSmallFieldAndGroup).</summary>
    public static Vector2Int SuperOf(int q, int r)
    {
        float fQ = (3f * q + r) / 7f;
        float fR = (-q + 2f * r) / 7f;
        return new Vector2Int(Mathf.RoundToInt(fQ), Mathf.RoundToInt(fR));
    }

    public static NaturePlacement.Zone ZoneForTerrain(int q, int r)
    {
        var s = SuperOf(q, r);
        return ZoneForHex(s.x, s.y);
    }

    public static float DensityScaleTerrain(int q, int r)
    {
        var s = SuperOf(q, r);
        return DensityScale(s.x, s.y);
    }

    public static string KindAtTerrain(int q, int r)
    {
        if (IsBansheeHex(q, r)) return "территория баньши";
        var s = SuperOf(q, r);
        return KindAt(s.x, s.y);
    }

    /// <summary>Принадлежит ли маленький гекс местности (q,r) территории баньши (ровно 1 гекс).</summary>
    public static bool IsBansheeHex(int q, int r)
        => Seed != 0 && q == BansheeHex.x && r == BansheeHex.y;

    public static bool IsHowlingArea(int q, int r)
    {
        var c = CenterSmall(Howling.x, Howling.y);
        return HexDist(q, r, c.x, c.y) <= 1;
    }

    /// <summary>Зона растительности всего гекса. Один гекс = одна территория.</summary>
    public static NaturePlacement.Zone ZoneForHex(int q, int r)
    {
        if (_roadGroves.Contains(new Vector2Int(q, r))) return NaturePlacement.Zone.Grove;
        return BaseZoneForHex(q, r);
    }

    static bool IsSite(Vector2Int p)
        => p == Village || p == Temple || p == Cemetery || p == Swamp || p == Howling;

    static NaturePlacement.Zone BaseZoneForHex(int q, int r)
    {
        var p = new Vector2Int(q, r);
        if (p == Village || HexDist(q, r, Village.x, Village.y) <= 1)
            return NaturePlacement.Zone.Grove;
        if (p == Temple || HexDist(q, r, Temple.x, Temple.y) <= 1)
            return NaturePlacement.Zone.Grove;
        if (p == Cemetery) return NaturePlacement.Zone.Clearing;
        // Воющая пуща — «темный лес» (между чащей и лесом, группы деревьев с коридорами). Было: чаща.
        if (p == Howling) return NaturePlacement.Zone.DarkForest;
        // Болото — место со своей растительностью, как было.
        if (p == Swamp) return NaturePlacement.Zone.Thicket;
        // Чаща — только по краям карты региона. Места (выше) и дорожные гексы не трогаем.
        // Было: чаща = соседи Воющей пущи (кольцо 1).
        if (IsEdgeHex(q, r) && !Road.Contains(p)) return NaturePlacement.Zone.Thicket;
        return NaturePlacement.Zone.Forest;
    }

    /// <summary>1 = норма, меньше = реже. Деревня — минимум, храм — норма.</summary>
    public static float DensityScale(int q, int r)
    {
        if (HexDist(q, r, Village.x, Village.y) <= 1) return 0.55f;
        if (HexDist(q, r, Temple.x, Temple.y) <= 1) return 1f;
        return 1f;
    }

    static List<Vector2Int> HexLine(int q0, int r0, int q1, int r1)
    {
        var list = new List<Vector2Int>();
        int n = HexDist(q0, r0, q1, r1);
        if (n == 0) { list.Add(new Vector2Int(q0, r0)); return list; }
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n;
            float q = Mathf.Lerp(q0, q1, t);
            float r = Mathf.Lerp(r0, r1, t);
            var c = HexRound(q, r);
            if (list.Count == 0 || list[list.Count - 1] != c)
                list.Add(c);
        }
        return list;
    }

    static int HexDist(int q0, int r0, int q1, int r1)
    {
        int dq = q1 - q0, dr = r1 - r0;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
    }

    static Vector2Int HexRound(float q, float r)
    {
        float s = -q - r;
        int rq = Mathf.RoundToInt(q), rr = Mathf.RoundToInt(r), rs = Mathf.RoundToInt(s);
        float qd = Mathf.Abs(rq - q), rd = Mathf.Abs(rr - r), sd = Mathf.Abs(rs - s);
        if (qd > rd && qd > sd) rq = -rr - rs;
        else if (rd > sd) rr = -rq - rs;
        return new Vector2Int(rq, rr);
    }

    static Vector2Int HexNeighbor(int q, int r, int dir)
    {
        int[] dq = { 1, 1, 0, -1, -1, 0 };
        int[] dr = { 0, -1, -1, 0, 1, 1 };
        return new Vector2Int(q + dq[dir], r + dr[dir]);
    }
}
public static class HexSpawnRequest
{
    public static bool HasRequest { get; private set; }
    public static int Q { get; private set; }
    public static int R { get; private set; }
    public static float Height { get; private set; }
    public static int Seed { get; private set; }
    public static float HexWorldSize { get; private set; }
    public static string PointName { get; private set; }

    public static void Set(int q, int r, float height, int seed, float hexWorldSize, string pointName = null)
    {
        Q = q;
        R = r;
        Height = height;
        Seed = seed;
        HexWorldSize = hexWorldSize;
        PointName = pointName;
        HasRequest = true;
        // переживает смену сцены даже если домен перезагрузится
        PlayerPrefs.SetInt("HexSpawn_Q", q);
        PlayerPrefs.SetInt("HexSpawn_R", r);
        PlayerPrefs.SetFloat("HexSpawn_H", height);
        PlayerPrefs.SetInt("HexSpawn_Seed", seed);
        PlayerPrefs.SetFloat("HexSpawn_Size", hexWorldSize);
        PlayerPrefs.SetString("HexSpawn_Point", pointName ?? "");
        PlayerPrefs.SetInt("HexSpawn_Has", 1);
        PlayerPrefs.Save();
    }

    public static bool TryRestore()
    {
        if (HasRequest) return true;
        if (PlayerPrefs.GetInt("HexSpawn_Has", 0) != 1) return false;
        Q = PlayerPrefs.GetInt("HexSpawn_Q");
        R = PlayerPrefs.GetInt("HexSpawn_R");
        Height = PlayerPrefs.GetFloat("HexSpawn_H");
        Seed = PlayerPrefs.GetInt("HexSpawn_Seed");
        HexWorldSize = PlayerPrefs.GetFloat("HexSpawn_Size", 200f);
        PointName = PlayerPrefs.GetString("HexSpawn_Point", "");
        if (string.IsNullOrEmpty(PointName)) PointName = null;
        HasRequest = true;
        return true;
    }

    /// <summary>Центр выбранного гекса в мире. Та же формула, что LocationStream.HexToWorld.</summary>
    public static Vector3 WorldCenter()
    {
        float size = HexWorldSize > 1f ? HexWorldSize : 100f;
        float x = size * (Mathf.Sqrt(3f) * Q + Mathf.Sqrt(3f) * 0.5f * R);
        float z = size * (1.5f * R);
        return new Vector3(x, Height, z);
    }

    public static void Clear()
    {
        HasRequest = false;
        PointName = null;
        PlayerPrefs.DeleteKey("HexSpawn_Has");
        PlayerPrefs.DeleteKey("HexSpawn_Point");
        PlayerPrefs.Save();
    }
}
