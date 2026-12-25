using UnityEngine;

/// <summary>
/// Стрела огромного лука дриады.
/// Два режима:
///   1) Предупредительная (isWarning = true) — летит в землю у ног игрока, втыкается, урона не наносит.
///   2) Боевая — если игрок не блокирует: пробивает на высокий урон;
///      если игрок блокирует в дуге блока: сниженный блочный урон + ощутимый тупой отброс.
/// </summary>
public class DryadArrow : MonoBehaviour
{
    public float speed = 26f;
    public float gravity = 7.5f;
    public float pierceDamage = 28f;
    public float blockedDamage = 14f;
    public float blockedKnockback = 12f;
    public float unblockedKnockback = 3.5f;
    public float maxFlightTime = 4.5f;
    public float stickDuration = 5f;
    public float hitRadius = 0.25f;

    private bool _isWarning;
    private Transform _shooter;
    private Vector3 _origin;
    private Vector3 _velocity;
    private Vector3 _warningGroundPoint;
    private bool _stuck;
    private float _timer;
    private int _hitMask;

    private static Material _shaftMat;
    private static Material _tipMat;
    private static Material _fletchMat;

    public static DryadArrow Spawn(
        Vector3 origin,
        Vector3 targetPoint,
        Transform shooter,
        bool isWarning,
        float speedOverride = 26f,
        float pierceDmg = 28f,
        float blockedDmg = 14f,
        float blockKnockback = 12f)
    {
        var go = new GameObject(isWarning ? "DryadArrow_Warning" : "DryadArrow");
        go.transform.position = origin;

        var arrow = go.AddComponent<DryadArrow>();
        arrow.speed = speedOverride;
        arrow.pierceDamage = pierceDmg;
        arrow.blockedDamage = blockedDmg;
        arrow.blockedKnockback = blockKnockback;
        arrow.Init(origin, targetPoint, shooter, isWarning);
        arrow.BuildVisual();
        return arrow;
    }

    void Init(Vector3 origin, Vector3 targetPoint, Transform shooter, bool isWarning)
    {
        _origin = origin;
        _shooter = shooter;
        _isWarning = isWarning;
        _warningGroundPoint = targetPoint;

        Vector3 delta = targetPoint - origin;
        float dist = delta.magnitude;
        float flightTime = Mathf.Clamp(dist / Mathf.Max(4f, speed), 0.08f, 2.5f);

        // Баллистическая поправка под гравитацию, чтобы стрела попадала точно в цель
        Vector3 vx = new Vector3(delta.x, 0f, delta.z) / flightTime;
        float vy = (delta.y + 0.5f * gravity * flightTime * flightTime) / flightTime;
        _velocity = new Vector3(vx.x, vy, vx.z);

        if (_velocity.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(_velocity.normalized, Vector3.up);

        int terrainLayer = LayerMask.NameToLayer("Terrain");
        int treesLayer = LayerMask.NameToLayer("Trees");
        int playerLayer = LayerMask.NameToLayer("Player");
        int mask = 1 << 0; // Default
        if (terrainLayer >= 0) mask |= 1 << terrainLayer;
        if (treesLayer >= 0) mask |= 1 << treesLayer;
        if (!isWarning && playerLayer >= 0) mask |= 1 << playerLayer;
        _hitMask = mask;
    }

    void Update()
    {
        _timer += Time.deltaTime;

        if (_stuck)
        {
            if (_timer >= stickDuration)
                Destroy(gameObject);
            return;
        }

        if (_timer >= maxFlightTime)
        {
            Destroy(gameObject);
            return;
        }

        Vector3 prevPos = transform.position;
        _velocity.y -= gravity * Time.deltaTime;
        Vector3 nextPos = prevPos + _velocity * Time.deltaTime;
        Vector3 step = nextPos - prevPos;
        float stepLen = step.magnitude;

        if (stepLen > 0.0001f)
        {
            Vector3 dir = step / stepLen;
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);

            if (Physics.SphereCast(prevPos, hitRadius, dir, out RaycastHit hit, stepLen, _hitMask, QueryTriggerInteraction.Ignore))
            {
                if (_shooter == null || !hit.transform.IsChildOf(_shooter))
                {
                    if (!_isWarning && TryHitPlayer(hit, dir))
                        return;

                    StickAt(hit.point, dir);
                    return;
                }
            }
        }

        // Страховка для предупредительной стрелы: если дошла до высоты земли у цели — втыкаем
        if (_isWarning && nextPos.y <= _warningGroundPoint.y + 0.05f && _velocity.y < 0f)
        {
            StickAt(_warningGroundPoint, _velocity.normalized);
            return;
        }

        transform.position = nextPos;
    }

    bool TryHitPlayer(RaycastHit hit, Vector3 arrowDir)
    {
        var resources = hit.collider.GetComponentInParent<PlayerResources>();
        if (resources == null) return false;
        if (!resources.IsAlive) return false;

        var combat = resources.GetComponent<HumanoidCombat>();
        var loco = resources.GetComponent<HumanoidLocomotion>();

        // Уворот/перекат даёт окно неуязвимости
        if (loco != null && (loco.IsDodging || loco.IsRolling))
            return false;

        Vector3 flatDir = new Vector3(arrowDir.x, 0f, arrowDir.z);
        if (flatDir.sqrMagnitude < 0.0001f)
            flatDir = (resources.transform.position - _origin);
        flatDir.y = 0f;
        flatDir = flatDir.sqrMagnitude > 0.0001f ? flatDir.normalized : Vector3.forward;

        // Проверка направленного блока щитом/оружием
        bool isBlocking = combat != null && combat.IsBlocking;
        if (isBlocking)
        {
            Vector3 toSource = _origin - resources.transform.position;
            toSource.y = 0f;
            if (toSource.sqrMagnitude > 0.0001f)
            {
                float angle = Vector3.Angle(resources.transform.forward, toSource);
                if (angle > resources.blockArcAngle * 0.5f)
                    isBlocking = false;
            }
        }

        if (isBlocking)
        {
            // Блокированная стрела: сниженный урон через блок + сильный тупой отброс
            resources.TakeDamage(blockedDamage, _origin);
            resources.ApplyKnockback(flatDir * blockedKnockback);
            GameMessages.Log("Стрела дриады отбросила вас", GameMessages.LogKind.Hurt);
        }
        else
        {
            // Пробитие: высокий чистый урон + лёгкий толчок
            resources.TakeDamage(pierceDamage);
            resources.ApplyKnockback(flatDir * unblockedKnockback);
            if (combat != null)
                combat.ReceiveHitShock(false);
        }

        Destroy(gameObject);
        return true;
    }

    void StickAt(Vector3 point, Vector3 dir)
    {
        _stuck = true;
        _timer = 0f;
        transform.position = point - dir * 0.15f;
        if (dir.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
    }

    void BuildVisual()
    {
        EnsureMaterials();

        // Длинное древко (огромный лук дриады: ~1.5 м)
        var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shaft.name = "Shaft";
        Destroy(shaft.GetComponent<Collider>());
        shaft.transform.SetParent(transform, false);
        shaft.transform.localPosition = new Vector3(0f, 0f, -0.55f);
        shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        shaft.transform.localScale = new Vector3(0.045f, 0.75f, 0.045f);
        shaft.GetComponent<Renderer>().sharedMaterial = _shaftMat;

        // Наконечник
        var tip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tip.name = "Tip";
        Destroy(tip.GetComponent<Collider>());
        tip.transform.SetParent(transform, false);
        tip.transform.localPosition = new Vector3(0f, 0f, 0.24f);
        tip.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        tip.transform.localScale = new Vector3(0.09f, 0.09f, 0.22f);
        tip.GetComponent<Renderer>().sharedMaterial = _tipMat;

        // Оперение
        var fletch = GameObject.CreatePrimitive(PrimitiveType.Cube);
        fletch.name = "Fletch";
        Destroy(fletch.GetComponent<Collider>());
        fletch.transform.SetParent(transform, false);
        fletch.transform.localPosition = new Vector3(0f, 0f, -1.18f);
        fletch.transform.localScale = new Vector3(0.16f, 0.02f, 0.26f);
        fletch.GetComponent<Renderer>().sharedMaterial = _fletchMat;
    }

    static void EnsureMaterials()
    {
        if (_shaftMat != null) return;
        Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        _shaftMat = new Material(sh) { enableInstancing = true };
        _shaftMat.color = new Color(0.28f, 0.19f, 0.10f);

        _tipMat = new Material(sh) { enableInstancing = true };
        _tipMat.color = new Color(0.18f, 0.20f, 0.17f);

        _fletchMat = new Material(sh) { enableInstancing = true };
        _fletchMat.color = new Color(0.20f, 0.42f, 0.18f);
    }
}
