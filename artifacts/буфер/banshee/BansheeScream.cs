using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Крики баньши: круговой (спец) и конусный.
/// ОПТИМИЗАЦИЯ: без Update — весь расчёт целей, укрытий MapGrid (Full / MaxHeight)
/// и блока щитом/оружием выполняется строго один раз в момент вызова каста.
/// </summary>
public class BansheeScream : MonoBehaviour
{
    [Header("Круговой крик (спец)")]
    public float radialRadius = 16f;
    public float radialDamage = 26f;
    public float radialKnockback = 11f;
    public float radialStaminaDrain = 22f;
    public float radialCooldown = 14f;

    [Header("Конусный крик")]
    public float coneRadius = 22f;
    [Range(5f, 90f)] public float coneHalfAngle = 32f;
    public float coneDamage = 20f;
    public float coneKnockback = 8f;
    public float coneStaminaDrain = 15f;
    public float coneCooldown = 7f;

    [Header("Высота и затухание")]
    [Tooltip("Высота источника крика над ногами баньши (м).")]
    public float screamEyeHeight = 1.55f;
    [Tooltip("Высота головы цели для проверки укрытия MaxHeight (м).")]
    public float targetEarHeight = 1.5f;
    [Tooltip("Минимальный множитель силы на границе радиуса.")]
    [Range(0.1f, 1f)] public float minDistanceMult = 0.45f;

    [Header("Укрытия MapGrid")]
    [Tooltip("Множитель силы крика при перекрытии низким укрытием (MapGrid.SightCoverMode.MaxHeight).")]
    [Range(0.1f, 0.95f)] public float maxHeightCoverMult = 0.45f;
    [Tooltip("Нижний предел множителя, если на линии несколько низких укрытий MaxHeight.")]
    [Range(0.1f, 0.95f)] public float maxHeightCoverFloor = 0.25f;

    [Header("Блок щитом и оружием")]
    [Range(0f, 1f)] public float shieldBlockDamageMult = 0.35f;
    [Range(0f, 1f)] public float shieldBlockKnockbackMult = 0.35f;
    [Range(0f, 1f)] public float weaponBlockDamageMult = 0.65f;
    [Range(0f, 1f)] public float weaponBlockKnockbackMult = 0.65f;

    [Header("Сообщения и отладка")]
    public bool showSubtitles = true;
    public bool logScreams = false;

    public bool CanCastRadial => Time.time >= _nextRadialTime;
    public bool CanCastCone => Time.time >= _nextConeTime;
    public float RadialCooldownRemaining => Mathf.Max(0f, _nextRadialTime - Time.time);
    public float ConeCooldownRemaining => Mathf.Max(0f, _nextConeTime - Time.time);

    float _nextRadialTime;
    float _nextConeTime;
    MapGrid _cachedGrid;

    static readonly List<Vector2Int> _losBuf = new List<Vector2Int>(64);
    static readonly List<PlayerResources> _targetsBuf = new List<PlayerResources>(16);

    /// <summary>
    /// Круговой крик (спец) вокруг origin. Возвращает число поражённых целей.
    /// </summary>
    public int CastRadialScream(Vector3 origin)
    {
        if (!CanCastRadial) return 0;
        _nextRadialTime = Time.time + radialCooldown;

        if (showSubtitles)
            GameMessages.Subtitle("Вопль баньши сотрясает воздух!", 2.2f);

        return ExecuteScream(
            origin,
            Vector3.zero,
            isCone: false,
            radius: radialRadius,
            halfAngle: 180f,
            baseDamage: radialDamage,
            baseKnockback: radialKnockback,
            baseStaminaDrain: radialStaminaDrain,
            heavyShock: true);
    }

    /// <summary>
    /// Конусный крик из origin в направлении forward. Возвращает число поражённых целей.
    /// </summary>
    public int CastConeScream(Vector3 origin, Vector3 forward)
    {
        if (!CanCastCone) return 0;
        _nextConeTime = Time.time + coneCooldown;

        Vector3 flatFwd = new Vector3(forward.x, 0f, forward.z);
        if (flatFwd.sqrMagnitude < 0.0001f) flatFwd = transform.forward;
        flatFwd.y = 0f;
        flatFwd = flatFwd.sqrMagnitude > 0.0001f ? flatFwd.normalized : Vector3.forward;

        if (showSubtitles)
            GameMessages.Subtitle("Баньши пронзительно кричит!", 1.8f);

        return ExecuteScream(
            origin,
            flatFwd,
            isCone: true,
            radius: coneRadius,
            halfAngle: coneHalfAngle,
            baseDamage: coneDamage,
            baseKnockback: coneKnockback,
            baseStaminaDrain: coneStaminaDrain,
            heavyShock: false);
    }

    int ExecuteScream(
        Vector3 origin,
        Vector3 flatForward,
        bool isCone,
        float radius,
        float halfAngle,
        float baseDamage,
        float baseKnockback,
        float baseStaminaDrain,
        bool heavyShock)
    {
        CollectTargets(_targetsBuf);
        if (_targetsBuf.Count == 0) return 0;

        MapGrid grid = ResolveGrid();
        Vector3 screamEye = new Vector3(origin.x, origin.y + screamEyeHeight, origin.z);
        float radiusSq = radius * radius;
        int affected = 0;

        for (int i = 0; i < _targetsBuf.Count; i++)
        {
            var res = _targetsBuf[i];
            if (res == null || !res.IsAlive) continue;

            Transform targetTr = res.transform;
            Vector3 toTarget = targetTr.position - origin;
            Vector3 flatToTarget = new Vector3(toTarget.x, 0f, toTarget.z);
            float flatDistSq = flatToTarget.sqrMagnitude;
            if (flatDistSq > radiusSq) continue;

            float flatDist = Mathf.Sqrt(flatDistSq);
            Vector3 pushDir = flatDist > 0.001f ? flatToTarget / flatDist : transform.forward;

            if (isCone && flatDist > 0.5f)
            {
                float angle = Vector3.Angle(flatForward, pushDir);
                if (angle > halfAngle) continue;
            }

            // 1. Затухание с расстоянием
            float distMult = Mathf.Lerp(1f, minDistanceMult, Mathf.Clamp01(flatDist / Mathf.Max(0.1f, radius)));

            // 2. Укрытия MapGrid (Full — глушит полностью; MaxHeight — режет силу)
            Vector3 targetEar = new Vector3(targetTr.position.x, targetTr.position.y + targetEarHeight, targetTr.position.z);
            float coverMult = EvaluateCoverMultiplier(grid, screamEye, targetEar);
            if (coverMult <= 0f)
            {
                if (logScreams)
                    Debug.Log($"BansheeScream: цель {targetTr.name} полностью прикрыта Full-укрытием MapGrid");
                continue;
            }

            // 3. Проверка направленного блока щитом / оружием
            var combat = res.GetComponent<HumanoidCombat>();
            bool facingOrigin = true;
            Vector3 toSource = origin - targetTr.position;
            toSource.y = 0f;
            if (toSource.sqrMagnitude > 0.0001f)
                facingOrigin = Vector3.Angle(targetTr.forward, toSource) <= res.blockArcAngle * 0.5f;

            bool isShieldBlock = combat != null && combat.IsBlocking && !combat.IsWeaponBlocking && facingOrigin;
            bool isWeaponBlock = combat != null && combat.IsWeaponBlocking && facingOrigin;

            float dmgMult = distMult * coverMult;
            float kbMult = distMult * coverMult;
            if (isShieldBlock)
            {
                dmgMult *= shieldBlockDamageMult;
                kbMult *= shieldBlockKnockbackMult;
            }
            else if (isWeaponBlock)
            {
                dmgMult *= weaponBlockDamageMult;
                kbMult *= weaponBlockKnockbackMult;
            }

            float finalDmg = baseDamage * dmgMult;
            float finalKb = baseKnockback * kbMult;
            float finalStamina = baseStaminaDrain * dmgMult;

            if (isShieldBlock || isWeaponBlock)
            {
                res.TakeDamage(finalDmg, origin);
                if (finalKb > 0.1f)
                    res.ApplyKnockback(pushDir * finalKb);
                GameMessages.Log(
                    isShieldBlock ? "Щит смягчил крик баньши" : "Крик баньши частично заблокирован",
                    GameMessages.LogKind.Hurt);
            }
            else
            {
                res.TakeDamage(finalDmg);
                if (finalStamina > 0.5f)
                    res.SpendStamina(finalStamina);
                if (finalKb > 0.1f)
                    res.ApplyKnockback(pushDir * finalKb);
                if (combat != null)
                    combat.ReceiveHitShock(heavyShock && coverMult >= 0.99f);
            }

            affected++;

            if (logScreams)
            {
                string kind = isCone ? "Cone" : "Radial";
                string blockStr = isShieldBlock ? "shield" : (isWeaponBlock ? "weapon" : "none");
                Debug.Log($"BansheeScream [{kind}]: {targetTr.name} dist={flatDist:F1} cover={coverMult:F2} block={blockStr} dmg={finalDmg:F1} kb={finalKb:F1}");
            }
        }

        return affected;
    }

    /// <summary>
    /// Трассирует клетки MapGrid между источником и целью строго в момент каста.
    /// MapGrid.SightCoverMode.Full -> 0 (глушит полностью).
    /// MapGrid.SightCoverMode.MaxHeight -> режет силу крика.
    /// </summary>
    float EvaluateCoverMultiplier(MapGrid grid, Vector3 eye, Vector3 target)
    {
        if (grid == null || !grid.IsReady) return 1f;

        grid.WorldToContainingCell(eye, out int x0, out int z0);
        grid.WorldToContainingCell(target, out int x1, out int z1);
        if (!grid.InBounds(x0, z0) || !grid.InBounds(x1, z1)) return 1f;
        if (x0 == x1 && z0 == z1) return 1f;

        MapGrid.SupercoverLine(x0, z0, x1, z1, _losBuf);
        Vector3 delta = target - eye;
        float flatLenSq = delta.x * delta.x + delta.z * delta.z;
        float mult = 1f;

        for (int i = 1; i < _losBuf.Count; i++)
        {
            var c = _losBuf[i];
            if (!grid.InBounds(c.x, c.y)) continue;

            grid.GetEffectiveSightCover(c.x, c.y, out var mode, out float coverHeight);
            if (mode == MapGrid.SightCoverMode.None) continue;

            bool isTargetCell = c.x == x1 && c.y == z1;
            if (mode == MapGrid.SightCoverMode.Full)
            {
                // Поверхность клетки самой цели не глушит, но любое Full-укрытие на пути глушит крик полностью.
                if (!isTargetCell) return 0f;
                continue;
            }

            if (mode == MapGrid.SightCoverMode.MaxHeight)
            {
                Vector3 cellCenter = grid.CellCenterWorld(c.x, c.y);
                float t = isTargetCell
                    ? 1f
                    : Mathf.Clamp01(((cellCenter.x - eye.x) * delta.x + (cellCenter.z - eye.z) * delta.z)
                        / Mathf.Max(0.0001f, flatLenSq));
                float rayAboveGround = Mathf.Lerp(eye.y, target.y, t) - cellCenter.y;

                // Низкое укрытие режет силу; сильнее, если луч проходит ниже его высоты
                float cut = rayAboveGround <= coverHeight
                    ? maxHeightCoverMult
                    : Mathf.Lerp(maxHeightCoverMult, 1f, 0.45f);
                mult = Mathf.Max(maxHeightCoverFloor, mult * cut);
            }
        }

        return mult;
    }

    void CollectTargets(List<PlayerResources> dst)
    {
        dst.Clear();
        Transform selfRoot = transform.root;

        var reg = PlayerRegistry.Instance;
        if (reg != null && reg.Count > 0)
        {
            var players = reg.Players;
            for (int i = 0; i < players.Count; i++)
            {
                var tr = players[i];
                if (tr == null || tr.root == selfRoot) continue;
                var res = tr.GetComponent<PlayerResources>() ?? tr.GetComponentInParent<PlayerResources>();
                if (res != null && res.IsAlive && !dst.Contains(res))
                    dst.Add(res);
            }
            if (dst.Count > 0) return;
        }

        var all = FindObjectsOfType<PlayerResources>();
        for (int i = 0; i < all.Length; i++)
        {
            var res = all[i];
            if (res == null || res.transform.root == selfRoot || !res.IsAlive) continue;
            dst.Add(res);
        }
    }

    MapGrid ResolveGrid()
    {
        if (_cachedGrid != null && _cachedGrid.IsReady) return _cachedGrid;
        _cachedGrid = FindObjectOfType<MapGrid>();
        return _cachedGrid;
    }
}
