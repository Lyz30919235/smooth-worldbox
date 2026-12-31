using System;
using System.Reflection;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.ui;
using SmoothWorldBox.Core;
using UnityEngine;
using UnityEngine.UI;

namespace SmoothWorldBox.UI
{
    /// <summary>
    /// Injects an "Open User Guide (Browser)" button at the top of NeoModLoader's
    /// ModConfigureWindow exclusively when SmoothWorldBox's own ModConfig is displayed.
    /// </summary>
    public static class ConfigGuideButton
    {
        private const string HarmonyId = "smooth_worldbox.ui.config_guide_button";
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static Harmony _harmony;
        private static FieldInfo _configField;
        private static PropertyInfo _contentTransformProp;
        private static GameObject _buttonRow;
        private static Text _buttonText;

        public static void Install()
        {
            try
            {
                _configField = typeof(ModConfigureWindow).GetField("_config", AllInstance);
                _contentTransformProp = typeof(ModConfigureWindow).GetProperty(
                    "ContentTransform",
                    AllInstance | BindingFlags.FlattenHierarchy);
                MethodInfo onEnable = typeof(ModConfigureWindow).GetMethod("OnNormalEnable", AllInstance, null, Type.EmptyTypes, null);
                MethodInfo onDisable = typeof(ModConfigureWindow).GetMethod("OnNormalDisable", AllInstance, null, Type.EmptyTypes, null);

                if (_configField == null || onEnable == null || onDisable == null)
                {
                    SmoothWorldBoxMod.LogWarning("[ConfigGuideButton] Could not locate ModConfigureWindow hooks; skipping config panel guide button.");
                    return;
                }

                _harmony = new Harmony(HarmonyId);
                _harmony.Patch(onEnable, postfix: new HarmonyMethod(typeof(ConfigGuideButton), nameof(OnNormalEnablePostfix)));
                _harmony.Patch(onDisable, postfix: new HarmonyMethod(typeof(ConfigGuideButton), nameof(OnNormalDisablePostfix)));
                SmoothWorldBoxMod.LogInfo("[ConfigGuideButton] Registered user guide button hook on ModConfigureWindow.");
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[ConfigGuideButton] Failed to install hook: {ex.Message}");
            }
        }

        public static void Uninstall()
        {
            try
            {
                _harmony?.UnpatchSelf();
                _harmony = null;
                if (_buttonRow != null)
                {
                    UnityEngine.Object.Destroy(_buttonRow);
                    _buttonRow = null;
                    _buttonText = null;
                }
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[ConfigGuideButton] Cleanup warning: {ex.Message}");
            }
        }

        private static void OnNormalEnablePostfix(ModConfigureWindow __instance)
        {
            try
            {
                if (__instance == null || _configField == null)
                {
                    return;
                }

                ModConfig currentConfig = _configField.GetValue(__instance) as ModConfig;
                ModConfig ownConfig = SmoothWorldBoxMod.Instance?.GetConfig();
                bool isOwnConfig = currentConfig != null && ReferenceEquals(currentConfig, ownConfig);

                if (!isOwnConfig)
                {
                    if (_buttonRow != null)
                    {
                        _buttonRow.SetActive(false);
                    }
                    return;
                }

                EnsureButtonRow(__instance);
                if (_buttonRow != null)
                {
                    RefreshLabel();
                    _buttonRow.transform.SetSiblingIndex(0);
                    _buttonRow.SetActive(true);
                    if (_buttonRow.transform.parent is RectTransform contentRect)
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
                    }
                }
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[ConfigGuideButton] OnNormalEnablePostfix error: {ex.Message}");
            }
        }

        private static void OnNormalDisablePostfix()
        {
            try
            {
                if (_buttonRow != null)
                {
                    _buttonRow.SetActive(false);
                }
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[ConfigGuideButton] OnNormalDisablePostfix error: {ex.Message}");
            }
        }

        private static void EnsureButtonRow(ModConfigureWindow window)
        {
            if (_buttonRow != null)
            {
                return;
            }

            Transform content = _contentTransformProp?.GetValue(window, null) as Transform;
            if (content == null)
            {
                content = window.transform.Find("Background/Scroll View/Viewport/Content");
            }
            if (content == null)
            {
                return;
            }

            GameObject row = new GameObject("SmoothWorldBox_UserGuideRow", typeof(RectTransform), typeof(LayoutElement), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(content, false);
            row.transform.localScale = Vector3.one;

            LayoutElement rowLayout = row.GetComponent<LayoutElement>();
            rowLayout.minWidth = 176f;
            rowLayout.preferredWidth = 176f;
            rowLayout.minHeight = 28f;
            rowLayout.preferredHeight = 28f;

            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            hlg.padding = new RectOffset(2, 2, 2, 4);

            GameObject btnObj = new GameObject("OpenGuideButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(TipButton));
            btnObj.transform.SetParent(row.transform, false);
            btnObj.transform.localScale = Vector3.one;

            Image bg = btnObj.GetComponent<Image>();
            Sprite btnSprite = SpriteTextureLoader.getSprite("ui/special/special_buttonRed");
            if (btnSprite == null)
            {
                btnSprite = SpriteTextureLoader.getSprite("ui/special/windowInnerSliced");
            }
            bg.sprite = btnSprite;
            bg.type = Image.Type.Sliced;

            Button button = btnObj.GetComponent<Button>();
            button.targetGraphic = bg;
            button.onClick.AddListener(() =>
            {
                GuideLauncher.OpenUserGuide(out _, out _);
            });

            TipButton tip = btnObj.GetComponent<TipButton>();
            tip.showOnClick = false;
            tip.textOnClick = "swb_open_user_guide";
            tip.text_description_2 = "swb_open_user_guide Description";

            GameObject txtObj = new GameObject("Text", typeof(RectTransform), typeof(Text));
            txtObj.transform.SetParent(btnObj.transform, false);
            txtObj.transform.localScale = Vector3.one;

            RectTransform txtRect = txtObj.GetComponent<RectTransform>();
            txtRect.anchorMin = Vector2.zero;
            txtRect.anchorMax = Vector2.one;
            txtRect.offsetMin = new Vector2(6f, 2f);
            txtRect.offsetMax = new Vector2(-6f, -2f);

            Text text = txtObj.GetComponent<Text>();
            OT.InitializeCommonText(text);
            text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 6;
            text.resizeTextMaxSize = 11;

            _buttonRow = row;
            _buttonText = text;
        }

        private static void RefreshLabel()
        {
            if (_buttonText == null)
            {
                return;
            }

            string localized = LM.Get("swb_open_user_guide");
            if (string.IsNullOrEmpty(localized) || localized == "swb_open_user_guide")
            {
                localized = ModSettings.UseChineseUI
                    ? "打开使用说明（浏览器）"
                    : "Open User Guide (Browser)";
            }

            if (LocalizedTextManager.current_font != null)
            {
                _buttonText.font = LocalizedTextManager.current_font;
            }
            _buttonText.text = localized;
        }
    }
}
