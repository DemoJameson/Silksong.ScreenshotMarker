using System.Diagnostics.CodeAnalysis;
using System.Linq;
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

        ScreenshotScale = config.Bind(
            "General",
            "Screenshot Scale",
            0.8f,
            new ConfigDescription(
                "The scale of the screenshot",
                new AcceptableValueRange<float>(0, 1),
                new ConfigurationManagerAttributes { Order = 3 },
                new ConfigEntryFactory.MenuElementGenerator(GenerateScaleChoice)
            )
        );

        ScreenshotKey = config.Bind(
            "General",
            "Screenshot Key",
            new KeyboardShortcut(KeyCode.P),
            Ordered("The key to take a screenshot and remove marker", 4)
        );
    }

    private static ConfigDescription Ordered(string description, int order) =>
        new(description, null, new ConfigurationManagerAttributes { Order = order });

    private static bool GenerateScaleChoice(
        ConfigEntryBase entry,
        [MaybeNullWhen(false)] out MenuElement element
    ) {
        element = null;

        if (entry is not ConfigEntry<float> scaleEntry ||
            scaleEntry.Description.AcceptableValues is not AcceptableValueRange<float> range) {
            return false;
        }

        var values = Enumerable.Range(0, 101)
            .Select(i => range.MinValue + (range.MaxValue - range.MinValue) * (i / 100f))
            .ToList();
        var model = new ListChoiceModel<float>(values) {
            Circular = false,
            DisplayFn = (_, value) => $"{value:0.00}"
        };
        var choice = new ChoiceElement<float>(
            scaleEntry.LabelName(),
            model,
            scaleEntry.DescriptionLine()
        );
        choice.SynchronizeWith(scaleEntry);
        element = choice;
        return true;
    }

    private sealed class ConfigurationManagerAttributes {
        public int Order;
    }
}
