using UnityEngine;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Стриминг природы по слоям.
/// Слои: Основной лес / Маленькие деревья / Кусты / Растения / Трава.
/// Настройки области (чаща, лес, роща, граница) и слоты — в Forest, создаёт Leshiy.
/// Плейсер принимает слоты из файла и ставит в них префабы.
/// </summary>
public class NaturePlacement : MonoBehaviour, CollectablePlant.IInstanceRemover
{
    public enum Zone : byte { None = 0, Grove = 1, Forest = 2, Thicket = 3, Clearing = 4, ForestBorder = 5, DarkForest = 6 }
    public enum LayerKind : byte { MainForest = 0, SmallTree = 1, Bush = 2, Plant = 3, Grass = 4 }

    [System.Serializable]
    public class NatureVariant
    {
        public string name = "Variant";
        [Tooltip("Префаб (для деревьев/live).")]
        public GameObject prefab;
        [Tooltip("Меш для инстансинга. Если пусто — из prefab.")]
        public Mesh mesh;
        [Tooltip("Материал с Enable GPU Instancing.")]
        public Material material;
        [Tooltip("Спрайт (кусты/растения).")]
        public Sprite sprite;

        [Range(0f, 100f)]
        [Tooltip("Доля среди вариантов слоя (вес).")]
        public float weight = 100f;

        public float minScale = 0.9f;
        public float maxScale = 1.3f;
        public float heightOffset = 0f;
        public bool randomYRotation = true;
        public bool castShadows = true;
        public Vector3 spriteEuler = Vector3.zero;

        [Header("Укрытие (зрение)")]
        [Tooltip("Свои значения вместо слоя.")]
        public bool overrideCover = false;
        public MapGrid.SightCoverMode sightCover = MapGrid.SightCoverMode.None;
        [Tooltip("Если MaxHeight — высота укрытия над землёй (м).")]
        public float maxCoverHeight = 2.5f;

        [Header("Legacy cover settings (trees now use fixed 0 / 1.5m / 1m rings)")]
        [Tooltip("Торчащие корни: вокруг ствола зоны укрытия. Внутренняя зона сильнее и не перезаписывается внешней.")]
        [HideInInspector] public bool hasProtrudingRoots = true;
        [Tooltip("Радиус полного укрытия (клетки). 0 = нет.")]
        [HideInInspector] public int fullCoverRadiusCells = 0;
        [Tooltip("Радиус высокого укрытия (клетки). 0 = нет.")]
        [HideInInspector] public int highCoverRadiusCells = 1;
        [Tooltip("Высота высокого укрытия над землёй клетки (м).")]
        [HideInInspector] public float highCoverHeight = 1.5f;
        [Tooltip("Радиус укрытия от корней (клетки). 0 = нет.")]
        [HideInInspector] public int rootCoverRadiusCells = 2;
        [Tooltip("Высота укрытия от корней над землёй клетки (м).")]
        [HideInInspector] public float rootCoverHeight = 1f;

        [HideInInspector] public Mesh resolvedMesh;
        [HideInInspector] public List<MeshPart> parts;
        [HideInInspector] public MaterialPropertyBlock propertyBlock;
        [HideInInspector] public Dictionary<Vector2Int, Matrix4x4[][]> sectors;
        [HideInInspector] public Dictionary<Vector2Int, List<Matrix4x4>> sectorLists;
    }

    public class MeshPart
    {
        public Mesh mesh;
        public Material material;
        public Matrix4x4 localToRoot;
        public int submesh;
    }

    [System.Serializable]
    public class NatureLayer
    {
        public string name = "Layer";
        public LayerKind kind = LayerKind.MainForest;
        public bool enabled = true;

        [Tooltip("Занятость клеток (только деревья). 3 = 3x3.")]
        public int footprint = 3;

        [Header("Варианты (вес = доля)")]
        public List<NatureVariant> variants = new List<NatureVariant>();

        [Header("Укрытие (зрение)")]
        [Tooltip("Full — глухое. MaxHeight — закрывает луч ниже maxCoverHeight.")]
        public MapGrid.SightCoverMode sightCover = MapGrid.SightCoverMode.None;
        [Tooltip("Высота укрытия над землёй клетки (м), если режим MaxHeight.")]
        public float maxCoverHeight = 2.5f;

        public bool IsTree => kind == LayerKind.MainForest || kind == LayerKind.SmallTree;
        public bool UsesVisionFade => IsTree;
    }

    [Header("Источники")]
    public HeightMapGenerator heightSource;
    public ChunkedTerrainBuilder terrainBuilder;
    public MapGrid mapGrid;

    [Header("Лес")]
    public Leshiy leshiy;
    public Forest forest;

    [HideInInspector] public List<NatureLayer> layers = new List<NatureLayer>();
    [HideInInspector] public MapLayout layout;
    [HideInInspector] public float waterLevel = 0f;
    [HideInInspector] public int borderCells = 2;
    [HideInInspector] public int sectorSize = 16;
    [HideInInspector] public float streamRadius = 50f;
    [HideInInspector] public float unloadExtra = 30f;
    [HideInInspector] public float grassUnderTreeMult = 0.28f;
    [HideInInspector] public float grassClusterNoiseScale = 0.09f;
    [HideInInspector] public Vector2 grassClusterOffset = new Vector2(41.2f, 8.7f);

    [Header("Темный лес (Воющая пуща): группы деревьев и коридоры")]
    [Tooltip("Шаг ячеек кластеров, в клетках MapGrid. Одна ячейка — одна густая группа деревьев.")]
    [Min(4)] public int darkClusterCell = 16;
    [Tooltip("Полуширина коридора между группами, в клетках (по границе ячеек Вороного).")]
    [Min(0.5f)] public float darkCorridorHalf = 1.6f;
    [Tooltip("Множитель плотности деревьев внутри группы (густо).")]
    [Range(1f, 3f)] public float darkClusterBoost = 1.6f;
    [Tooltip("Множитель плотности деревьев в коридоре. 0 = чистый проход.")]
    [Range(0f, 1f)] public float darkCorridorMult = 0f;
    [Tooltip("Множитель кустов в коридоре (чтобы проход был виден и проходим).")]
    [Range(0f, 1f)] public float darkCorridorBushMult = 0.25f;

    [Header("Отладка")]
    public bool verboseLogs = false;

    [Header("Проходимость")]
    [Tooltip("Cost клеток корней вокруг ствола (кольца 1..rootMoveRadiusCells). Не понижает уже выставленный.")]
    public float rootMoveCost = 2.75f;
    [Tooltip("Сколько колец вокруг ствола считаются корнями (макс. 2 = зона 5x5).")]
    [Range(0, 2)] public int rootMoveRadiusCells = 2;
    [Tooltip("Cost клетки куста.")]
    public float bushMoveCost = 2.2f;

    public bool IsReady => _ready;
    public ICellGround streamGround;
    /// <summary>Растёт на каждой загрузке/выгрузке сектора. NatureRenderer по нему решает, пересобирать ли списки.</summary>
    public int StreamStamp { get; private set; }

    private bool _ready;
    private readonly HashSet<Vector2Int> _loaded = new HashSet<Vector2Int>();
    private readonly List<Vector2Int> _toUnload = new List<Vector2Int>();
    private const int BatchSize = 1023;

    [HideInInspector] public List<NatureVariant> allVariants = new List<NatureVariant>();
    [HideInInspector] public List<NatureLayer> variantLayer = new List<NatureLayer>();

    [ContextMenu("Fill Default Layers (HP Forest)")]
    public void FillDefaultLayers()
    {
        layers = new List<NatureLayer>
        {
            new NatureLayer
            {
                name = "Основной лес",
                kind = LayerKind.MainForest,
                enabled = true,
                footprint = 3,
                sightCover = MapGrid.SightCoverMode.Full,
                maxCoverHeight = 0f,
                variants = new List<NatureVariant>
                {
                    new NatureVariant
                    {
                        name = "Tree_Main",
                        weight = 100f,
                        minScale = 2.8f,
                        maxScale = 4.2f,
                        castShadows = true,
                        randomYRotation = true
                    }
                }
            },
            new NatureLayer
            {
                name = "Маленькие деревья",
                kind = LayerKind.SmallTree,
                enabled = false,
                footprint = 2,
                sightCover = MapGrid.SightCoverMode.MaxHeight,
                maxCoverHeight = 2.4f,
                variants = new List<NatureVariant>
                {
                    new NatureVariant { name = "SmallTree_Stub", weight = 100f, minScale = 0.5f, maxScale = 0.85f }
                }
            },
            new NatureLayer
            {
                name = "Кусты",
                kind = LayerKind.Bush,
                enabled = false,
                footprint = 1,
                sightCover = MapGrid.SightCoverMode.MaxHeight,
                maxCoverHeight = 1.2f,
                variants = new List<NatureVariant>
                {
                    new NatureVariant { name = "Bush_Stub", weight = 100f, minScale = 0.7f, maxScale = 1.1f }
                }
            },
            new NatureLayer
            {
                name = "Растения",
                kind = LayerKind.Plant,
                enabled = false,
                footprint = 1,
                variants = new List<NatureVariant>
                {
                    new NatureVariant { name = "Plant_Stub", weight = 100f, minScale = 0.6f, maxScale = 1.0f }
                }
            },
            MakeDefaultGrassLayer()
        };
        Debug.Log("NaturePlacement: default layers filled (Main Forest + Grass).");
    }

    [ContextMenu("Init")]
    public void Init()
    {
        if (!Validate()) return;

        PullFromLeshiy();
        if (layers == null || layers.Count == 0)
            FillDefaultLayers();
        EnsureGrassLayer();
        BindForest();
        EnsureGrassField();

        allVariants.Clear();
        variantLayer.Clear();

        foreach (var layer in layers)
        {
            if (layer == null || !layer.enabled || layer.variants == null) continue;
            foreach (var v in layer.variants)
            {
                if (v == null) continue;
                if (!ResolveParts(v))
                {
                    if (layer.kind != LayerKind.Grass)
                        Debug.LogWarning($"NaturePlacement: '{layer.name}/{v.name}' — нет частей mesh/material, пропуск.");
                    continue;
                }
                v.propertyBlock = new MaterialPropertyBlock();
                if (v.sprite != null && v.mesh == null && v.prefab == null)
                {
                    v.propertyBlock.SetTexture("_BaseMap", v.sprite.texture);
                    v.propertyBlock.SetTexture("_MainTex", v.sprite.texture);
                }
                if (v.sectors == null) v.sectors = new Dictionary<Vector2Int, Matrix4x4[][]>();
                if (v.sectorLists == null) v.sectorLists = new Dictionary<Vector2Int, List<Matrix4x4>>();
                allVariants.Add(v);
                variantLayer.Add(layer);
            }
        }

        _ready = true;
        int partSum = 0;
        for (int i = 0; i < allVariants.Count; i++)
            if (allVariants[i].parts != null) partSum += allVariants[i].parts.Count;
        if (verboseLogs)
        {
            Debug.Log($"NaturePlacement: Init OK, variants={allVariants.Count}, parts={partSum}");
            DumpSettings("Init");
        }
    }

    private void Start()
    {
        if (verboseLogs) DumpSettings("Start");
    }

    public void UpdateStreaming(Vector3 playerPos)
    {
        if (!_ready) return;

        // Hex: хозяин стрима — LocationStream. Здесь не грузим и не выгружаем.
        if (streamGround != null) return;

        if (heightSource == null || !heightSource.isGenerated || terrainBuilder == null)
            return;

        float ts = terrainBuilder.TileSize;
        float sectorWorld = Mathf.Max(0.01f, sectorSize * ts);
        int w = heightSource.width;
        int d = heightSource.depth;
        Vector3 origin = new Vector3(-w * ts / 2f, 0f, -d * ts / 2f);
        Vector3 playerLocal = terrainBuilder.WorldToMapLocal(playerPos);

        int pcx = Mathf.FloorToInt((playerLocal.x - origin.x) / sectorWorld);
        int pcz = Mathf.FloorToInt((playerLocal.z - origin.z) / sectorWorld);
        int loadR = Mathf.Max(1, Mathf.CeilToInt(streamRadius / sectorWorld));
        int unloadR = Mathf.Max(loadR + 1, Mathf.CeilToInt((streamRadius + unloadExtra) / sectorWorld));

        for (int sx = pcx - loadR; sx <= pcx + loadR; sx++)
        {
            for (int sz = pcz - loadR; sz <= pcz + loadR; sz++)
            {
                var key = new Vector2Int(sx, sz);
                if (_loaded.Contains(key)) continue;
                if (sx < 0 || sz < 0 || sx * sectorSize >= w || sz * sectorSize >= d) continue;
                GenerateSector(sx, sz);
                _loaded.Add(key);
                StreamStamp++;
            }
        }

        _toUnload.Clear();
        foreach (var key in _loaded)
        {
            if (Mathf.Abs(key.x - pcx) > unloadR || Mathf.Abs(key.y - pcz) > unloadR)
                _toUnload.Add(key);
        }
        for (int i = 0; i < _toUnload.Count; i++)
        {
            UnloadSector(_toUnload[i].x, _toUnload[i].y);
            _loaded.Remove(_toUnload[i]);
        }
        if (_toUnload.Count > 0) StreamStamp++;
    }

    [ContextMenu("Unload All")]
    public void UnloadAll()
    {
        _toUnload.Clear();
        foreach (var k in _loaded) _toUnload.Add(k);
        for (int i = 0; i < _toUnload.Count; i++)
            UnloadSector(_toUnload[i].x, _toUnload[i].y);
        _loaded.Clear();
        StreamStamp++;
    }

    public bool RemoveInstance(int typeIndex, Vector2Int sector, Vector3 worldPos)
    {
        if (typeIndex < 0 || typeIndex >= allVariants.Count) return false;
        var v = allVariants[typeIndex];
        if (v.sectorLists == null || !v.sectorLists.TryGetValue(sector, out var list)) return false;

        for (int i = 0; i < list.Count; i++)
        {
            Vector3 p = list[i].GetColumn(3);
            if ((p - worldPos).sqrMagnitude < 0.0001f)
            {
                list.RemoveAt(i);
                v.sectors[sector] = SplitToBatches(list);
                return true;
            }
        }
        return false;
    }

    public void PlaceStreamSector(int sx, int sz)
    {
        if (streamGround == null) return;
        if (!_ready) Init();
        if (!_ready) return;
        var key = new Vector2Int(sx, sz);
        if (_loaded.Contains(key)) return;
        GenerateSector(sx, sz);
        _loaded.Add(key);
        StreamStamp++;
        int n = 0;
        for (int i = 0; i < allVariants.Count; i++)
            if (allVariants[i].sectorLists != null && allVariants[i].sectorLists.TryGetValue(key, out var l) && l != null)
                n += l.Count;
        if (verboseLogs && n == 0 && (StreamStamp % 32) == 1)
            Debug.Log($"[AF.Load] NaturePlacement сектор {sx},{sz} пуст (stamp={StreamStamp})");
    }

    public void ReleaseStreamSector(int sx, int sz)
    {
        if (!_ready) return;
        UnloadSector(sx, sz);
        _loaded.Remove(new Vector2Int(sx, sz));
        StreamStamp++;
    }

    float GroundY(float wx, float wz, float fallback)
    {
        var origin = new Vector3(wx, 800f, wz);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1600f, TerrainMask()))
            return hit.point.y;
        return fallback;
    }

    int TerrainMask()
    {
        int m = LayerMask.GetMask("Terrain");
        return m != 0 ? m : ~0;
    }

    private void GenerateSector(int sx, int sz)
    {
        float t0 = Time.realtimeSinceStartup;
        float ts = terrainBuilder != null ? terrainBuilder.TileSize : 4f;
        bool stream = streamGround != null;
        int w = stream ? int.MaxValue / 4 : heightSource.width;
        int d = stream ? int.MaxValue / 4 : heightSource.depth;
        Vector3 origin = stream
            ? streamGround.CellOrigin
            : new Vector3(-w * ts / 2f, 0f, -d * ts / 2f);
        int border = stream ? 0 : borderCells;

        int x0 = sx * sectorSize;
        int z0 = sz * sectorSize;
        int x1 = stream ? x0 + sectorSize : Mathf.Min(w, x0 + sectorSize);
        int z1 = stream ? z0 + sectorSize : Mathf.Min(d, z0 + sectorSize);
        var key = new Vector2Int(sx, sz);

        for (int pass = 0; pass < 2; pass++)
            for (int vi = 0; vi < allVariants.Count; vi++)
            {
                var v = allVariants[vi];
                var layer = variantLayer[vi];
                if (v.parts == null || v.parts.Count == 0) continue;
                if (layer.IsTree != (pass == 0)) continue;

                if (!v.sectorLists.TryGetValue(key, out var list))
                {
                    list = new List<Matrix4x4>();
                    v.sectorLists[key] = list;
                }
                else list.Clear();

                int fp = layer.IsTree ? Mathf.Max(1, layer.footprint) : 1;
                int half = fp / 2;
                bool useGrid = mapGrid != null && mapGrid.IsReady && layer.IsTree;
                // в stream абсолютные клетки → локальные индекса окна MapGrid
                int cellOx = (stream && mapGrid != null && mapGrid.Streaming) ? mapGrid.StreamOriginX : 0;
                int cellOz = (stream && mapGrid != null && mapGrid.Streaming) ? mapGrid.StreamOriginZ : 0;
                int step = layer.IsTree ? Mathf.Max(1, fp) : 1;
                Quaternion spriteRot = Quaternion.Euler(v.spriteEuler);

                float layerWeightSum = 0f;
                foreach (var ov in layer.variants) if (ov != null) layerWeightSum += Mathf.Max(0f, ov.weight);
                float myChance = layerWeightSum > 0f ? Mathf.Max(0f, v.weight) / layerWeightSum : 1f;

                int xLo = stream ? x0 : Mathf.Max(x0, border + half);
                int zLo = stream ? z0 : Mathf.Max(z0, border + half);
                int xHi = stream ? x1 : Mathf.Min(w - border - half, x1);
                int zHi = stream ? z1 : Mathf.Min(d - border - half, z1);
                for (int x = xLo; x < xHi; x += step)
                {
                    for (int z = zLo; z < zHi; z += step)
                    {
                        float h = stream ? streamGround.Height(x, z) : heightSource.GetHeight(x, z);
                        if (h <= waterLevel) continue;

                        Zone zone = stream ? streamGround.ZoneAt(x, z) : GetZone(x, z);
                        // слоты из файла Forest: плотность и что ставить
                        if (!CanGrow(layer, zone)) continue;

                        bool stable = true;
                        float dens = EffectiveDensity(layer, zone, x, z);
                        if (Hash01(x, z, vi, 0) > dens) continue;
                        if (Hash01(x, z, vi, 1) > myChance) continue;

                        bool road = stream
                            ? streamGround.IsRoad(x, z)
                            : mapGrid != null && mapGrid.IsReady && mapGrid.HasFlag(x, z, MapGrid.OccupancyFlags.Road);
                        if (road) continue;
                        if (stream && FootprintHitsRoadStream(x, z, layer.IsTree ? fp + 2 : fp)) continue;

                        if (useGrid)
                        {
                            int lx = x - cellOx;
                            int lz = z - cellOz;
                            if (!mapGrid.CanPlace(lx, lz, fp, fp, anchorCenter: true)) continue;
                            if (layer.IsTree && TreesTooClose(lx, lz, 5)) continue; // мин. ~3-4 свободных клетки между центрами
                            if (!stream && FootprintHitsRoad(x, z, fp)) continue;
                        }

                        Vector3 pos;
                        if (stream)
                        {
                            // в hex-режиме клетки уже в мировых координатах, origin = CellOrigin (обычно 0)
                            float px, pz;
                            if (layer.IsTree)
                            {
                                px = origin.x + (x + 0.5f) * ts;
                                pz = origin.z + (z + 0.5f) * ts;
                            }
                            else
                            {
                                float m = ts * 0.15f;
                                float rx = stable ? Hash01(x, z, vi, 10) : Random.value;
                                float rz = stable ? Hash01(x, z, vi, 20) : Random.value;
                                px = origin.x + x * ts + Mathf.Lerp(m, ts - m, rx);
                                pz = origin.z + z * ts + Mathf.Lerp(m, ts - m, rz);
                            }
                            float gy = GroundY(px, pz, h);
                            pos = new Vector3(px, gy + v.heightOffset, pz);
                        }
                        else if (layer.IsTree)
                        {
                            pos = terrainBuilder.MapLocalToWorld(new Vector3(
                                origin.x + (x + 0.5f) * ts,
                                h + v.heightOffset,
                                origin.z + (z + 0.5f) * ts));
                        }
                        else
                        {
                            float m = ts * 0.15f;
                            float rx = stable ? Hash01(x, z, vi, 10) : Random.value;
                            float rz = stable ? Hash01(x, z, vi, 20) : Random.value;
                            pos = terrainBuilder.MapLocalToWorld(new Vector3(
                                origin.x + x * ts + Mathf.Lerp(m, ts - m, rx),
                                h + v.heightOffset,
                                origin.z + z * ts + Mathf.Lerp(m, ts - m, rz)));
                        }

                        float scale = stable
                            ? Mathf.Lerp(v.minScale, v.maxScale, Hash01(x, z, vi, 30))
                            : Random.Range(v.minScale, v.maxScale);
                        Quaternion rot;
                        if (v.randomYRotation)
                        {
                            float yaw = stable ? Hash01(x, z, vi, 40) * 360f : Random.Range(0f, 360f);
                            rot = Quaternion.Euler(0f, yaw, 0f);
                        }
                        else
                            rot = v.sprite != null ? spriteRot : Quaternion.identity;

                        list.Add(Matrix4x4.TRS(pos, rot, Vector3.one * scale));

                        if (useGrid)
                        {
                            int lx = x - cellOx;
                            int lz = z - cellOz;
                            mapGrid.Occupy(lx, lz, fp, fp, MapGrid.OccupancyFlags.Tree, anchorCenter: true);
                            mapGrid.Occupy(lx, lz, 1, 1, MapGrid.OccupancyFlags.TreeTrunk, anchorCenter: true);
                            StampZoneCover(lx, lz, v);
                        }
                        else if (layer.kind == LayerKind.Bush && mapGrid != null && mapGrid.IsReady)
                        {
                            int lx = x - cellOx;
                            int lz = z - cellOz;
                            ResolveCover(layer, v, out var coverMode, out var coverH);
                            mapGrid.SetSightCover(lx, lz, 1, 1, coverMode, coverH, anchorCenter: true);
                            mapGrid.RaiseCost(lx, lz, bushMoveCost);
                        }
                    }
                }

                v.sectors[key] = SplitToBatches(list);
            }
        if (verboseLogs)
        {
            float ms = (Time.realtimeSinceStartup - t0) * 1000f;
            int inst = 0;
            for (int i = 0; i < allVariants.Count; i++)
                if (allVariants[i].sectorLists != null && allVariants[i].sectorLists.TryGetValue(key, out var ls) && ls != null)
                    inst += ls.Count;
            Debug.Log($"[AF.Load] NaturePlacement.GenerateSector {sx},{sz} {ms:0.0}ms instances={inst} stamp={StreamStamp}");
        }
    }

    private void UnloadSector(int sx, int sz)
    {
        var key = new Vector2Int(sx, sz);
        bool gridOk = mapGrid != null && mapGrid.IsReady;
        int bx0 = int.MaxValue, bz0 = int.MaxValue, bx1 = int.MinValue, bz1 = int.MinValue;
        bool any = false;
        _zoneDirty = false;

        for (int vi = 0; vi < allVariants.Count; vi++)
        {
            var v = allVariants[vi];
            var layer = variantLayer[vi];
            if (gridOk && layer.IsTree)
            {
                int fp = Mathf.Max(1, layer.footprint);
                if (v.sectorLists != null && v.sectorLists.TryGetValue(key, out var list) && list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                        ClearTreeFootprint(list[i], fp, v, ref any, ref bx0, ref bz0, ref bx1, ref bz1);
                }
                else if (v.sectors != null && v.sectors.TryGetValue(key, out var batches) && batches != null)
                {
                    for (int b = 0; b < batches.Length; b++)
                    {
                        var batch = batches[b];
                        if (batch == null) continue;
                        for (int i = 0; i < batch.Length; i++)
                            ClearTreeFootprint(batch[i], fp, v, ref any, ref bx0, ref bz0, ref bx1, ref bz1);
                    }
                }
            }
            else if (gridOk && layer.kind == LayerKind.Bush)
            {
                if (v.sectorLists != null && v.sectorLists.TryGetValue(key, out var list) && list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                        ClearBushCover(list[i], ref any, ref bx0, ref bz0, ref bx1, ref bz1);
                }
                else if (v.sectors != null && v.sectors.TryGetValue(key, out var batches) && batches != null)
                {
                    for (int b = 0; b < batches.Length; b++)
                    {
                        var batch = batches[b];
                        if (batch == null) continue;
                        for (int i = 0; i < batch.Length; i++)
                            ClearBushCover(batch[i], ref any, ref bx0, ref bz0, ref bx1, ref bz1);
                    }
                }
            }

            if (v.sectorLists != null) v.sectorLists.Remove(key);
            if (v.sectors != null) v.sectors.Remove(key);
        }

        if (gridOk && any)
            mapGrid.RebuildAggregatesInBounds(bx0, bz0, bx1, bz1);
        // Снятые зоны могли перекрывать укрытия соседних (ещё загруженных) деревьев и кустов — восстановить.
        if (gridOk && _zoneDirty)
            RestampCoverInBounds(_zx0, _zz0, _zx1, _zz1);
    }

    // ===== Зоны укрытия вокруг ствола (полное / высокое / корни) =====
    private bool _zoneDirty;
    private int _zx0, _zz0, _zx1, _zz1;
    private readonly List<Vector3> _coverTmp = new List<Vector3>();

    // The local terrain grid is square: ring 1 = 8 neighbors, ring 2 = 16.
    // Fixed gameplay contract, also applied to old serialized variants (legacy fields kept for compatibility).
    private static int MaxZoneRadius(NatureVariant v) => 2;

    private void StampZoneCover(int cx, int cz, NatureVariant v)
    {
        for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                int ring = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
                mapGrid.SetSightCover(cx + dx, cz + dz, 1, 1,
                    ring == 0 ? MapGrid.SightCoverMode.Full : MapGrid.SightCoverMode.MaxHeight,
                    ring == 1 ? 1.5f : ring == 2 ? 1f : 0f, anchorCenter: true);
                if (ring >= 1 && ring <= rootMoveRadiusCells)
                    mapGrid.RaiseCost(cx + dx, cz + dz, rootMoveCost);
            }
    }

    // Снять укрытие в зоне дерева (кроме клеток, занятых деревьями). Перекрытия потом восстанавливает RestampCoverInBounds.
    private void ClearZoneCover(int cx, int cz, NatureVariant v)
    {
        int R = MaxZoneRadius(v);
        if (R == 0) return;
        for (int dx = -R; dx <= R; dx++)
        {
            for (int dz = -R; dz <= R; dz++)
            {
                int x = cx + dx;
                int z = cz + dz;
                if (mapGrid.HasFlag(x, z, MapGrid.OccupancyFlags.TreeTrunk)) continue;
                mapGrid.ClearSightCover(x, z, 1, 1, anchorCenter: true);
                mapGrid.ResetCost(x, z, 1, 1, anchorCenter: true);
            }
        }
        if (!_zoneDirty)
        {
            _zoneDirty = true;
            _zx0 = cx - R; _zz0 = cz - R; _zx1 = cx + R; _zz1 = cz + R;
        }
        else
        {
            if (cx - R < _zx0) _zx0 = cx - R;
            if (cz - R < _zz0) _zz0 = cz - R;
            if (cx + R > _zx1) _zx1 = cx + R;
            if (cz + R > _zz1) _zz1 = cz + R;
        }
    }

    private static void CollectInstancePositions(NatureVariant v, List<Vector3> dst)
    {
        dst.Clear();
        if (v.sectorLists != null)
        {
            foreach (var kv in v.sectorLists)
            {
                var list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++) dst.Add(list[i].GetColumn(3));
            }
        }
        if (v.sectors != null)
        {
            foreach (var kv in v.sectors)
            {
                if (v.sectorLists != null && v.sectorLists.ContainsKey(kv.Key)) continue;
                var batches = kv.Value;
                if (batches == null) continue;
                for (int b = 0; b < batches.Length; b++)
                {
                    var batch = batches[b];
                    if (batch == null) continue;
                    for (int i = 0; i < batch.Length; i++) dst.Add(batch[i].GetColumn(3));
                }
            }
        }
    }

    // Переналожить укрытия оставшихся деревьев (зоны) и кустов, задевающих прямоугольник клеток.
    private void RestampCoverInBounds(int x0, int z0, int x1, int z1)
    {
        for (int vi = 0; vi < allVariants.Count; vi++)
        {
            var v = allVariants[vi];
            var layer = variantLayer[vi];
            if (v == null || layer == null) continue;
            bool zones = layer.IsTree;
            bool bush = layer.kind == LayerKind.Bush;
            if (!zones && !bush) continue;
            var bm = MapGrid.SightCoverMode.None;
            float bh = 0f;
            if (bush)
            {
                ResolveCover(layer, v, out bm, out bh);
            }
            int reach = zones ? MaxZoneRadius(v) : 0;
            CollectInstancePositions(v, _coverTmp);
            for (int i = 0; i < _coverTmp.Count; i++)
            {
                mapGrid.WorldToContainingCell(_coverTmp[i], out int cx, out int cz);
                if (cx + reach < x0 || cx - reach > x1 || cz + reach < z0 || cz - reach > z1) continue;
                if (zones) StampZoneCover(cx, cz, v);
                else
                {
                    mapGrid.SetSightCover(cx, cz, 1, 1, bm, bh, anchorCenter: true);
                    mapGrid.RaiseCost(cx, cz, bushMoveCost);
                }
            }
        }
        _coverTmp.Clear();
    }

    private void ClearTreeFootprint(Matrix4x4 m, int fp, NatureVariant v,
        ref bool any, ref int bx0, ref int bz0, ref int bx1, ref int bz1)
    {
        Vector3 p = m.GetColumn(3);
        mapGrid.WorldToContainingCell(p, out int cx, out int cz);
        mapGrid.ClearOccupancy(cx, cz, fp, fp, MapGrid.OccupancyFlags.Tree, anchorCenter: true, rebuild: false);
        mapGrid.ClearOccupancy(cx, cz, 1, 1, MapGrid.OccupancyFlags.TreeTrunk, anchorCenter: true, rebuild: false);
        ClearZoneCover(cx, cz, v);

        int hx = fp / 2;
        int hz = fp / 2;
        int x0 = cx - hx;
        int z0 = cz - hz;
        int x1 = x0 + fp - 1;
        int z1 = z0 + fp - 1;
        if (!any)
        {
            bx0 = x0; bz0 = z0; bx1 = x1; bz1 = z1;
            any = true;
        }
        else
        {
            if (x0 < bx0) bx0 = x0;
            if (z0 < bz0) bz0 = z0;
            if (x1 > bx1) bx1 = x1;
            if (z1 > bz1) bz1 = z1;
        }
    }

    private void ClearBushCover(Matrix4x4 m,
        ref bool any, ref int bx0, ref int bz0, ref int bx1, ref int bz1)
    {
        Vector3 p = m.GetColumn(3);
        mapGrid.WorldToContainingCell(p, out int cx, out int cz);
        if (mapGrid.HasFlag(cx, cz, MapGrid.OccupancyFlags.TreeTrunk)) return;
        mapGrid.ClearSightCover(cx, cz, 1, 1, anchorCenter: true);
        mapGrid.ResetCost(cx, cz, 1, 1, anchorCenter: true);
        // Clearing a bush may also remove an overlapping tree-root cover stamp.
        if (!_zoneDirty)
        {
            _zoneDirty = true;
            _zx0 = _zx1 = cx; _zz0 = _zz1 = cz;
        }
        else
        {
            _zx0 = Mathf.Min(_zx0, cx); _zx1 = Mathf.Max(_zx1, cx);
            _zz0 = Mathf.Min(_zz0, cz); _zz1 = Mathf.Max(_zz1, cz);
        }

        if (!any)
        {
            bx0 = cx; bz0 = cz; bx1 = cx; bz1 = cz;
            any = true;
        }
        else
        {
            if (cx < bx0) bx0 = cx;
            if (cz < bz0) bz0 = cz;
            if (cx > bx1) bx1 = cx;
            if (cz > bz1) bz1 = cz;
        }
    }

    private static NatureLayer MakeDefaultGrassLayer()
    {
        return new NatureLayer
        {
            name = "Трава",
            kind = LayerKind.Grass,
            enabled = true,
            footprint = 1,
            sightCover = MapGrid.SightCoverMode.None,
            maxCoverHeight = 0f,
            variants = new List<NatureVariant>()
        };
    }

    private void EnsureGrassLayer()
    {
        if (layers == null) layers = new List<NatureLayer>();
        NatureLayer grass = null;
        for (int i = 0; i < layers.Count; i++)
        {
            if (layers[i] != null && layers[i].kind == LayerKind.Grass)
            {
                grass = layers[i];
                break;
            }
        }
        if (grass == null)
        {
            layers.Add(MakeDefaultGrassLayer());
            return;
        }

        grass.enabled = true;
        if (grass.name == "Трава (Unity later)") grass.name = "Трава";
        if (grass.variants == null) grass.variants = new List<NatureVariant>();
    }

    void PullFromLeshiy()
    {
        if (leshiy == null) leshiy = GetComponent<Leshiy>();
        if (leshiy == null) return;
        leshiy.PushToPlacement(this);
    }

    void BindForest()
    {
        if (leshiy == null) leshiy = GetComponent<Leshiy>();
        if (leshiy == null) leshiy = FindObjectOfType<Leshiy>();
        if (forest == null && leshiy != null) forest = leshiy.forest;
        if (forest == null && leshiy != null)
        {
            if (leshiy.forest == null)
                leshiy.forest = ScriptableObject.CreateInstance<Forest>();
            if (string.IsNullOrEmpty(leshiy.forest.name))
                leshiy.forest.name = "Forest";
            leshiy.WriteAreas();
            forest = leshiy.forest;
        }
        if (forest == null && Application.isPlaying)
        {
            forest = ScriptableObject.CreateInstance<Forest>();
            forest.name = "Forest_RuntimeDefault";
            Debug.LogWarning("NaturePlacement: нет Leshiy/Forest — создан runtime Forest по умолчанию.");
        }
        if (forest == null)
            Debug.LogWarning("NaturePlacement: нет Forest. Назначь Leshiy или создай файл Forest.");
    }

    void EnsureGrassField()
    {
        if (!Application.isPlaying) return;
        if (FindObjectOfType<GrassField>() != null) return;
        var gf = GetComponent<GrassField>();
        if (gf == null) gf = gameObject.AddComponent<GrassField>();
        gf.naturePlacement = this;
        gf.natureRenderer = GetComponent<NatureRenderer>() ?? FindObjectOfType<NatureRenderer>();
        if (gf.grassMaterial == null || gf.grassMaterial.shader == null
            || gf.grassMaterial.shader.name != "Nature/GrassStrip")
        {
            var sh = Shader.Find("Nature/GrassStrip");
            if (sh != null) gf.grassMaterial = new Material(sh) { name = "GrassStrip" };
        }
    }

    private float EffectiveDensity(NatureLayer layer, Zone zone, int x, int z)
    {
        float dens = GetDensity(layer, zone);
        if (streamGround is LocationStream hexStream)
            dens *= hexStream.DensityAt(x, z);
        if (zone == Zone.DarkForest && layer != null
            && (layer.IsTree || layer.kind == LayerKind.Bush))
        {
            bool corridor = DarkForestCorridor(x, z);
            if (layer.IsTree) dens = corridor ? dens * darkCorridorMult : Mathf.Min(0.95f, dens * darkClusterBoost);
            else if (corridor) dens *= darkCorridorBushMult;
        }
        if (layer == null || layer.kind != LayerKind.Grass) return dens;
        if (CellHasTree(x, z)) dens *= grassUnderTreeMult;
        float n = Mathf.PerlinNoise(
            (x + grassClusterOffset.x) * grassClusterNoiseScale,
            (z + grassClusterOffset.y) * grassClusterNoiseScale);
        dens *= Mathf.Lerp(0.4f, 1.2f, n);
        return Mathf.Clamp01(dens);
    }

    /// <summary>
    /// Темный лес: клетки делятся на ячейки darkClusterCell×darkClusterCell со сдвинутым центром (Вороной, F1/F2).
    /// Коридор — полоса вдоль границы ячеек: (F2 − F1)/2 &lt; darkCorridorHalf. Границы Вороного связны,
    /// поэтому коридоры образуют сеть проходов между густыми группами. Только от абсолютных клеток — стабильно
    /// между секторами и при стриминге.
    /// </summary>
    public bool DarkForestCorridor(int x, int z)
    {
        int cell = Mathf.Max(4, darkClusterCell);
        int cx = Mathf.FloorToInt(x / (float)cell);
        int cz = Mathf.FloorToInt(z / (float)cell);
        float px = x + 0.5f, pz = z + 0.5f;
        float f1 = float.MaxValue, f2 = float.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int gx = cx + dx, gz = cz + dz;
                float sx = (gx + Mathf.Lerp(0.25f, 0.75f, Hash01(gx, gz, 977, 1))) * cell;
                float sz = (gz + Mathf.Lerp(0.25f, 0.75f, Hash01(gx, gz, 977, 2))) * cell;
                float d = Mathf.Sqrt((px - sx) * (px - sx) + (pz - sz) * (pz - sz));
                if (d < f1) { f2 = f1; f1 = d; }
                else if (d < f2) f2 = d;
            }
        return (f2 - f1) * 0.5f < darkCorridorHalf;
    }

    private bool CellHasTree(int x, int z)
    {
        if (mapGrid == null || !mapGrid.IsReady) return false;
        return mapGrid.HasFlag(x, z, MapGrid.OccupancyFlags.Tree);
    }

    /// <summary>Есть ли уже дерево ближе чем minCells клеток (по клеткам с флагом Tree).</summary>
    private bool TreesTooClose(int cx, int cz, int minCells)
    {
        if (mapGrid == null || !mapGrid.IsReady || minCells <= 0) return false;
        int r2 = minCells * minCells;
        for (int dx = -minCells; dx <= minCells; dx++)
        {
            for (int dz = -minCells; dz <= minCells; dz++)
            {
                if (dx * dx + dz * dz >= r2) continue;
                if (dx == 0 && dz == 0) continue;
                if (mapGrid.HasFlag(cx + dx, cz + dz, MapGrid.OccupancyFlags.Tree))
                    return true;
            }
        }
        return false;
    }

    [ContextMenu("Dump Settings")]
    public void DumpSettingsFromMenu()
    {
        DumpSettings("Menu");
    }

    private void DumpSettings(string when)
    {
        var sb = new StringBuilder(1024);
        sb.Append("NaturePlacement settings [").Append(when).Append("]\n");
        sb.Append("  heightSource=").Append(heightSource != null ? heightSource.name : "null");
        sb.Append(" terrainBuilder=").Append(terrainBuilder != null ? terrainBuilder.name : "null");
        sb.Append(" mapGrid=").Append(mapGrid != null ? mapGrid.name : "null").Append('\n');
        sb.Append("  layout=").Append(layout != null ? layout.name : "null");
        sb.Append(" forest=").Append(forest != null ? forest.name : "null").Append('\n');
        sb.Append("  waterLevel=").Append(waterLevel);
        sb.Append(" borderCells=").Append(borderCells);
        sb.Append(" sectorSize=").Append(sectorSize).Append('\n');
        sb.Append("  streamRadius=").Append(streamRadius);
        sb.Append(" unloadExtra=").Append(unloadExtra).Append('\n');
        sb.Append("  grassUnderTreeMult=").Append(grassUnderTreeMult);
        sb.Append(" grassClusterNoiseScale=").Append(grassClusterNoiseScale);
        sb.Append(" grassClusterOffset=").Append(grassClusterOffset).Append('\n');
        sb.Append("  ready=").Append(_ready);
        sb.Append(" loadedSectors=").Append(_loaded.Count);
        sb.Append(" allVariants=").Append(allVariants != null ? allVariants.Count : 0).Append('\n');
        int n = layers != null ? layers.Count : 0;
        sb.Append("  layers=").Append(n).Append('\n');
        for (int i = 0; i < n; i++)
        {
            var L = layers[i];
            if (L == null)
            {
                sb.Append("    [").Append(i).Append("] null\n");
                continue;
            }
            int vc = L.variants != null ? L.variants.Count : 0;
            sb.Append("    [").Append(i).Append("] ").Append(L.name);
            sb.Append(" kind=").Append(L.kind);
            sb.Append(" enabled=").Append(L.enabled);
            sb.Append(" footprint=").Append(L.footprint).Append('\n');
            if (forest != null)
            {
                sb.Append("      dens T/D/F/G/B=").Append(forest.DensityFor(Zone.Thicket, L.kind)).Append('/')
                    .Append(forest.DensityFor(Zone.DarkForest, L.kind)).Append('/')
                    .Append(forest.DensityFor(Zone.Forest, L.kind)).Append('/')
                    .Append(forest.DensityFor(Zone.Grove, L.kind)).Append('/')
                    .Append(forest.DensityFor(Zone.ForestBorder, L.kind)).Append('\n');
            }
            sb.Append("      cover=").Append(L.sightCover);
            sb.Append(" maxCoverH=").Append(L.maxCoverHeight);
            sb.Append(" variants=").Append(vc).Append('\n');
            for (int vi = 0; vi < vc; vi++)
            {
                var v = L.variants[vi];
                if (v == null)
                {
                    sb.Append("        (").Append(vi).Append(") null\n");
                    continue;
                }
                int parts = v.parts != null ? v.parts.Count : 0;
                sb.Append("        (").Append(vi).Append(") ").Append(v.name);
                sb.Append(" w=").Append(v.weight);
                sb.Append(" scale=").Append(v.minScale).Append('-').Append(v.maxScale);
                sb.Append(" yOff=").Append(v.heightOffset);
                sb.Append(" rndY=").Append(v.randomYRotation);
                sb.Append(" shadows=").Append(v.castShadows);
                sb.Append(" prefab=").Append(v.prefab != null ? v.prefab.name : "null");
                sb.Append(" mesh=").Append(v.mesh != null ? v.mesh.name : "null");
                sb.Append(" mat=").Append(v.material != null ? v.material.name : "null");
                sb.Append(" sprite=").Append(v.sprite != null ? v.sprite.name : "null");
                sb.Append(" parts=").Append(parts).Append('\n');
            }
        }
        Debug.Log(sb.ToString());
    }

    public bool TryCellOrigin(out Vector3 origin)
    {
        if (streamGround == null)
        {
            origin = default;
            return false;
        }
        origin = streamGround.CellOrigin;
        return true;
    }

    public Zone GetZone(int x, int z)
    {
        if (layout == null) layout = GetComponent<MapLayout>();
        return layout != null ? layout.GetZone(x, z) : Zone.Forest;
    }

    private bool CanGrow(NatureLayer layer, Zone zone)
    {
        if (layer == null) return false;
        if (zone == Zone.Clearing) return layer.kind == LayerKind.Grass;
        if (forest == null) return false;
        return forest.Grows(zone, layer.kind);
    }

    private float GetDensity(NatureLayer layer, Zone zone)
    {
        if (layer == null) return 0f;
        if (zone == Zone.Clearing)
            return layer.kind == LayerKind.Grass && forest != null
                ? forest.DensityFor(Zone.Grove, LayerKind.Grass)
                : 0f;
        if (forest == null) return 0f;
        return forest.DensityFor(zone, layer.kind);
    }

    public static void ResolveCover(NatureLayer layer, NatureVariant v,
        out MapGrid.SightCoverMode mode, out float height)
    {
        if (v != null && v.overrideCover)
        {
            mode = v.sightCover;
            height = v.maxCoverHeight;
        }
        else if (layer != null)
        {
            mode = layer.sightCover;
            height = layer.maxCoverHeight;
        }
        else
        {
            mode = MapGrid.SightCoverMode.None;
            height = 0f;
        }

        if (mode == MapGrid.SightCoverMode.MaxHeight && height <= 0f)
            mode = MapGrid.SightCoverMode.None;
    }

    private static float Hash01(int x, int z, int typeIndex, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + typeIndex * 1274126177 + salt * 374761393);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= (h >> 16);
            return (h & 0xFFFFFF) / 16777215f;
        }
    }

    private bool FootprintHitsRoad(int cx, int cz, int fp)
    {
        int hx = fp / 2;
        int x0 = cx - hx, z0 = cz - hx;
        int x1 = x0 + fp - 1, z1 = z0 + fp - 1;
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (mapGrid.HasFlag(x, z, MapGrid.OccupancyFlags.Road))
                    return true;
        return false;
    }

    private bool FootprintHitsRoadStream(int cx, int cz, int fp)
    {
        if (streamGround == null) return false;
        int hx = fp / 2;
        int x0 = cx - hx, z0 = cz - hx;
        int x1 = x0 + fp - 1, z1 = z0 + fp - 1;
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (streamGround.IsRoad(x, z))
                    return true;
        return false;
    }

    private bool ResolveParts(NatureVariant v)
    {
        if (v.parts == null) v.parts = new List<MeshPart>();
        else v.parts.Clear();
        v.resolvedMesh = null;

        if (v.prefab != null)
            CollectPrefabParts(v.prefab, v.parts);

        if (v.parts.Count == 0 && v.mesh != null && v.material != null)
            v.parts.Add(new MeshPart { mesh = v.mesh, material = v.material, localToRoot = Matrix4x4.identity, submesh = 0 });

        if (v.parts.Count == 0 && v.sprite != null && v.material != null)
        {
            v.resolvedMesh = BuildQuadFromSprite(v.sprite);
            v.parts.Add(new MeshPart { mesh = v.resolvedMesh, material = v.material, localToRoot = Matrix4x4.identity, submesh = 0 });
        }

        for (int i = v.parts.Count - 1; i >= 0; i--)
        {
            var p = v.parts[i];
            if (p.mesh == null || p.material == null)
                v.parts.RemoveAt(i);
        }

        if (v.parts.Count == 0) return false;
        v.resolvedMesh = v.parts[0].mesh;
        if (v.material == null) v.material = v.parts[0].material;
        return true;
    }

    private static void CollectPrefabParts(GameObject prefab, List<MeshPart> dst)
    {
        Transform root = prefab.transform;
        var lodGroup = prefab.GetComponentInChildren<LODGroup>();
        if (lodGroup != null)
        {
            var lods = lodGroup.GetLODs();
            if (lods != null && lods.Length > 0 && lods[0].renderers != null)
            {
                for (int i = 0; i < lods[0].renderers.Length; i++)
                    AddRendererParts(lods[0].renderers[i], root, dst);
                return;
            }
        }

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
            AddRendererParts(renderers[i], root, dst);
    }

    private static void AddRendererParts(Renderer r, Transform root, List<MeshPart> dst)
    {
        if (r == null || r is ParticleSystemRenderer) return;

        Mesh mesh = null;
        if (r is MeshRenderer)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null) mesh = mf.sharedMesh;
        }
        else if (r is SkinnedMeshRenderer smr)
            mesh = smr.sharedMesh;

        if (mesh == null) return;

        Matrix4x4 local = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
        var mats = r.sharedMaterials;
        int subCount = Mathf.Max(1, mesh.subMeshCount);
        for (int s = 0; s < subCount; s++)
        {
            Material mat = null;
            if (mats != null && mats.Length > 0)
                mat = mats[Mathf.Min(s, mats.Length - 1)];
            if (mat == null) continue;
            dst.Add(new MeshPart
            {
                mesh = mesh,
                material = mat,
                localToRoot = local,
                submesh = s
            });
        }
    }

    private static void EnsureInstancing(Material mat)
    {
        if (mat != null && !mat.enableInstancing)
            mat.enableInstancing = true;
    }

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

    private bool Validate()
    {
        // в hex-режиме HeightMap не генерируется — достаточно streamGround и TileSize
        if (streamGround != null)
        {
            if (terrainBuilder == null)
            {
                Debug.LogError("NaturePlacement: нет ChunkedTerrainBuilder (нужен TileSize)!");
                return false;
            }
            return true;
        }
        if (heightSource == null || !heightSource.isGenerated)
        {
            Debug.LogError("NaturePlacement: HeightMapGenerator не готов!");
            return false;
        }
        if (terrainBuilder == null)
        {
            Debug.LogError("NaturePlacement: нет ChunkedTerrainBuilder!");
            return false;
        }
        return true;
    }

}
