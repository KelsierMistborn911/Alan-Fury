using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Простые субтитры по центру внизу.
/// Показывает строки на несколько секунд.
/// </summary>
public class SubtitleSystem : MonoBehaviour
{
    public static SubtitleSystem Instance { get; private set; }

    [Header("Вид")]
    public float showSeconds = 3.2f;
    public int fontSize = 22;
    public Color textColor = new Color(0.95f, 0.92f, 0.85f, 1f);
    public Color outlineColor = new Color(0.1f, 0.08f, 0.05f, 0.9f);

    Text _text;
    Coroutine _hide;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        BuildUI();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void BuildUI()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 80;

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        gameObject.AddComponent<GraphicRaycaster>();

        var go = new GameObject("SubtitleText");
        go.transform.SetParent(transform, false);
        _text = go.AddComponent<Text>();
        _text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_text.font == null) _text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        _text.fontSize = fontSize;
        _text.color = textColor;
        _text.alignment = TextAnchor.MiddleCenter;
        _text.horizontalOverflow = HorizontalWrapMode.Wrap;
        _text.verticalOverflow = VerticalWrapMode.Overflow;
        _text.raycastTarget = false;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = outlineColor;
        outline.effectDistance = new Vector2(1.2f, -1.2f);

        var rt = _text.rectTransform;
        rt.anchorMin = new Vector2(0.15f, 0.08f);
        rt.anchorMax = new Vector2(0.85f, 0.18f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        _text.text = "";
        _text.gameObject.SetActive(false);
    }

    public static void Show(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        if (Instance == null)
        {
            var go = new GameObject("SubtitleSystem");
            go.AddComponent<SubtitleSystem>();
        }
        if (Instance != null)
            Instance.ShowInternal(line);
    }

    void ShowInternal(string line)
    {
        if (_text == null) return;
        _text.text = line;
        _text.gameObject.SetActive(true);
        if (_hide != null) StopCoroutine(_hide);
        _hide = StartCoroutine(HideAfter(showSeconds));
    }

    IEnumerator HideAfter(float sec)
    {
        yield return new WaitForSeconds(sec);
        if (_text != null) _text.gameObject.SetActive(false);
        _hide = null;
    }
}
