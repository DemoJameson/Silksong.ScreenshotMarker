using System.IO;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace Silksong.ScreenshotMarker;

public static class ScreenshotPreview {
    private const float Offset = 64f;
    private const float Margin = 12f;
    public const string PreviewSuffix = ".preview.png";
    public const int ThumbnailMaxWidth = 960;
    public const int ThumbnailMaxHeight = 540;
    private const string RootObjectName = "ScreenshotMarker_Preview";

    private static GameObject? rootObject;
    private static RectTransform? rootRect;
    private static RectTransform? panelRect;
    private static Image? previewImage;
    private static TextMeshProUGUI? placeholderText;

    private static Texture2D? texture;
    private static Sprite? sprite;
    private static string? currentPath;
    private static bool currentContentIsPlaceholder = true;

    public static void Show(string? filePath, Vector3 screenPosition) {
        if (!PluginConfig.Enabled.Value || ScreenshotDisplay.IsShowing) {
            Hide();
            return;
        }

        EnsureCreated();
        if (rootObject == null || rootRect == null || panelRect == null || previewImage == null || placeholderText == null) {
            return;
        }

        rootObject.SetActive(true);
        panelRect.gameObject.SetActive(true);

        if (currentPath != filePath || (filePath == null && !placeholderText.gameObject.activeSelf)) {
            SetContent(filePath);
            currentPath = filePath;
        }

        if (currentContentIsPlaceholder) {
            ShowPlaceholder();
        } else {
            previewImage.enabled = true;
            placeholderText.gameObject.SetActive(false);
            if (texture != null) {
                SetPanelSize(texture.width, texture.height);
            }
        }

        UpdatePosition(screenPosition);
    }

    public static void Hide() {
        if (rootObject != null) {
            rootObject.SetActive(false);
        }
    }

    public static void ClearCache() {
        Hide();
        ReleaseCachedContent();

        GameObject? previousRoot = rootObject;
        rootObject = null;
        rootRect = null;
        panelRect = null;
        previewImage = null;
        placeholderText = null;
        currentPath = null;
        currentContentIsPlaceholder = true;
        if (previousRoot != null) {
            UnityEngine.Object.Destroy(previousRoot);
        }

        DestroyStaleObjects(previousRoot);
    }

    private static void ReleaseCachedContent() {
        ClearContent();
        currentPath = null;
        currentContentIsPlaceholder = true;
    }

    internal static void ReleaseCachedContent(GameObject source) {
        if (rootObject != source) {
            return;
        }

        rootObject = null;
        rootRect = null;
        panelRect = null;
        previewImage = null;
        placeholderText = null;
        ReleaseCachedContent();
    }

    private static void DestroyStaleObjects(GameObject? excludedObject = null) {
        foreach (GameObject staleObject in Resources.FindObjectsOfTypeAll<GameObject>()) {
            if (!staleObject || staleObject == excludedObject || !staleObject.scene.IsValid() ||
                staleObject.name != RootObjectName) {
                continue;
            }

            if (!IsOwnPreviewRoot(staleObject)) {
                continue;
            }

            staleObject.SetActive(false);
            UnityEngine.Object.Destroy(staleObject);
        }
    }

    private static bool IsOwnPreviewRoot(GameObject candidate) {
        if (candidate.name != RootObjectName) {
            return false;
        }

        foreach (MonoBehaviour behaviour in candidate.GetComponents<MonoBehaviour>()) {
            if (behaviour && behaviour.GetType().FullName == "Silksong.ScreenshotMarker.ScreenshotPreviewLifetime") {
                return true;
            }
        }

        Transform panel = candidate.transform.Find("ScreenshotMarker_PreviewPanel");
        return panel != null && panel.Find("ScreenshotMarker_PreviewImage") != null;
    }

    private static float PreviewScale => Mathf.Clamp(PluginConfig.PreviewScale.Value, 0f, 0.5f);
    private static float PreviewWidth => GetCanvasWidth() * PreviewScale;
    private static float PreviewHeight => GetCanvasHeight() * PreviewScale;

    private static float GetCanvasWidth() {
        float width = rootRect != null ? rootRect.rect.width : 0f;
        return width > 0f ? width : Mathf.Max(1f, Screen.width);
    }

    private static float GetCanvasHeight() {
        float height = rootRect != null ? rootRect.rect.height : 0f;
        return height > 0f ? height : Mathf.Max(1f, Screen.height);
    }

    private static void EnsureCreated() {
        if (rootObject != null) {
            return;
        }

        currentPath = null;
        DestroyStaleObjects();
        rootObject = new GameObject(RootObjectName, typeof(RectTransform));
        rootObject.AddComponent<ScreenshotPreviewLifetime>();
        Canvas canvas = rootObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 9998;

        CanvasScaler scaler = rootObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(Screen.width, Screen.height);
        scaler.matchWidthOrHeight = 0.5f;

        rootRect = rootObject.GetComponent<RectTransform>();
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        GameObject panel = new GameObject("ScreenshotMarker_PreviewPanel", typeof(RectTransform));
        panel.transform.SetParent(rootObject.transform, false);
        panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = Vector2.zero;
        panelRect.sizeDelta = new Vector2(PreviewWidth, PreviewHeight);

        Image background = panel.AddComponent<Image>();
        background.color = new Color(0f, 0f, 0f, 0.9f);
        background.raycastTarget = false;

        GameObject imageObject = new GameObject("ScreenshotMarker_PreviewImage", typeof(RectTransform));
        imageObject.transform.SetParent(panel.transform, false);
        RectTransform imageRect = imageObject.GetComponent<RectTransform>();
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = new Vector2(2f, 2f);
        imageRect.offsetMax = new Vector2(-2f, -2f);
        previewImage = imageObject.AddComponent<Image>();
        previewImage.preserveAspect = true;
        previewImage.raycastTarget = false;
        previewImage.enabled = false;

        GameObject textObject = new GameObject("ScreenshotMarker_PreviewMissing", typeof(RectTransform));
        textObject.transform.SetParent(panel.transform, false);
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        placeholderText = textObject.AddComponent<TextMeshProUGUI>();
        placeholderText.font = TMP_Settings.defaultFontAsset;
        placeholderText.fontSize = 18f;
        placeholderText.alignment = TextAlignmentOptions.Center;
        placeholderText.color = Color.white;
        placeholderText.text = "Image missing";
        placeholderText.raycastTarget = false;
        placeholderText.gameObject.SetActive(false);

        panel.SetActive(false);
        rootObject.SetActive(false);
    }

    private static void SetContent(string? filePath) {
        ClearContent();
        currentContentIsPlaceholder = true;

        Texture2D? loadedTexture = null;
        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath)) {
            loadedTexture = LoadTexture(GetPreviewFilePath(filePath));
            if (loadedTexture == null) {
                loadedTexture = LoadTexture(filePath);
            }
        }

        if (loadedTexture == null) {
            ShowPlaceholder();
            return;
        }

        texture = loadedTexture;
        sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        previewImage!.sprite = sprite;
        previewImage.enabled = true;
        placeholderText!.gameObject.SetActive(false);
        currentContentIsPlaceholder = false;
        SetPanelSize(texture.width, texture.height);
    }

    private static Texture2D? LoadTexture(string filePath) {
        if (!File.Exists(filePath)) {
            return null;
        }

        try {
            byte[] bytes = File.ReadAllBytes(filePath);
            Texture2D loadedTexture = new Texture2D(2, 2);
            if (loadedTexture.LoadImage(bytes)) {
                return loadedTexture;
            }

            UnityEngine.Object.Destroy(loadedTexture);
        } catch {
        }

        return null;
    }
    public static string GetPreviewFilePath(string filePath) => filePath + PreviewSuffix;
    private static void SetPanelSize(int imageWidth, int imageHeight) {
        if (panelRect == null || imageWidth <= 0 || imageHeight <= 0) {
            return;
        }

        float aspect = (float)imageWidth / imageHeight;
        float maxWidth = PreviewWidth;
        float maxHeight = PreviewHeight;
        if (maxWidth <= 0f || maxHeight <= 0f) {
            panelRect.sizeDelta = Vector2.zero;
        } else if (maxWidth / maxHeight > aspect) {
            panelRect.sizeDelta = new Vector2(maxHeight * aspect, maxHeight);
        } else {
            panelRect.sizeDelta = new Vector2(maxWidth, maxWidth / aspect);
        }
    }

    private static void ShowPlaceholder() {
        currentContentIsPlaceholder = true;
        if (previewImage != null) {
            previewImage.sprite = null;
            previewImage.enabled = false;
        }

        if (placeholderText != null) {
            placeholderText.gameObject.SetActive(true);
        }

        if (panelRect != null) {
            panelRect.sizeDelta = new Vector2(PreviewWidth, PreviewHeight);
        }
    }

    private static void UpdatePosition(Vector3 screenPosition) {
        if (rootRect == null || panelRect == null) {
            return;
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRect, screenPosition, null, out Vector2 localPoint)) {
            return;
        }

        Rect rect = rootRect.rect;
        Vector2 size = panelRect.sizeDelta;
        float x = localPoint.x + Offset;
        float y = localPoint.y + Offset;

        if (x + size.x > rect.xMax - Margin) {
            x = localPoint.x - size.x - Offset;
        }

        if (y + size.y > rect.yMax - Margin) {
            y = localPoint.y - size.y - Offset;
        }

        float minX = rect.xMin + Margin;
        float maxX = Mathf.Max(minX, rect.xMax - Margin - size.x);
        float minY = rect.yMin + Margin;
        float maxY = Mathf.Max(minY, rect.yMax - Margin - size.y);
        x = Mathf.Clamp(x, minX, maxX);
        y = Mathf.Clamp(y, minY, maxY);
        panelRect.anchoredPosition = new Vector2(x, y);
    }

    private static void ClearContent() {
        currentContentIsPlaceholder = true;
        if (previewImage != null) {
            previewImage.sprite = null;
            previewImage.enabled = false;
        }

        if (placeholderText != null) {
            placeholderText.gameObject.SetActive(false);
        }

        if (sprite != null) {
            UnityEngine.Object.Destroy(sprite);
            sprite = null;
        }

        if (texture != null) {
            UnityEngine.Object.Destroy(texture);
            texture = null;
        }
    }
}

public class ScreenshotPreviewLifetime : MonoBehaviour {
    private void OnDestroy() {
        ScreenshotPreview.ReleaseCachedContent(gameObject);
    }
}
