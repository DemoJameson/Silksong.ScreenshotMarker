using HarmonyLib;
using Newtonsoft.Json;
using Silksong.ScreenshotMarker.Extensions;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Silksong.ScreenshotMarker;

public partial class MarkerManager {
    // 从远到近排序，解决标记过于靠近无法准确吸附的问题
    [HarmonyPatch(typeof(MapMarkerMenu))]
    private static class MapMarkerMenuPatches {
        [HarmonyPatch(nameof(MapMarkerMenu.AddToCollidingList))]
        [HarmonyPostfix]
        private static void AddToCollidingList(MapMarkerMenu __instance) {
            var collidingMarkers = __instance.collidingMarkers;
            var cursorPosition = __instance.placementCursor.transform.position;
            var gameMapPosition = __instance.gameMap.transform.parent.position;
            collidingMarkers.Sort((go1, go2) => {
                float distance1 = Vector2.Distance(go1.transform.position - gameMapPosition, cursorPosition);
                float distance2 = Vector2.Distance(go2.transform.position - gameMapPosition, cursorPosition);
                float diff = distance2 - distance1;
                return diff switch {
                    > 0 => 1,
                    < 0 => -1,
                    _ => 0,
                };
            });
        }

        [HarmonyPatch(nameof(MapMarkerMenu.Update))]
        [HarmonyPrefix]
        private static bool Update(MapMarkerMenu __instance) {
            if (__instance.inPlacementMode && __instance.collidingMarkers.Count > 0) {
                if (!ScreenshotDisplay.IsShowing) {
                    HeroActions inputActions = InputHandler.Instance.inputActions;
                    Platform.MenuActions menuAction = Platform.Current.GetMenuAction(inputActions);
                    if (PluginConfig.ScreenshotKey.IsDown() || inputActions.QuickMap.WasPressed || menuAction == Platform.MenuActions.Extra) {
                        var invMarker = __instance.collidingMarkers[^1].GetComponent<InvMarker>();
                        if (!invMarker || invMarker.Colour != ScreenshotMarkerType) {
                            return true;
                        }

                        ScreenshotPreview.Hide();
                        if (!TryGetMarkerData(invMarker, out var markerData)) {
                            ScreenshotDisplay.Show(null);
                            return false;
                        }

                        var filePath = GetScreenshotFilePath(currentSaveSlot, markerData.FileName);
                        ScreenshotDisplay.Show(filePath);
                        return false;
                    }
                }
            }

            if (ScreenshotDisplay.IsShowing) {
                return false;
            }

            return true;
        }

        [HarmonyPatch(nameof(MapMarkerMenu.Close))]
        [HarmonyPostfix]
        private static void Close() {
            ScreenshotPreview.Hide();
        }

        [HarmonyPatch(nameof(MapMarkerMenu.RemoveMarker))]
        [HarmonyPrefix]
        private static bool RemoveMarker(MapMarkerMenu __instance) {
            if (__instance.collidingMarkers == null || __instance.collidingMarkers.Count == 0) {
                ScreenshotPreview.Hide();
                __instance.IsNotColliding();
                return false;
            }

            var marker = __instance.collidingMarkers[^1];
            if (!marker) {
                __instance.collidingMarkers.RemoveAt(__instance.collidingMarkers.Count - 1);
                if (__instance.collidingMarkers.Count == 0) {
                    __instance.IsNotColliding();
                }

                ScreenshotPreview.Hide();
                return false;
            }

            var invMarker = marker.GetComponent<InvMarker>();
            if (!invMarker) {
                ScreenshotPreview.Hide();
                return false;
            }

            if (invMarker.Colour != ScreenshotMarkerType) {
                return true;
            }

            RemoveScreenshotMarker(__instance);

            return false;
        }
    }

    private static void UpdateMapPreview() {
        GameManager? gameManager = GameManager._instance;
        GameMap? gameMap = gameManager ? gameManager.gameMap : null;
        if (!PluginConfig.Enabled.Value || ScreenshotDisplay.IsShowing || !gameMap || !gameMap.gameObject.activeInHierarchy) {
            ScreenshotPreview.Hide();
            return;
        }

        InventoryMapManager? mapManager = gameMap.mapManager;
        MapMarkerMenu? menu = mapManager ? mapManager.mapMarkerMenu : null;
        if (!mapManager || !menu) {
            ScreenshotPreview.Hide();
            return;
        }

        if (menu.inPlacementMode) {
            UpdatePreview(menu);
            return;
        }

        InventoryCursor? cursor = FindActiveMapCursor(mapManager);
        if (!cursor) {
            ScreenshotPreview.Hide();
            return;
        }

        UpdatePreview(menu, cursor);
    }

    private static InventoryCursor? FindActiveMapCursor(InventoryMapManager mapManager) {
        foreach (InventoryCursor cursor in mapManager.GetComponentsInChildren<InventoryCursor>(true)) {
            if (cursor && cursor.enabled && cursor.gameObject.activeInHierarchy) {
                return cursor;
            }
        }

        foreach (InventoryCursor cursor in Resources.FindObjectsOfTypeAll<InventoryCursor>()) {
            if (cursor && cursor.enabled && cursor.gameObject.activeInHierarchy &&
                cursor.GetComponentInParent<InventoryMapManager>() == mapManager) {
                return cursor;
            }
        }

        return null;
    }

    private static void UpdatePreview(MapMarkerMenu menu, InventoryCursor? cursor = null) {
        if (!PluginConfig.Enabled.Value || ScreenshotDisplay.IsShowing || !IsMapOpen(menu)) {
            ScreenshotPreview.Hide();
            return;
        }

        if (menu.inPlacementMode) {
            UpdatePlacementPreview(menu);
            return;
        }

        if (cursor) {
            UpdateNormalMapPreview(menu, cursor);
        }
    }

    private static void UpdatePlacementPreview(MapMarkerMenu menu) {
        if (menu.collidingMarkers == null || menu.collidingMarkers.Count == 0) {
            ScreenshotPreview.Hide();
            return;
        }

        GameObject marker = menu.collidingMarkers[^1];
        if (!marker || !TryGetMarkerScreenPosition(menu, marker, out Vector3 screenPosition)) {
            ScreenshotPreview.Hide();
            return;
        }

        ShowMarkerPreview(marker, screenPosition);
    }

    private static void UpdateNormalMapPreview(MapMarkerMenu menu, InventoryCursor cursor) {

        if (!TryGetCursorScreenPosition(menu, cursor, out Vector3 cursorScreenPosition)) {
            ScreenshotPreview.Hide();
            return;
        }

        GameObject? closestMarker = null;
        Vector3 closestScreenPosition = default;
        float closestDistance = float.MaxValue;


        foreach (GameObject marker in spawnedMapMarkers) {
            if (!marker || !marker.activeInHierarchy) {
                continue;
            }

            InvMarker? invMarker = marker.GetComponent<InvMarker>();
            if (!invMarker || invMarker.Colour != ScreenshotMarkerType ||
                !TryGetMarkerScreenPosition(menu, marker, out Vector3 markerScreenPosition)) {
                continue;
            }

            float distance = Vector2.Distance(cursorScreenPosition, markerScreenPosition);

            if (distance > GetMarkerHoverRadius(menu, marker) || distance >= closestDistance) {
                continue;
            }

            closestMarker = marker;
            closestScreenPosition = markerScreenPosition;
            closestDistance = distance;
        }

        if (!closestMarker) {
            ScreenshotPreview.Hide();
            return;
        }

        ShowMarkerPreview(closestMarker, closestScreenPosition);
    }

    private static void ShowMarkerPreview(GameObject marker, Vector3 screenPosition) {
        InvMarker? invMarker = marker.GetComponent<InvMarker>();
        if (!invMarker || invMarker.Colour != ScreenshotMarkerType) {
            ScreenshotPreview.Hide();
            return;
        }

        if (!TryGetMarkerData(invMarker, out MarkerData markerData)) {
            ScreenshotPreview.Show(null, screenPosition);
            return;
        }

        string filePath = GetScreenshotFilePath(currentSaveSlot, markerData.FileName);
        ScreenshotPreview.Show(File.Exists(filePath) ? filePath : null, screenPosition);
    }

    private static bool IsMapOpen(MapMarkerMenu? menu) {
        if (!menu) {
            return false;
        }

        GameManager? gameManager = GameManager._instance;
        return gameManager && gameManager.gameMap && gameManager.gameMap.gameObject.activeInHierarchy;
    }

    private static bool TryGetCursorScreenPosition(MapMarkerMenu menu, InventoryCursor cursor, out Vector3 screenPosition) {
        InventoryMapManager? mapManager = menu.mapManager;
        if (mapManager && TryWorldToScreen(mapManager.mapCamera, cursor.gameObject, out screenPosition)) {
            return true;
        }

        if (TryWorldToScreen(menu.mapCamera, cursor.gameObject, out screenPosition)) {
            return true;
        }

        GameCameras? gameCameras = GameCameras.instance;
        if (TryWorldToScreen(gameCameras ? gameCameras.hudCamera : null, cursor.gameObject, out screenPosition)) {
            return true;
        }

        if (TryWorldToScreen(Camera.main, cursor.gameObject, out screenPosition)) {
            return true;
        }

        screenPosition = default;
        return false;
    }

    private static float GetMarkerHoverRadius(MapMarkerMenu menu, GameObject marker) {
        const float minimumRadius = 28f;
        const float extraRadius = 8f;

        Camera? camera = GetMapCamera(menu);
        SpriteRenderer? renderer = marker.GetComponentInChildren<SpriteRenderer>();
        if (!camera || !renderer) {
            return 40f;
        }

        Bounds bounds = renderer.bounds;
        Vector3 center = camera.WorldToScreenPoint(bounds.center);
        Vector3 xEdge = camera.WorldToScreenPoint(bounds.center + Vector3.right * bounds.extents.x);
        Vector3 yEdge = camera.WorldToScreenPoint(bounds.center + Vector3.up * bounds.extents.y);
        if (center.z <= 0f || xEdge.z <= 0f || yEdge.z <= 0f) {
            return 40f;
        }

        float radius = Mathf.Max(Vector2.Distance(center, xEdge), Vector2.Distance(center, yEdge));
        return Mathf.Max(minimumRadius, radius + extraRadius);
    }

    private static Camera? GetMapCamera(MapMarkerMenu menu) {
        InventoryMapManager? mapManager = menu.mapManager;
        if (mapManager && mapManager.mapCamera) {
            return mapManager.mapCamera;
        }

        return menu.mapCamera;
    }


    // 显示图片时禁用菜单按钮
    [HarmonyPatch(typeof(Platform))]
    private static class PlatformPatches {
        [HarmonyPatch(nameof(Platform.GetMenuAction), typeof(HeroActions), typeof(bool), typeof(bool))]
        [HarmonyPrefix]
        private static bool GetMenuAction() {
            if (ScreenshotDisplay.IsShowing) {
                return false;
            }

            return true;
        }
    }

    private static readonly Version DlcMinimumVersion = new(1, 1, 33339);
    private static bool? isDlcVersion;

    private static bool IsDlcVersion() {
        if (isDlcVersion.HasValue) {
            return isDlcVersion.Value;
        }

        isDlcVersion = Version.TryParse(Application.version, out Version? gameVersion) && gameVersion >= DlcMinimumVersion;
        return isDlcVersion.Value;
    }

    private static string? GetCurrentSceneGroupName(GameMap gameMap) {
        if (!IsDlcVersion()) {
            return null;
        }

        GameMapScene? scene = gameMap.currentScene;
        if (!scene) {
            return null;
        }

        Transform? sceneParent = scene.transform.parent;
        Component? islandMapGroup = sceneParent ? sceneParent.GetComponent("GameMapIsolatedSceneGroup") : null;
        return islandMapGroup ? sceneParent?.name : null;
    }

    private static bool IsMarkerVisibleOnMap(MarkerData markerData, string? sceneGroupName) {
        string? markerSceneGroup = string.IsNullOrEmpty(markerData.SceneGroup) ? null : markerData.SceneGroup;
        return markerSceneGroup == sceneGroupName;
    }

    [HarmonyPatch(typeof(GameMap))]
    private static class GameMapPatches {
        [HarmonyPatch(nameof(GameMap.SetupMapMarkers))]
        [HarmonyPostfix]
        private static void SetupMapMarkers(GameMap __instance) {
            if (!PluginConfig.Enabled.Value) {
                return;
            }

            if (CollectableItemManager.IsInHiddenMode()) {
                return;
            }

            string? sceneGroup = GetCurrentSceneGroupName(__instance);
            for (int i = 0; i < markerDataList.Count; i++) {
                MarkerData markerData = markerDataList[i];
                if (!IsMarkerVisibleOnMap(markerData, sceneGroup)) {
                    continue;
                }

                var marker = CreateMarker(__instance, markerData, i);
                marker.SetActive(value: true);
                marker.transform.SetLocalPosition2D(markerData.Position);
            }
        }

        [HarmonyPatch(nameof(GameMap.DisableMarkers))]
        [HarmonyPostfix]
        private static void DisableMarkers() {
            foreach (var marker in spawnedMapMarkers) {
                UnityEngine.Object.Destroy(marker);
            }

            spawnedMapMarkers.Clear();
            markerDataByObject.Clear();
            ScreenshotPreview.Hide();
        }
    }

    [HarmonyPatch(typeof(GameManager))]
    private static class GameManagerPatches {
        [HarmonyPatch(nameof(GameManager.SetLoadedGameData), typeof(SaveGameData), typeof(int))]
        [HarmonyPostfix]
        private static void LoadMarkers(int saveSlot) {
            if (!File.Exists(GetMarkerDataPath(saveSlot))) {
                markerDataList.Clear();
                return;
            }

            string json = File.ReadAllText(GetMarkerDataPath(saveSlot));
            markerDataList = JsonConvert.DeserializeObject<List<MarkerData>>(json) ?? [];
            StartPreviewThumbnailMigration(saveSlot);
        }

        [HarmonyPatch(nameof(GameManager.ClearSaveFile))]
        [HarmonyPostfix]
        private static void ClearMarkers(int saveSlot) {
            if (Directory.Exists(GetScreenshotPath(saveSlot))) {
                Directory.Delete(GetScreenshotPath(saveSlot), true);
            }

            markerDataList.Clear();
        }
    }

    private static void LoadMarkers(int saveSlot) {
        if (!File.Exists(GetMarkerDataPath(saveSlot))) {
            markerDataList.Clear();
            return;
        }

        string json = File.ReadAllText(GetMarkerDataPath(saveSlot));
        markerDataList = JsonConvert.DeserializeObject<List<MarkerData>>(json) ?? [];
        StartPreviewThumbnailMigration(saveSlot);
    }


    private static bool TryGetMarkerData(InvMarker invMarker, out MarkerData markerData) {
        return markerDataByObject.TryGetValue(invMarker.gameObject, out markerData!);
    }

    private static bool TryGetMarkerScreenPosition(MapMarkerMenu menu, GameObject marker, out Vector3 screenPoint) {
        InventoryMapManager? mapManager = menu.mapManager;
        if (mapManager && TryWorldToScreen(mapManager.mapCamera, marker, out screenPoint)) {
            return true;
        }

        if (TryWorldToScreen(menu.mapCamera, marker, out screenPoint)) {
            return true;
        }

        GameCameras? gameCameras = GameCameras.instance;
        if (TryWorldToScreen(gameCameras ? gameCameras.hudCamera : null, marker, out screenPoint)) {
            return true;
        }

        if (TryWorldToScreen(Camera.main, marker, out screenPoint)) {
            return true;
        }

        screenPoint = default;
        return false;
    }

    private static bool TryWorldToScreen(Camera? camera, GameObject marker, out Vector3 screenPoint) {
        if (!camera) {
            screenPoint = default;
            return false;
        }

        screenPoint = camera.WorldToScreenPoint(marker.transform.position);
        return screenPoint.z > 0f && screenPoint.x >= 0f && screenPoint.x <= Screen.width && screenPoint.y >= 0f && screenPoint.y <= Screen.height;
    }
    private static void RemoveScreenshotMarker(MapMarkerMenu markerMenu) {
        var collidingMarkers = markerMenu.collidingMarkers;
        if (collidingMarkers == null || collidingMarkers.Count == 0) {
            ScreenshotPreview.Hide();
            return;
        }

        int markerIndex = collidingMarkers.Count - 1;
        var marker = collidingMarkers[markerIndex];
        var invMarker = marker ? marker.GetComponent<InvMarker>() : null;
        if (!invMarker || !TryGetMarkerData(invMarker, out var markerData)) {
            collidingMarkers.RemoveAt(markerIndex);
            if (collidingMarkers.Count <= 0) {
                markerMenu.IsNotColliding();
            }

            ScreenshotPreview.Hide();
            if (markerMenu.gameMap) {
                markerMenu.gameMap.SetupMapMarkers();
            }
            return;
        }

        RemoveMarkerData(markerData);

        collidingMarkers.RemoveAt(markerIndex);
        if (collidingMarkers.Count <= 0) {
            markerMenu.IsNotColliding();
        }

        markerMenu.audioSource.PlayOneShot(markerMenu.removeClip);
        VibrationManager.PlayVibrationClipOneShot(markerMenu.placementVibration);
        ScreenshotPreview.Hide();
        if (markerMenu.gameMap) {
            markerMenu.gameMap.SetupMapMarkers();
        }
    }
}
