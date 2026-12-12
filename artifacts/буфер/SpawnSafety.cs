using UnityEngine;

/// <summary>
/// Проверка свободного места для спавна (Акер, Скамиус, волки): не в стволе дерева и не в коллайдере.
///  1) MapGrid (если на сцене есть готовая сетка): клетки со стволом (OccupancyFlags.TreeTrunk) в радиусе тела — занято.
///  2) Физика: Physics.OverlapCapsule по слоям Trees + Default от земли (+0.3 м) до макушки.
///     Триггеры, TerrainCollider, CharacterController, свои коллайдеры и огромные плоские коллайдеры земли игнорируются.
/// Поиск — кольцами вокруг желаемой точки (шаг ringStep, до maxSearch м), берётся ближайшая свободная.
/// Жёсткий лимит MaxChecks проверок; ничего не нашли — возвращается исходная точка (спавн никогда не ломается).
/// Высота: исходный подъём над землёй (например «+1.5 м, упадёт сам») сохраняется для новой точки.
/// </summary>
public static class SpawnSafety
{
    public const int MaxChecks = 96;
    const float StepClearance = 0.3f;      // нижняя сфера капсулы над землёй (кочки, бордюры не мешают)
    const float GroundRayUp = 6f;
    const float GroundRayDown = 14f;
    const float MaxStepUp = 2.5f;          // земля для соседней точки — не выше исходной на это (кроны отсекаются)
    const float HugeColliderXZ = 30f;      // такие коллайдеры — земля/пол, не препятствие

    static readonly Collider[] _hits = new Collider[32];
    static readonly RaycastHit[] _rays = new RaycastHit[24];
    static MapGrid _grid;
    static float _nextGridLookup;
    static int _treesLayer = -2;

    /// <summary>Сколько проверок сделал последний поиск и был ли найден свободный пятак.</summary>
    public static int LastChecks { get; private set; }
    public static bool LastFound { get; private set; }

    /// <summary>Trees + Default. Если слоёв нет — все слои (Terrain всё равно отсекается).</summary>
    public static int DefaultObstacleMask
    {
        get
        {
            int m = LayerMask.GetMask("Trees", "Default");
            return m != 0 ? m : ~0;
        }
    }

    static int TreesLayer
    {
        get
        {
            if (_treesLayer == -2) _treesLayer = LayerMask.NameToLayer("Trees");
            return _treesLayer;
        }
    }

    // ============ Тело ============

    /// <summary>Радиус, рост и расстояние от пивота до подошвы по CharacterController (или капсуле) тела.</summary>
    public static void BodyOf(GameObject body, out float radius, out float height, out float pivotToFeet)
    {
        radius = 0.45f;
        height = 1.8f;
        pivotToFeet = 0f;
        if (body == null) return;
        CharacterController cc = null;
        try { cc = body.GetComponent<CharacterController>(); }
        catch (System.Exception) { return; } // уничтоженный префаб
        if (cc != null)
        {
            Vector3 s = body.transform.localScale;
            float sxz = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
            radius = Mathf.Max(0.15f, cc.radius * sxz);
            height = Mathf.Max(radius * 2f, cc.height * Mathf.Abs(s.y));
            pivotToFeet = -(cc.center.y * s.y - height * 0.5f);
            return;
        }
        CapsuleCollider cap = body.GetComponent<CapsuleCollider>();
        if (cap != null)
        {
            Vector3 s = body.transform.localScale;
            radius = Mathf.Max(0.15f, cap.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));
            height = Mathf.Max(radius * 2f, cap.height * Mathf.Abs(s.y));
            pivotToFeet = -(cap.center.y * s.y - height * 0.5f);
        }
    }

    // ============ Публичное API ============

    /// <summary>Свободна ли точка пивота pivot для тела body (префаб или экземпляр).</summary>
    public static bool IsClearFor(GameObject body, Vector3 pivot, Transform ignoreRoot = null)
    {
        BodyOf(body, out float r, out float h, out float pf);
        Vector3 feet = pivot - Vector3.up * pf;
        float baseY = GroundY(feet, feet.y, ignoreRoot, out bool ok);
        if (ok) feet.y = Mathf.Max(feet.y, baseY);
        return IsSpotClear(feet, r, h, ignoreRoot, DefaultObstacleMask);
    }

    /// <summary>Ближайшая к pivot свободная точка пивота для тела body. Не нашли — pivot.</summary>
    public static Vector3 ClearPosFor(GameObject body, Vector3 pivot, float maxSearch = 8f,
                                      Transform ignoreRoot = null, float ringStep = 1f)
    {
        BodyOf(body, out float r, out float h, out float pf);
        return FindClearSpot(pivot, pf, r, h, ignoreRoot, maxSearch, ringStep, 0);
    }

    /// <summary>
    /// Ближайшая свободная точка пивота. pivotToFeet — сколько от пивота до подошвы (1 для капсулы 2 м с центром в пивоте).
    /// </summary>
    public static Vector3 FindClearSpot(Vector3 pivot, float pivotToFeet, float radius, float height,
                                        Transform ignoreRoot, float maxSearch, float ringStep, int obstacleMask)
    {
        int mask = obstacleMask != 0 ? obstacleMask : DefaultObstacleMask;
        radius = Mathf.Max(0.15f, radius);
        height = Mathf.Max(radius * 2f, height);
        ringStep = Mathf.Max(0.5f, ringStep);
        maxSearch = Mathf.Clamp(maxSearch, 0f, 40f);

        Vector3 feet = pivot - Vector3.up * pivotToFeet;
        float g0 = GroundY(feet, feet.y, ignoreRoot, out bool g0ok);
        float lift = g0ok ? Mathf.Clamp(feet.y - g0, -3f, 3f) : 0f;
        Vector3 check = feet;
        if (g0ok) check.y = g0;

        int checks = 1;
        if (IsSpotClear(check, radius, height, ignoreRoot, mask))
        {
            LastChecks = checks;
            LastFound = true;
            return pivot;
        }

        float refY = g0ok ? g0 : feet.y;
        // поворот колец от позиции: разные точки — разный старт, но детерминированно
        float phase = Mathf.Repeat(feet.x * 12.9898f + feet.z * 78.233f, 360f);
        for (float rr = ringStep; rr <= maxSearch + 0.001f && checks < MaxChecks; rr += ringStep)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * rr / ringStep), 6, 24);
            float stepDeg = 360f / n;
            for (int k = 0; k < n && checks < MaxChecks; k++)
            {
                float a = (phase + k * stepDeg) * Mathf.Deg2Rad;
                Vector3 c = new Vector3(feet.x + Mathf.Cos(a) * rr, refY, feet.z + Mathf.Sin(a) * rr);
                float gy = GroundY(c, refY, ignoreRoot, out bool ok);
                if (ok) c.y = gy;
                checks++;
                if (!IsSpotClear(c, radius, height, ignoreRoot, mask)) continue;

                LastChecks = checks;
                LastFound = true;
                return new Vector3(c.x, c.y + lift + pivotToFeet, c.z);
            }
        }

        LastChecks = checks;
        LastFound = false;
        return pivot; // запасной вариант: как было
    }

    /// <summary>Капсула тела стоит на feet (подошва на земле) и ни во что не упирается.</summary>
    public static bool IsSpotClear(Vector3 feet, float radius, float height, Transform ignoreRoot, int obstacleMask)
    {
        if (GridBlocked(feet, radius)) return false;

        float r = Mathf.Max(0.1f, radius);
        Vector3 p0 = feet + Vector3.up * (r + StepClearance);
        Vector3 p1 = feet + Vector3.up * Mathf.Max(r + StepClearance, height - r);
        int n = Physics.OverlapCapsuleNonAlloc(p0, p1, r, _hits, obstacleMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = _hits[i];
            _hits[i] = null;
            if (c == null || IsIgnored(c, ignoreRoot)) continue;
            Bounds b = c.bounds;
            if (b.max.y < feet.y + StepClearance + 0.05f) continue;          // ниже колена — кочка/бордюр
            if (b.size.x > HugeColliderXZ && b.size.z > HugeColliderXZ && c.gameObject.layer != TreesLayer)
                continue;                                                     // кусок земли / пол
            for (int j = i + 1; j < n; j++) _hits[j] = null;
            return false;
        }
        return true;
    }

    // ============ Внутреннее ============

    static bool IsIgnored(Collider c, Transform ignoreRoot)
    {
        if (c is TerrainCollider || c is CharacterController) return true;
        if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) return true;
        return false;
    }

    static MapGrid Grid()
    {
        if (_grid != null && _grid.IsReady) return _grid;
        if (Time.unscaledTime < _nextGridLookup) return null;
        _nextGridLookup = Time.unscaledTime + 1f;
        _grid = null;
        MapGrid[] all = Object.FindObjectsOfType<MapGrid>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].IsReady) { _grid = all[i]; break; }
        }
        return _grid;
    }

    static bool GridBlocked(Vector3 feet, float radius)
    {
        MapGrid g = Grid();
        if (g == null) return false;
        float ts = Mathf.Max(0.1f, g.TileSize);
        g.WorldToContainingCell(feet, out int cx, out int cz);
        if (cx < 0 && cz < 0) return false;
        int rc = Mathf.Clamp(Mathf.CeilToInt(radius / ts), 0, 3);
        for (int dx = -rc; dx <= rc; dx++)
            for (int dz = -rc; dz <= rc; dz++)
                if (g.HasFlag(cx + dx, cz + dz, MapGrid.OccupancyFlags.TreeTrunk)) return true;
        return false;
    }

    /// <summary>Земля под xz: самое высокое попадание не выше refY + MaxStepUp, без крон (Trees) и своих коллайдеров.</summary>
    static float GroundY(Vector3 at, float refY, Transform ignoreRoot, out bool ok)
    {
        ok = false;
        Vector3 from = new Vector3(at.x, refY + GroundRayUp, at.z);
        int n = Physics.RaycastNonAlloc(from, Vector3.down, _rays, GroundRayUp + GroundRayDown, ~0,
                                        QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        float top = refY + MaxStepUp;
        int trees = TreesLayer;
        for (int i = 0; i < n; i++)
        {
            Collider c = _rays[i].collider;
            if (c == null) continue;
            if (c is CharacterController) continue;
            if (trees >= 0 && c.gameObject.layer == trees) continue;
            if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            float y = _rays[i].point.y;
            if (y > top) continue;
            if (y > best) { best = y; ok = true; }
        }
        return ok ? best : refY;
    }
}
