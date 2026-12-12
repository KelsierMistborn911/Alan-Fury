using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Спавнит напарника Skamius рядом с Акером через spawnDelay секунд после старта (1 с по умолчанию).
///
/// Работает САМ, без ручной настройки сцены: при входе в Play (и при каждой загрузке сцены)
/// RuntimeInitializeOnLoadMethod создаёт объект «SkamiusSpawner (auto)», если на сцене нет ни
/// SkamiusSpawner, ни SkamiusBrain. Префаб берётся из поля skamiusPrefab; если оно пустое —
/// в редакторе грузится Assets/Alan_Fury/Player/Skamius/Skamius.prefab, иначе Resources.Load("Skamius").
///
/// Акер может появиться не сразу (в SampleScene он создаётся только после Host — кнопка/клавиша H),
/// поэтому спавнер ждёт его без таймаута и спавнит, как только Акер найден. Меню/загрузочные сцены
/// безопасны: там Акера нет, спавнер просто ждёт и перезапускается на каждой новой сцене.
/// Все шаги пишутся в Console с префиксом [SkamiusSpawner].
/// Акера не трогает.
/// </summary>
public class SkamiusSpawner : MonoBehaviour
{
    const string Log = "[SkamiusSpawner] ";
    const string PrefabAssetPath = "Assets/Alan_Fury/Player/Skamius/Skamius.prefab";
    const string PrefabResourcesName = "Skamius";

    [Header("Что спавнить")]
    [Tooltip("Пусто — найдёт Skamius.prefab сам (редактор: AssetDatabase, иначе Resources/Skamius).")]
    public GameObject skamiusPrefab;

    [Header("Когда и где")]
    [Tooltip("Задержка после старта сцены, с.")]
    public float spawnDelay = 1f;
    [Tooltip("Расстояние от Акера, м.")]
    public float spawnDistance = 4f;
    [Tooltip("Угол от направления взгляда Акера (135 — сзади-сбоку), градусы.")]
    public float spawnAngleOffset = 135f;
    [Tooltip("Один раз на сцену. Выключено — после гибели/удаления Skamius появится снова через spawnDelay.")]
    public bool spawnOnlyOnce = true;

    [Header("Поиск Акера и земли")]
    [Tooltip("Как часто искать Акера, пока его нет, с.")]
    public float akerPollInterval = 0.5f;
    [Tooltip("Сколько секунд ждать, пока под точкой появится земля (карта может стримиться).")]
    public float groundWaitTimeout = 5f;
    public float groundRayUp = 20f;
    public float groundRayDown = 60f;
    [Tooltip("Земля ниже Акера не больше чем на это значение (иначе игнорируется).")]
    public float maxGroundDeltaY = 6f;
    [Tooltip("Запас над землёй при появлении, м.")]
    public float groundClearance = 0.1f;
    [Header("Не в деревьях")]
    [Tooltip("Проверять клетку (MapGrid, ствол) и коллайдеры (Trees/Default) перед появлением; занято — другой угол / ближайшее свободное место.")]
    public bool avoidTrees = true;
    [Tooltip("Насколько далеко от выбранной точки искать свободное место, если все углы заняты, м.")]
    public float treeSearchRadius = 6f;

    public GameObject Spawned { get; private set; }

    bool _auto;
    Coroutine _routine;

    // ============ Автосоздание ============

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoadedStatic;
        SceneManager.sceneLoaded += OnSceneLoadedStatic;
        Debug.Log(Log + "bootstrap: сцена «" + SceneManager.GetActiveScene().name + "».");
        EnsureSpawnerExists();
    }

    static void OnSceneLoadedStatic(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        Debug.Log(Log + "загружена сцена «" + scene.name + "».");
        EnsureSpawnerExists();
    }

    static void EnsureSpawnerExists()
    {
        SkamiusSpawner existing = FindObjectOfType<SkamiusSpawner>();
        if (existing != null)
        {
            Debug.Log(Log + "спавнер уже есть («" + existing.name + "»), новый не создаю.");
            return;
        }
        if (FindObjectOfType<SkamiusBrain>() != null)
        {
            Debug.Log(Log + "Skamius уже стоит на сцене, спавнер не нужен.");
            return;
        }

        GameObject go = new GameObject("SkamiusSpawner (auto)");
        DontDestroyOnLoad(go);
        SkamiusSpawner sp = go.AddComponent<SkamiusSpawner>();
        sp._auto = true;
        Debug.Log(Log + "создан автоматически (на сцене спавнера не было).");
    }

    // ============ Жизненный цикл ============

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoadedInstance;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoadedInstance;
    }

    void Start()
    {
        Restart();
    }

    // Автоспавнер живёт между сценами: на новой сцене начинаем заново (Skamius прошлой сцены уничтожен).
    void OnSceneLoadedInstance(Scene scene, LoadSceneMode mode)
    {
        if (!_auto || mode != LoadSceneMode.Single) return;
        Spawned = null;
        Restart();
    }

    void Restart()
    {
        if (_routine != null) StopCoroutine(_routine);
        _routine = StartCoroutine(SpawnRoutine());
    }

    // ============ Основной цикл ============

    IEnumerator SpawnRoutine()
    {
        while (true)
        {
            if (FindObjectOfType<SkamiusBrain>() != null)
            {
                Debug.Log(Log + "Skamius уже есть на сцене — не спавню.");
                if (spawnOnlyOnce) yield break;
                while (FindObjectOfType<SkamiusBrain>() != null) yield return new WaitForSeconds(1f);
            }

            yield return new WaitForSeconds(spawnDelay);

            GameObject prefab = ResolvePrefab();
            if (!IsValidPrefab(prefab))
            {
                Debug.LogWarning(Log + "префаб Skamius не найден: поле skamiusPrefab пусто/сломано, " + PrefabAssetPath +
                                 " не загрузился, Resources/Skamius нет. Повторю поиск через 2 с.", this);
                yield return new WaitForSeconds(2f);
                continue;
            }

            // Акер: ждём без таймаута (в SampleScene он появляется после Host).
            Transform aker = SkamiusBrain.ResolveAker(transform.position, null);
            float waited = 0f, nextLog = 0f;
            while (aker == null)
            {
                if (waited >= nextLog)
                {
                    Debug.Log(Log + "жду Акера (PlayerRegistry / тег Player / PlayerMovement3D)... " +
                              "В SampleScene Акер появляется после Host (клавиша H / кнопка Host). Ждал " + Mathf.RoundToInt(waited) + " с.");
                    nextLog += waited < 10f ? 5f : 30f;
                }
                yield return new WaitForSeconds(akerPollInterval);
                waited += akerPollInterval;
                aker = SkamiusBrain.ResolveAker(transform.position, null);
            }
            Debug.Log(Log + "Акер найден: «" + aker.name + "» в " + aker.position + ".");

            if (IsClientOnly())
            {
                Debug.LogWarning(Log + "запущен чистый клиент сети (не Host) — Skamius не создаю, это работа Host.", this);
                yield break;
            }

            if (FindObjectOfType<SkamiusBrain>() != null)
            {
                Debug.Log(Log + "Skamius появился на сцене, пока ждали Акера — не спавню.");
                if (spawnOnlyOnce) yield break;
                continue;
            }

            // Земля под точкой спавна: карта может стримиться — подождём немного.
            Vector3 pos;
            bool grounded;
            float gw = 0f;
            while (true)
            {
                if (aker == null) aker = SkamiusBrain.ResolveAker(transform.position, null);
                if (aker == null) { yield return new WaitForSeconds(akerPollInterval); continue; }
                if (!IsValidPrefab(prefab)) prefab = ResolvePrefab();
                if (!IsValidPrefab(prefab)) { yield return new WaitForSeconds(1f); continue; }
                pos = FindSpawnPosition(aker, prefab, out grounded);
                if (grounded || gw >= groundWaitTimeout) break;
                yield return new WaitForSeconds(0.25f);
                gw += 0.25f;
            }
            if (!grounded)
                Debug.LogWarning(Log + "земля под точкой спавна не найдена за " + groundWaitTimeout + " с — создаю на высоте Акера.", this);

            if (!IsValidPrefab(prefab)) prefab = ResolvePrefab();
            if (!IsValidPrefab(prefab))
            {
                Debug.LogWarning(Log + "префаб Skamius пропал перед созданием — начинаю заново.", this);
                continue;
            }
            Spawned = Spawn(aker, prefab, pos);
            if (Spawned == null) { yield return new WaitForSeconds(1f); continue; }
            if (spawnOnlyOnce) yield break;

            while (Spawned != null) yield return new WaitForSeconds(0.5f);
            Debug.Log(Log + "Skamius пропал, спавню снова через " + spawnDelay + " с.");
        }
    }

    [ContextMenu("Spawn now")]
    public void SpawnNow()
    {
        GameObject prefab = ResolvePrefab();
        if (!IsValidPrefab(prefab)) { Debug.LogWarning(Log + "префаб не найден.", this); return; }
        Transform aker = SkamiusBrain.ResolveAker(transform.position, null);
        if (aker == null) { Debug.LogWarning(Log + "Акер не найден.", this); return; }
        Spawned = Spawn(aker, prefab, FindSpawnPosition(aker, prefab, out _));
    }

    // ============ Префаб ============

    /// <summary>
    /// Префаб Skamius. Поле skamiusPrefab может быть «Missing» (битая ссылка в сцене) —
    /// тогда оно НЕ равно null для C#, но бросает MissingReferenceException при обращении.
    /// Поэтому проверяем через IsValidPrefab и при неудаче грузим префаб сами:
    /// редактор — AssetDatabase по пути, затем поиск по имени; всегда — Resources.
    /// </summary>
    GameObject ResolvePrefab()
    {
        if (IsValidPrefab(_resolvedPrefab)) return _resolvedPrefab;

        bool broken = false;
        try
        {
            if (IsValidPrefab(skamiusPrefab))
            {
                _resolvedPrefab = skamiusPrefab;
                return _resolvedPrefab;
            }
            broken = !ReferenceEquals(skamiusPrefab, null);
        }
        catch (System.Exception)
        {
            broken = true;
        }
        if (broken)
            Debug.LogWarning(Log + "поле skamiusPrefab в инспекторе сломано (Missing) — ищу префаб сам.", this);
        skamiusPrefab = null;

        GameObject found = null;
#if UNITY_EDITOR
        try
        {
            found = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabAssetPath);
            if (!IsValidPrefab(found)) found = FindPrefabInAssetDatabase();
        }
        catch (System.Exception e)
        {
            Debug.LogWarning(Log + "AssetDatabase: " + e.Message, this);
            found = null;
        }
        if (IsValidPrefab(found))
        {
            _resolvedPrefab = found;
            skamiusPrefab = found;
            Debug.Log(Log + "префаб загружен из проекта: " + SafeAssetPath(found) + ".");
            return _resolvedPrefab;
        }
#endif
        string[] resNames = { PrefabResourcesName, "Player/Skamius/Skamius", "Skamius/Skamius" };
        for (int i = 0; i < resNames.Length; i++)
        {
            try { found = Resources.Load<GameObject>(resNames[i]); }
            catch (System.Exception) { found = null; }
            if (IsValidPrefab(found))
            {
                _resolvedPrefab = found;
                skamiusPrefab = found;
                Debug.Log(Log + "префаб загружен из Resources/" + resNames[i] + ".");
                return _resolvedPrefab;
            }
        }
        return null;
    }

    GameObject _resolvedPrefab;

    /// <summary>
    /// Живой ли объект. Ловит и обычный null, и «Missing»/уничтоженный Unity-объект
    /// (у него перегруженный == даёт true для null, а доступ к членам бросает исключение).
    /// </summary>
    static bool IsValidPrefab(GameObject go)
    {
        if (ReferenceEquals(go, null)) return false;
        try
        {
            if (!go) return false;
            var _ = go.name;
            var __ = go.transform;
            return true;
        }
        catch (System.Exception)
        {
            return false;
        }
    }

#if UNITY_EDITOR
    static GameObject FindPrefabInAssetDatabase()
    {
        string[] guids = UnityEditor.AssetDatabase.FindAssets("Skamius t:Prefab");
        GameObject fallback = null;
        for (int i = 0; i < guids.Length; i++)
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
            if (string.IsNullOrEmpty(path)) continue;
            GameObject go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!IsValidPrefab(go)) continue;
            if (System.IO.Path.GetFileNameWithoutExtension(path) == "Skamius")
            {
                if (path.Replace('\\', '/').Contains("/Player/Skamius/")) return go;
                if (fallback == null) fallback = go;
            }
        }
        return fallback;
    }

    static string SafeAssetPath(GameObject go)
    {
        try { return UnityEditor.AssetDatabase.GetAssetPath(go); }
        catch (System.Exception) { return "?"; }
    }
#endif

    static bool IsClientOnly()
    {
        NetworkManager nm = NetworkManager.Singleton;
        return nm != null && nm.IsListening && !nm.IsServer;
    }

    // ============ Спавн ============

    GameObject Spawn(Transform aker, GameObject prefab, Vector3 pos)
    {
        Vector3 toAker = aker.position - pos;
        toAker.y = 0f;
        Quaternion rot = toAker.sqrMagnitude > 0.01f
            ? Quaternion.LookRotation(toAker.normalized, Vector3.up)
            : Quaternion.identity;

        if (!IsValidPrefab(prefab))
        {
            Debug.LogWarning(Log + "Instantiate: префаб недоступен.", this);
            return null;
        }
        GameObject go;
        try { go = Instantiate(prefab, pos, rot); }
        catch (System.Exception e)
        {
            Debug.LogError(Log + "Instantiate не удался: " + e.Message, this);
            return null;
        }
        go.name = prefab.name;

        if (go.GetComponentInChildren<SkamiusBrain>(true) == null)
        {
            go.AddComponent<SkamiusBrain>();
            Debug.LogWarning(Log + "на префабе не было SkamiusBrain — добавил при создании.", go);
        }

        Debug.Log(Log + "Skamius создан в " + pos + " (Акер «" + aker.name + "» в " + aker.position +
                  ", " + Vector3.Distance(pos, aker.position).ToString("0.0") + " м).", go);
        return go;
    }

    // Точка на spawnDistance от Акера под углом spawnAngleOffset; непроходимую (Pathfinder) пропускаем,
    // пробуем другие углы. grounded=false — земли ни под одной точкой нет (берём высоту Акера).
    Vector3 FindSpawnPosition(Transform aker, GameObject prefab, out bool grounded)
    {
        Pathfinder pf = FindObjectOfType<Pathfinder>();
        bool checkWalk = pf != null && pf.IsReady;
        float baseYaw = aker.eulerAngles.y + spawnAngleOffset;
        float[] extra = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
        float bottom = FootOffset(prefab);

        bool haveGrounded = false;
        Vector3 firstGrounded = Vector3.zero;
        for (int i = 0; i < extra.Length; i++)
        {
            Vector3 flat = aker.position + Quaternion.Euler(0f, baseYaw + extra[i], 0f) * Vector3.forward * spawnDistance;
            if (!TryGroundY(flat, aker, out float gy)) continue;

            Vector3 p = new Vector3(flat.x, gy - bottom + groundClearance, flat.z);
            if (!haveGrounded) { haveGrounded = true; firstGrounded = p; }
            bool walk = !checkWalk || !pf.ContainsWorld(p) || pf.IsWalkableWorld(p);
            if (walk && (!avoidTrees || SpawnSafety.IsClearFor(prefab, p)))
            {
                grounded = true;
                return p;
            }
        }

        if (haveGrounded)
        {
            grounded = true;
            if (!avoidTrees) return firstGrounded;
            // все 8 углов в деревьях — ближайшее свободное место от первой точки (кольца, лимит проверок)
            Vector3 safe = SpawnSafety.ClearPosFor(prefab, firstGrounded, treeSearchRadius);
            if (!SpawnSafety.LastFound)
                Debug.LogWarning(Log + "свободного места рядом с Акером не нашлось — спавню в первой точке.", this);
            return safe;
        }

        grounded = false;
        Vector3 f = aker.position + Quaternion.Euler(0f, baseYaw, 0f) * Vector3.forward * spawnDistance;
        return new Vector3(f.x, aker.position.y, f.z);
    }

    // Расстояние от пивота до подошвы капсулы (отрицательное, если пивот в центре тела).
    static float FootOffset(GameObject prefab)
    {
        if (!IsValidPrefab(prefab)) return 1f;
        CharacterController cc;
        try { cc = prefab.GetComponent<CharacterController>(); }
        catch (System.Exception) { return 1f; }
        if (cc == null) return 0f;
        return (cc.center.y - cc.height * 0.5f) * prefab.transform.localScale.y;
    }

    // Земля: самое высокое попадание луча сверху вниз, не выше Акера (+0.6 м на ступеньку) и не ниже maxGroundDeltaY.
    // Триггеры, Акер и напарники игнорируются (кроны деревьев выше Акера отсекаются верхней границей).
    bool TryGroundY(Vector3 flat, Transform aker, out float y)
    {
        y = aker.position.y;
        Vector3 from = new Vector3(flat.x, aker.position.y + groundRayUp, flat.z);
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, groundRayUp + groundRayDown,
                                               ~0, QueryTriggerInteraction.Ignore);
        bool found = false;
        float best = float.NegativeInfinity;
        float top = aker.position.y + 0.6f;
        float bottom = aker.position.y - maxGroundDeltaY;
        for (int i = 0; i < hits.Length; i++)
        {
            Transform t = hits[i].collider.transform;
            if (t.IsChildOf(aker) || t.GetComponentInParent<SkamiusBrain>() != null) continue;
            float hy = hits[i].point.y;
            if (hy > top || hy < bottom) continue;
            if (hy > best) { best = hy; found = true; }
        }
        if (found) y = best;
        return found;
    }
}
