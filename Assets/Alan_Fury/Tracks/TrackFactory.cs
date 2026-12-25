using UnityEngine;

/// <summary>
/// Фабрика runtime-меток маршрута: TrackMark + простой меш + sphere trigger.
/// Префаб не обязателен — визуал создаётся на лету.
/// </summary>
public static class TrackFactory
{
    static Transform _root;

    /// <summary>Забыть корень (смена сцены): при следующем спавне найдётся / создастся заново.</summary>
    public static void ResetRoot()
    {
        _root = null;
    }

    public static Transform Root
    {
        get
        {
            if (_root != null) return _root;
            var go = GameObject.Find("ScentTracks");
            if (go == null)
                go = new GameObject("ScentTracks");
            _root = go.transform;
            return _root;
        }
    }

    /// <summary>
    /// Создаёт видимую метку в мире и регистрирует в TrackRegistry.
    /// В цепочку существа её добавляет вызывающий (TrailSpawner → TrackRegistry.Append).
    /// </summary>
    public static TrackMark Spawn(TrackPoint point, Transform parent = null)
    {
        if (point == null) return null;

        var go = new GameObject($"TrackMark_{point.source}_{point.interaction}");
        go.transform.position = point.worldPos;
        if (point.facing.sqrMagnitude > 0.0001f)
        {
            Vector3 f = point.facing;
            f.y = 0f;
            if (f.sqrMagnitude > 0.0001f)
                go.transform.rotation = Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        go.transform.SetParent(parent != null ? parent : Root, true);
        go.layer = 0; // Default — всегда видима

        // Визуал: мягкое пятно на земле (квад с радиальным градиентом), цвет по источнику
        var mesh = GameObject.CreatePrimitive(PrimitiveType.Quad);
        mesh.name = "Visual";
        mesh.transform.SetParent(go.transform, false);
        mesh.transform.localPosition = new Vector3(0f, 0.06f, 0f);
        mesh.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        mesh.transform.localScale = new Vector3(0.95f, 0.95f, 1f);
        Object.Destroy(mesh.GetComponent<Collider>());

        var rend = mesh.GetComponent<Renderer>();

        // Лёгкий «эффект»: дочерний куб-ветка / клок
        var accent = GameObject.CreatePrimitive(PrimitiveType.Cube);
        accent.name = "Accent";
        accent.transform.SetParent(go.transform, false);
        accent.transform.localPosition = new Vector3(0.12f, 0.12f, 0f);
        accent.transform.localRotation = Quaternion.Euler(20f, 35f, 10f);
        accent.transform.localScale = AccentScale(point.interaction);
        Object.Destroy(accent.GetComponent<Collider>());
        var ar = accent.GetComponent<Renderer>();

        var mark = go.AddComponent<TrackMark>();
        var gc = ColorFor(point.source, point.interaction);
        gc.a = 0.75f;
        var ac = AccentColor(point.interaction);
        ac.a = 0.7f;
        mark.AddSoft(rend, gc, TrackSoft.Radial);
        mark.AddSoft(ar, ac);
        mark.Init(point);
        TrackChainVisual.EnsureInstance();
        return mark;
    }

    static Color ColorFor(TrackKind.Source source, TrackKind.Interaction interaction)
    {
        switch (source)
        {
            case TrackKind.Source.Player:
                return new Color(0.55f, 0.42f, 0.28f, 1f);
            case TrackKind.Source.Wolf:
                return new Color(0.45f, 0.45f, 0.5f, 1f);
            case TrackKind.Source.Deer:
                return new Color(0.5f, 0.55f, 0.3f, 1f);
            default:
                return new Color(0.4f, 0.4f, 0.35f, 1f);
        }
    }

    static Vector3 AccentScale(TrackKind.Interaction i)
    {
        switch (i)
        {
            case TrackKind.Interaction.Break: return new Vector3(0.35f, 0.06f, 0.08f);
            case TrackKind.Interaction.Drop: return new Vector3(0.12f, 0.08f, 0.12f);
            default: return new Vector3(0.2f, 0.03f, 0.14f);
        }
    }

    static Color AccentColor(TrackKind.Interaction i)
    {
        switch (i)
        {
            case TrackKind.Interaction.Break: return new Color(0.35f, 0.22f, 0.1f);
            case TrackKind.Interaction.Drop: return new Color(0.75f, 0.72f, 0.65f);
            default: return new Color(0.3f, 0.45f, 0.2f);
        }
    }
}
