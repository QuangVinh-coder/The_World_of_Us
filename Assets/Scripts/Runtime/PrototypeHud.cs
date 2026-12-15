using System;
using System.Globalization;
using System.IO;
using GameProject3D.Domain;
using GameProject3D.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace GameProject3D.Runtime
{
    public sealed class PrototypeHud : MonoBehaviour
    {
        public LocalizationCatalogService Catalog { get; private set; }
        public Button LanguageButton { get; private set; }
        public TMP_Text Title { get; private set; }
        public TMP_FontAsset Typeface { get; private set; }
        public Canvas Canvas { get; private set; }
        private TMP_Text vitals;
        private TMP_Text status;
        private TMP_Text language;
        private TMP_Text prompt;
        private TMP_Text feedback;
        private TMP_Text controls;
        private string feedbackKey;
        private float feedbackTime;

        // 90 pt sampling with 9 px SDF padding on a 1024x1024 Alpha8 atlas matches
        // TextMeshPro's standard dynamic SDF profile (~1 MiB VRAM), keeping stacked
        // Vietnamese diacritics legible without glyph bleed or multi-page churn.
        private const int FontSamplingPointSize = 90;
        private const int FontAtlasPaddingPixels = 9;
        private const int FontAtlasDimensionPixels = 1024;

        // Two seconds leaves enough time to read an error banner without masking the next prompt.
        private const float FeedbackDisplaySeconds = 2f;

        // 0.3 m sits comfortably past the camera's 0.06 m near clip plane while remaining
        // closer than nearby world geometry so HUD text never clips behind walls.
        private const float CanvasPlaneDistanceMeters = 0.3f;

        private static readonly string[] PreferredWindowsFontFamilies = { "Segoe UI", "Arial", "Tahoma" };
        private static readonly string[] PreferredWindowsFontFileNames = { "segoeui.ttf", "arial.ttf", "tahoma.ttf" };
        private static readonly Color Panel = new Color(0.045f, 0.1f, 0.16f, 0.93f);
        private static readonly Color Accent = new Color(0.55f, 1, 0.84f);

        public void Initialize(Camera camera)
        {
            Catalog = new LocalizationCatalogService();
            Typeface = CreateWindowsTypeface();
            if (!Typeface)
                throw new InvalidOperationException("Windows HUD TrueType font unavailable.");

            var surface = new GameObject("Interface", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            surface.transform.SetParent(transform, false);
            Canvas = surface.GetComponent<Canvas>();
            // Camera space keeps the interface in the same rendered frame as
            // the world, including when a test redirects the camera to a texture.
            Canvas.renderMode = RenderMode.ScreenSpaceCamera;
            Canvas.worldCamera = camera;
            Canvas.planeDistance = CanvasPlaneDistanceMeters;
            CanvasScaler scaler = surface.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            if (!EventSystem.current)
            {
                var events = new GameObject("Interface input", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(transform, false);
            }

            RectTransform summary = PanelAt(surface.transform, new Vector2(0, 1),
                new Vector2(24, -24), new Vector2(420, 134));
            Title = Label(summary, 42, -8, 23, Accent);
            vitals = Label(summary, 36, -50, 21, Color.white);
            status = Label(summary, 36, -86, 21, Color.white);
            RectTransform button = PanelAt(surface.transform, Vector2.one,
                new Vector2(-24, -24), new Vector2(142, 54));
            button.GetComponent<Image>().raycastTarget = true;
            LanguageButton = button.gameObject.AddComponent<Button>();
            LanguageButton.targetGraphic = button.GetComponent<Image>();
            LanguageButton.navigation = new Navigation { mode = Navigation.Mode.None };
            LanguageButton.onClick.AddListener(Catalog.Toggle);
            language = Label(button, 54, 0, 22, Accent);
            RectTransform hints = PanelAt(surface.transform, new Vector2(0.5f, 0),
                new Vector2(0, 22), new Vector2(920, 110));
            feedback = Label(hints, 32, -3, 19, new Color(1, 0.8f, 0.45f));
            prompt = Label(hints, 38, -34, 24, Accent);
            controls = Label(hints, 32, -73, 18, Color.white);
        }

        private static TMP_FontAsset CreateWindowsTypeface()
        {
            // Phase 4 Linux and Steam builds must bundle a licensed SIL OFL Vietnamese
            // font asset; Windows system fonts are only valid for this Windows prototype.
            // Do not wrap Font.CreateDynamicFontFromOSFont inside TMP_FontAsset.CreateFontAsset(Font):
            // legacy dynamic OS Font handles do not expose raw TrueType bytes to FreeType,
            // which triggers a warning and returns null at runtime.
            foreach (string familyName in PreferredWindowsFontFamilies)
            {
                TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(familyName, "Regular", FontSamplingPointSize);
                if (fontAsset)
                    return fontAsset;
            }

            // Fallback to direct TrueType file path lookup if the OS font index reports
            // a localized style name rather than "Regular".
            string[] operatingSystemFontPaths = Font.GetPathsToOSFonts();
            foreach (string preferredFileName in PreferredWindowsFontFileNames)
            {
                foreach (string fontFilePath in operatingSystemFontPaths)
                {
                    if (!string.Equals(Path.GetFileName(fontFilePath), preferredFileName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                        fontFilePath,
                        0,
                        FontSamplingPointSize,
                        FontAtlasPaddingPixels,
                        GlyphRenderMode.SDFAA,
                        FontAtlasDimensionPixels,
                        FontAtlasDimensionPixels);
                    if (fontAsset)
                        return fontAsset;
                }
            }

            return null;
        }

        private static RectTransform PanelAt(Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
        {
            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            var rectangle = panel.GetComponent<RectTransform>();
            rectangle.SetParent(parent, false);
            rectangle.anchorMin = rectangle.anchorMax = rectangle.pivot = anchor;
            rectangle.sizeDelta = size;
            rectangle.anchoredPosition = position;
            panel.GetComponent<Image>().color = Panel;
            panel.GetComponent<Image>().raycastTarget = false;
            return rectangle;
        }

        private TMP_Text Label(Transform parent, float height, float top, int size, Color color)
        {
            // Assign the dynamic face before activation so TMP never tries
            // to load a separate default font from a sample resources pack.
            var label = new GameObject("Label", typeof(RectTransform));
            label.SetActive(false);
            var rectangle = label.GetComponent<RectTransform>();
            rectangle.SetParent(parent, false);
            rectangle.anchorMin = new Vector2(0, 1);
            rectangle.anchorMax = Vector2.one;
            rectangle.pivot = new Vector2(0.5f, 1);
            rectangle.anchoredPosition = new Vector2(0, top);
            rectangle.sizeDelta = new Vector2(-16, height);
            TMP_Text text = label.AddComponent<TextMeshProUGUI>();
            text.font = Typeface;
            text.fontSize = size;
            text.alignment = TextAlignmentOptions.Center;
            text.color = color;
            text.raycastTarget = false;
            label.SetActive(true);
            return text;
        }

        public void Notify(string key)
        {
            feedbackKey = key;
            feedbackTime = FeedbackDisplaySeconds;
        }

        public void Refresh(CombatActionStateMachine combat, ResidentInventoryState inventory,
            WorldInteractableNode nearest)
        {
            Title.text = Catalog.Get("TITLE");
            language.text = Catalog.Get("SWITCH");
            vitals.text = string.Format(CultureInfo.InvariantCulture, Catalog.Get("VITALS"), (int)combat.Stamina,
                CombatActionStateMachine.MaximumStamina, inventory.Count, inventory.Capacity);
            status.text = string.Format(CultureInfo.InvariantCulture, Catalog.Get("STATUS"), inventory.Durability,
                combat.ComboStep, Catalog.Get(combat.Phase.ToString()));
            controls.text = Catalog.Get("CONTROLS");
            prompt.text = Catalog.Get(nearest ? nearest.Kind.ToString() : "EXPLORE");
            feedbackTime -= Time.deltaTime;
            feedback.text = feedbackTime > 0 ? Catalog.Get(feedbackKey) : string.Empty;
        }

        private void OnDestroy()
        {
            if (Typeface)
            {
                if (Typeface.atlasTextures != null)
                {
                    foreach (Texture2D atlas in Typeface.atlasTextures)
                    {
                        if (atlas)
                            Destroy(atlas);
                    }
                }
                if (Typeface.material)
                    Destroy(Typeface.material);
                Destroy(Typeface);
            }
        }
    }
}
