using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Спавн 2D-спрайтов (кусты, трава) и 3D-мешей (грибы) на клетках суши через GPU Instancing.
/// - Зоны роста через Perlin noise (пятна зарослей)
/// - Несколько штук на клетку
/// - Рисуются только секторы в радиусе от игрока
/// - Собираемые типы (collectible) получают триггер-объекты для подбора в инвентарь
/// Спрайты стоят с фиксированным поворотом (spriteEuler), 3D-меши — случайный поворот по Y.
///
/// Режим streaming (hex-мир LocationStream, включается сам — см. TrySpawnStreaming): растения секторами вокруг игрока,
/// только в свободных клетках травы и не ближе клетки от деревьев; по кадрам с бюджетом, как GrassField.
/// </summary>
public class SpriteVegetationPlacer : MonoBehaviour
{
    [System.Serializable]
    public class VegetationType
    {
        public string name;
        [Tooltip("Спрайт (для 2D). Игнорируется, если задан mesh3D.")]
        public Sprite sprite;
        [Tooltip("3D-меш (грибы и т.п.). Если задан — рисуется вместо спрайта,материал должен быть с текстурой меша.")]
        public Mesh mesh3D;
        [Tooltip("Материал с Enable GPU Instancing = true. Для спрайтов текстура подставится из спрайта.")]
        public Material material;

        [Header("Зоны роста (Perlin)")]
        [Tooltip("Масштаб пятен: меньше = крупнее заросли")]
        public float noiseScale = 0.08f;
        [Tooltip("Порог: выше = пятна реже и меньше")]
        [Range(0f, 1f)] public float noiseThreshold = 0.55f;

        [Header("Плотность")]
        [Tooltip("Шанс заполнить клетку внутри зоны (0..1)")]
        [Range(0f, 1f)] public float density = 0.6f;
        [Tooltip("Штук на клетку (мин/макс)")]
        public int minPerCell = 1;
        public int maxPerCell = 3;

        [Header("Внешний вид")]
        public float minScale = 0.8f;
        public float maxScale = 1.2f;
        public float heightOffset = 0f;
        [Tooltip("Отбрасывать тени")]
        public bool castShadows = false;

        [Header("Сбор (грибы и т.п.)")]
        [Tooltip("Можно собирать: у каждого экземпляра появится триггер подбора")]
        public bool collectible = false;
        [Tooltip("Что падает в инвентарь")]
        public ItemData itemData;
        [Tooltip("Сколько штук за сбор")]
        public int itemCount = 1;
        [Tooltip("Радиус триггера подбора")]
        public float pickupRadius = 1f;

        [Header("Streaming: вес и размер")]
        [Tooltip("Относительный вес типа при выборе растения для клетки. Только режим streaming.")]
        public float weight = 1f;
        [Tooltip("Высота спрайта в метрах при scale = 1 (0 — по размеру спрайта и pixelsPerUnit). Только режим streaming.")]
        public float targetHeight = 0f;
        [Tooltip("Куст: в режиме streaming растёт группами (см. «Streaming: кусты»), крупнее и колышется. Если не задано — определяется по имени bush / berry_bush.")]
        public bool bushLike = false;

        // Служебное
        [HideInInspector] public Mesh mesh;
        [HideInInspector] public MaterialPropertyBlock propertyBlock;
        [HideInInspector] public Dictionary<Vector2Int, Matrix4x4[][]> sectors;      // сектор -> батчи по <=1023
        [HideInInspector] public Dictionary<Vector2Int, List<Matrix4x4>> sectorLists; // только для collectible (пересборка при сборе)
        [HideInInspector] public Vector2 noiseOffset;
    }

    [Header("Источники")]
    public HeightMapGenerator heightSource;
    public ChunkedTerrainBuilder terrainBuilder;
    public Transform player;

    [Header("Типы растительности")]
    public List<VegetationType> types = new List<VegetationType>();

    [Header("Общие настройки")]
    [Tooltip("Клетка считается сушей, если высота выше этого значения")]
    public float waterLevel = 0f;
    [Tooltip("Поворот квада спрайта (подогнать под камеру)")]
    public Vector3 spriteEuler = new Vector3(0f, 0f, 0f);
    [Tooltip("Отступ от края карты в клетках")]
    public int borderCells = 2;

    [Header("Секторы и прорисовка")]
    [Tooltip("Размер сектора в клетках")]
    public int sectorSize = 16;
    [Tooltip("Радиус прорисовки вокруг игрока, мировые единицы")]
    public float drawRadius = 60f;

    [Header("Сид")]
    public bool randomSeed = true;
    public int seed = 42;

    private bool isGenerated = false;
    private Transform pickupsRoot; // контейнер триггеров сбора
    private const int BatchSize = 1023;

    // =================== Публичный API ===================

    [ContextMenu("Разместить растительность")]
    public void PlaceAll()
    {
        if (!Validate()) return;

        DestroyPickupsRoot();

        if (randomSeed) seed = Random.Range(0, 100000);
        Random.InitState(seed);

        float ts = terrainBuilder.TileSize;
        int w = heightSource.width;
        int d = heightSource.depth;
        Vector3 origin = new Vector3(-w * ts / 2f, 0, -d * ts / 2f);
        Quaternion spriteRot = Quaternion.Euler(spriteEuler);

        for (int ti = 0; ti < types.Count; ti++)
        {
            var t = types[ti];
            bool is3D = t.mesh3D != null;

            if (!is3D && t.sprite == null || t.material == null)
            {
                Debug.LogWarning($"SpriteVegetationPlacer: '{t.name}' — нет спрайта/меша или материала.");
                continue;
            }

            t.mesh = is3D ? t.mesh3D : BuildQuadFromSprite(t.sprite);
            t.propertyBlock = new MaterialPropertyBlock();
            if (!is3D)
            {
                t.propertyBlock.SetTexture("_BaseMap", t.sprite.texture);
                t.propertyBlock.SetTexture("_MainTex", t.sprite.texture);
            }
            t.noiseOffset = new Vector2(Random.Range(0f, 9999f), Random.Range(0f, 9999f));

            var temp = new Dictionary<Vector2Int, List<Matrix4x4>>();
            int total = PlaceType(t, ti, w, d, ts, origin, spriteRot, is3D, temp);

            // Списки -> готовые батчи, чтобы не копировать каждый кадр
            t.sectors = new Dictionary<Vector2Int, Matrix4x4[][]>();
            foreach (var kv in temp)
                t.sectors[kv.Key] = SplitToBatches(kv.Value);

            // Для собираемых храним и списки — из них удаляем при сборе
            t.sectorLists = t.collectible ? temp : null;

            Debug.Log($"SpriteVegetationPlacer: '{t.name}' — {total} шт, секторов: {t.sectors.Count}");
        }

        isGenerated = true;
    }

    [ContextMenu("Очистить")]
    public void ClearAll()
    {
        foreach (var t in types)
        {
            t.sectors = null;
            t.sectorLists = null;
        }
        DestroyPickupsRoot();
        isGenerated = false;
    }

    /// <summary>
    /// Убрать один экземпляр (сбор). Ищет по позиции в списке сектора и пересобирает его батчи.
    /// </summary>
    public bool RemoveInstance(int typeIndex, Vector2Int sector, Vector3 worldPos)
    {
        if (streaming) return RemoveStreamInstance(typeIndex, sector, worldPos);
        if (typeIndex < 0 || typeIndex >= types.Count) return false;
        var t = types[typeIndex];
        if (t.sectorLists == null || !t.sectorLists.TryGetValue(sector, out var list)) return false;

        for (int i = 0; i < list.Count; i++)
        {
            Vector3 p = list[i].GetColumn(3);
            if ((p - worldPos).sqrMagnitude < 0.0001f)
            {
                list.RemoveAt(i);
                t.sectors[sector] = SplitToBatches(list);
                return true;
            }
        }
        return false;
    }

    // =================== Генерация ===================

    private int PlaceType(VegetationType t, int typeIndex, int w, int d, float ts, Vector3 origin,
                          Quaternion spriteRot, bool is3D, Dictionary<Vector2Int, List<Matrix4x4>> temp)
    {
        int total = 0;

        for (int x = borderCells; x < w - borderCells; x++)
        {
            for (int z = borderCells; z < d - borderCells; z++)
            {
                float h = heightSource.GetHeight(x, z);
                if (h <= waterLevel) continue; // только суша

                // Зона роста
                float n = Mathf.PerlinNoise((x + t.noiseOffset.x) * t.noiseScale,
                                            (z + t.noiseOffset.y) * t.noiseScale);
                if (n < t.noiseThreshold) continue;

                if (Random.value > t.density) continue;

                int count = Random.Range(t.minPerCell, t.maxPerCell + 1);
                Vector2Int sector = new Vector2Int(x / sectorSize, z / sectorSize);
                if (!temp.TryGetValue(sector, out var list))
                {
                    list = new List<Matrix4x4>();
                    temp[sector] = list;
                }

                for (int i = 0; i < count; i++)
                {
                    // Случайная точка внутри клетки, с отступом чтобы не вылезать за край
                    float margin = ts * 0.15f;
                    float px = origin.x + x * ts + Random.Range(margin, ts - margin);
                    float pz = origin.z + z * ts + Random.Range(margin, ts - margin);
                    float scale = Random.Range(t.minScale, t.maxScale);
                    Vector3 pos = new Vector3(px, h + t.heightOffset, pz);
                    Quaternion rot = is3D ? Quaternion.Euler(0, Random.Range(0f, 360f), 0) : spriteRot;

                    list.Add(Matrix4x4.TRS(pos, rot, Vector3.one * scale));
                    total++;

                    if (t.collectible)
                        CreatePickup(t, typeIndex, sector, pos);
                }
            }
        }
        return total;
    }

    private void CreatePickup(VegetationType t, int typeIndex, Vector2Int sector, Vector3 pos)
    {
        if (pickupsRoot == null)
        {
            pickupsRoot = new GameObject("Pickups").transform;
            pickupsRoot.SetParent(transform, false);
        }

        var go = new GameObject($"Pickup_{t.name}");
        go.transform.SetParent(pickupsRoot, false);
        go.transform.position = pos;

        var col = go.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = t.pickupRadius;

        var plant = go.AddComponent<CollectablePlant>();
        plant.Init(this, typeIndex, sector, pos, t.itemData, t.itemCount);
    }

    private void DestroyPickupsRoot()
    {
        if (pickupsRoot == null) return;
        if (Application.isPlaying) Destroy(pickupsRoot.gameObject);
        else DestroyImmediate(pickupsRoot.gameObject);
        pickupsRoot = null;
    }

    private Matrix4x4[][] SplitToBatches(List<Matrix4x4> list)
    {
        int batchCount = (list.Count + BatchSize - 1) / BatchSize;
        var result = new Matrix4x4[batchCount][];
        for (int i = 0; i < batchCount; i++)
        {
            int start = i * BatchSize;
            int len = Mathf.Min(BatchSize, list.Count - start);
            result[i] = new Matrix4x4[len];
            list.CopyTo(start, result[i], 0, len);
        }
        return result;
    }

    /// <summary>Квад по размеру спрайта, опора снизу (pivot по нижней грани).</summary>
    private Mesh BuildQuadFromSprite(Sprite s)
    {
        float wWorld = s.rect.width / s.pixelsPerUnit;
        float hWorld = s.rect.height / s.pixelsPerUnit;
        float hw = wWorld * 0.5f;

        Rect tr = s.textureRect;
        float tw = s.texture.width, th = s.texture.height;
        Vector2 uvMin = new Vector2(tr.xMin / tw, tr.yMin / th);
        Vector2 uvMax = new Vector2(tr.xMax / tw, tr.yMax / th);

        var mesh = new Mesh();
        mesh.vertices = new Vector3[]
        {
            new Vector3(-hw, 0, 0), new Vector3(hw, 0, 0),
            new Vector3(-hw, hWorld, 0), new Vector3(hw, hWorld, 0)
        };
        mesh.uv = new Vector2[]
        {
            new Vector2(uvMin.x, uvMin.y), new Vector2(uvMax.x, uvMin.y),
            new Vector2(uvMin.x, uvMax.y), new Vector2(uvMax.x, uvMax.y)
        };
        mesh.triangles = new int[] { 0, 2, 1, 2, 3, 1 };
        mesh.RecalculateNormals();
        return mesh;
    }

    // =================== Отрисовка ===================

    void Update()
    {
        if (streaming) { StreamUpdate(); return; }
        if (!isGenerated || player == null) return;

        float ts = terrainBuilder.TileSize;
        float sectorWorld = sectorSize * ts;
        int w = heightSource.width;
        int d = heightSource.depth;
        Vector3 origin = new Vector3(-w * ts / 2f, 0, -d * ts / 2f);

        // Сектор игрока и радиус в секторах
        int pcx = Mathf.FloorToInt((player.position.x - origin.x) / sectorWorld);
        int pcz = Mathf.FloorToInt((player.position.z - origin.z) / sectorWorld);
        int r = Mathf.CeilToInt(drawRadius / sectorWorld);

        foreach (var t in types)
        {
            if (t.sectors == null || t.mesh == null) continue;

            var shadows = t.castShadows
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;

            for (int sx = pcx - r; sx <= pcx + r; sx++)
            {
                for (int sz = pcz - r; sz <= pcz + r; sz++)
                {
                    if (!t.sectors.TryGetValue(new Vector2Int(sx, sz), out var batches)) continue;

                    foreach (var batch in batches)
                    {
                        Graphics.DrawMeshInstanced(
                            t.mesh, 0, t.material,
                            batch, batch.Length, t.propertyBlock,
                            shadows, false);
                    }
                }
            }
        }
    }

    // =================== Streaming: секторы вокруг игрока (hex-мир LocationStream) ===================
    // Тот же ритм, что у деревьев и травы: сектор = NaturePlacement.sectorSize клеток, абсолютные клетки мира.
    // Деревья читаются из MapGrid (флаги в координатах окна!), дорога и вода — из ICellGround.
    // Запекание сектора ограничено по кадрам (sectorsPerFrame / bakeBudgetMs), как в GrassField.

    [Header("Streaming (секторы вокруг игрока)")]
    [Tooltip("true — ставить растения секторами вокруг игрока в мире LocationStream (как деревья и трава). " +
             "false — старый режим: всё сразу по HeightMap (в сценах этот компонент выключен).")]
    public bool streaming = false;
    [Tooltip("Шанс, что в клетке вообще есть растение (0.15–0.25 — редко, видно поштучно).")]
    [Range(0f, 1f)] public float streamDensity = 0.2f;
    [Tooltip("Максимум растений на клетку (1–2).")]
    [Range(1, 2)] public int streamMaxPerCell = 2;
    [Tooltip("Шанс второго растения в клетке, если streamMaxPerCell = 2.")]
    [Range(0f, 1f)] public float secondPlantChance = 0.2f;
    [Tooltip("Сид для хеша клетки: одна и та же клетка всегда даёт одно и то же.")]
    public int streamSeed = 1337;
    [Tooltip("Только клетки, где по слотам Forest растёт трава (не дорога, не поляна без травы).")]
    public bool requireGrassZone = true;
    [Tooltip("Не ставить рядом с деревьями: во всех клетках в радиусе treeGapCells нет флага Tree (MapGrid).")]
    public bool avoidTrees = true;
    [Tooltip("Отступ от клеток дерева (клеток). 1 = между растением и пятном 3×3 дерева минимум одна свободная клетка.")]
    [Min(0)] public int treeGapCells = 1;
    [Tooltip("Пропускать клетки с укрытием (Full / MaxHeight) и трудные клетки (cost > 1).")]
    public bool skipCover = true;
    [Tooltip("Не ставить на дорогу и в клетки, соседние с дорогой (спрайт шире половины клетки).")]
    public bool skipRoadsAndVerge = true;
    [Tooltip("Высота земли: Raycast по Terrain на каждое растение (поверхность чанка после сглаживания террас). false — Height клетки.")]
    public bool streamRaycastHeight = true;
    [Tooltip("Поворот спрайта берётся у камеры (CameraFollow.fixedRotation, иначе Camera.main) один раз при запекании.")]
    public bool useCameraRotation = true;
    [Tooltip("Запасной поворот, если камеры нет. (45,45,0) — изометрия проекта: плоскость спрайта параллельна экрану.")]
    public Vector3 streamSpriteEuler = new Vector3(45f, 45f, 0f);
    [Tooltip("Случайное зеркало по X (мало спрайтов — больше разнообразия).")]
    public bool randomMirror = true;
    [Tooltip("Подъём над землёй (м), против z-fighting с террейном.")]
    public float streamHeightOffset = 0.02f;
    [Tooltip("Радиус загрузки вокруг игрока, м (в секторах: ceil(R / (sectorSize·tile))). Деревья грузятся в кольце 1 сектор, глубже растений нет.")]
    public float streamDrawRadius = 56f;
    [Tooltip("Сколько метров за streamDrawRadius держать сектор до выгрузки.")]
    public float streamUnloadExtra = 25f;
    [Header("Streaming: бюджет на кадр")]
    [Tooltip("Максимум секторов, запекаемых за кадр.")]
    public int sectorsPerFrame = 1;
    [Tooltip("Бюджет времени запекания за кадр, мс. Сектор неделим (~0.3–1 мс), поэтому после превышения берётся следующий кадр.")]
    public float bakeBudgetMs = 2f;
    [Tooltip("Проверка стриминга раз в N кадров, пока всё запечено.")]
    public int streamCheckEveryNFrames = 20;
    [Tooltip("Писать [AF.Load] StreamBake в консоль.")]
    public bool logBake = false;

    [Header("Streaming: кусты (подлесок группами)")]
    [Tooltip("true — bush / berry_bush растут группами (пятна 3–7 кустов) и не попадают в обычный выбор по клеткам. false — как раньше, по одному.")]
    public bool bushClusters = true;
    [Tooltip("Во сколько раз кусты крупнее (1.4–1.5).")]
    public float bushScaleMul = 1.45f;
    [Tooltip("Размер ячейки кластеров, в клетках. Меньше = больше пятен.")]
    [Min(2)] public int bushClusterSpacing = 5;
    [Tooltip("Шанс пятна в ячейке (0..1), до учёта шума. Основная ручка плотности.")]
    [Range(0f, 1f)] public float bushClusterChance = 0.6f;
    [Tooltip("Масштаб Perlin-шума для пятен: меньше = шире области, где кусты вообще бывают.")]
    public float bushNoiseScale = 0.06f;
    [Tooltip("Порог шума: выше = кусты только в «густых» зонах, реже.")]
    [Range(0f, 1f)] public float bushNoiseThreshold = 0.40f;
    [Tooltip("Кустов в пятне (мин / макс).")]
    [Range(1, 10)] public int bushMinPerCluster = 3;
    [Range(1, 10)] public int bushMaxPerCluster = 7;
    [Tooltip("Радиус пятна, м.")]
    public float bushClusterRadius = 4.5f;
    [Tooltip("Минимальное расстояние между кустами в пятне, м (куст ~3.4 м в ширину).")]
    public float bushMinSpacing = 2.2f;
    [Tooltip("Отступ от деревьев для кустов, клеток (1 = минимум одна свободная клетка до пятна дерева).")]
    [Min(0)] public int bushTreeGapCells = 1;
    [Header("Streaming: кусты — вид и колыхание (шейдер Nature/BushBillboard)")]
    [Tooltip("Материал кустов на шейдере Nature/BushBillboard: ветер + прогиб от игрока. false — обычный URP Lit, как у остальных спрайтов. Применяется при создании материалов.")]
    public bool bushSway = true;
    public Color bushTint = new Color(0.95f, 1.12f, 0.95f, 1f);
    [Tooltip("Яркость кустов (1 = как есть).")]
    public float bushBrightness = 1.15f;
    [Tooltip("Лёгкий ветер: амплитуда у верха, м.")]
    public float bushWindStrength = 0.10f;
    public float bushWindSpeed = 0.9f;
    [Tooltip("Игрок ближе этого расстояния, м — куст клонится от него.")]
    public float bushPushRadius = 1.8f;
    [Tooltip("Насколько клонится у верха при вплотную, м.")]
    public float bushPushStrength = 0.55f;

    private bool[] _sBush;          // тип — куст
    private float[] _sBushCum;      // накопленные веса только по кустам (для выбора типа в пятне)
    private float _sBushWeightSum;
    private bool _sBushSep;         // кусты идут отдельным проходом (кластеры), не через PickType
    private Shader _bushShader;
    private readonly List<Vector2> _bushTmp = new List<Vector2>(16);
    private static readonly int BushPlayerPosId = Shader.PropertyToID("_BushPlayerPos");

    private class StreamSector
    {
        public int stamp;
        public List<Matrix4x4>[] perType;
        public Transform pickups;
    }

    private struct StreamDef
    {
        public string name, res;
        public float weight, height;
        public bool collectible;
        public StreamDef(string name, string res, float weight, float height, bool collectible)
        { this.name = name; this.res = res; this.weight = weight; this.height = height; this.collectible = collectible; }
    }

    // Тестовый набор: ресурс (Resources/ForestSprites/<res>.png), вес, высота спрайта в метрах при scale 1.
    private static readonly StreamDef[] TestDefs =
    {
        new StreamDef("bush",               "bush",               0.25f, 1.9f,  false),
        new StreamDef("berry_bush",         "berry_bush",         0.10f, 1.7f,  true),
        new StreamDef("grass_tuft",         "grass_tuft",         0.25f, 0.8f,  false),
        new StreamDef("fern_herbs",         "fern_herbs",         0.20f, 1.2f,  false),
        new StreamDef("mushroom_brown",     "mushroom_brown",     0.12f, 0.65f, true),
        new StreamDef("mushroom_flyagaric", "mushroom_flyagaric", 0.08f, 0.55f, true),
    };

    private const string ResPath = "ForestSprites/";
    public const string AutoSpawnPref = "AF_ForestSprites";

    private readonly Dictionary<Vector2Int, StreamSector> _ss = new Dictionary<Vector2Int, StreamSector>();
    private readonly List<Vector2Int> _ssDrop = new List<Vector2Int>();
    private readonly System.Diagnostics.Stopwatch _ssWatch = new System.Diagnostics.Stopwatch();
    private readonly List<Matrix4x4> _ssTmp = new List<Matrix4x4>(256);
    private LocationStream _sLs;
    private NaturePlacement _sNature;
    private MapGrid _sGrid;
    private NatureRenderer _sRenderer;
    private ICellGround _sGround;
    private float _sTs = 4f;
    private int _sSector = 16;
    private float _sNextProbe;
    private bool _sTypesReady;
    private Material[] _sMat;
    private float[] _sScale;
    private float[] _sCum;       // накопленные веса (для выбора типа)
    private float _sWeightSum;
    private Quaternion _sRot = Quaternion.identity;
    private bool _sRotReady;
    private bool _sBusy;
    private bool _sDrawDirty = true;
    private int _sPcx = int.MinValue, _sPcz = int.MinValue, _sLoadR = 1;
    private Matrix4x4[][][] _sBatches;
    private Transform _sRoot;
    private int _sTerrainMask;
    private int _sRays;

    // ---- автозапуск без правки сцены ----

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoStart()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoadedAuto;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoadedAuto;
        TrySpawnStreaming();
    }

    private static void OnSceneLoadedAuto(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
    {
        TrySpawnStreaming();
    }

    /// <summary>Создаёт объект с растениями в мире LocationStream, если его ещё нет. Выключатель: PlayerPrefs AF_ForestSprites (меню Alan Fury → Forest Sprites).</summary>
    public static void TrySpawnStreaming()
    {
        if (PlayerPrefs.GetInt(AutoSpawnPref, 1) == 0) return;
        if (FindObjectOfType<LocationStream>() == null) return;
        var all = FindObjectsOfType<SpriteVegetationPlacer>();
        for (int i = 0; i < all.Length; i++)
            if (all[i] != null && all[i].streaming && all[i].enabled) return;
        var go = new GameObject("ForestSpritePlants");
        var p = go.AddComponent<SpriteVegetationPlacer>();
        p.streaming = true;
    }

    [ContextMenu("Streaming: заполнить 6 тестовых типов")]
    public void FillTestTypes()
    {
        types = new List<VegetationType>();
        for (int i = 0; i < TestDefs.Length; i++)
        {
            var d = TestDefs[i];
            types.Add(new VegetationType
            {
                name = d.name,
                sprite = LoadForestSprite(d.res),
                weight = d.weight,
                targetHeight = d.height,
                bushLike = d.name == "bush" || d.name == "berry_bush",
                minScale = 0.85f,
                maxScale = 1.15f,
                collectible = d.collectible,
                pickupRadius = 1.2f,
            });
        }
        _sTypesReady = false;
    }

    private static Sprite LoadForestSprite(string res)
    {
        var s = Resources.Load<Sprite>(ResPath + res);
        if (s != null) return s;
        // Запас: PNG ещё не успел стать Sprite (импорт без настроек) — делаем спрайт сами, точечный фильтр, опора снизу.
        var tex = Resources.Load<Texture2D>(ResPath + res);
        if (tex == null) return null;
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0f), 100f, 0, SpriteMeshType.FullRect);
    }

    // ---- подготовка ----

    private bool StreamReady()
    {
        if (_sTypesReady && _sNature != null && _sGrid != null && _sGround != null) return _sGrid.IsReady && _sGrid.Streaming;
        if (Time.unscaledTime < _sNextProbe) return false;
        _sNextProbe = Time.unscaledTime + 1f;

        // Те же объекты, что использует LocationStream: его NaturePlacement (там деревья этого мира) и первый MapGrid.
        if (_sLs == null) _sLs = FindObjectOfType<LocationStream>();
        if (_sLs == null) return false;
        if (_sNature == null) _sNature = _sLs.nature != null ? _sLs.nature : FindObjectOfType<NaturePlacement>();
        if (_sGrid == null) _sGrid = FindObjectOfType<MapGrid>();
        if (_sNature == null || _sGrid == null || !_sNature.IsReady) return false;
        _sGround = _sNature.streamGround;
        if (_sGround == null || !_sGrid.IsReady || !_sGrid.Streaming) return false;

        _sTs = _sGrid.TileSize > 0.01f ? _sGrid.TileSize : 4f;
        _sSector = Mathf.Max(1, _sNature.sectorSize);
        if (!_sTypesReady && !PrepareStreamTypes()) return false;
        return true;
    }

    private bool PrepareStreamTypes()
    {
        if (types == null || types.Count == 0) FillTestTypes();
        int n = types.Count;
        _sMat = new Material[n];
        _sScale = new float[n];
        _sCum = new float[n];
        _sWeightSum = 0f;
        _sBush = new bool[n];
        _sBushCum = new float[n];
        _sBushWeightSum = 0f;
        _sBushSep = bushClusters;
        int valid = 0;
        for (int i = 0; i < n; i++)
        {
            var t = types[i];
            _sScale[i] = 1f;
            bool ok = t != null && (t.mesh3D != null || t.sprite != null);
            if (ok)
            {
                if (t.mesh3D != null) t.mesh = t.mesh3D;
                else if (t.mesh == null)
                {
                    t.mesh = BuildQuadFromSprite(t.sprite);
                    if (t.targetHeight > 0.001f)
                    {
                        float quadH = t.sprite.rect.height / t.sprite.pixelsPerUnit;
                        if (quadH > 0.0001f) _sScale[i] = t.targetHeight / quadH;
                    }
                }
                _sBush[i] = IsBush(t);
                _sMat[i] = t.material != null ? t.material : null;
                if (_sMat[i] == null && _sBush[i] && bushSway && t.sprite != null) _sMat[i] = MakeBushMaterial(t.sprite, t.name);
                if (_sMat[i] == null) _sMat[i] = MakeStreamMaterial(t.sprite, t.name);
                if (_sBush[i]) _sScale[i] *= Mathf.Max(0.1f, bushScaleMul);
                if (_sMat[i] != null) _sMat[i].enableInstancing = true;
                ok = t.mesh != null && _sMat[i] != null;
            }
            _sBushCum[i] = -1f;
            if (ok && t.weight > 0f)
            {
                if (_sBushSep && _sBush[i]) { _sBushWeightSum += t.weight; _sBushCum[i] = _sBushWeightSum; }
                else _sWeightSum += t.weight;
            }
            _sCum[i] = ok ? _sWeightSum : -1f;
            if (ok) valid++;
        }
        if (valid == 0 || (_sWeightSum <= 0f && _sBushWeightSum <= 0f))
        {
            Debug.LogWarning("SpriteVegetationPlacer(streaming): нет ни одного типа со спрайтом/материалом и весом > 0. " +
                             "Проверьте Assets/Alan_Fury/Map/Forest/Resources/ForestSprites/*.png");
            _sNextProbe = Time.unscaledTime + 5f;
            return false;
        }
        _sBatches = new Matrix4x4[n][][];
        _sTypesReady = true;
        _sDrawDirty = true;
        if (logBake)
            Debug.Log($"[AF.Load] SpriteVegetationPlacer(streaming): типов {valid}/{n}, density={streamDensity}, sector={_sSector}, tile={_sTs}");
        return true;
    }

    private static bool IsBush(VegetationType t)
    {
        return t != null && (t.bushLike || t.name == "bush" || t.name == "berry_bush");
    }

    /// <summary>Материал куста на Nature/BushBillboard (ветер + прогиб от _BushPlayerPos, инстансинг). null — шейдер не найден.</summary>
    private Material MakeBushMaterial(Sprite sprite, string nameHint)
    {
        if (sprite == null) return null;
        if (_bushShader == null) _bushShader = Resources.Load<Shader>(ResPath + "BushBillboard");
        if (_bushShader == null) _bushShader = Shader.Find("Nature/BushBillboard");
        if (_bushShader == null)
        {
            Debug.LogWarning("SpriteVegetationPlacer: шейдер Nature/BushBillboard не найден — кусты без колыхания (Resources/ForestSprites/BushBillboard.shader).");
            return null;
        }
        var m = new Material(_bushShader) { name = "ForestBush_" + nameHint, enableInstancing = true };
        m.SetTexture("_BaseMap", sprite.texture);
        m.SetColor("_Color", bushTint);
        m.SetFloat("_Brightness", bushBrightness);
        m.SetFloat("_WindStrength", bushWindStrength);
        m.SetFloat("_WindSpeed", bushWindSpeed);
        m.SetFloat("_PushRadius", bushPushRadius);
        m.SetFloat("_PushStrength", bushPushStrength);
        m.renderQueue = 2450;
        return m;
    }

    /// <summary>URP Lit с отсечкой по альфе (cutout), инстансинг. Текстура — из спрайта (Point задаётся импортом / LoadForestSprite).</summary>
    private Material MakeStreamMaterial(Sprite sprite, string nameHint)
    {
        if (sprite == null) return null;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) return null;

        var m = new Material(sh) { name = "ForestSprite_" + nameHint, enableInstancing = true };
        var tex = sprite.texture;
        m.SetTexture("_BaseMap", tex);
        m.SetTexture("_MainTex", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_AlphaClip", 1f);
        m.SetFloat("_Cutoff", 0.5f);
        m.SetFloat("_Cull", 0f);
        m.SetFloat("_ZWrite", 1f);
        m.SetFloat("_SrcBlend", 1f);
        m.SetFloat("_DstBlend", 0f);
        m.SetFloat("_Smoothness", 0f);
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_SpecularHighlights", 0f);
        m.SetFloat("_EnvironmentReflections", 0f);
        m.SetFloat("_ReceiveShadows", 0f);
        m.EnableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        m.SetOverrideTag("RenderType", "TransparentCutout");
        m.renderQueue = 2450;
        return m;
    }

    private void ResolveStreamRotation()
    {
        if (_sRotReady) return;
        Quaternion fallback = Quaternion.Euler(streamSpriteEuler);
        Quaternion r = fallback;
        bool found = false;
        if (useCameraRotation)
        {
            var cf = FindObjectOfType<CameraFollow>();
            if (cf != null && cf.lockRotation) { r = Quaternion.Euler(cf.fixedRotation); found = true; }
            else if (Camera.main != null) { r = Camera.main.transform.rotation; found = true; }
        }
        _sRot = r;
        _sRotReady = found || !useCameraRotation;
        if (_sRotReady && logBake)
            Debug.Log($"[AF.Load] SpriteVegetationPlacer(streaming): поворот спрайта {_sRot.eulerAngles}");
    }

    private bool StreamPlayer()
    {
        if (_sLs != null && _sLs.player != null) { player = _sLs.player; return true; }
        if (_sRenderer == null) _sRenderer = FindObjectOfType<NatureRenderer>();
        if (_sRenderer != null && _sRenderer.player != null) { player = _sRenderer.player; return true; }
        if (player != null) return true;
        player = PlayerRegistry.ResolvePrimary();
        return player != null;
    }

    // ---- цикл ----

    private void StreamUpdate()
    {
        if (!StreamReady()) return;
        if (!StreamPlayer()) return;
        Shader.SetGlobalVector(BushPlayerPosId, player.position); // для Nature/BushBillboard: прогиб кустов от игрока

        int every = _sBusy ? 1 : Mathf.Max(1, streamCheckEveryNFrames);
        if (Time.frameCount % every == 0)
            StreamTick();
        DrawStream();
    }

    private void StreamTick()
    {
        ResolveStreamRotation();
        float sectorWorld = Mathf.Max(0.01f, _sSector * _sTs);
        Vector3 co = _sGround.CellOrigin;
        int pcx = Mathf.FloorToInt((player.position.x - co.x) / sectorWorld);
        int pcz = Mathf.FloorToInt((player.position.z - co.z) / sectorWorld);
        int loadR = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(streamDrawRadius, 16f) / sectorWorld));
        int unloadR = Mathf.Max(loadR + 1, Mathf.CeilToInt((Mathf.Max(streamDrawRadius, 16f) + streamUnloadExtra) / sectorWorld));
        if (pcx != _sPcx || pcz != _sPcz || loadR != _sLoadR) _sDrawDirty = true;
        _sPcx = pcx; _sPcz = pcz; _sLoadR = loadR;

        // выгрузка далёких
        _ssDrop.Clear();
        foreach (var kv in _ss)
            if (Mathf.Abs(kv.Key.x - pcx) > unloadR || Mathf.Abs(kv.Key.y - pcz) > unloadR)
                _ssDrop.Add(kv.Key);
        for (int i = 0; i < _ssDrop.Count; i++) StreamUnload(_ssDrop[i]);

        // запекание: ближайший сектор, у которого загружены деревья и устарел штамп
        var sw = _ssWatch;
        sw.Restart();
        int done = 0;
        int maxDone = sectorsPerFrame <= 0 ? int.MaxValue : sectorsPerFrame;
        double budget = bakeBudgetMs <= 0f ? double.MaxValue : bakeBudgetMs;
        while (true)
        {
            if (!PickStaleSector(pcx, pcz, loadR, out int bsx, out int bsz, out int bstamp))
            {
                _sBusy = false;
                return;
            }
            StreamBake(bsx, bsz, bstamp);
            done++;
            if (done >= maxDone || sw.Elapsed.TotalMilliseconds >= budget)
            {
                _sBusy = true; // что-то могло остаться
                return;
            }
        }
    }

    private bool PickStaleSector(int pcx, int pcz, int loadR, out int bsx, out int bsz, out int bstamp)
    {
        bool found = false;
        bsx = bsz = bstamp = 0;
        int bd2 = 0;
        for (int sx = pcx - loadR; sx <= pcx + loadR; sx++)
        {
            for (int sz = pcz - loadR; sz <= pcz + loadR; sz++)
            {
                // без деревьев сектора растения не ставим: иначе они «выскочат» там, где потом вырастет дерево
                if (!TreesLoaded(sx, sz)) continue;
                int stamp = SectorStamp(sx, sz);
                if (_ss.TryGetValue(new Vector2Int(sx, sz), out var ex) && ex.stamp == stamp) continue;
                int dx = sx - pcx, dz = sz - pcz;
                int d2 = dx * dx + dz * dz;
                if (!found || d2 < bd2) { found = true; bsx = sx; bsz = sz; bstamp = stamp; bd2 = d2; }
            }
        }
        return found;
    }

    /// <summary>Деревья сектора есть в NaturePlacement (есть списки деревьев этого сектора).</summary>
    private bool TreesLoaded(int sx, int sz)
    {
        var variants = _sNature.allVariants;
        var layers = _sNature.variantLayer;
        if (variants == null || layers == null) return true;
        var key = new Vector2Int(sx, sz);
        bool anyTreeLayer = false;
        for (int i = 0; i < variants.Count && i < layers.Count; i++)
        {
            if (layers[i] == null || !layers[i].IsTree) continue;
            anyTreeLayer = true;
            var lists = variants[i].sectorLists;
            if (lists != null && lists.ContainsKey(key)) return true;
        }
        return !anyTreeLayer;
    }

    /// <summary>
    /// Хеш деревьев в секторе + treeGapCells клеток вокруг и сдвига окна MapGrid. Изменился (соседний сектор догрузил деревья, окно сдвинулось) — сектор перезапекается.
    /// Флаги MapGrid — в координатах окна: x - StreamOriginX (в отличие от старого CellHasTree, не абсолютные).
    /// </summary>
    private int SectorStamp(int sx, int sz)
    {
        int ox = _sGrid.StreamOriginX, oz = _sGrid.StreamOriginZ;
        int b = Mathf.Max(1, Mathf.Max(treeGapCells, bushTreeGapCells)); // граница = отступ от деревьев: дерево соседнего сектора может задеть наши клетки
        int x0 = sx * _sSector - b, z0 = sz * _sSector - b;
        int x1 = sx * _sSector + _sSector - 1 + b, z1 = sz * _sSector + _sSector - 1 + b;
        unchecked
        {
            int h = 17;
            h = h * 31 + ox;
            h = h * 31 + oz;
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    int lx = x - ox, lz = z - oz;
                    if (!_sGrid.InBounds(lx, lz)) { h = h * 31 + 7; continue; }
                    if (_sGrid.HasFlag(lx, lz, MapGrid.OccupancyFlags.Tree | MapGrid.OccupancyFlags.TreeTrunk))
                        h = (h * 16777619) ^ (x * 73856093 ^ z * 19349663);
                }
            }
            return h;
        }
    }

    // ---- запекание сектора ----

    private void StreamBake(int sx, int sz, int stamp)
    {
        float t0 = Time.realtimeSinceStartup;
        _sRays = 0;
        var key = new Vector2Int(sx, sz);
        StreamUnload(key); // старая версия убирается только сейчас — без «дыры»
        var data = new StreamSector { stamp = stamp, perType = new List<Matrix4x4>[types.Count] };
        int total = 0;
        float ts = _sTs;
        Vector3 co = _sGround.CellOrigin;
        int x0 = sx * _sSector, z0 = sz * _sSector;
        int perCell = Mathf.Clamp(streamMaxPerCell, 1, 2);

        for (int x = x0; x < x0 + _sSector; x++)
        {
            for (int z = z0; z < z0 + _sSector; z++)
            {
                // дешёвый отсев по хешу клетки до всех проверок
                if (Hash01(x, z, streamSeed, 1) >= streamDensity) continue;
                if (!CellFree(x, z)) continue;

                int count = (perCell >= 2 && Hash01(x, z, streamSeed, 2) < secondPlantChance) ? 2 : 1;
                for (int i = 0; i < count; i++)
                {
                    int ti = PickType(Hash01(x, z, streamSeed, 10 + i));
                    if (ti < 0) continue;
                    var t = types[ti];

                    float fx, fz;
                    if (count == 1)
                    {
                        fx = Mathf.Lerp(0.2f, 0.8f, Hash01(x, z, streamSeed, 20));
                        fz = Mathf.Lerp(0.2f, 0.8f, Hash01(x, z, streamSeed, 21));
                    }
                    else
                    {
                        // двое в одной клетке — по разным половинам, чтобы не слипались
                        float cx = i == 0 ? 0.28f : 0.72f;
                        float cz = i == 0 ? 0.30f : 0.70f;
                        fx = Mathf.Clamp(cx + (Hash01(x, z, streamSeed, 22 + i) - 0.5f) * 0.24f, 0.12f, 0.88f);
                        fz = Mathf.Clamp(cz + (Hash01(x, z, streamSeed, 24 + i) - 0.5f) * 0.24f, 0.12f, 0.88f);
                    }
                    float px = co.x + (x + fx) * ts;
                    float pz = co.z + (z + fz) * ts;
                    float gy = StreamGroundY(px, pz, _sGround.Height(x, z));
                    var pos = new Vector3(px, gy + streamHeightOffset + t.heightOffset, pz);

                    float s = Mathf.Lerp(t.minScale, t.maxScale, Hash01(x, z, streamSeed, 30 + i)) * _sScale[ti];
                    float mirror = randomMirror && Hash01(x, z, streamSeed, 40 + i) < 0.5f ? -1f : 1f;
                    var m = Matrix4x4.TRS(pos, _sRot, new Vector3(s * mirror, s, s));

                    var list = data.perType[ti];
                    if (list == null) { list = new List<Matrix4x4>(16); data.perType[ti] = list; }
                    list.Add(m);
                    total++;

                    // подбор — только если задан предмет: без ItemData подсказка «Собрать [E]» была бы ложной
                    if (t.collectible && t.itemData != null)
                        CreateStreamPickup(t, ti, key, data, pos);
                }
            }
        }

        if (_sBushSep && _sBushWeightSum > 0f) BakeBushClusters(sx, sz, key, data, ref total);

        _ss[key] = data;
        _sDrawDirty = true;
        if (logBake)
        {
            float ms = (Time.realtimeSinceStartup - t0) * 1000f;
            Debug.Log($"[AF.Load] SpriteVegetationPlacer.StreamBake {sx},{sz} {ms:0.0}ms plants={total} rays={_sRays} stamp={stamp}");
        }
    }

    private int PickBushType(float r01)
    {
        float r = r01 * _sBushWeightSum;
        int last = -1;
        for (int i = 0; i < _sBushCum.Length; i++)
        {
            if (_sBushCum[i] < 0f) continue;
            last = i;
            if (r < _sBushCum[i]) return i;
        }
        return last;
    }

    /// <summary>
    /// Кусты пятнами: мир поделён на ячейки bushClusterSpacing клеток, в каждой (по хешу + Perlin) может быть центр пятна.
    /// Кусты пятна считаются целиком детерминированно (хеш ячейки), сектор берёт только те, что попали в его клетки —
    /// пятно на границе секторов получается цельным. Только свободные клетки травы (CellFree с bushTreeGapCells).
    /// </summary>
    private void BakeBushClusters(int sx, int sz, Vector2Int key, StreamSector data, ref int total)
    {
        int S = _sSector;
        int x0 = sx * S, z0 = sz * S;
        float ts = _sTs;
        Vector3 co = _sGround.CellOrigin;
        int sp = Mathf.Max(2, bushClusterSpacing);
        float radius = Mathf.Max(0.5f, bushClusterRadius);
        float reach = radius / ts + 1f; // клеток: насколько пятно выходит за свою ячейку
        int gx0 = Mathf.FloorToInt((x0 - reach) / sp), gx1 = Mathf.FloorToInt((x0 + S + reach) / sp);
        int gz0 = Mathf.FloorToInt((z0 - reach) / sp), gz1 = Mathf.FloorToInt((z0 + S + reach) / sp);
        float noff = 100f + (streamSeed & 0xFFFF) * 0.37f;
        int minN = Mathf.Min(bushMinPerCluster, bushMaxPerCluster), maxN = Mathf.Max(bushMinPerCluster, bushMaxPerCluster);
        float minD2 = bushMinSpacing * bushMinSpacing;
        int seed = streamSeed + 7919;

        for (int gx = gx0; gx <= gx1; gx++)
        {
            for (int gz = gz0; gz <= gz1; gz++)
            {
                // центр пятна: джиттер внутри ячейки, координаты в клетках
                float cx = (gx + Mathf.Lerp(0.15f, 0.85f, Hash01(gx, gz, seed, 101))) * sp;
                float cz = (gz + Mathf.Lerp(0.15f, 0.85f, Hash01(gx, gz, seed, 102))) * sp;

                // Perlin: где вообще бывают заросли; на краю зоны шанс плавно падает
                float n = Mathf.PerlinNoise(cx * bushNoiseScale + noff, cz * bushNoiseScale + noff);
                float f = Mathf.Clamp01(Mathf.InverseLerp(bushNoiseThreshold - 0.1f, bushNoiseThreshold + 0.15f, n));
                f = f * f * (3f - 2f * f);
                if (Hash01(gx, gz, seed, 100) >= bushClusterChance * f) continue;

                int count = minN + Mathf.Min(maxN - minN, (int)(Hash01(gx, gz, seed, 103) * (maxN - minN + 1)));
                float wcx = co.x + cx * ts, wcz = co.z + cz * ts;
                _bushTmp.Clear();
                int attempts = count * 4;
                for (int a = 0; a < attempts && _bushTmp.Count < count; a++)
                {
                    float ang = Hash01(gx, gz, seed, 200 + a * 4) * (Mathf.PI * 2f);
                    float rad = Mathf.Sqrt(Hash01(gx, gz, seed, 201 + a * 4)) * radius;
                    float px = wcx + Mathf.Cos(ang) * rad;
                    float pz = wcz + Mathf.Sin(ang) * rad;

                    bool tooClose = false;
                    for (int j = 0; j < _bushTmp.Count; j++)
                    {
                        float ddx = _bushTmp[j].x - px, ddz = _bushTmp[j].y - pz;
                        if (ddx * ddx + ddz * ddz < minD2) { tooClose = true; break; }
                    }
                    if (tooClose) continue;
                    _bushTmp.Add(new Vector2(px, pz)); // слот занят независимо от сектора и местности — одинаково для всех секторов
                    int bi = _bushTmp.Count - 1;

                    int ix = Mathf.FloorToInt((px - co.x) / ts), iz = Mathf.FloorToInt((pz - co.z) / ts);
                    if (ix < x0 || ix >= x0 + S || iz < z0 || iz >= z0 + S) continue; // этот куст рисует соседний сектор
                    if (!CellFree(ix, iz, bushTreeGapCells)) continue;

                    int ti = PickBushType(Hash01(gx, gz, seed, 300 + bi));
                    if (ti < 0) continue;
                    var t = types[ti];

                    float gy = StreamGroundY(px, pz, _sGround.Height(ix, iz));
                    var pos = new Vector3(px, gy + streamHeightOffset + t.heightOffset, pz);
                    float s = Mathf.Lerp(t.minScale, t.maxScale, Hash01(gx, gz, seed, 400 + bi)) * _sScale[ti];
                    float mirror = randomMirror && Hash01(gx, gz, seed, 500 + bi) < 0.5f ? -1f : 1f;
                    var m = Matrix4x4.TRS(pos, _sRot, new Vector3(s * mirror, s, s));

                    var list = data.perType[ti];
                    if (list == null) { list = new List<Matrix4x4>(16); data.perType[ti] = list; }
                    list.Add(m);
                    total++;

                    if (t.collectible && t.itemData != null)
                        CreateStreamPickup(t, ti, key, data, pos);
                }
            }
        }
    }

    private int PickType(float r01)
    {
        float r = r01 * _sWeightSum;
        int last = -1;
        for (int i = 0; i < _sCum.Length; i++)
        {
            if (_sCum[i] < 0f) continue;
            if (_sBushSep && _sBush != null && _sBush[i]) continue; // кусты — отдельно, пятнами
            last = i;
            if (r < _sCum[i]) return i;
        }
        return last;
    }

    /// <summary>
    /// Свободная клетка травы: суша, не дорога (и не рядом с дорогой), зона с травой по слотам Forest, нет дерева в радиусе treeGapCells
    /// (проверка по MapGrid в координатах окна), нет укрытия (Full / MaxHeight) и трудной клетки (корни, кусты).
    /// </summary>
    private bool CellFree(int x, int z) { return CellFree(x, z, treeGapCells); }

    private bool CellFree(int x, int z, int gapCells)
    {
        if (_sGround.Height(x, z) <= waterLevel) return false;

        int ox = _sGrid.StreamOriginX, oz = _sGrid.StreamOriginZ;
        int lx = x - ox, lz = z - oz;
        int gap = avoidTrees ? Mathf.Max(0, gapCells) : 0;
        for (int dz = -gap; dz <= gap; dz++)
        {
            for (int dx = -gap; dx <= gap; dx++)
            {
                int ax = lx + dx, az = lz + dz;
                if (!_sGrid.InBounds(ax, az)) return false; // за окном флаги неизвестны
                if (avoidTrees && _sGrid.HasFlag(ax, az, MapGrid.OccupancyFlags.Tree | MapGrid.OccupancyFlags.TreeTrunk)) return false;
            }
        }
        if (!_sGrid.InBounds(lx, lz)) return false;

        if (skipRoadsAndVerge)
        {
            if (_sGrid.HasFlag(lx, lz, MapGrid.OccupancyFlags.Road)) return false;
            if (_sGround.IsRoad(x, z) || _sGround.IsRoad(x - 1, z) || _sGround.IsRoad(x + 1, z)
                || _sGround.IsRoad(x, z - 1) || _sGround.IsRoad(x, z + 1)) return false;
        }
        if (skipCover)
        {
            if (_sGrid.HasSightCover(lx, lz)) return false;
            if (_sGrid.GetCost(lx, lz) > 1.01f) return false;
        }
        if (requireGrassZone && !GrassZone(x, z)) return false; // самая дорогая проверка — последней
        return true;
    }

    private bool GrassZone(int x, int z)
    {
        var zone = _sGround.ZoneAt(x, z);
        if (zone == NaturePlacement.Zone.None) return false;
        if (_sNature.forest != null)
            return _sNature.forest.DensityFor(zone, NaturePlacement.LayerKind.Grass) > 0.0001f;
        return true;
    }

    private float StreamGroundY(float wx, float wz, float fallback)
    {
        if (!streamRaycastHeight) return fallback;
        _sRays++;
        if (_sTerrainMask == 0)
        {
            int m = LayerMask.GetMask("Terrain");
            _sTerrainMask = m != 0 ? m : ~0;
        }
        if (Physics.Raycast(new Vector3(wx, 800f, wz), Vector3.down, out RaycastHit hit, 1600f, _sTerrainMask, QueryTriggerInteraction.Ignore))
            return hit.point.y;
        return fallback;
    }

    private static float Hash01(int x, int z, int a, int b)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + a * 1274126177 + b);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) * (1f / 4294967295f);
        }
    }

    // ---- подбор, выгрузка, отрисовка ----

    private void CreateStreamPickup(VegetationType t, int typeIndex, Vector2Int sector, StreamSector data, Vector3 pos)
    {
        if (_sRoot == null)
        {
            _sRoot = new GameObject("StreamPickups").transform;
            _sRoot.SetParent(transform, false);
        }
        if (data.pickups == null)
        {
            data.pickups = new GameObject($"Pickups_{sector.x}_{sector.y}").transform;
            data.pickups.SetParent(_sRoot, false);
        }
        var go = new GameObject($"Pickup_{t.name}");
        go.transform.SetParent(data.pickups, false);
        go.transform.position = pos;
        var col = go.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = t.pickupRadius;
        go.AddComponent<CollectablePlant>().Init(this, typeIndex, sector, pos, t.itemData, t.itemCount);
    }

    private bool RemoveStreamInstance(int typeIndex, Vector2Int sector, Vector3 worldPos)
    {
        if (!_ss.TryGetValue(sector, out var data) || data.perType == null) return false;
        if (typeIndex < 0 || typeIndex >= data.perType.Length || data.perType[typeIndex] == null) return false;
        var list = data.perType[typeIndex];
        for (int i = 0; i < list.Count; i++)
        {
            Vector3 p = list[i].GetColumn(3);
            if ((p - worldPos).sqrMagnitude < 0.0001f)
            {
                list.RemoveAt(i);
                _sDrawDirty = true;
                return true;
            }
        }
        return false;
    }

    private void StreamUnload(Vector2Int key)
    {
        if (!_ss.TryGetValue(key, out var data)) return;
        if (data.pickups != null) SafeDestroy(data.pickups.gameObject);
        _ss.Remove(key);
        _sDrawDirty = true;
    }

    /// <summary>Склеивает матрицы секторов в окне по типам в батчи по 1023. Пересобирается только при изменении набора секторов или смене сектора игрока.</summary>
    private void RebuildStreamBatches()
    {
        for (int ti = 0; ti < types.Count; ti++)
        {
            _ssTmp.Clear();
            if (_sCum[ti] >= 0f)
            {
                for (int sx = _sPcx - _sLoadR; sx <= _sPcx + _sLoadR; sx++)
                    for (int sz = _sPcz - _sLoadR; sz <= _sPcz + _sLoadR; sz++)
                        if (_ss.TryGetValue(new Vector2Int(sx, sz), out var d) && d.perType != null && ti < d.perType.Length && d.perType[ti] != null)
                            _ssTmp.AddRange(d.perType[ti]);
            }
            _sBatches[ti] = _ssTmp.Count > 0 ? SplitToBatches(_ssTmp) : null;
        }
        _sDrawDirty = false;
    }

    private void DrawStream()
    {
        if (_sBatches == null || _sCum == null) return;
        if (_sDrawDirty) RebuildStreamBatches();
        for (int ti = 0; ti < types.Count; ti++)
        {
            var batches = _sBatches[ti];
            var t = types[ti];
            if (batches == null || t.mesh == null || _sMat[ti] == null) continue;
            for (int b = 0; b < batches.Length; b++)
                Graphics.DrawMeshInstanced(t.mesh, 0, _sMat[ti], batches[b], batches[b].Length, null,
                    UnityEngine.Rendering.ShadowCastingMode.Off, false);
        }
    }

    private static void SafeDestroy(Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) Destroy(o);
        else DestroyImmediate(o);
    }

    private void OnDestroy()
    {
        if (streaming) Shader.SetGlobalVector(BushPlayerPosId, new Vector4(1e6f, 0f, 1e6f, 0f)); // кусты больше не клонятся
        _ssDrop.Clear();
        foreach (var k in _ss.Keys) _ssDrop.Add(k);
        for (int i = 0; i < _ssDrop.Count; i++) StreamUnload(_ssDrop[i]);
        if (_sRoot != null) SafeDestroy(_sRoot.gameObject);
        if (_sMat != null)
            for (int i = 0; i < _sMat.Length; i++)
                if (_sMat[i] != null && (types[i] == null || types[i].material == null)) SafeDestroy(_sMat[i]);
        if (types != null)
            for (int i = 0; i < types.Count; i++)
                if (types[i] != null && types[i].mesh != null && types[i].mesh3D == null) SafeDestroy(types[i].mesh);
    }

    // =================== Проверка ===================

    private bool Validate()
    {
        if (heightSource == null || !heightSource.isGenerated)
        {
            Debug.LogError("SpriteVegetationPlacer: HeightMapGenerator не готов!");
            return false;
        }
        if (terrainBuilder == null)
        {
            Debug.LogError("SpriteVegetationPlacer: нет ChunkedTerrainBuilder!");
            return false;
        }
        return true;
    }
}
