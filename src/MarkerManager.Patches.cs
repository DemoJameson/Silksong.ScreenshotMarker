using HarmonyLib;
using Newtonsoft.Json;
using Silksong.ScreenshotMarker.Extensions;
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
                        if (invMarker.Colour != ScreenshotMarkerType) {
                            return true;
                        }

                        var markerData = markerDataList[invMarker.Index];
                        var filePath = GetScreenshotFilePath(currentSaveSlot, markerData.FileName);
                        if (File.Exists(filePath)) {
                            ScreenshotDisplay.Show(filePath);
                        } else {
                            RemoveScreenshotMarker(__instance);
                        }

                        return false;
                    }
                }
            }

            if (ScreenshotDisplay.IsShowing) {
                return false;
            }

            return true;
        }

        [HarmonyPatch(nameof(MapMarkerMenu.RemoveMarker))]
        [HarmonyPrefix]
        private static bool RemoveMarker(MapMarkerMenu __instance) {
            var invMarker = __instance.collidingMarkers[^1].GetComponent<InvMarker>();
            if (invMarker.Colour != ScreenshotMarkerType) {
                return true;
            }

            RemoveScreenshotMarker(__instance);

            return false;
        }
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

            for (int i = 0; i < markerDataList.Count; i++) {
                var marker = CreateMarker(__instance, i);
                marker.SetActive(value: true);
                marker.transform.SetLocalPosition2D(markerDataList[i].Position);
            }
        }

        [HarmonyPatch(nameof(GameMap.DisableMarkers))]
        [HarmonyPostfix]
        private static void DisableMarkers() {
            foreach (var marker in spawnedMapMarkers) {
                UnityEngine.Object.Destroy(marker);
            }

            spawnedMapMarkers.Clear();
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
    }

    private static void RemoveScreenshotMarker(MapMarkerMenu markerMenu) {
        var collidingMarkers = markerMenu.collidingMarkers;
        var marker = collidingMarkers[^1];
        var invMarker = marker.GetComponent<InvMarker>();
        RemoveMarkerData(markerDataList[invMarker.Index]);

        collidingMarkers.Remove(marker);
        if (collidingMarkers.Count <= 0) {
            markerMenu.IsNotColliding();
        }

        markerMenu.audioSource.PlayOneShot(markerMenu.removeClip);
        VibrationManager.PlayVibrationClipOneShot(markerMenu.placementVibration);
        markerMenu.gameMap.SetupMapMarkers();
    }
}
