using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal static class RunOptions
{
    private const string Chipless = "unchipped";
    private const string Endless = "endless";
    internal const string WallCoverage = "themountaineer_wallcoverage";
    internal const string DisableAbilities = "themountaineer_disableabilities";
    internal const string MetadataCost = "themountaineer_metadatacost";

    internal static bool AbilitiesDisabled => WorldGeneration.runSettings.GetValueOrDefault(DisableAbilities) is true;
    internal static float CostMultiplier => (float)WorldGeneration.runSettings.GetValueOrDefault(MetadataCost, 1f);
    private static Sprite? modeIcon;

    internal static void Install(Harmony h)
    {
        var menu = typeof(PreRunScript);
        foreach (string method in new[] { "Start", nameof(PreRunScript.UpdateAllSettingDisplays) })
            PatchSet.Add(h, PatchSet.Method(menu, method), typeof(RunOptions), nameof(Refresh), "postfix");
        h.Patch(PatchSet.Method(menu, nameof(PreRunScript.StartRun)), prefix:
            new HarmonyMethod(typeof(RunOptions), nameof(Refresh)) { priority = Priority.First });
        PatchSet.Add(h, PatchSet.Method(typeof(RunSettingDisplay), nameof(RunSettingDisplay.SetAssociated)),
            typeof(RunOptions), nameof(ConfigureRow), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(RunSettingDisplay), nameof(RunSettingDisplay.UpdateSetting)),
            typeof(RunOptions), nameof(SettingChanged), "postfix");
    }

    private static void ConfigureRow(RunSettingDisplay __instance)
    {
        if (__instance.associated.name == MetadataCost)
        {
            var slider = __instance.transform.GetChild(1).GetComponent<Slider>();
            var colors = slider.colors;
            colors.disabledColor = new Color32(170, 170, 170, 255);
            slider.colors = colors;
            return;
        }
        if (__instance.associated.name != FlowRules.Setting) return;
        var label = __instance.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
        if (!modeIcon) modeIcon = WoodenScaffold.Art("ui_icon", 8f, Vector2.one * .5f);
        var icon = new GameObject("Mountaineer Icon", typeof(Image)).GetComponent<Image>();
        icon.transform.SetParent(label.transform, false);
        icon.sprite = modeIcon;
        icon.raycastTarget = false;
        var rect = icon.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, .5f);
        rect.sizeDelta = Vector2.one * 32f;
        rect.anchoredPosition = new Vector2(label.preferredWidth + 34f, 0f);
    }

    private static void SettingChanged(RunSettingDisplay __instance)
    {
        if (__instance.associated.name is FlowRules.Setting or Chipless or Endless && PreRunScript.instance)
            Refresh(PreRunScript.instance);
    }

    internal static bool Selected(Dictionary<string, object>? settings) =>
        settings != null && settings.TryGetValue(FlowRules.Setting, out object enabled) && enabled is true;

    private static void Refresh(PreRunScript __instance)
    {
        bool enabled = Selected(__instance.runSettings);
        SetLocked(__instance, Chipless, enabled);
        SetLocked(__instance, Endless, enabled);
        QoLBridge.RefreshSizes(enabled);
        foreach (var row in __instance.runSettingObjects)
        {
            if (row.associated.name is not (WallCoverage or DisableAbilities or MetadataCost)) continue;
            var control = row.transform.GetChild(1).GetComponent<Selectable>();
            control.interactable = enabled;
            float alpha = enabled ? 1f : .45f;
            row.transform.GetChild(0).GetComponent<TextMeshProUGUI>().alpha = alpha;
            if (control is TMP_Dropdown dropdown) dropdown.captionText.alpha = alpha;
            if (control is Slider slider)
            {
                slider.fillRect.GetComponent<Image>().enabled = enabled;
                row.transform.GetChild(2).GetComponent<TextMeshProUGUI>().alpha = alpha;
            }
        }
    }

    private static void SetLocked(PreRunScript menu, string key, bool locked)
    {
        if (locked) menu.runSettings[key] = false;
        var row = menu.runSettingObjects?.FirstOrDefault(display => display.associated.name == key);
        if (!row) return;
        var toggle = row!.transform.GetChild(1).GetComponent<Toggle>();
        if (locked) toggle.SetIsOnWithoutNotify(false);
        toggle.interactable = !locked;
        row.transform.GetChild(0).GetComponent<TextMeshProUGUI>().alpha = locked ? 0.45f : 1f;
    }
}
