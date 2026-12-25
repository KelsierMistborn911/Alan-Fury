using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Пень-миньон дриады (постоянный житель леса).
/// В покое прячется внутри ближайшего дерева или куста из NaturePlacement (слой Trees).
/// При опасности (игрок подходит к дриаде в ближний бой или атакует) вылезает из растения,
/// быстро бежит к игроку, хватает его и накладывает складывающееся замедление.
/// Не умирает навсегда: если стряхнуть/ранить — отлетает, оглушается и снова прячется в ближайшем растении.
/// </summary>
public class StumpMinion : MonoBehaviour, IDamageable
{
    public enum State { Hidden, Emerging, Chasing, Grabbing, Stunned, Retreating }

    [Header("Движение и захват")]
    public float chaseSpeed = 6.2f;
    public float retreatSpeed = 5.4f;
    public float grabDistance = 1.35f;
    public float emergeDuration = 0.25f;

    [Header("Замедление (складывается по пням)")]
    [Range(0.3f, 0.95f)] public float slowMultiplier = 0.78f;
    public float grabRadiusOffset = 0.55f;

    [Header("Стряхивание уроном (пень живёт постоянно)")]
    public float shakeOffDamage = 15f;
    public float stunDuration = 2.5f;

    public State CurrentState { get; private set; } = State.Hidden;
    public bool IsAlive => CurrentState != State.Hidden && CurrentState != State.Stunned;

    private DryadTerritory _territory;
    private int _slotIndex;
    private Vector3 _homePlantPos;
    private bool _hasHomePlant;
    private Transform _targetPlayer;
    private HumanoidLocomotion _grabbedLoco;
    private float _stateTimer;
    private float _damageAccum;
    private Vector3 _knockbackVel;

    private Collider _collider;
    private Renderer[] _renderers;
    private Pathfinder _pathfinder;
    private readonly List<Vector3> _path = new List<Vector3>(16);
    private int _pathIdx;
    private float _nextRepath;

    private int _treesLayer;
    private int _furyLayer;

    private static Material _barkMat;
    private static Material _mossMat;

    public void Initialize(DryadTerritory territory, int slotIndex, Vector3 initialPlantPos, Pathfinder pathfinder)
    {
        _territory = territory;
        _slotIndex = slotIndex;
        _homePlantPos = initialPlantPos;
        _hasHomePlant = true;
        _pathfinder = pathfinder;

        _treesLayer = LayerMask.NameToLayer("Trees");
        _furyLayer = LayerMask.NameToLayer("Fury");
        if (_treesLayer < 0) _treesLayer = 0;
        if (_furyLayer < 0) _furyLayer = 0;

        BuildVisualAndCollider();
        EnterHidden(initialPlantPos);
    }

    void OnDestroy()
    {
        ReleaseGrab();
    }

    void OnDisable()
    {
        ReleaseGrab();
    }

    public void AlertDanger(Transform player)
    {
        if (player == null) return;
        _targetPlayer = player;

        if (CurrentState == State.Hidden)
        {
            // При выходе из укрытия обновляем ближайшее растение, если сектор Nature подгрузился позже
            if (_territory != null && _territory.TryFindNearestNaturePlant(transform.position, 28f, out Vector3 plant))
                _homePlantPos = plant;

            EnterEmerging();
        }
        else if (CurrentState == State.Retreating)
        {
            CurrentState = State.Chasing;
            _nextRepath = 0f;
        }
    }

    public void CalmDown()
    {
        _targetPlayer = null;
        if (CurrentState == State.Hidden) return;

        ReleaseGrab();
        BeginRetreat();
    }

    void Update()
    {
        if (_knockbackVel.sqrMagnitude > 0.001f)
        {
            transform.position += _knockbackVel * Time.deltaTime;
            SnapToGround();
            _knockbackVel = Vector3.MoveTowards(_knockbackVel, Vector3.zero, 16f * Time.deltaTime);
        }

        switch (CurrentState)
        {
            case State.Hidden:
                break;
            case State.Emerging:
                TickEmerging();
                break;
            case State.Chasing:
                TickChasing();
                break;
            case State.Grabbing:
                TickGrabbing();
                break;
            case State.Stunned:
                TickStunned();
                break;
            case State.Retreating:
                TickRetreating();
                break;
        }
    }

    void EnterHidden(Vector3 plantPos)
    {
        ReleaseGrab();
        CurrentState = State.Hidden;
        _damageAccum = 0f;
        _homePlantPos = plantPos;
        transform.position = plantPos;
        transform.localScale = Vector3.one * 0.25f;
        SetLayerRecursive(_treesLayer);
        SetVisibleAndSolid(false);
    }

    void EnterEmerging()
    {
        CurrentState = State.Emerging;
        _stateTimer = 0f;
        _damageAccum = 0f;
        transform.position = _homePlantPos;
        transform.localScale = Vector3.one * 0.25f;
        SetLayerRecursive(_furyLayer);
        SetVisibleAndSolid(true);
    }

    void TickEmerging()
    {
        _stateTimer += Time.deltaTime;
        float t = Mathf.Clamp01(_stateTimer / Mathf.Max(0.05f, emergeDuration));
        transform.localScale = Vector3.Lerp(Vector3.one * 0.25f, Vector3.one, t);
        if (t >= 1f)
        {
            CurrentState = State.Chasing;
            _nextRepath = 0f;
        }
    }

    void TickChasing()
    {
        if (_targetPlayer == null || !IsTargetValid(_targetPlayer))
        {
            BeginRetreat();
            return;
        }

        Vector3 targetPos = _targetPlayer.position;
        Vector3 toPlayer = targetPos - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;

        if (dist <= grabDistance)
        {
            BeginGrab(_targetPlayer);
            return;
        }

        MoveToward(targetPos, chaseSpeed);
    }

    void BeginGrab(Transform player)
    {
        CurrentState = State.Grabbing;
        _damageAccum = 0f;
        _grabbedLoco = player.GetComponent<HumanoidLocomotion>();
        if (_grabbedLoco != null)
            _grabbedLoco.SetExternalSlow(GetInstanceID(), slowMultiplier);

        GameMessages.SubtitleOnce("stump-grab", "Пни хватают за ноги!", 6f);
    }

    void TickGrabbing()
    {
        if (_targetPlayer == null || !IsTargetValid(_targetPlayer))
        {
            ReleaseGrab();
            BeginRetreat();
            return;
        }

        // Распределяем прилипших пней вокруг ног игрока по углу слота
        float angle = (_slotIndex * 72f + 20f) * Mathf.Deg2Rad;
        Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * grabRadiusOffset;
        Vector3 desired = _targetPlayer.position + offset;
        transform.position = Vector3.Lerp(transform.position, desired, Mathf.Clamp01(18f * Time.deltaTime));

        Vector3 face = _targetPlayer.position - transform.position;
        face.y = 0f;
        if (face.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
    }

    void ReleaseGrab()
    {
        if (_grabbedLoco != null)
        {
            _grabbedLoco.ClearExternalSlow(GetInstanceID());
            _grabbedLoco = null;
        }
    }

    void TickStunned()
    {
        _stateTimer -= Time.deltaTime;
        if (_stateTimer <= 0f)
            BeginRetreat();
    }

    void BeginRetreat()
    {
        CurrentState = State.Retreating;
        _path.Clear();
        _nextRepath = 0f;

        if (_territory != null && _territory.TryFindNearestNaturePlant(transform.position, 45f, out Vector3 plant))
        {
            _homePlantPos = plant;
            _hasHomePlant = true;
        }
    }

    void TickRetreating()
    {
        if (!_hasHomePlant)
        {
            EnterHidden(transform.position);
            return;
        }

        Vector3 toHome = _homePlantPos - transform.position;
        toHome.y = 0f;
        if (toHome.sqrMagnitude <= 0.8f * 0.8f)
        {
            EnterHidden(_homePlantPos);
            return;
        }

        MoveToward(_homePlantPos, retreatSpeed);
    }

    void MoveToward(Vector3 destination, float speed)
    {
        Vector3 moveTarget = destination;

        if (_pathfinder != null && _pathfinder.IsReady && (destination - transform.position).sqrMagnitude > 25f)
        {
            if (Time.time >= _nextRepath)
            {
                _nextRepath = Time.time + 0.6f;
                _path.Clear();
                if (_pathfinder.TryFindPath(transform.position, destination, _path) && _path.Count > 0)
                    _pathIdx = 0;
            }

            while (_pathIdx < _path.Count)
            {
                Vector3 wp = _path[_pathIdx];
                Vector3 diff = wp - transform.position;
                diff.y = 0f;
                if (diff.sqrMagnitude < 0.7f * 0.7f)
                    _pathIdx++;
                else
                {
                    moveTarget = wp;
                    break;
                }
            }
        }

        Vector3 dir = moveTarget - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
        {
            dir.Normalize();
            transform.position += dir * (speed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                Quaternion.LookRotation(dir, Vector3.up),
                12f * Time.deltaTime);
        }

        SnapToGround();
    }

    void SnapToGround()
    {
        if (_territory != null && _territory.TrySampleGroundY(transform.position, out float y))
        {
            Vector3 p = transform.position;
            p.y = y;
            transform.position = p;
        }
    }

    bool IsTargetValid(Transform t)
    {
        var res = t.GetComponent<PlayerResources>();
        if (res != null && !res.IsAlive) return false;
        if (_territory != null && !_territory.IsInsideLeash(t.position)) return false;
        return true;
    }

    // ==================== IDamageable (стряхивание, не уничтожение) ====================

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, transform.position + transform.forward);
    }

    public void TakeDamage(float amount, Vector3 sourcePosition)
    {
        if (CurrentState == State.Hidden || amount <= 0f) return;

        _damageAccum += amount;
        DamagePopup.Spawn(transform.position + Vector3.up * 0.9f, amount, new Color(0.75f, 0.55f, 0.30f));

        if (_damageAccum >= shakeOffDamage)
        {
            ReleaseGrab();
            _damageAccum = 0f;
            CurrentState = State.Stunned;
            _stateTimer = stunDuration;

            Vector3 away = transform.position - sourcePosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.001f) away = -transform.forward;
            _knockbackVel = away.normalized * 7.5f;
        }
    }

    public void ApplyKnockback(Vector3 force)
    {
        if (CurrentState == State.Hidden) return;
        Vector3 flat = new Vector3(force.x, 0f, force.z);
        _knockbackVel += flat * 0.8f;

        if (CurrentState == State.Grabbing && flat.sqrMagnitude >= 9f)
        {
            ReleaseGrab();
            CurrentState = State.Stunned;
            _stateTimer = stunDuration * 0.7f;
        }
    }

    // ==================== Процедурная модель пня ====================

    void BuildVisualAndCollider()
    {
        EnsureMaterials();

        var cap = gameObject.AddComponent<CapsuleCollider>();
        cap.center = new Vector3(0f, 0.32f, 0f);
        cap.radius = 0.30f;
        cap.height = 0.68f;
        _collider = cap;

        // Основной пенёк
        var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        trunk.name = "Trunk";
        Destroy(trunk.GetComponent<Collider>());
        trunk.transform.SetParent(transform, false);
        trunk.transform.localPosition = new Vector3(0f, 0.28f, 0f);
        trunk.transform.localScale = new Vector3(0.46f, 0.28f, 0.46f);
        trunk.GetComponent<Renderer>().sharedMaterial = _barkMat;

        // Мшистая шапка
        var moss = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        moss.name = "MossCap";
        Destroy(moss.GetComponent<Collider>());
        moss.transform.SetParent(transform, false);
        moss.transform.localPosition = new Vector3(0f, 0.54f, 0f);
        moss.transform.localScale = new Vector3(0.48f, 0.16f, 0.48f);
        moss.GetComponent<Renderer>().sharedMaterial = _mossMat;

        // Три корня-лапы
        for (int i = 0; i < 3; i++)
        {
            float a = i * 120f * Mathf.Deg2Rad;
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = "Root_" + i;
            Destroy(root.GetComponent<Collider>());
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.24f, 0.08f, Mathf.Sin(a) * 0.24f);
            root.transform.localRotation = Quaternion.Euler(0f, -i * 120f, 18f);
            root.transform.localScale = new Vector3(0.24f, 0.10f, 0.11f);
            root.GetComponent<Renderer>().sharedMaterial = _barkMat;
        }

        _renderers = GetComponentsInChildren<Renderer>(true);
    }

    void SetVisibleAndSolid(bool active)
    {
        if (_collider != null) _collider.enabled = active;
        if (_renderers != null)
        {
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].enabled = active;
        }
    }

    void SetLayerRecursive(int layer)
    {
        gameObject.layer = layer;
        for (int i = 0; i < transform.childCount; i++)
            transform.GetChild(i).gameObject.layer = layer;
    }

    static void EnsureMaterials()
    {
        if (_barkMat != null) return;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        _barkMat = new Material(sh) { enableInstancing = true };
        _barkMat.color = new Color(0.26f, 0.17f, 0.10f);

        _mossMat = new Material(sh) { enableInstancing = true };
        _mossMat.color = new Color(0.18f, 0.36f, 0.16f);
    }
}
