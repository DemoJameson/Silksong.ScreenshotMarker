using BepInEx;
using GlobalEnums;
using Newtonsoft.Json;
using Silksong.ScreenshotMarker.Extensions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using Image = UnityEngine.UI.Image;
using Random = UnityEngine.Random;

namespace Silksong.ScreenshotMarker;

public partial class MarkerManager : PluginComponent {
    private static List<MarkerData> markerDataList = [];
    private static List<GameObject> spawnedMapMarkers = [];
    private static readonly Dictionary<GameObject, MarkerData> markerDataByObject = [];
    private static Sprite sprite;
    private static string markerNamePrefix = "ScreenshotMarker_";
    private static MapMarkerMenu.MarkerTypes ScreenshotMarkerType = (MapMarkerMenu.MarkerTypes)9527;
    private static AudioSource placeAudioSource = null!;
    private static readonly HashSet<int> previewMigrationStarted = [];
    private static int currentSaveSlot => GameManager._instance.profileID;

    private void Awake() {
        var bytes = GetEmbeddedResourceBytes("ScreenshotMarker.png");
        Texture2D tex = new Texture2D(2, 2);
        tex.LoadImage(bytes);
        sprite = Sprite.Create(tex, new Rect(0, 0, 73, 73), Vector2.one / 2f);

        if (GameManager._instance && currentSaveSlot > 0) {
            LoadMarkers(currentSaveSlot);
        }
    }

    private void OnDestroy() {
        foreach (var marker in spawnedMapMarkers) {
            Destroy(marker);
        }

        markerDataByObject.Clear();
        Destroy(sprite);
        Destroy(placeAudioSource);
    }

    private void LateUpdate() {
        UpdateMapPreview();
        if (!PluginConfig.Enabled.Value) {
            return;
        }

        if (!HeroController._instance || HeroController._instance.IsInputBlocked()) {
            return;
        }

        if (GameManager._instance) {
            if (GameManager._instance.GameState != GameState.PLAYING) {
                return;
            }

            if (GameManager._instance.IsMemoryScene() &&
                GameManager._instance.GetCurrentMapZoneEnum() != MapZone.CLOVER) {
                return;
            }
        }

        HeroActions actions = InputHandler.Instance.inputActions;
        if (PluginConfig.ScreenshotKey.IsDown() || actions.QuickMap.WasPressed && actions.DreamNail.IsPressed) {
            if (currentSaveSlot > 0) {
                StartCoroutine(CreateScreenshotMarker());

                if (PluginConfig.FlashEffect.Value) {
                    StartCoroutine(CreateFlashEffect());
                }
            }
        }
    }

    private static string GetScreenshotPath(int saveSlot) =>
        Path.Combine(Paths.ConfigPath, "ScreenshotMarker", "Save_" + saveSlot);

    private static string GetScreenshotFilePath(int saveSlot, string fileName) =>
        Path.Combine(GetScreenshotPath(saveSlot), fileName);

    private static string GetMarkerDataPath(int saveSlot) =>
        Path.Combine(GetScreenshotPath(saveSlot), "marker_data.json");

    private static IEnumerator CreateScreenshotMarker() {
        yield return new WaitForEndOfFrame();

        int saveSlot = currentSaveSlot;

        var gameManager = GameManager._instance;
        var gameMap = gameManager.gameMap;
        gameMap.UpdateCurrentScene();
        string? sceneGroup = GetCurrentSceneGroupName(gameMap);
        var currentPosition = gameMap.GetMapPosition(HeroController._instance.transform.position, gameMap.currentScene,
            gameMap.currentSceneObj, gameMap.currentScenePos, gameMap.currentSceneSize);

        // 移除附近的截图标记
        foreach (var data in markerDataList.ToList()) {
            if (IsMarkerVisibleOnMap(data, sceneGroup) &&
                Vector2.Distance(data.Position, currentPosition) < 0.1f) {
                RemoveMarkerData(data);
            }
        }

        string fileName = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png";
        string filePath = GetScreenshotFilePath(saveSlot, fileName);

        var markerData = new MarkerData {
            Name = gameMap.currentScene ? gameMap.currentScene.Name : gameManager.sceneName,
            Time = DateTime.Now,
            FileName = fileName,
            Position = currentPosition,
            SceneGroup = sceneGroup
        };

        Directory.CreateDirectory(GetScreenshotPath(saveSlot));
        TakeScreenshot(filePath);

        markerDataList.Add(markerData);
        SaveMakers(saveSlot);

        var markerMenu = gameMap.mapManager.mapMarkerMenu;
        VibrationManager.PlayVibrationClipOneShot(markerMenu.placementVibration);
        if (!placeAudioSource) {
            placeAudioSource = new GameObject("ScreenshotMarker_PlaceAudioSource").AddComponent<AudioSource>();
            placeAudioSource.clip = markerMenu.placeClip;
            placeAudioSource.playOnAwake = false;

            AudioSource menuAudioSource = markerMenu.audioSource;
            if (menuAudioSource) {
                placeAudioSource.outputAudioMixerGroup = menuAudioSource.outputAudioMixerGroup;
                placeAudioSource.volume = menuAudioSource.volume;
                placeAudioSource.mute = menuAudioSource.mute;
                placeAudioSource.ignoreListenerVolume = menuAudioSource.ignoreListenerVolume;
                placeAudioSource.ignoreListenerPause = menuAudioSource.ignoreListenerPause;
                placeAudioSource.spatialBlend = menuAudioSource.spatialBlend;
            }
        }

        placeAudioSource.Play();
    }

    private static GameObject CreateMarker(GameMap gameMap, MarkerData markerData, int index) {
        GameObject newObject = Instantiate(gameMap.mapMarkerTemplates[0], gameMap.markerParent);
        newObject.name = $"{markerNamePrefix}{index}";

        var renderer = newObject.GetComponentInChildren<SpriteRenderer>();
        renderer.sprite = sprite;
        MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
        materialPropertyBlock.SetFloat(Shader.PropertyToID("_TimeOffset"), Random.Range(0f, 10f));
        renderer.SetPropertyBlock(materialPropertyBlock);

        var invMarker = newObject.GetComponentInChildren<InvMarker>();
        invMarker.Colour = ScreenshotMarkerType;
        invMarker.Index = index;
        markerDataByObject[invMarker.gameObject] = markerData;

        spawnedMapMarkers.Add(newObject);
        return newObject;
    }

    private static void SaveMakers(int saveSlot) {
        File.WriteAllText(GetMarkerDataPath(saveSlot), JsonConvert.SerializeObject(markerDataList));
    }

    private static void RemoveMarkerData(MarkerData markerData) {
        if (markerDataList.Remove(markerData)) {
            string screenshotPath = GetScreenshotFilePath(currentSaveSlot, markerData.FileName);
            File.Delete(screenshotPath);
            File.Delete(ScreenshotPreview.GetPreviewFilePath(screenshotPath));
            SaveMakers(currentSaveSlot);
        }
    }

    private static void TakeScreenshot(string filePath) {
        int screenWidth = Screen.width;
        int screenHeight = Screen.height;

        float aspectRatio = (float)screenWidth / screenHeight;
        int targetHeight = Mathf.Min(screenHeight, 1080);
        int targetWidth = Mathf.RoundToInt(aspectRatio * targetHeight);

        var camera = Camera.main;

        var origTargetTexture = camera.targetTexture;
        var origActive = RenderTexture.active;

        RenderTexture rt = new RenderTexture(targetWidth, targetHeight, 24,
            RenoDxOrLumaEnabled ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default);
        camera.targetTexture = rt;
        camera.Render();

        RenderTexture.active = rt;
        Texture2D screenshot = new Texture2D(targetWidth, targetHeight,
            RenoDxOrLumaEnabled ? TextureFormat.RGBAHalf : TextureFormat.RGB24, false);
        screenshot.ReadPixels(new Rect(0, 0, targetWidth, targetHeight), 0, 0);

        if (RenoDxOrLumaEnabled) {
            Color[] pixels = screenshot.GetPixels();
            for (int i = 0; i < pixels.Length; i++) {
                pixels[i].a = 1f;
            }

            screenshot.SetPixels(pixels);
        }

        screenshot.Apply();

        File.WriteAllBytes(filePath, EncodePng(screenshot));

        try {
            SavePreviewThumbnail(filePath, screenshot);
        } catch {
        }

        camera.targetTexture = origTargetTexture;
        RenderTexture.active = origActive;
        Destroy(rt);
        Destroy(screenshot);
    }

    private static void StartPreviewThumbnailMigration(int saveSlot) {
        if (!Plugin.Instance || !previewMigrationStarted.Add(saveSlot)) {
            return;
        }

        Plugin.Instance.StartCoroutine(EnsurePreviewThumbnails(saveSlot));
    }

    private static IEnumerator EnsurePreviewThumbnails(int saveSlot) {
        foreach (MarkerData markerData in markerDataList.ToList()) {
            string filePath = GetScreenshotFilePath(saveSlot, markerData.FileName);
            if (!File.Exists(filePath)) {
                continue;
            }

            bool isExr = Path.GetExtension(filePath).Equals(".exr", StringComparison.OrdinalIgnoreCase);
            string previewPath = ScreenshotPreview.GetPreviewFilePath(filePath);
            if (!isExr && File.Exists(previewPath)) {
                continue;
            }

            Texture2D? source = null;
            try {
                byte[] bytes = File.ReadAllBytes(filePath);
                source = new Texture2D(2, 2);
                if (!source.LoadImage(bytes)) {
                    continue;
                }

                if (isExr) {
                    string pngPath = Path.ChangeExtension(filePath, ".png");
                    string oldFileName = markerData.FileName;
                    string oldPreviewPath = ScreenshotPreview.GetPreviewFilePath(filePath);
                    File.WriteAllBytes(pngPath, EncodePng(source));
                    markerData.FileName = Path.GetFileName(pngPath);
                    try {
                        SaveMakers(saveSlot);
                    } catch {
                        markerData.FileName = oldFileName;
                        File.Delete(pngPath);
                        throw;
                    }

                    File.Delete(oldPreviewPath);
                    File.Delete(filePath);
                    filePath = pngPath;
                    previewPath = ScreenshotPreview.GetPreviewFilePath(filePath);
                }

                if (!File.Exists(previewPath)) {
                    SavePreviewThumbnail(filePath, source);
                }
            } catch {
            } finally {
                if (source) {
                    Destroy(source);
                }
            }

            yield return null;
        }
    }
    private static byte[] EncodePng(Texture2D source) {
        Texture2D pngTexture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try {
            pngTexture.SetPixels(source.GetPixels());
            pngTexture.Apply();
            return pngTexture.EncodeToPNG();
        } finally {
            Destroy(pngTexture);
        }
    }

    private static void SavePreviewThumbnail(string filePath, Texture2D source) {
        float scale = Mathf.Min(
            (float)ScreenshotPreview.ThumbnailMaxWidth / source.width,
            (float)ScreenshotPreview.ThumbnailMaxHeight / source.height);
        int width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
        Color[] sourcePixels = source.GetPixels();
        Color[] thumbnailPixels = new Color[width * height];
        for (int y = 0; y < height; y++) {
            int sourceY = y * source.height / height;
            for (int x = 0; x < width; x++) {
                int sourceX = x * source.width / width;
                thumbnailPixels[y * width + x] = sourcePixels[sourceY * source.width + sourceX];
            }
        }

        Texture2D thumbnail = new Texture2D(width, height, TextureFormat.RGBA32, false);
        try {
            thumbnail.SetPixels(thumbnailPixels);
            thumbnail.Apply();
            File.WriteAllBytes(ScreenshotPreview.GetPreviewFilePath(filePath), thumbnail.EncodeToPNG());
        } finally {
            Destroy(thumbnail);
        }
    }
    private static IEnumerator CreateFlashEffect() {
        GameObject flashObject = new GameObject("ScreenshotMarker_Flash");
        Canvas canvas = flashObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 9999;

        CanvasScaler scaler = flashObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(Screen.width, Screen.height);

        Image flashImage = flashObject.AddComponent<Image>();
        float defaultAlpha = 0.25f;
        flashImage.color = new Color(1f, 1f, 1f, defaultAlpha);

        float duration = 0.3f;
        float elapsed = 0f;
        while (elapsed < duration) {
            elapsed += Time.deltaTime;
            float alpha = Mathf.Lerp(defaultAlpha, 0f, elapsed / duration);
            flashImage.color = new Color(1f, 1f, 1f, alpha);
            yield return null;
        }

        Destroy(flashObject);
    }

    private static byte[] GetEmbeddedResourceBytes(string resourceName) {
        var assembly = Assembly.GetExecutingAssembly();
        string fullResourceName = $"Silksong.ScreenshotMarker.{resourceName}";
        using var stream = assembly.GetManifestResourceStream(fullResourceName);
        if (stream == null) {
            throw new ArgumentException($"找不到资源: {fullResourceName}");
        }

        using var memoryStream = new MemoryStream();
        stream.CopyTo(memoryStream);
        return memoryStream.ToArray();
    }

    private static bool? renoDxOrLumaEnabled;

    private static bool RenoDxOrLumaEnabled {
        get {
            if (renoDxOrLumaEnabled != null) {
                return renoDxOrLumaEnabled.Value;
            }

            if (File.Exists(Path.Combine(Paths.GameRootPath, "dxgi.dll"))) {
                renoDxOrLumaEnabled =
                    File.Exists(Path.Combine(Paths.GameRootPath, "renodx-hollowknight-silksong.addon64")) ||
                    File.Exists(Path.Combine(Paths.GameRootPath, "Luma-Unity Engine.addon"));
            } else {
                renoDxOrLumaEnabled = false;
            }

            return renoDxOrLumaEnabled.Value;
        }
    }
}
