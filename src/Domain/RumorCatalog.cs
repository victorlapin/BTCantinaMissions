using System;
using System.Collections.Generic;
using System.IO;
using BattleTech;
using Newtonsoft.Json;

namespace BTCantinaMissions.Domain
{
    /// <summary>Loads and indexes CantinaRumorDef files from the custom resource
    /// manifest. The FinishedLoading signature (loadOrder + customResources) is
    /// duck-typed by this pack's ModTek build, which scans mod assemblies for
    /// static methods with exactly this shape — same mechanism JobCatalog
    /// relies on (there is no explicit caller in this assembly, verified
    /// 04.12: ModTek.dll exposes FinishedLoadingMods + GetTypesSafe +
    /// GetResourceDictionariesForTypes).</summary>
    public static class RumorCatalog
    {
        private const string ResourceTypeName = "CantinaRumorDef";

        private static readonly Dictionary<string, CantinaRumorDef> defs =
            new Dictionary<string, CantinaRumorDef>();
        private static bool loaded;

        public static int Count => defs.Count;
        public static bool IsLoaded => loaded;
        public static IEnumerable<CantinaRumorDef> AllDefs => defs.Values;

        /// <summary>The single active rumor def (first loaded). The system is
        /// designed around one def per pack.</summary>
        public static CantinaRumorDef Def
        {
            get
            {
                foreach (var def in defs.Values) return def;
                return null;
            }
        }

        public static void FinishedLoading(List<string> loadOrder,
            Dictionary<string, Dictionary<string, VersionManifestEntry>> customResources)
        {
            defs.Clear();
            loaded = false;

            if (customResources == null
                || !customResources.TryGetValue(ResourceTypeName, out var entries)
                || entries.Count == 0)
            {
                Core.LogWarning($"[{nameof(RumorCatalog)}] No '{ResourceTypeName}' resources registered, rumors are disabled");
                loaded = true;
                return;
            }

            foreach (var entry in entries.Values)
                LoadDef(entry);

            loaded = true;
            Core.Log($"[{nameof(RumorCatalog)}] Loaded {defs.Count} CantinaRumorDef(s) from {entries.Count} file(s)");
        }

        private static void LoadDef(VersionManifestEntry entry)
        {
            var path = entry.FilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Core.LogWarning($"[{nameof(RumorCatalog)}] File not found: {path ?? "<null>"} (id={entry.Id})");
                return;
            }

            try
            {
                var def = JsonConvert.DeserializeObject<CantinaRumorDef>(File.ReadAllText(path));
                if (def == null)
                {
                    Core.LogWarning($"[{nameof(RumorCatalog)}] Invalid def (null after parse): {path}");
                    return;
                }
                // the file is the identity — the catalog keys by manifest entry id
                if (defs.ContainsKey(entry.Id))
                {
                    Core.LogWarning($"[{nameof(RumorCatalog)}] Duplicate def id '{entry.Id}', skipping {path}");
                    return;
                }
                if (def.TargetMechs == null || def.TargetMechs.Count == 0)
                {
                    Core.LogWarning($"[{nameof(RumorCatalog)}] Def '{entry.Id}' has an empty TargetMechs pool — " +
                        "it will never produce a rumor offer; fill the pool to enable");
                }

                // Reveal tiers must line up with the fragment count — the board
                // renders tier [FragmentsBought] for the next fragment.
                if (def.RevealTiers == null || def.RevealTiers.Count != def.FragmentsRequired)
                {
                    Core.LogWarning($"[{nameof(RumorCatalog)}] Def '{entry.Id}': RevealTiers count " +
                        $"({def.RevealTiers?.Count ?? 0}) != FragmentsRequired ({def.FragmentsRequired}) — " +
                        "tier rendering will fall back to the nearest entry");
                }
                ValidateTiers(def, path);

                defs.Add(entry.Id, def);
                Core.Debug($"[{nameof(RumorCatalog)}]   {entry.Id}: {def.TargetMechs?.Count ?? 0} target(s), " +
                    $"chance {def.BoardChance}, {def.FragmentsRequired} fragments");
            }
            catch (Exception e)
            {
                Core.LogError($"[{nameof(RumorCatalog)}] Failed to parse {path}: {e.Message}");
            }
        }

        /// <summary>Placeholder white-list per tier index: {weight} from tier 0,
        /// +{chassis} from tier 1, +{variant}/{system} only in the last tier.
        /// A warning (not a rejection) — an illegal placeholder renders empty,
        /// but the author should know the ladder leaks.</summary>
        private static void ValidateTiers(CantinaRumorDef def, string path)
        {
            if (def.RevealTiers == null) return;
            for (var i = 0; i < def.RevealTiers.Count; i++)
            {
                var tier = def.RevealTiers[i];
                if (tier?.Titles == null || tier.Titles.Length == 0) continue;
                var isLast = i == def.RevealTiers.Count - 1;
                foreach (var title in tier.Titles)
                {
                    if (!isLast && (ContainsPlaceholder(title, "variant") || ContainsPlaceholder(title, "system")))
                        Core.LogWarning($"[{nameof(RumorCatalog)}] Tier {i} title uses {{variant}}/{{system}} before the last tier in {path} — " +
                            "the reveal ladder would leak; the placeholders render empty");
                    if (i < 1 && ContainsPlaceholder(title, "chassis"))
                        Core.LogWarning($"[{nameof(RumorCatalog)}] Tier {i} title uses {{chassis}} before tier 1 in {path} — " +
                            "the reveal ladder would leak; the placeholder renders empty");
                }
            }
        }

        private static bool ContainsPlaceholder(string text, string name)
        {
            return text != null && text.IndexOf("{" + name + "}", StringComparison.Ordinal) >= 0;
        }
    }
}
