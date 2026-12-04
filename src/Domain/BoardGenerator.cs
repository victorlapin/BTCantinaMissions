using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using CustomComponents;
using HBS.Collections;
using LewdableTanks;

namespace BTCantinaMissions.Domain
{
    /// <summary>Generates job board. Pure random — knows nothing about
    /// the player's active jobs.</summary>
    public static class BoardGenerator
    {
        private static readonly Random random = new Random();

        /// <summary>Refreshes the board (monthly or first visit).
        /// Same def can appear multiple times with different resolved targets
        /// (e.g. "Collect Locust" and "Collect Cicada" from one collectMech def).</summary>
        public static void RefreshBoard(StarSystem system)
        {
            if (Core.State.Board == null)
            {
                Core.LogWarning("Board is null, nothing to refresh");
                return;
            }

            Core.State.Board.ClearSlots();

            // v0.10: rumor chains are derived from live contract state — close
            // the ones whose lead/hunt vanished (expiry, vanilla regeneration,
            // cancelled breadcrumbs) before offering anything new
            RumorService.Sweep(system.Sim);

            // Roll services FIRST — each success consumes one board slot
            int serviceCount = RollServices(system);
            // v0.10: rumor offer rolls exactly like a service (one low-chance
            // roll; chain start or next fragment) and consumes a slot too
            serviceCount += RumorService.RollOffer(system);

            var eligible = FilterEligible(system);
            if (eligible.Count == 0)
            {
                Core.Debug($"[BoardGenerator] No eligible defs for {system.Name}, board empty");
                return;
            }

            // Track used (defId, target) pairs to ensure variety on this board
            var usedOnBoard = new HashSet<string>();

            for (int slot = 0; slot < Core.Settings.JobsPerBoard - serviceCount; slot++)
            {
                var def = WeightedPick(eligible);
                if (def == null) break;

                var instance = CreateInstance(def, system.ID, system, usedOnBoard);
                if (instance == null)
                {
                    // All targets of this def exhausted on this board — try another def
                    var alternatives = eligible.Where(d => d != def).ToList();
                    if (alternatives.Count == 0) break;
                    def = WeightedPick(alternatives);
                    if (def == null) break;
                    instance = CreateInstance(def, system.ID, system, usedOnBoard);
                    if (instance == null) continue;
                }

                Core.State.Board.Slots.Add(instance);
                usedOnBoard.Add($"{def.Id}|{instance.ResolvedTarget}");
                Core.Debug($"[BoardGenerator]   + {instance.DisplayString()}");
            }

            Core.Log($"[BoardGenerator] Board for {system.Name}: {Core.State.Board.Slots.Count} job(s) + {serviceCount} service(s)"
                + (Core.State.Board.RumorOffer != null ? " + rumor offer" : ""));
        }

        /// <summary>v0.8: rolls contractor crew availability. Each configured
        /// service type gets an independent BoardChance roll; if it succeeds and
        /// the boost isn't already active, a ServiceEntry is added to the board.
        /// Each success consumes one of the JobsPerBoard slots (contractors
        /// compete with jobs for the player's attention). Returns service count.</summary>
        private static int RollServices(StarSystem system)
        {
            var sim = system.Sim;
            if (Core.Settings?.Services == null) return 0;
            int count = 0;

            foreach (var kvp in Core.Settings.Services)
            {
                var type = kvp.Key;
                var cfg = kvp.Value;
                if (cfg == null || cfg.BoardChance <= 0) continue;

                // skip if boost is already active
                if (RewardService.IsServiceActive(sim, type))
                {
                    Core.Debug($"[BoardGenerator] Service {type}: boost active, skipped");
                    continue;
                }

                if (random.NextDouble() < cfg.BoardChance)
                {
                    Core.State.Board.ServiceSlots.Add(new ServiceEntry(type));
                    count++;
                    Core.Log($"[BoardGenerator] Service offered: {cfg.DisplayName} ({SimGameState.GetCBillString(cfg.Cost)})");
                }
            }
            return count;
        }

        /// <summary>Filters defs by system difficulty and required tags.</summary>
        private static List<CantinaJobDef> FilterEligible(StarSystem system)
        {
            var difficulty = system.Def.GetDifficulty(system.Sim.SimGameMode);
            var result = new List<CantinaJobDef>();

            foreach (var def in JobCatalog.AllDefs)
            {
                if (def.MinSystemDifficulty > difficulty || def.MaxSystemDifficulty < difficulty)
                    continue;
                if (def.RequiredSystemTags != null && def.RequiredSystemTags.Count > 0)
                {
                    var hasAll = def.RequiredSystemTags.All(tag => system.Tags.Contains(tag));
                    if (!hasAll) continue;
                }
                result.Add(def);
            }

            return result;
        }

        /// <summary>Single weighted random pick (with replacement — same def can be picked again).</summary>
        private static CantinaJobDef WeightedPick(List<CantinaJobDef> pool)
        {
            if (pool.Count == 0) return null;
            var totalWeight = pool.Sum(d => d.Weight);
            var roll = random.Next(totalWeight);
            var cumulative = 0;
            for (var i = 0; i < pool.Count; i++)
            {
                cumulative += pool[i].Weight;
                if (roll < cumulative) return pool[i];
            }
            return pool[pool.Count - 1];
        }

        /// <summary>Creates a JobInstance, resolving a target from pools.
        /// Skips targets already used on this board to ensure variety.</summary>
        private static JobInstance CreateInstance(CantinaJobDef def, string systemId,
            StarSystem system, HashSet<string> usedOnBoard)
        {
            var pool = ResolveTargetPool(def, system);
            string target = null;

            if (pool != null && pool.Count > 0)
            {
                var available = pool.Where(t => !usedOnBoard.Contains($"{def.Id}|{t}")).ToList();
                if (available.Count == 0) return null;
                target = available[random.Next(available.Count)];
            }
            else if (usedOnBoard.Contains($"{def.Id}|"))
            {
                // Fixed-mode def already on this board
                return null;
            }
            var name = def.Name;
            if (target != null && name.Contains("{target}"))
                name = name.Replace("{target}", ResolveDisplayName(def, target));

            var targetCount = random.Next(def.MinTargetCount, def.MaxTargetCount + 1);

            return new JobInstance(def.Id, target, name, targetCount, systemId);
        }

        /// <summary>Effective target pool for a def on a given system.
        /// DestroyFaction with FactionSource=OwnerEnemies derives candidates from
        /// the system owner's Enemies list (FactionDef.Enemies — exactly the
        /// factions whose contracts spawn in this region); FactionPool is the
        /// fallback for owners with no eligible enemies. All faction targets are
        /// filtered: must resolve to a real faction, must not be on the pack's
        /// ExcludedFactions blacklist. Everything else uses the def's static
        /// pools unchanged.</summary>
        private static List<string> ResolveTargetPool(CantinaJobDef def, StarSystem system)
        {
            var pool = def.GetTargetPool();
            if (def.ObjectiveType != ObjectiveType.DestroyFaction)
                return pool;

            if (def.FactionSource == FactionSourceType.OwnerEnemies)
            {
                var ownerDef = system?.OwnerValue?.FactionDef;
                if (ownerDef?.Enemies != null && ownerDef.Enemies.Length > 0)
                {
                    var candidates = new List<string>();
                    foreach (var enemy in ownerDef.Enemies)
                    {
                        if (!candidates.Contains(enemy))
                            candidates.Add(enemy);
                    }

                    // Narrowing: keep only enemies this system can actually field as
                    // contract targets. A bare Enemies list is map-wide lore (far
                    // broader than the region); ContractTargetIDList is the live
                    // "who fights here" list the game generates contracts against —
                    // and WarTechIIC rewrites it on ownership flips, so the board
                    // follows the war. Empty intersection falls back to full Enemies.
                    var targets = system?.Def?.ContractTargetIDList;
                    if (targets != null && targets.Count > 0)
                    {
                        var local = candidates.Where(c => targets.Contains(c)).ToList();
                        if (local.Count > 0)
                        {
                            Core.Debug($"[BoardGenerator] OwnerEnemies: {system.Name} owner {ownerDef.Name}: " +
                                       $"{candidates.Count} enemies, {targets.Count} local contract targets -> {local.Count} candidate(s)");
                            candidates = local;
                        }
                        else
                        {
                            Core.Debug($"[BoardGenerator] OwnerEnemies: {system.Name} intersection with local " +
                                       $"targets empty, keeping full Enemies list ({candidates.Count})");
                        }
                    }

                    if (candidates.Count > 0)
                        pool = candidates;
                }
            }

            return FilterFactions(pool);
        }

        /// <summary>Drops faction ids that don't resolve to a real faction or are
        /// blacklisted in settings. Keeps the pool null-safe.</summary>
        private static List<string> FilterFactions(List<string> pool)
        {
            if (pool == null || pool.Count == 0) return pool;

            var excluded = Core.Settings?.ExcludedFactions;
            var result = new List<string>();
            foreach (var id in pool)
            {
                var fv = FactionEnumeration.GetFactionByName(id);
                if (fv == null || !fv.IsRealFaction)
                {
                    Core.Debug($"[BoardGenerator] Faction '{id}' is not a real faction, dropped");
                    continue;
                }
                if (excluded != null && excluded.Contains(id))
                {
                    Core.Debug($"[BoardGenerator] Faction '{id}' is excluded by settings, dropped");
                    continue;
                }
                result.Add(id);
            }
            return result;
        }

        /// <summary>Re-resolves display names for all persisted jobs (active list +
        /// board slots). Called on save load: ResolvedName is persisted, so jobs saved
        /// while a name source was unavailable (e.g. the vehicle registry not yet
        /// populated) would otherwise carry the raw target string forever.</summary>
        public static void RefreshDisplayNames(SimGameState sim)
        {
            // the caller passes the rehydrating instance: BattleTechGame.Simulation
            // may not be assigned yet at Rehydrate time
            var dm = sim?.DataManager;
            if (dm == null) return;

            var changed = 0;
            void Refresh(JobInstance job)
            {
                var def = JobCatalog.GetDef(job.DefId);
                if (def == null || !def.Name.Contains("{target}")) return;
                var fresh = def.Name.Replace("{target}", ResolveDisplayName(def, job.ResolvedTarget));
                if (fresh != job.ResolvedName)
                {
                    job.ResolvedName = fresh;
                    changed++;
                }
            }

            foreach (var job in Core.State.ActiveJobs) Refresh(job);
            if (Core.State.Board?.Slots != null)
                foreach (var job in Core.State.Board.Slots) Refresh(job);

            if (changed > 0)
                Core.Log($"[Load] Display names refreshed for {changed} job(s)");
        }

        /// <summary>Resolves the human-readable display name for a pool target
        /// by looking up actual game data via DataManager. Falls back to
        /// simple humanization if lookup fails.</summary>
        private static string ResolveDisplayName(CantinaJobDef def, string target)
        {
            var dm = UnityGameInstance.BattleTechGame.Simulation.DataManager;
            if (dm == null) return FallbackHumanize(target);

            switch (def.ObjectiveType)
            {
                case ObjectiveType.CollectMech:
                case ObjectiveType.CollectMechParts:
                case ObjectiveType.DestroyChassis:
                    {
                        var name = FindChassisName(dm, target);
                        if (name != null) return name;
                        break;
                    }
                case ObjectiveType.CollectItems:
                    {
                        // explicit catalog from the def — the ID prefix is not reliable
                        // for modded items (e.g. Gear_Engine_* in the HeatSink store)
                        var entry = def.FindItemTarget(target);
                        var name = entry != null ? ItemCatalog.LookupName(dm, target, entry.ItemType) : null;
                        if (name != null) return name;
                        break;
                    }
                case ObjectiveType.DestroyTagged:
                    {
                        // "unit_vtol" → strip prefix, capitalize
                        if (target.StartsWith("unit_"))
                            return FallbackHumanize(target);
                        break;
                    }
                case ObjectiveType.DestroyFaction:
                    {
                        // "Kurita" → "Kuritan" (demonym) → "Draconis Combine" (Name)
                        var factionDef = FactionEnumeration.GetFactionByName(target)?.FactionDef;
                        var demonym = factionDef?.CapitalizedDemonym;
                        if (!string.IsNullOrEmpty(demonym)) return demonym;
                        var factionName = factionDef?.Name;
                        if (!string.IsNullOrEmpty(factionName)) return factionName;
                        break;
                    }
            }

            return FallbackHumanize(target);
        }

        /// <summary>Display-name cache per chassis family — FindChassisName scans the
        /// whole ChassisDefs store (thousands of entries in modded games) twice per call.</summary>
        private static readonly Dictionary<string, string> chassisNameCache = new Dictionary<string, string>();

        /// <summary>Finds a chassis display name by family. Two passes:
        /// 1) exact prefix match with sub-family exclusion (wasp ≠ wasp_lam)
        /// 2) normalized match: strip _ and - from both sides (hermesii → hermes_ii)</summary>
        private static string FindChassisName(BattleTech.Data.DataManager dm, string target)
        {
            if (chassisNameCache.TryGetValue(target, out var cached))
                return cached;

            var name = FindChassisNameUncached(dm, target);
            // cache positive results only: a null often means "registry not populated
            // yet" (the sim DataManager may not carry VehicleDefs until something loads
            // them) — caching it would pin the raw fallback forever
            if (name != null)
                chassisNameCache[target] = name;
            return name;
        }

        private static string FindChassisNameUncached(BattleTech.Data.DataManager dm, string target)
        {
            // Pass 1: exact prefix, skip sub-families (variant code starts uppercase)
            var prefix = $"chassisdef_{target}_";
            foreach (var kvp in dm.ChassisDefs)
            {
                if (!kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                var rest = kvp.Key.Substring(prefix.Length);
                if (string.IsNullOrEmpty(rest) || char.IsLower(rest[0]))
                    continue; // sub-family like "lam_", "iic_"
                var name = kvp.Value.Description?.Name;
                if (!string.IsNullOrEmpty(name))
                    return name;
            }

            // Pass 2: normalized — strip separators from both sides
            var normalizedTarget = NormalizeChassisKey(target);
            foreach (var kvp in dm.ChassisDefs)
            {
                if (!kvp.Key.StartsWith("chassisdef_", StringComparison.OrdinalIgnoreCase))
                    continue;
                var rest = kvp.Key.Substring("chassisdef_".Length);
                // Find variant code start (first uppercase char)
                int variantStart = -1;
                for (int i = 0; i < rest.Length; i++)
                {
                    if (char.IsUpper(rest[i])) { variantStart = i; break; }
                }
                if (variantStart <= 0) continue;
                var familyPart = rest.Substring(0, variantStart).TrimEnd('_');
                if (NormalizeChassisKey(familyPart) == normalizedTarget)
                {
                    var name = kvp.Value.Description?.Name;
                    if (!string.IsNullOrEmpty(name))
                        return name;
                }
            }

            // Pass 3: vehicles (LewdableTanks) — vehicle families are PrefabIDs, not
            // chassisdef id prefixes; match via VAssemblyVariant and take the real
            // vehicle chassis display name
            if (Integrations.IsLT)
            {
                var vehicleName = FindVehicleChassisName(dm, target);
                if (!string.IsNullOrEmpty(vehicleName))
                    return vehicleName;
            }

            return null;
        }

        /// <summary>Vehicle display name by family (PrefabID): scans VehicleDefs and
        /// matches VAssemblyVariant. LT types are isolated here for soft-dependency JIT;
        /// fail-soft against LT version drift. Runs once per family (chassisNameCache).</summary>
        private static string FindVehicleChassisName(BattleTech.Data.DataManager dm, string target)
        {
            var scanned = 0;
            var withVariant = 0;
            try
            {
                foreach (var kvp in dm.VehicleDefs)
                {
                    scanned++;
                    var chassis = kvp.Value?.Chassis;
                    if (chassis == null) continue;

                    var prefab = chassis.GetComponent<VAssemblyVariant>()?.PrefabID;
                    if (prefab == null) continue;
                    withVariant++;

                    if (!string.Equals(prefab, target, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var name = chassis.Description?.Name;
                    if (!string.IsNullOrEmpty(name))
                        return name;
                }
            }
            catch (Exception e)
            {
                Core.LogWarning($"[BoardGenerator] LewdableTanks API drift: {e.GetType().Name}: {e.Message}");
            }

            Core.Debug($"[BoardGenerator] vehicle name miss for '{target}': scanned={scanned}, withVariant={withVariant}");
            return null;
        }

        /// <summary>Normalizes a chassis key fragment: lowercase, strip _ and -.</summary>
        private static string NormalizeChassisKey(string s)
        {
            return s?.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant() ?? "";
        }

        /// <summary>Splits a composite target ("unit_mech&unit_light") into individual tags.</summary>
        public static string[] SplitTarget(string target)
        {
            return target?.Split('&') ?? new string[0];
        }

        /// <summary>Checks if a unit's tags match a target (all tags in a composite entry must be present).</summary>
        public static bool MatchesTarget(TagSet unitTags, string target)
        {
            var parts = SplitTarget(target);
            foreach (var tag in parts)
                if (!unitTags.Contains(tag.Trim()))
                    return false;
            return true;
        }

        /// <summary>Humanizes a target by stripping unit_ prefixes, capitalizing, joining with spaces.
        /// "unit_legendary&unit_assault&unit_mech" → "Legendary Assault Mech".</summary>
        private static string FallbackHumanize(string target)
        {
            if (string.IsNullOrEmpty(target)) return target;

            var parts = SplitTarget(target);
            var words = new List<string>();

            foreach (var part in parts)
            {
                var tag = part.Trim();
                if (Core.Settings.DisplayNameTagOverrides != null && Core.Settings.DisplayNameTagOverrides.TryGetValue(tag, out var known))
                {
                    words.Add(known);
                    continue;
                }
                var s = tag;
                if (s.StartsWith("unit_")) s = s.Substring(5);
                if (string.IsNullOrEmpty(s)) continue;
                words.Add(char.ToUpper(s[0]) + s.Substring(1));
            }

            return string.Join(" ", words);
        }
    }
}
