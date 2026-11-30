using UnityEngine;

/// <summary>
/// Фабрика runtime-меток маршрута: TrackMark + простой меш + sphere trigger.
/// Префаб не обязателен — визуал создаётся на лету.
/// </summary>
public static class TrackFactory
{
    static Transform _root;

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

        // Визуал: приплюснутый цилиндр (метка на земле), цвет по источнику
        var mesh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        mesh.name = "Visual";
        mesh.transform.SetParent(go.transform, false);
        mesh.transform.localPosition = new Vector3(0f, 0.05f, 0f);
        mesh.transform.localScale = new Vector3(0.55f, 0.04f, 0.55f);
        Object.Destroy(mesh.GetComponent<Collider>());

        var rend = mesh.GetComponent<Renderer>();
        if (rend != null)
            rend.material = MakeMat(ColorFor(point.source, point.interaction));

        // Лёгкий «эффект»: дочерний куб-ветка / клок
        var accent = GameObject.CreatePrimitive(PrimitiveType.Cube);
        accent.name = "Accent";
        accent.transform.SetParent(go.transform, false);
        accent.transform.localPosition = new Vector3(0.12f, 0.12f, 0f);
        accent.transform.localRotation = Quaternion.Euler(20f, 35f, 10f);
        accent.transform.localScale = AccentScale(point.interaction);
        Object.Destroy(accent.GetComponent<Collider>());
        var ar = accent.GetComponent<Renderer>();
        if (ar != null)
            ar.material = MakeMat(AccentColor(point.interaction));

        var mark = go.AddComponent<TrackMark>();
        mark.Init(point);
        return mark;
    }


    static Material MakeMat(Color color)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Standard");
        var mat = new Material(sh);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        mat.color = color;
        return mat;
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
