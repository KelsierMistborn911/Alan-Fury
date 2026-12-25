using UnityEngine;

/// <summary>
/// Занятость волка вне боя: патруль / охотник / свита / свободный.
/// Куда идти говорит PackManager. Шаг — через WerewolfHuntPatrol или Locomotion.
/// Боевые роли не трогает.
/// </summary>
[RequireComponent(typeof(WerewolfLocomotion))]
public class WolfDuty : MonoBehaviour
{
    public WerewolfLocomotion locomotion;
    public WerewolfHuntPatrol patrol;
    public NpcPerception perception;

    [Tooltip("Плоский маркер только в Scene view. SpriteRenderer в игре выключен.")]
    public GameObject farSprite;

    Renderer[] _body;

    WerewolfPackManager.Occupation _job = WerewolfPackManager.Occupation.Free;
    int _patrolHex;
    float _nextGoal;
    Vector3 _goal;
    float _restUntil;
    int _scenario;

    public bool live { get; private set; }

    public static bool BlocksMove(Component c)
    {
        if (c == null) return false;
        var d = c.GetComponent<WolfDuty>();
        return d != null && !d.live;
    }

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<WerewolfLocomotion>();
        if (patrol == null) patrol = GetComponent<WerewolfHuntPatrol>();
        if (perception == null) perception = GetComponent<NpcPerception>();
        CacheBody();
    }

    void CacheBody()
    {
        var all = GetComponentsInChildren<Renderer>(true);
        int n = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (farSprite != null && all[i].transform.IsChildOf(farSprite.transform)) continue;
            if (farSprite != null && all[i].gameObject == farSprite) continue;
            n++;
        }
        _body = new Renderer[n];
        int k = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (farSprite != null && all[i].transform.IsChildOf(farSprite.transform)) continue;
            if (farSprite != null && all[i].gameObject == farSprite) continue;
            _body[k++] = all[i];
        }
    }

    void ApplyLook(bool inZone)
    {
        if (farSprite != null) farSprite.SetActive(false);
        if (_body == null) CacheBody();
        for (int i = 0; i < _body.Length; i++)
            if (_body[i] != null) _body[i].enabled = inZone;
    }

    void OnDrawGizmos()
    {
        if (Camera.current == null || Camera.current.cameraType != CameraType.SceneView) return;
        if (farSprite == null) return;

        var marker = farSprite.transform;
        var sr = farSprite.GetComponent<SpriteRenderer>();
        var bounds = sr != null && sr.sprite != null
            ? sr.sprite.bounds : new Bounds(Vector3.zero, Vector3.one);
        var size = bounds.size;
        size.z = 0.01f;
        var oldMatrix = Gizmos.matrix;
        var oldColor = Gizmos.color;
        try
        {
            Gizmos.matrix = Matrix4x4.TRS(marker.position, marker.rotation, marker.lossyScale);
            Gizmos.color = sr != null ? sr.color : Color.white;
            Gizmos.DrawCube(bounds.center, size);
        }
        finally
        {
            Gizmos.matrix = oldMatrix;
            Gizmos.color = oldColor;
        }
    }

    void OnEnable()
    {
        var cc = GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        live = false;
        SetSenses(false);
        ApplyLook(false);
    }

    public void SetLive(bool on)
    {
        if (live == on) return;
        live = on;
        var cc = GetComponent<CharacterController>();
        if (on)
        {
            var stream = FindObjectOfType<LocationStream>();
            if (stream != null)
            {
                var p = transform.position;
                p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
                if (cc != null) cc.enabled = false;
                transform.position = p;
            }
            SnapCapsuleAboveGround(cc);
        }
        if (cc != null) cc.enabled = on;
        SetSenses(on);
        ApplyLook(on);
    }

    void SnapCapsuleAboveGround(CharacterController cc)
    {
        if (cc == null) return;
        float probe = locomotion != null ? locomotion.groundProbeHeight : 50f;
        int layers = locomotion != null ? locomotion.groundLayers.value : ~0;
        Vector3 origin = transform.position + Vector3.up * probe;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit,
                             probe * 2f, layers, QueryTriggerInteraction.Ignore))
            return;
        Vector3 p = transform.position;
        p.y = hit.point.y + cc.skinWidth + cc.height * 0.5f - cc.center.y + 0.02f;
        cc.enabled = false;
        transform.position = p;
    }

    void SetSenses(bool on)
    {
        if (perception != null)
        {
            perception.enabled = true;
            perception.simpleVision = !on;
        }
        var notice = GetComponent<WerewolfNoticeIndicator>();
        if (notice != null) notice.enabled = on;
    }

    [Tooltip("Живой патруль: точка кольца считается пройденной ближе этого (м).")]
    public float patrolArriveDistance = 4f;

    int _patrolIndex;
    bool _onPatrol;
    float _nextReport;

    /// <summary>
    /// WolfDuty ведёт этого живого волка сам (патруль или охотник): WerewolfHuntPatrol тогда не вызывает MoveTo.
    /// false — WolfDuty нет, волк далеко (!live) или занят боем/слежкой (тогда двигают боевые скрипты).
    /// </summary>
    public static bool DrivesMove(Component c)
    {
        if (c == null) return false;
        var d = c.GetComponent<WolfDuty>();
        if (d == null || !d.isActiveAndEnabled || !d.live) return false;
        if (d._stats == null) d._stats = d.GetComponent<WerewolfStats>();
        if (d._stats != null && !d._stats.IsAlive) return false;
        if (d.GetComponent<WerewolfPackManager>() != null) return false;
        var pack = WerewolfPackManager.Instance;
        if (pack == null || d.locomotion == null) return false;
        if (Time.time < d._restUntil) return false;
        var brain = d.GetComponent<WerewolfBrain>();
        bool ignoring = brain != null && brain.IgnoringPlayer;
        if (!ignoring)
        {
            if (pack.Phase == WerewolfPackManager.PackPhase.Hunt) return false;
            if (d.perception != null && d.perception.IsLocked) return false;
        }
        pack.GetOccupation(d.transform, out var job, out _);
        return job == WerewolfPackManager.Occupation.Patrol || job == WerewolfPackManager.Occupation.Hunter;
    }

    // ---------- патруль по сети звериных троп (запасной вариант — PatrolPoint менеджера) ----------

    Vector3 PatrolGoal(WerewolfPackManager pack, int index)
    {
        var net = WolfTrailNetwork.Instance;
        if (net != null && net.TryGetPatrolPoint(_patrolHex, index, out var p, out _))
            return p;
        return pack.PatrolPoint(_patrolHex, index);
    }

    int NextPatrolIndex(WerewolfPackManager pack)
    {
        var net = WolfTrailNetwork.Instance;
        if (net != null && net.TryNextPatrolIndex(_patrolHex, _patrolIndex, out int next))
            return next;
        return pack.NextPatrolPoint(_patrolIndex);
    }

    public void BeginPatrol(int hex)
    {
        _patrolHex = hex;
        _patrolIndex = 0;
        _onPatrol = true;
        _goal = Vector3.zero;
        _nextReport = Time.time + Random.Range(80f, 110f);
    }

    /// <summary>Далеко: непрерывный шаг каждый кадр. Патруль — по кольцу точек.</summary>
    public void AdvanceAbstract()
    {
        if (GetComponent<WerewolfPackManager>() != null) return;
        var pack = WerewolfPackManager.Instance;
        if (pack == null) return;
        pack.GetOccupation(transform, out _job, out _patrolHex);

        if (_job == WerewolfPackManager.Occupation.Patrol)
        {
            if (!_onPatrol)
            {
                _patrolIndex = 0;
                _onPatrol = true;
                var start = PatrolGoal(pack, 0);
                start.y = transform.position.y;
                transform.position = start;
            }
            _goal = PatrolGoal(pack, _patrolIndex);
            TryReport(pack);
        }
        else if (_goal == Vector3.zero || Time.time >= _nextGoal)
            PickGoal(pack);

        Vector3 to = _goal - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist < 6f)
        {
            if (_job == WerewolfPackManager.Occupation.Patrol)
                _patrolIndex = NextPatrolIndex(pack);
            else
                PickGoal(pack);
            return;
        }
        float speed = _job == WerewolfPackManager.Occupation.Patrol ? 2.2f : 3.1f;
        float step = Mathf.Min(dist, speed * Time.deltaTime);
        var pos = transform.position + to.normalized * step;
        pos.y = transform.position.y;
        transform.position = pos;
    }

    WerewolfStats _stats;

    void Update()
    {
        // Мёртвый волк не патрулирует и не выбирает цели.
        if (_stats == null) _stats = GetComponent<WerewolfStats>();
        if (_stats != null && !_stats.IsAlive) return;

        if (!live)
        {
            AdvanceAbstract();
#if UNITY_EDITOR
            DrawFarCircle();
#endif
            return;
        }
        if (GetComponent<WerewolfPackManager>() != null) return;
        var pack = WerewolfPackManager.Instance;
        if (pack == null || locomotion == null) return;
        // Территория: волк, которому игрок «не его дело» (не охотник при игроке за краем / отпустили),
        // сразу продолжает своё занятие внутри, даже если видит игрока.
        var brain = GetComponent<WerewolfBrain>();
        bool ignoring = brain != null && brain.IgnoringPlayer;
        if (!ignoring)
        {
            if (pack.Phase == WerewolfPackManager.PackPhase.Hunt) return;
            if (perception != null && perception.IsLocked) return;
        }

        pack.GetOccupation(transform, out _job, out _patrolHex);

        if (Time.time < _restUntil)
            return;

        if (Time.time >= _nextGoal)
            PickGoal(pack);

        // Охотник на охотничьей тропе: цель каждый кадр (следующая точка, разворот назад, отдых).
        if (_job == WerewolfPackManager.Occupation.Hunter && HunterTrailNetwork.TryGetGoal(transform, out var trailGoal))
            _goal = trailGoal;

        if (_job == WerewolfPackManager.Occupation.Patrol)
        {
            // Живой патруль ведёт WolfDuty (раньше — WerewolfHuntPatrol по своим точкам): по кольцу сети звериных троп.
            if (!_onPatrol) { _patrolIndex = 0; _onPatrol = true; }
            _goal = PatrolGoal(pack, _patrolIndex);
            Vector3 toGoal = _goal - transform.position;
            toGoal.y = 0f;
            if (toGoal.magnitude < patrolArriveDistance)
            {
                _patrolIndex = NextPatrolIndex(pack);
                _goal = PatrolGoal(pack, _patrolIndex);
            }
            TryReport(pack);
        }

        float speed = _job == WerewolfPackManager.Occupation.Patrol ? 2.2f : 3.1f;
        locomotion.MoveTo(_goal, speed, Time.deltaTime);
    }

#if UNITY_EDITOR
    void DrawFarCircle()
    {
        float r = perception != null && perception.sightRange > 1f ? perception.sightRange : 24f;
        Vector3 c = transform.position + Vector3.up * 0.35f;
        const int n = 28;
        var col = new Color(0.35f, 0.9f, 0.45f);
        Vector3 prev = c + new Vector3(r, 0f, 0f);
        for (int i = 1; i <= n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            Vector3 next = c + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            Debug.DrawLine(prev, next, col);
            prev = next;
        }
    }
#endif

    void PickGoal(WerewolfPackManager pack)
    {
        _nextGoal = Time.time + Random.Range(8f, 16f);
        switch (_job)
        {
            case WerewolfPackManager.Occupation.Patrol:
                if (!_onPatrol) { _patrolIndex = 0; _onPatrol = true; }
                _goal = PatrolGoal(pack, _patrolIndex);
                break;
            case WerewolfPackManager.Occupation.Hunter:
                // Охотничья тропа (HunterTrailNetwork): из пущи наружу и обратно той же тропой.
                // Сети нет или она выключена — как раньше, случайный гекс второго ряда.
                if (!HunterTrailNetwork.TryGetGoal(transform, out _goal))
                    _goal = pack.HunterPoint(transform.position);
                break;
            case WerewolfPackManager.Occupation.Retinue:
                _goal = pack.RetinuePoint(transform);
                break;
            default:
                PickFree(pack);
                break;
        }
    }

    void TryReport(WerewolfPackManager pack)
    {
        if (Time.time < _nextReport) return;
        _nextReport = Time.time + Random.Range(80f, 110f);
        if (_job != WerewolfPackManager.Occupation.Patrol) return;

        int status = 0;
        Vector3 pos = transform.position;
        if (perception != null && (perception.IsLocked || perception.HasCue))
        {
            status = 2;
            pos = perception.HasCue ? perception.CuePos : perception.PlayerPos;
        }
        pack.ReportHex(_patrolHex, status, pos);

        // запрос у соседей: если у них свежий контакт — сдвинуть цель к границе
        for (int d = -1; d <= 1; d += 2)
        {
            int neigh = pack.NeighborHex(_patrolHex, d);
            var intel = pack.GetIntel(neigh);
            if (intel.time > Time.time - 180f && intel.status >= 2)
            {
                var border = Vector3.Lerp(pack.PatrolPoint(_patrolHex, 0), pack.PatrolPoint(neigh, 0), 0.5f);
                _goal = border;
                break;
            }
        }
    }

    void PickFree(WerewolfPackManager pack)
    {
        _goal = pack.TerritoryPoint();
        _goal.y = transform.position.y;
    }
}
