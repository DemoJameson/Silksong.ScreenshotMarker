using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using Silksong.ModMenu.Elements;
using Silksong.ModMenu.Models;
using Silksong.ModMenu.Plugin;
using UnityEngine;

namespace Silksong.ScreenshotMarker;

public class PluginConfig : PluginComponent {
    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> FlashEffect { get; private set; }
    public static ConfigEntry<float> ScreenshotScale { get; private set; }
    public static ConfigEntry<float> PreviewScale { get; private set; }
    public static ConfigEntry<KeyboardShortcut> ScreenshotKey { get; private set; }

    private void Awake() {
        var config = Plugin.Instance.Config;

        Enabled = config.Bind(
            "General",
            "Screenshot Marker",
            true,
            Ordered("Whether to enable screenshot marker", 1)
        );

        FlashEffect = config.Bind(
            "General",
            "Flash Effect",
            true,
            Ordered("Whether to enable flash effect when taking a screenshot", 2)
        );

        ScreenshotKey = config.Bind(
            "General",
            "Screenshot Key",
            new KeyboardShortcut(KeyCode.P),
            Ordered("The key to take a screenshot and remove marker", 3)
        );

        ScreenshotScale = config.Bind(
            "General",
            "Screenshot Scale",
            0.8f,
            new ConfigDescription(
                "The scale of the screenshot",
                new AcceptableValueRange<float>(0, 1),
                new ConfigurationManagerAttributes { Order = 4 },
                new ConfigEntryFactory.MenuElementGenerator(GenerateScaleSlider)
            )
        );

        PreviewScale = config.Bind(
            "General",
            "Preview Scale",
            0.4f,
            new ConfigDescription(
                "The size of the map preview as a fraction of the screen",
                new AcceptableValueRange<float>(0f, 0.5f),
                new ConfigurationManagerAttributes { Order = 5 },
                new ConfigEntryFactory.MenuElementGenerator(GenerateScaleSlider)
            )
        );

        MigratePreviewScale();
    }

    private static void MigratePreviewScale() {
        string markerPath = Path.Combine(Paths.ConfigPath, "ScreenshotMarker", "preview_scale_v3.migrated");
        if (File.Exists(markerPath)) {
            return;
        }

        PreviewScale.Value = 0.4f;
        try {
            Directory.CreateDirectory(Path.Combine(Paths.ConfigPath, "ScreenshotMarker"));
            File.WriteAllText(markerPath, "0.4");
        } catch {
        }
    }

    private static ConfigDescription Ordered(string description, int order) =>
        new(description, null, new ConfigurationManagerAttributes { Order = order });

    private static bool GenerateScaleSlider(
        ConfigEntryBase entry,
        [MaybeNullWhen(false)] out MenuElement element
    ) {
        element = null;

        if (entry is not ConfigEntry<float> scaleEntry ||
            scaleEntry.Description.AcceptableValues is not AcceptableValueRange<float> range) {
            return false;
        }

        int tickCount = Mathf.Max(2, Mathf.RoundToInt((range.MaxValue - range.MinValue) * 100f) + 1);
        var model = SliderModels.ForFloats(range.MinValue, range.MaxValue, tickCount);
        model.DisplayFn = (_, value) => $"{value:0.00}";
        var slider = new SliderElement<float>(scaleEntry.LabelName(), model);
        slider.SynchronizeWith(scaleEntry);
        element = slider;
        return true;
    }
    private sealed class ConfigurationManagerAttributes {
        public int Order;
    }
}
