using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Простая локомоция оленя: CharacterController + поворот + аниматор.
/// ithappy Deer: параметры Vert (0 idle / 1 move) и State (0 walk / 1 run).
/// Дополнительно выставляет Speed, если параметр есть (как у волков).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class DeerLocomotion : MonoBehaviour
{
    [Header("Скорости")]
    [Tooltip("Шаг по тропе (м/с).")]
    public float walkSpeed = 2.2f;
    [Tooltip("Бег при Flee / Entering (м/с).")]
    public float runSpeed = 7.5f;
    [Tooltip("Порог прибытия (м).")]
    public float arriveThreshold = 1.25f;
    [Tooltip("Скорость поворота.")]
    public float rotationSpeed = 7f;
    [Tooltip("Гравитация для CC.")]
    public float gravity = -20f;

    [Header("Земля")]
    [Tooltip("Источник высот (тропы / LocationStream / HeightMap). Назначается менеджером.")]
    public DeerTrailNetwork trails;
    public LayerMask groundLayers = ~0;
    public float groundProbeHeight = 12f;

    [Header("Аниматор")]
    [Tooltip("Пусто — GetComponentInChildren.")]
    public Animator animator;
    [Tooltip("Порог Speed → run для параметра State (ithappy).")]
    public float runAnimThreshold = 4.5f;

    CharacterController _cc;
    float _verticalVel;
    float _currentSpeed;
    bool _moving;
    readonly HashSet<string> _animParams = new HashSet<string>();
    readonly RaycastHit[] _hitBuf = new RaycastHit[8];

    public float CurrentSpeed => _currentSpeed;
    public bool IsGrounded => _cc != null && _cc.enabled && _cc.isGrounded;

    void Awake()
    {
        _cc = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        CacheAnimParams();
    }

    void CacheAnimParams()
    {
        _animParams.Clear();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (var p in animator.parameters) _animParams.Add(p.name);
    }

    bool HasParam(string name) =>
        animator != null && _animParams != null && _animParams.Contains(name);

    void SetFloatIf(string name, float v)
    {
        if (HasParam(name)) animator.SetFloat(name, v);
    }

    /// <summary>Идти к цели с заданной скоростью. true = прибыли.</summary>
    public bool MoveTo(Vector3 target, float speed, float dt)
    {
        if (_cc == null || !_cc.enabled) return false;
        if (dt <= 0f) dt = Time.deltaTime;

        Vector3 pos = transform.position;
        Vector3 flat = target - pos;
        flat.y = 0f;
        float dist = flat.magnitude;
        if (dist <= arriveThreshold)
        {
            Stop(dt);
            return true;
        }

        Vector3 dir = flat / dist;
        FaceDir(dir, dt);

        float useSpeed = Mathf.Max(0f, speed);
        Vector3 delta = dir * useSpeed * dt;
        _currentSpeed = useSpeed;
        _moving = true;

        ApplyGravity(dt);
        delta.y = _verticalVel * dt;
        _cc.Move(delta);
        SnapToGroundSoft();
        PushAnimator();
        return false;
    }

    public void FaceTowards(Vector3 worldPoint, float dt)
    {
        Vector3 flat = worldPoint - transform.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) return;
        FaceDir(flat.normalized, dt);
    }

    void FaceDir(Vector3 dir, float dt)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        Quaternion want = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, want, rotationSpeed * dt);
    }

    public void Stop()
    {
        Stop(Time.deltaTime);
    }

    public void Stop(float dt)
    {
        _currentSpeed = 0f;
        _moving = false;
        if (_cc != null && _cc.enabled)
        {
            if (dt <= 0f) dt = Time.deltaTime;
            ApplyGravity(dt);
            _cc.Move(new Vector3(0f, _verticalVel * dt, 0f));
            SnapToGroundSoft();
        }
        PushAnimator();
    }

    void ApplyGravity(float dt)
    {
        if (_cc == null || !_cc.enabled) return;
        if (_cc.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
        else _verticalVel += gravity * dt;
    }

    void SnapToGroundSoft()
    {
        if (_cc == null || !_cc.enabled) return;
        if (_cc.isGrounded) return;

        // 1) Приоритет — аналитическая высота мира (LocationStream / HeightMap), без raycast по себе/кронам.
        if (trails != null)
        {
            float targetY = trails.SampleY(transform.position);
            float diff = targetY - transform.position.y;
            if (Mathf.Abs(diff) > 0.02f && Mathf.Abs(diff) < 4f)
            {
                _cc.Move(new Vector3(0f, diff * 0.35f, 0f));
                return;
            }
        }

        // 2) Fallback: RaycastNonAlloc с игнорированием собственного CharacterController и дочерних коллайдеров.
        Vector3 origin = transform.position + Vector3.up * groundProbeHeight;
        int hits = Physics.RaycastNonAlloc(origin, Vector3.down, _hitBuf, groundProbeHeight * 2f,
            groundLayers, QueryTriggerInteraction.Ignore);
        float bestY = float.NegativeInfinity;
        float myY = transform.position.y;
        for (int i = 0; i < hits; i++)
        {
            Collider col = _hitBuf[i].collider;
            if (col == null) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;
            float hy = _hitBuf[i].point.y;
            if (Mathf.Abs(myY - hy) < 2.5f && hy > bestY)
                bestY = hy;
        }
        if (bestY > float.NegativeInfinity)
        {
            float dy = (bestY - myY) * 0.35f;
            _cc.Move(new Vector3(0f, dy, 0f));
        }
    }

    void LateUpdate()
    {
        if (!_moving) PushAnimator();
    }

    void PushAnimator()
    {
        // Animator optional (debug capsules have none).
        if (animator == null) return;
        float spd = _moving ? _currentSpeed : 0f;
        SetFloatIf("Speed", spd);

        // ithappy Animals_FREE / Deer: Vert + State
        if (spd < 0.05f)
        {
            SetFloatIf("Vert", 0f);
            SetFloatIf("State", 0f);
        }
        else
        {
            SetFloatIf("Vert", 1f);
            SetFloatIf("State", spd >= runAnimThreshold ? 1f : 0f);
        }
    }

    public float WalkSpeed => walkSpeed;
    public float RunSpeed => runSpeed;
}
