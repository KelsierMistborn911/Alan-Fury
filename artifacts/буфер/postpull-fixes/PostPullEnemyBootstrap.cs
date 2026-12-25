using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Автоспавн без правки сцен: если в сцене есть LocationStream и нет BansheeDenPoint —
/// создаёт маркер территории баньши (BansheeDenPoint сам встаёт на гекс RegionLayout.BansheeHex).
/// Если нет GhostHost — ставит хост призрака «ghost-set (1)» (он сам спавнит 5 дронов).
/// Префаб призрака в редакторе берётся по пути ассета, в билде — из Resources/GhostHost, если положить его туда.
/// Уже расставленные вручную объекты не дублируются.
/// </summary>
public class PostPullEnemyBootstrap : MonoBehaviour
{
    const string GhostPrefabPath = "Assets/Alan_Fury/VRAGI/GHOST/ghost-set (1).prefab";
    const string GhostResourcesName = "GhostHost";

    [Tooltip("Смещение хоста призрака от точки появления игрока, м.")]
    public Vector3 ghostOffset = new Vector3(28f, 0f, 22f);

    bool _denDone;
    bool _ghostDone;
    float _next;
    float _giveUpAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Ensure();
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        Ensure();
    }

    static void Ensure()
    {
        if (FindObjectOfType<PostPullEnemyBootstrap>() != null) return;
        var go = new GameObject("PostPullEnemyBootstrap (auto)");
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<PostPullEnemyBootstrap>();
    }

    void Start()
    {
        _giveUpAt = Time.time + 120f;
    }

    void Update()
    {
        if (Time.time < _next) return;
        _next = Time.time + 0.5f;

        var stream = FindObjectOfType<LocationStream>();
        if (stream == null)
        {
            if (Time.time > _giveUpAt) Destroy(gameObject);
            return;
        }

        if (!_denDone)
        {
            _denDone = true;
            if (FindObjectOfType<BansheeDenPoint>() == null)
            {
                var den = new GameObject("BansheeDenPoint (auto)");
                den.AddComponent<BansheeDenPoint>();
                Debug.Log("[PostPullEnemyBootstrap] создан BansheeDenPoint (auto) на гексе баньши.");
            }
        }

        if (!_ghostDone)
        {
            if (FindObjectOfType<GhostHost>() != null)
            {
                _ghostDone = true;
            }
            else
            {
                Transform anchor = stream.player != null ? stream.player : null;
                if (anchor == null)
                {
                    var pm = FindObjectOfType<PlayerMovement3D>();
                    if (pm != null) anchor = pm.transform;
                }
                if (anchor == null && Time.time < _giveUpAt) return;

                _ghostDone = true;
                GameObject prefab = LoadGhostPrefab();
                if (prefab == null)
                {
                    Debug.LogWarning("[PostPullEnemyBootstrap] префаб призрака не найден: " + GhostPrefabPath);
                }
                else
                {
                    Vector3 pos = (anchor != null ? anchor.position : stream.transform.position) + ghostOffset;
                    if (Physics.Raycast(pos + Vector3.up * 60f, Vector3.down, out var hit, 200f))
                        pos.y = hit.point.y + 0.2f;
                    var ghost = Instantiate(prefab, pos, Quaternion.identity);
                    ghost.name = "ghost-set host (auto)";
                    Debug.Log("[PostPullEnemyBootstrap] хост призрака поставлен в " + pos);
                }
            }
        }

        if (_denDone && _ghostDone) Destroy(gameObject);
    }

    static GameObject LoadGhostPrefab()
    {
#if UNITY_EDITOR
        var p = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(GhostPrefabPath);
        if (p != null) return p;
#endif
        return Resources.Load<GameObject>(GhostResourcesName);
    }
}
