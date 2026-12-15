using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GameProject3D.Localization
{
    public sealed class LocalizationCatalogService
    {
        [Serializable]
        private sealed class Entry
        {
            public string key = "";
            public string value = "";
        }

        [Serializable]
        private sealed class Catalog
        {
            public Entry[] entries = Array.Empty<Entry>();
        }

        private readonly Dictionary<string, Dictionary<string, string>> catalogs =
            new Dictionary<string, Dictionary<string, string>>();

        public string Language { get; private set; } = "vi";
        public IEnumerable<string> Keys => catalogs[Language].Keys;

        public LocalizationCatalogService()
        {
            // Load both files before showing the HUD. Reject duplicates and
            // blank values so switching language cannot hide a broken label.
            foreach (string language in new[] { "vi", "en" })
            {
                string path = Path.Combine(Application.streamingAssetsPath, "Localization", language + ".json");
                Catalog catalog = JsonUtility.FromJson<Catalog>(File.ReadAllText(path));
                if (catalog?.entries == null || catalog.entries.Length == 0)
                    throw new InvalidDataException("Empty catalog: " + language);
                var labels = new Dictionary<string, string>();
                foreach (Entry entry in catalog.entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.key) || string.IsNullOrWhiteSpace(entry.value))
                        throw new InvalidDataException("Invalid localization entry: " + language);
                    labels.Add(entry.key, entry.value);
                }
                catalogs.Add(language, labels);
            }
        }

        public void Toggle() => Language = Language == "vi" ? "en" : "vi";

        public string Get(string key)
        {
            if (key != null && catalogs[Language].TryGetValue(key, out string value))
                return value;
            Debug.LogWarning($"[Localization][WARN] Missing localization key language={Language} key={key}");
            return $"[MISSING:{key}]";
        }
    }
}
