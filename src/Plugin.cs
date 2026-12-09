using BepInEx;

namespace Silksong.ScreenshotMarker;

[BepInDependency("org.silksong-modding.modmenu")]
[BepInAutoPlugin(id: "mod.silksong.screenshotmarker", name: "Screenshot Marker")]
public partial class Plugin : BaseUnityPlugin {
    public static Plugin Instance { get; private set; }

    private void Awake() {
        Instance = this;
        PluginComponent.Initialize(gameObject);
    }

    private void OnDestroy() {
        PluginComponent.DestroyAll(gameObject);
        ScreenshotPreview.ClearCache();
        ScreenshotDisplay.Close();
    }

}
