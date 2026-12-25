using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Территория дриад (по аналогии с волчьей территорией, но без воя и без дележа стаи).
/// Спавнит дриад (DRIADA@ATTACK.prefab или зелёную капсулу ~4 м как запасной вариант)
/// и постоянных пней-миньонов (StumpMinion), спрятанных внутри деревьев и кустов NaturePlacement.
/// Авто-бутстрап при старте лесной сцены создаёт тестовую территорию, если на сцене ещё нет ни одной.
/// </summary>
public class DryadTerritory : MonoBehaviour
{
    public const string DefaultPrefabPath = "Assets/Alan_Fury/VRAGI/DRIADA/DRIADA@ATTACK.prefab";
    public static bool AutoBootstrapEnabled = true;

    [Header("Префаб дриады")]
    [Tooltip("Пусто — подгрузит DRIADA@ATTACK.prefab или соберёт зелёную капсулу ~4 м.")]
    public GameObject dryadPrefab;

    [Header("Границы территории")]
    public float outerRadius = 32f;
    public float innerHostileRadius = 20f;
    public float leashMargin = 8f;

    [Header("Состав")]
    [Min(1)] public int dryadCount = 2;
    [Min(0)] public int stumpCount = 5;
    [Min(3)] public int patrolPointCount = 5;
    public float warningMessageCooldown = 8f;

    private readonly List<Vector3> _patrolPoints = new List<Vector3>(8);
    private readonly List<DryadBrain> _dryads = new List<DryadBrain>(4);
    private readonly List<StumpMinion> _stumps = new List<StumpMinion>(8);

    private Pathfinder _pathfinder;
    private NaturePlacement _nature;
    private float _lastWarningTime = -999f;
    private bool _stumpsAlerted;
    private bool _spawned;

    private static Material _fallbackDryadMat;

    public int PatrolPointCount => _patrolPoints.Count;

    public Vector3 GetPatrolPoint(int index)
    {
        if (_patrolPoints.Count == 0) return transform.position;
        return _patrolPoints[Mathf.Abs(index) % _patrolPoints.Count];
    }

    public bool IsInsideOuter(Vector3 worldPos) => FlatDistSq(worldPos, transform.position) <= outerRadius * outerRadius;
    public bool IsInsideInner(Vector3 worldPos) => FlatDistSq(worldPos, transform.position) <= innerHostileRadius * innerHostileRadius;
    public bool IsInsideLeash(Vector3 worldPos)
    {
        float r = outerRadius + leashMargin;
        return FlatDistSq(worldPos, transform.position) <= r * r;
    }

    void Start()
    {
        StartCoroutine(InitWhenReady());
    }

    IEnumerator InitWhenReady()
    {
        // Даём сцене 1 кадр (и немного времени на загрузку земли/леса), чтобы не спавнить в воздухе
        yield return null;
        float wait = 0f;
        while (wait < 4f && !TrySampleGroundY(transform.position, out _))
        {
            wait += 0.25f;
            yield return new WaitForSeconds(0.25f);
        }

        _pathfinder = FindObjectOfType<Pathfinder>();
        _nature = FindObjectOfType<NaturePlacement>();

        if (!_spawned)
            SpawnTerritory();
    }

    public void SpawnTerritory()
    {
        _spawned = true;
        if (TrySampleGroundY(transform.position, out float cy))
        {
            Vector3 c = transform.position;
            c.y = cy;
            transform.position = c;
        }

        BuildPatrolPoints();
        SpawnDryads();
        SpawnStumps();
    }

    void BuildPatrolPoints()
    {
        _patrolPoints.Clear();
        float ringR = Mathf.Clamp(outerRadius * 0.65f, 6f, outerRadius - 3f);

        for (int i = 0; i < patrolPointCount; i++)
        {
            float angle = (i / (float)patrolPointCount) * Mathf.PI * 2f + 0.35f;
            Vector3 raw = transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ringR;
            if (TrySampleGroundY(raw, out float gy))
                raw.y = gy;
            Vector3 clear = SpawnSafety.FindClearSpot(raw, 0f, 0.7f, 4f, null, 8f, 1f, 0);
            _patrolPoints.Add(clear);
        }
    }

    void SpawnDryads()
    {
        GameObject prefab = ResolveDryadPrefab();
        int furyLayer = LayerMask.NameToLayer("Fury");
        if (furyLayer < 0) furyLayer = 0;

        for (int i = 0; i < dryadCount; i++)
        {
            Vector3 basePos = _patrolPoints.Count > 0
                ? _patrolPoints[i % _patrolPoints.Count]
                : transform.position + new Vector3(i * 4f, 0f, 0f);

            Vector3 spawnPos = SpawnSafety.FindClearSpot(basePos, 0f, 0.65f, 4.0f, null, 8f, 1f, 0);
            if (TrySampleGroundY(spawnPos, out float gy))
                spawnPos.y = gy;

            GameObject root = new GameObject("Dryad_" + (i + 1));
            root.transform.SetParent(transform, true);
            root.transform.position = spawnPos;
            root.layer = furyLayer;

            // Тело ~4 м высотой (выше Акера)
            var cc = root.AddComponent<CharacterController>();
            cc.center = new Vector3(0f, 2.0f, 0f);
            cc.radius = 0.55f;
            cc.height = 4.0f;
            cc.slopeLimit = 50f;
            cc.stepOffset = 0.6f;

            // Визуал: DRIADA@ATTACK.prefab или запасная зелёная капсула ~4 м
            if (prefab != null)
            {
                GameObject visual = Instantiate(prefab, root.transform);
                visual.name = "Visual";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                // В DRIADA@ATTACK.prefab стоит scale 2 — гарантируем рост ~4 м
                if (visual.transform.localScale.y < 1.5f)
                    visual.transform.localScale = Vector3.one * 2f;
                SetLayerRecursive(visual, furyLayer);
            }
            else
            {
                BuildFallbackDryadVisual(root.transform, furyLayer);
            }

            root.AddComponent<DryadStats>();
            var brain = root.AddComponent<DryadBrain>();
            brain.Initialize(this, _pathfinder, i % Mathf.Max(1, _patrolPoints.Count));
            root.AddComponent<EnemyPresence>();

            _dryads.Add(brain);
        }
    }

    void SpawnStumps()
    {
        for (int i = 0; i < stumpCount; i++)
        {
            float angle = (i / (float)Mathf.Max(1, stumpCount)) * Mathf.PI * 2f;
            Vector3 probe = transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (innerHostileRadius * 0.65f);

            if (!TryFindNearestNaturePlant(probe, outerRadius, out Vector3 plantPos))
            {
                plantPos = probe;
                if (TrySampleGroundY(plantPos, out float gy))
                    plantPos.y = gy;
            }

            GameObject go = new GameObject("StumpMinion_" + (i + 1));
            go.transform.SetParent(transform, true);
            go.transform.position = plantPos;

            var stump = go.AddComponent<StumpMinion>();
            stump.Initialize(this, i, plantPos, _pathfinder);
            _stumps.Add(stump);
        }
    }

    public void NotifyWarningIssued()
    {
        if (Time.time - _lastWarningTime < warningMessageCooldown) return;
        _lastWarningTime = Time.time;
        GameMessages.Subtitle("вам здесь не рады", 3.5f);
        Debug.Log("[DryadTerritory] вам здесь не рады");
    }

    public void AlertStumps(Transform player)
    {
        if (player == null) return;
        _stumpsAlerted = true;
        for (int i = 0; i < _stumps.Count; i++)
        {
            if (_stumps[i] != null)
                _stumps[i].AlertDanger(player);
        }
    }

    public void OnDryadCalmed()
    {
        if (!_stumpsAlerted) return;
        // Успокаиваем пней, только если все живые дриады вернулись к патрулю
        for (int i = 0; i < _dryads.Count; i++)
        {
            var d = _dryads[i];
            if (d != null && d.CurrentState == DryadBrain.State.Hostile)
                return;
        }

        _stumpsAlerted = false;
        for (int i = 0; i < _stumps.Count; i++)
        {
            if (_stumps[i] != null)
                _stumps[i].CalmDown();
        }
    }

    /// <summary>
    /// Ищет ближайшее дерево или куст из NaturePlacement (MainForest / SmallTree / Bush),
    /// а при отсутствии загруженных секторов — ближайший коллайдер на слое Trees.
    /// </summary>
    public bool TryFindNearestNaturePlant(Vector3 from, float maxRadius, out Vector3 plantPos)
    {
        plantPos = from;
        float bestSq = maxRadius * maxRadius;
        bool found = false;

        if (_nature == null)
            _nature = FindObjectOfType<NaturePlacement>();

        if (_nature != null && _nature.allVariants != null && _nature.variantLayer != null)
        {
            int count = Mathf.Min(_nature.allVariants.Count, _nature.variantLayer.Count);
            for (int vi = 0; vi < count; vi++)
            {
                var layer = _nature.variantLayer[vi];
                var variant = _nature.allVariants[vi];
                if (layer == null || variant == null) continue;
                if (!layer.IsTree && layer.kind != NaturePlacement.LayerKind.Bush) continue;

                if (variant.sectorLists != null)
                {
                    foreach (var kv in variant.sectorLists)
                    {
                        var list = kv.Value;
                        if (list == null) continue;
                        for (int i = 0; i < list.Count; i++)
                        {
                            Matrix4x4 m = list[i];
                            Vector3 p = new Vector3(m.m03, m.m13, m.m23);
                            float sq = FlatDistSq(from, p);
                            if (sq < bestSq)
                            {
                                bestSq = sq;
                                plantPos = p;
                                found = true;
                            }
                        }
                    }
                }
                else if (variant.sectors != null)
                {
                    foreach (var kv in variant.sectors)
                    {
                        var batches = kv.Value;
                        if (batches == null) continue;
                        for (int b = 0; b < batches.Length; b++)
                        {
                            var batch = batches[b];
                            if (batch == null) continue;
                            for (int i = 0; i < batch.Length; i++)
                            {
                                Matrix4x4 m = batch[i];
                                Vector3 p = new Vector3(m.m03, m.m13, m.m23);
                                float sq = FlatDistSq(from, p);
                                if (sq < bestSq)
                                {
                                    bestSq = sq;
                                    plantPos = p;
                                    found = true;
                                }
                            }
                        }
                    }
                }
            }
        }

        if (found) return true;

        // Запасной поиск по слою Trees (layer 8)
        int treesLayer = LayerMask.NameToLayer("Trees");
        if (treesLayer >= 0)
        {
            Collider[] cols = Physics.OverlapSphere(from, maxRadius, 1 << treesLayer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < cols.Length; i++)
            {
                Vector3 p = cols[i].transform.position;
                float sq = FlatDistSq(from, p);
                if (sq < bestSq)
                {
                    bestSq = sq;
                    plantPos = p;
                    found = true;
                }
            }
        }

        return found;
    }

    public bool TrySampleGroundY(Vector3 worldPos, out float groundY)
    {
        int terrainLayer = LayerMask.NameToLayer("Terrain");
        int mask = terrainLayer >= 0 ? (1 << terrainLayer) | (1 << 0) : ~0;
        Vector3 start = new Vector3(worldPos.x, worldPos.y + 40f, worldPos.z);
        if (Physics.Raycast(start, Vector3.down, out RaycastHit hit, 120f, mask, QueryTriggerInteraction.Ignore))
        {
            groundY = hit.point.y;
            return true;
        }
        groundY = worldPos.y;
        return false;
    }

    GameObject ResolveDryadPrefab()
    {
        if (dryadPrefab != null) return dryadPrefab;
#if UNITY_EDITOR
        var loaded = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
        if (loaded != null) return loaded;
#endif
        return Resources.Load<GameObject>("DRIADA@ATTACK");
    }

    static void BuildFallbackDryadVisual(Transform parent, int layer)
    {
        if (_fallbackDryadMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _fallbackDryadMat = new Material(sh) { enableInstancing = true };
            _fallbackDryadMat.color = new Color(0.16f, 0.45f, 0.20f);
        }

        var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        cap.name = "FallbackDryadCapsule";
        Destroy(cap.GetComponent<Collider>());
        cap.transform.SetParent(parent, false);
        cap.transform.localPosition = new Vector3(0f, 2.0f, 0f);
        cap.transform.localScale = new Vector3(0.95f, 2.0f, 0.95f); // ~4 м высотой
        cap.GetComponent<Renderer>().sharedMaterial = _fallbackDryadMat;
        cap.layer = layer;
    }

    static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursive(child.gameObject, layer);
    }

    static float FlatDistSq(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.85f, 0.3f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, outerRadius);
        Gizmos.color = new Color(0.9f, 0.35f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(transform.position, innerHostileRadius);
    }

    // ==================== Авто-бутстрап тестовой территории в лесной сцене ====================

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoBootstrap()
    {
        if (!AutoBootstrapEnabled) return;
        if (FindObjectOfType<DryadTerritory>() != null) return;

        // Только в сценах с лесом (NaturePlacement)
        var nature = FindObjectOfType<NaturePlacement>();
        if (nature == null) return;

        var host = new GameObject("DryadTerritory_Auto");
        var bootstrap = host.AddComponent<DryadTerritoryAutoPlacer>();
        bootstrap.BeginPlacement(nature);
    }
}

/// <summary>
/// Ждёт появления игрока/спавна и ставит тестовую территорию дриад в лесу в стороне от точки спавна.
/// </summary>
internal class DryadTerritoryAutoPlacer : MonoBehaviour
{
    private NaturePlacement _nature;

    public void BeginPlacement(NaturePlacement nature)
    {
        _nature = nature;
        StartCoroutine(PlaceRoutine());
    }

    IEnumerator PlaceRoutine()
    {
        // Ждём спавн игрока или PlayerSpawnPoint, чтобы поставить территорию в ~48 м от него
        Transform anchor = null;
        float waited = 0f;
        while (waited < 6f)
        {
            if (PlayerRegistry.Instance != null && PlayerRegistry.Instance.Count > 0)
            {
                anchor = PlayerRegistry.Instance.Players[0];
                break;
            }
            var sp = FindObjectOfType<PlayerSpawnPoint>();
            if (sp != null)
            {
                anchor = sp.transform;
                break;
            }
            waited += 0.5f;
            yield return new WaitForSeconds(0.5f);
        }

        // Если за это время территория появилась вручную — не дублируем
        if (FindObjectOfType<DryadTerritory>() != null)
        {
            Destroy(gameObject);
            yield break;
        }

        Vector3 basePos = anchor != null ? anchor.position : Vector3.zero;
        Vector3 dir = anchor != null ? anchor.forward : Vector3.forward;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
        dir.Normalize();

        // Ставим на ~48 м спереди-справа от точки старта (в лесу, вне радиуса мгновенного агра)
        Vector3 side = new Vector3(dir.z, 0f, -dir.x);
        Vector3 targetCenter = basePos + (dir * 0.85f + side * 0.52f).normalized * 48f;
        transform.position = targetCenter;

        gameObject.AddComponent<DryadTerritory>();
        Destroy(this);
    }
}
