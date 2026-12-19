using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using BattleTech.UI;
using BTCantinaMissions.UI;
using HBS;

namespace BTCantinaMissions.Domain
{
    /// <summary>Rumor chain logic (v0.10): MW5-style mech rumors sold on cantina
    /// boards — collect fragments, receive a lead (travel-only pointer), fly
    /// there, hunt the exact 'Mech in a spawned Assassinate contract.
    /// Board/ledger rendering lives here too, as the single source of tier
    /// texts (paid information only).</summary>
    public static class RumorService
    {
        private static readonly Random random = new Random();
        private static bool poolLoadRequested;

        /// <summary>Pending decoration context for the AddContract postfix
        /// (H10): our own AddContract call runs the patch before control
        /// returns here, and the chain's contract Guid is only known after —
        /// so the patch reads the chain from these fields instead.</summary>
        internal static RumorChain PendingLead;
        internal static RumorChain PendingHunt;

        public static bool Enabled => Core.Settings?.Rumors?.Enabled == true;

        // ── Board roll ────────────────────────────────────────────────

        /// <summary>Rolls a rumor offer for the board being refreshed. One roll
        /// per refresh covers both kinds: a chain start (no collecting chain)
        /// or the next fragment (chain active — the same cantina is allowed;
        /// pacing is the low BoardChance, not travel rules). Success consumes
        /// one board slot, exactly like contractor crews. Returns slot cost.</summary>
        public static int RollOffer(StarSystem system)
        {
            if (!Enabled) return 0;
            var def = RumorCatalog.Def;
            if (def == null || def.BoardChance <= 0) return 0;
            if (def.TargetMechs == null || def.TargetMechs.Count == 0) return 0;

            var sim = system.Sim;
            if (sim == null) return 0;
            EnsurePoolLoaded(sim);

            if (random.NextDouble() >= def.BoardChance) return 0;

            // Build the offer menu: a fragment offer per collecting chain, plus
            // a chain start while below the cap — uniform pick. Several chains
            // collecting at once is the norm (MaxCollectingChains, default 2):
            // an unwanted chain never blocks new rumors from appearing.
            var chains = Core.State.CollectingChains;
            var options = chains.Cast<object>().ToList();
            if (chains.Count < Core.Settings.Rumors.MaxCollectingChains)
                options.Add(null); // null = chain start

            var pick = options[random.Next(options.Count)];
            if (pick is RumorChain picked)
            {
                Core.State.Board.RumorOffer = RumorOffer.ForChain(picked);
                Core.Log($"[Rumor] Fragment offer: {picked.TargetMechDefId} " +
                    $"({picked.FragmentsBought + 1}/{def.FragmentsRequired})");
                return 1;
            }

            // Chain start: roll a spawnable target NOW — the check runs before
            // the rumor is published, not when it is bought
            var target = PickTarget(sim, def);
            if (target == null)
            {
                Core.Debug("[Rumor] Roll succeeded but no spawnable target — no offer");
                return 0;
            }

            Core.State.Board.RumorOffer = new RumorOffer(target);
            Core.Log($"[Rumor] Chain-start offer published: {target}");
            return 1;
        }

        /// <summary>Picks a random pool target that is spawnable right now and
        /// not already pursued by an unresolved chain.</summary>
        private static string PickTarget(SimGameState sim, CantinaRumorDef def)
        {
            var taken = new HashSet<string>(
                Core.State.OpenRumors.Select(c => c.TargetMechDefId),
                StringComparer.OrdinalIgnoreCase);
            var candidates = def.TargetMechs
                .Where(id => !taken.Contains(id))
                .Where(id => IsSpawnable(sim, id))
                .ToList();
            if (candidates.Count == 0) return null;
            return candidates[random.Next(candidates.Count)];
        }

        /// <summary>Mirrors the engine's own unit gate
        /// (TagSetQueryExtensions.CanRandomlySelectUnitDef): MinAppearanceDate
        /// must have arrived and the company must carry every
        /// RequiredToSpawnCompanyTags entry (e.g. clantech_available).
        /// A def absent from the DataManager (optional content package not
        /// installed, or a typo) is skipped silently — expected condition in
        /// modpacks with optional components; debug-log only.</summary>
        public static bool IsSpawnable(SimGameState sim, string mechDefId)
        {
            var dm = sim.DataManager;
            if (dm == null) return false;
            if (!dm.MechDefs.Exists(mechDefId))
            {
                Core.Debug($"[Rumor] {mechDefId}: not in the DataManager (optional content not installed?) — skipped");
                return false;
            }
            var mechDef = dm.MechDefs.Get(mechDefId);
            if (mechDef == null) return false;

            if (mechDef.MinAppearanceDate != null && sim.CurrentDate < mechDef.MinAppearanceDate)
            {
                Core.Debug($"[Rumor] {mechDefId}: MinAppearanceDate {mechDef.MinAppearanceDate} not reached");
                return false;
            }
            var required = mechDef.RequiredToSpawnCompanyTags;
            if (required != null && required.Count > 0 && !sim.CompanyTags.ContainsAll(required))
            {
                Core.Debug($"[Rumor] {mechDefId}: missing RequiredToSpawnCompanyTags");
                return false;
            }
            return true;
        }

        /// <summary>Pool mechdefs are lazy-loaded; page them in once so the
        /// spawnability check and tier rendering see real defs. Missing defs
        /// simply fail the check until they arrive.</summary>
        private static void EnsurePoolLoaded(SimGameState sim)
        {
            if (poolLoadRequested) return;
            var def = RumorCatalog.Def;
            var missing = def.TargetMechs
                .Where(id => !sim.DataManager.MechDefs.Exists(id))
                .ToList();
            if (missing.Count == 0)
            {
                poolLoadRequested = true;
                return;
            }
            try
            {
                var request = sim.DataManager.CreateLoadRequest(null, false);
                foreach (var id in missing)
                    request.AddLoadRequest<MechDef>(BattleTechResourceType.MechDef, id, null, false);
                request.ProcessRequests(10U);
                Core.Log($"[Rumor] Paged in {missing.Count} pool mechdef(s)");
            }
            catch (Exception e)
            {
                Core.LogWarning($"[Rumor] Pool load request failed: {e.Message}");
            }
            poolLoadRequested = true;
        }

        // ── Purchase ──────────────────────────────────────────────────

        public enum BuyResult { Success, NoOffer, NoFunds, InvalidTarget, NotEnabled }

        /// <summary>Buys the offered fragment: starts a chain (offer target) or
        /// advances the collecting one. The final fragment completes the chain
        /// and issues the lead — the collection slot frees immediately
        /// ("we did our part": not flying or not taking the hunt is the
        /// player's problem, the mod stops waiting).</summary>
        public static BuyResult BuyFragment(SimGameState sim, out int cost, out bool leadIssued)
        {
            cost = 0;
            leadIssued = false;
            if (!Enabled) return BuyResult.NotEnabled;

            var def = RumorCatalog.Def;
            var offer = Core.State.Board?.RumorOffer;
            if (def == null || offer == null) return BuyResult.NoOffer;

            // Fragment offers carry their chain id; chain starts carry the
            // rolled target. A fragment offer whose chain vanished from state
            // (should not happen — Collecting chains are never swept) is a
            // dead offer, not a fallback onto another chain.
            RumorChain chain = null;
            if (!string.IsNullOrEmpty(offer.ChainId))
            {
                chain = Core.State.FindChain(offer.ChainId);
                if (chain == null || chain.Status != RumorStatus.Collecting)
                    return BuyResult.NoOffer;
            }
            if (chain == null)
            {
                if (string.IsNullOrEmpty(offer.PendingTarget) || !IsSpawnable(sim, offer.PendingTarget))
                    return BuyResult.InvalidTarget;
                chain = new RumorChain(offer.PendingTarget);
                Core.State.RumorChains.Add(chain);
                Core.Log($"[Rumor] Chain started: {chain.TargetMechDefId}");
            }

            cost = def.FragmentCostAt(chain.FragmentsBought);
            if (sim.Funds < cost) return BuyResult.NoFunds;

            sim.AddFunds(-cost, "CantinaRumor", true, false);
            chain.FragmentsBought++;
            Core.State.Board.RumorOffer = null;
            Core.Log($"[Rumor] Fragment {chain.FragmentsBought}/{def.FragmentsRequired} bought " +
                $"({SimGameState.GetCBillString(cost)}), target {chain.TargetMechDefId}");

            if (chain.FragmentsBought >= def.FragmentsRequired)
            {
                IssueLead(sim, chain);
                leadIssued = chain.Status != RumorStatus.Collecting;
            }
            return BuyResult.Success;
        }

        // ── Lead (TravelOnly pointer contract) ────────────────────────

        /// <summary>Completes a chain: rolls the target system fresh (less
        /// stale under WarTechIIC flips), spawns the lead, frees the
        /// collection slot. "mod's job ends at handover".</summary>
        private static void IssueLead(SimGameState sim, RumorChain chain)
        {
            var system = PickTargetSystem(sim, chain);
            if (system == null)
            {
                chain.Status = RumorStatus.Resolved;
                Core.LogWarning("[Rumor] No candidate system for the lead — chain closed cold");
                return;
            }
            chain.TargetSystemId = system.ID;
            chain.Status = RumorStatus.LeadIssued;

            var data = new SimGameState.AddContractData
            {
                ContractName = Core.Settings.Rumors.LeadContractId,
                Employer = Core.Settings.Rumors.EmployerFaction,
                Target = ResolveTargetFaction(system),
                TargetSystem = system.ID
            };
            PendingLead = chain;
            Contract contract;
            try
            {
                contract = sim.AddContract(data);
            }
            finally
            {
                PendingLead = null;
            }
            if (contract == null)
            {
                chain.Status = RumorStatus.Resolved;
                Core.LogWarning($"[Rumor] AddContract rejected the lead for {system.Name} — chain closed cold");
                return;
            }
            // TravelOnly contracts never receive an engine guid — AddTravelContract
            // skips SetGuid (only the system-contract branch of AddContract assigns
            // one), so GUID is null here and null.ToString() killed the buy
            // callback with the contract already spawned (field bug 18.12). Stamp
            // our own handle: nothing in the engine matches travel contracts by
            // guid, so a private one is free.
            if (string.IsNullOrEmpty(contract.GUID))
                contract.SetGuid(Guid.NewGuid().ToString());
            chain.LeadGuid = contract.GUID;
            Core.Log($"[Rumor] Lead issued: {chain.TargetMechDefId} → {system.Name} (guid {chain.LeadGuid})");
            Notifications.OnRumorLeadIssued(TargetName(sim, chain));
        }

        /// <summary>Candidate systems for the hunt, nearest-first ladder:
        /// difficulty band around the target's weight class (the hunt should
        /// be a fight, not a cakewalk) AND within LeadMaxDistance of the
        /// player; each constraint is dropped in turn when its pool is empty.
        /// An unrestricted roll on a 2888-system map is a trip half a map
        /// wide — the first Naryn lead (field bug 18.12).</summary>
        private static StarSystem PickTargetSystem(SimGameState sim, RumorChain chain)
        {
            var weightClass = TargetWeightClass(sim, chain);
            var maxDistance = Core.Settings.Rumors.LeadMaxDistance;
            // Def.Position is FakeVector3? — copy the value once, gate on HasValue
            var hereOpt = sim.CurSystem?.Def?.Position;
            var useDistance = maxDistance > 0 && hereOpt.HasValue;
            var here = hereOpt.GetValueOrDefault();

            var bandNear = new List<StarSystem>();
            var near = new List<StarSystem>();
            var band = new List<StarSystem>();
            var all = new List<StarSystem>();
            foreach (var system in sim.StarSystems)
            {
                if (system == null || system.Def == null) continue;
                all.Add(system);
                var inBand = DifficultyBandOk(weightClass, system.Def.GetDifficulty(sim.SimGameMode));
                if (inBand) band.Add(system);
                if (useDistance)
                {
                    var p = system.Def.Position;
                    var dx = p.x - here.x;
                    var dy = p.y - here.y;
                    if (dx * dx + dy * dy <= maxDistance * maxDistance)
                    {
                        near.Add(system);
                        if (inBand) bandNear.Add(system);
                    }
                }
                else if (inBand)
                {
                    // no distance cap configured — the band pool is the near pool
                    bandNear.Add(system);
                }
            }

            var candidates =
                bandNear.Count > 0 ? bandNear :
                near.Count > 0 ? near :      // nothing fitting nearby — take the fair fight out of range? no: nearby cakewalk beats a 48-day hike
                band.Count > 0 ? band :
                all;
            Core.Debug($"[Rumor] Lead pool: bandNear {bandNear.Count}, near {near.Count}, band {band.Count}, all {all.Count}");
            return candidates.Count == 0 ? null : candidates[random.Next(candidates.Count)];
        }

        /// <summary>Weight class of a chain's target ('LIGHT'…'ASSAULT'),
        /// straight from the chassisdef.</summary>
        private static string TargetWeightClass(SimGameState sim, RumorChain chain)
        {
            if (chain == null) return null;
            if (!sim.DataManager.MechDefs.Exists(chain.TargetMechDefId)) return null;
            var mechDef = sim.DataManager.MechDefs.Get(chain.TargetMechDefId);
            return mechDef?.Chassis?.weightClass.ToString();
        }

        private static bool DifficultyBandOk(string weightClass, int difficulty)
        {
            // Assault targets on backwaters feel wrong, lights in hellholes too —
            // a loose band keeps the hunt plausible without hard gating
            switch (weightClass)
            {
                case "LIGHT": return difficulty <= 6;
                case "MEDIUM": return difficulty >= 2 && difficulty <= 9;
                case "HEAVY": return difficulty >= 4;
                case "ASSAULT": return difficulty >= 5;
                default: return true;
            }
        }

        /// <summary>OpFor for the contracts: a random faction this system can
        /// actually field as a contract target (the engine's own "who fights
        /// here" list — follows WarTechIIC flips); fallback = system owner.</summary>
        private static string ResolveTargetFaction(StarSystem system)
        {
            var targets = system?.Def?.ContractTargetIDList;
            if (targets != null && targets.Count > 0)
                return targets[random.Next(targets.Count)];
            return system?.OwnerValue?.Name ?? Core.Settings.Rumors.TargetFactionFallback;
        }

        // ── Hunt (spawned on lead completion) ─────────────────────────

        /// <summary>Called by H11 (FinishCompleteBreadcrumbProcess) when the
        /// player closes our lead on arrival: spawns the hunt Assassinate into
        /// the current system. The player is standing right there — no travel
        /// flow needed, negotiation and drop are immediate.
        /// Returns true when a hunt was spawned.</summary>
        public static bool OnLeadCompleted(SimGameState sim, string leadGuid)
        {
            // null guid identifies nothing — skip the guid match or every
            // guid-less chain (vanilla breadcrumbs complete with null too)
            // would latch onto it
            var chain = leadGuid != null
                ? Core.State.RumorChains.FirstOrDefault(
                    c => c.Status == RumorStatus.LeadIssued && c.LeadGuid == leadGuid)
                : null;
            if (chain == null)
            {
                // guid miss → "the lead that points here": our stamp can be
                // dropped by a save/load cycle, and chains bought before the
                // 18.12 fix carry no LeadGuid at all. Arrival system is the
                // lead's own target, so this is exact; first match wins on
                // the rare two-chains-one-system pair.
                var here = sim.CurSystem?.ID;
                if (here != null)
                    chain = Core.State.RumorChains.FirstOrDefault(
                        c => c.Status == RumorStatus.LeadIssued && c.TargetSystemId == here);
            }
            if (chain == null) return false; // not ours or already handled (idempotency)

            // The system's FIRST contract fetch (the loading flash on the first
            // command center entry) Clear()s SystemContracts and regenerates
            // them (GeneratePotentialContracts(clearExisting: true)) — a hunt
            // spawned before it is wiped (immediate-Proceed path, field note
            // 19.12; the Start-on-stub path worked because the player had
            // already opened the board). Chain after the fetch.
            if (!sim.CurSystem.InitialContractsFetched)
            {
                Core.Debug("[Rumor] Initial contracts not fetched yet — hunt spawn deferred");
                sim.CurSystem.GenerateInitialContracts(() => SpawnHunt(sim, chain));
            }
            else
            {
                SpawnHunt(sim, chain);
            }
            return true;
        }

        /// <summary>Spawns the hunt Assassinate into the current system. The
        /// player is standing right there — no travel flow needed, negotiation
        /// and drop are immediate. Runs directly, or from the initial-contracts
        /// callback when the arrival raced the system's first fetch.</summary>
        private static void SpawnHunt(SimGameState sim, RumorChain chain)
        {
            if (chain.Status != RumorStatus.LeadIssued) return; // double-fire guard

            var data = new SimGameState.AddContractData
            {
                ContractName = Core.Settings.Rumors.HuntContractId,
                Employer = Core.Settings.Rumors.EmployerFaction,
                Target = ResolveTargetFaction(sim.CurSystem),
                TargetSystem = sim.CurSystem.ID
            };
            PendingHunt = chain;
            Contract contract;
            try
            {
                contract = sim.AddContract(data);
            }
            finally
            {
                PendingHunt = null;
            }
            if (contract == null)
            {
                chain.Status = RumorStatus.Resolved;
                Core.LogWarning("[Rumor] Hunt AddContract failed — chain closed cold");
                return;
            }
            chain.HuntGuid = contract.GUID;
            chain.Status = RumorStatus.HuntSpawned;
            Core.Log($"[Rumor] Hunt spawned on {sim.CurSystem.Name} for {chain.TargetMechDefId} (guid {chain.HuntGuid})");
            Notifications.OnRumorHuntSpawned(TargetName(sim, chain));
            RefreshContractsWidget(sim);
        }

        /// <summary>The command center's contract list is populated at
        /// screen-open only and does not observe AddContract — rebuild it in
        /// place when it is on screen, so the closed lead stub disappears and
        /// the hunt shows up without a manual reopen (field note 18.12).</summary>
        private static void RefreshContractsWidget(SimGameState sim)
        {
            var widget = LazySingletonBehavior<UIManager>.Instance?.Find(
                m => m is SGContractsWidget) as SGContractsWidget;
            if (widget != null && widget.Visible)
                widget.ListContracts(sim.GetAllCurrentlySelectableContracts(true));
        }

        /// <summary>Vanilla AddContract picks the FIRST released map for the
        /// contract type with no biome filter (SimGameState.cs:3150) — a hunt
        /// on a dead martian world came up urban (field note 19.12). Re-roll
        /// in memory over the SAME query AddContract just ran (a second SQL
        /// path could fail invisibly under UCU's CoreCLR shims), keeping only
        /// maps whose biome skin is in the hunt system's SupportedBiomes.
        /// Called from H10 on every hunt materialization, so save-restored
        /// hunts re-roll too.</summary>
        internal static void RerollHuntMap(SimGameState sim, Contract contract)
        {
            try
            {
                StarSystem system = null;
                if (!string.IsNullOrEmpty(contract.TargetSystem))
                    sim.StarSystemDictionary.TryGetValue(contract.TargetSystem, out system);
                system = system ?? sim.CurSystem;
                var def = system?.Def;
                if (def == null) return;

                var typeId = contract.ContractTypeValue.ID;
                var pool = MetadataDatabase.Instance
                    .GetReleasedMapsAndEncountersByContractTypeAndOwnership(typeId, false)
                    .Where(m => m.Encounters != null && m.Encounters.Length > 0
                        && def.SupportedBiomes.Contains((Biome.BIOMESKIN)m.Map.BiomeSkinID))
                    .ToList();
                if (pool.Count == 0)
                {
                    Core.LogWarning($"[H10] No biome-fit map for a hunt on {system.Name} — keeping the vanilla pick");
                    return;
                }
                var me = pool[random.Next(pool.Count)];
                var layer = me.Encounters[random.Next(me.Encounters.Length)];
                contract.mapName = me.Map.MapName;
                contract.mapPath = me.Map.MapPath;
                contract.encounterObjectGuid = layer.EncounterLayerGUID;
                // the command center list shows ContractBiome, derived from the
                // vanilla [0] pick at construction — it must follow the re-roll
                // too, or the hunt lists as urban while dropping martian
                contract.SetBiomeSkin((Biome.BIOMESKIN)me.Map.BiomeSkinID);
                Core.Debug($"[H10] Hunt map re-rolled: {contract.mapName} on {system.Name}");
            }
            catch (Exception e)
            {
                Core.LogException("[H10] Hunt map re-roll failed", e);
            }
        }

        /// <summary>Called by the Contract.CompleteContract postfix: any outcome
        /// of the hunt (Victory/Defeat/Retreat) closes the chain — the same
        /// "kills count regardless" philosophy as cantina kill jobs.</summary>
        public static void OnHuntCompleted(Contract contract)
        {
            var guid = contract?.GUID;
            if (guid == null) return;
            var chain = Core.State.RumorChains.FirstOrDefault(
                c => c.Status == RumorStatus.HuntSpawned && c.HuntGuid == guid);
            if (chain == null) return;
            chain.Status = RumorStatus.Resolved;
            Core.Log($"[Rumor] Hunt completed, chain resolved: {chain.TargetMechDefId}");
        }

        /// <summary>Post-load redecoration. Contract.Hydrate rebuilds Override
        /// from the stored template on every load (Contract.cs:680, Override is
        /// not save-serialized) — wiping the runtime texts and the target-mech
        /// substitution. The map fields survive (serialized), so the redeco
        /// pass skips the map re-roll. Called from the SimGameState rehydrate
        /// postfix, after the CustomSaveBlock state is back.</summary>
        public static void ReapplyContractDecorations(SimGameState sim)
        {
            if (!Enabled) return;
            foreach (var chain in Core.State.RumorChains)
            {
                try
                {
                    if (chain.Status == RumorStatus.LeadIssued && !string.IsNullOrEmpty(chain.LeadGuid))
                    {
                        var lead = FindContractByGuid(sim, chain.LeadGuid);
                        if (lead != null)
                            Patches.SimGameState_AddContract_RumorPatch.DecorateLead(sim, lead);
                    }
                    else if (chain.Status == RumorStatus.HuntSpawned && !string.IsNullOrEmpty(chain.HuntGuid))
                    {
                        var hunt = FindContractByGuid(sim, chain.HuntGuid);
                        if (hunt != null)
                            Patches.SimGameState_AddContract_RumorPatch.DecorateHunt(sim, hunt, rerollMap: false);
                    }
                }
                catch (Exception e)
                {
                    Core.LogException($"[Rumor] Redecoration failed for {chain.ChainId}", e);
                }
            }
        }

        /// <summary>Live contract lookup by guid: system lists, global list,
        /// the taken one and the active breadcrumb.</summary>
        private static Contract FindContractByGuid(SimGameState sim, string guid)
        {
            if (sim.SelectedContract?.GUID == guid) return sim.SelectedContract;
            if (sim.HasTravelContract && sim.ActiveTravelContract?.GUID == guid) return sim.ActiveTravelContract;
            var global = sim.GlobalContracts.FirstOrDefault(c => c != null && c.GUID == guid);
            if (global != null) return global;
            foreach (var system in sim.StarSystems)
            {
                var found = system?.SystemContracts?.FirstOrDefault(c => c != null && c.GUID == guid);
                if (found != null) return found;
            }
            return null;
        }

        // ── Sweep (refresh / load) ────────────────────────────────────

        /// <summary>Closes chains whose contract vanished without completion:
        /// an unaccepted lead expired (usesExpiration), an unaccepted hunt was
        /// purged by the game's system-contract regeneration, or a breadcrumb
        /// was cancelled mid-flight (FailBreadcrumb). Display is derived from
        /// live state — "derive, don't track".</summary>
        public static void Sweep(SimGameState sim)
        {
            if (!Enabled) return;
            foreach (var chain in Core.State.RumorChains)
            {
                if (chain.Status == RumorStatus.LeadIssued && !LeadAlive(sim, chain))
                {
                    chain.Status = RumorStatus.Resolved;
                    Core.Log($"[Rumor] Trail went cold (lead gone): {chain.TargetMechDefId}");
                    Notifications.RumorTrailCold(TargetName(sim, chain));
                }
                else if (chain.Status == RumorStatus.HuntSpawned && !ContractAlive(sim, chain.HuntGuid, expectHunt: true))
                {
                    chain.Status = RumorStatus.Resolved;
                    Core.Log($"[Rumor] Trail went cold (hunt gone): {chain.TargetMechDefId}");
                    Notifications.RumorTrailCold(TargetName(sim, chain));
                }
            }
        }

        /// <summary>Lead liveness with a safety net: travel contracts carry no
        /// engine guid and our stamp may not survive a save/load — while any of
        /// our lead contracts still targets the chain's system, the trail is
        /// walkable. Also adopts orphaned leads from the pre-18.12 build.</summary>
        private static bool LeadAlive(SimGameState sim, RumorChain chain)
        {
            if (ContractAlive(sim, chain.LeadGuid, expectHunt: false)) return true;
            var leadId = Core.Settings.Rumors.LeadContractId;
            // Contract.TargetSystem is the system id string (save-serialized)
            return sim.GlobalContracts.Any(c => c != null && c.Override != null
                && c.Override.ID == leadId
                && c.TargetSystem == chain.TargetSystemId);
        }

        /// <summary>Live lookup: is a contract with this guid still offered
        /// anywhere (system or global list), taken (SelectedContract), or — for
        /// leads — still the active breadcrumb? A contract that completed goes
        /// through OnHuntCompleted before the sweep ever sees it missing.
        /// Plain string equality: travel contracts have null guids and must
        /// not throw here (the old .ToString() sweeps crashed on the first
        /// vanilla travel contract in the global list).</summary>
        private static bool ContractAlive(SimGameState sim, string guid, bool expectHunt)
        {
            if (string.IsNullOrEmpty(guid)) return false;
            if (!expectHunt && sim.HasTravelContract && sim.ActiveTravelContract?.GUID == guid)
                return true; // en route — never yank an accepted breadcrumb
            if (sim.SelectedContract?.GUID == guid)
                return true; // mid-negotiation
            if (sim.GlobalContracts.Any(c => c.GUID == guid))
                return true;
            foreach (var system in sim.StarSystems)
                if (system.SystemContracts.Any(c => c.GUID == guid))
                    return true;
            return false;
        }

        // ── Rendering (board offer + ledger + contract texts) ─────────

        /// <summary>The chain a fragment offer belongs to (null for chain
        /// starts / dead offers).</summary>
        public static RumorChain OfferChain()
        {
            var offer = Core.State.Board?.RumorOffer;
            if (offer == null || string.IsNullOrEmpty(offer.ChainId)) return null;
            var chain = Core.State.FindChain(offer.ChainId);
            return chain != null && chain.Status == RumorStatus.Collecting ? chain : null;
        }

        /// <summary>Is the current board offer still purchasable? Fragment
        /// offers die with their chain (abandoned); a dead offer renders as
        /// nothing rather than a broken start-offer.</summary>
        public static bool OfferIsAlive()
        {
            var offer = Core.State.Board?.RumorOffer;
            if (offer == null) return false;
            if (string.IsNullOrEmpty(offer.ChainId))
                return !string.IsNullOrEmpty(offer.PendingTarget);
            return OfferChain() != null;
        }

        /// <summary>Tier index of the fragment this offer sells.</summary>
        public static int OfferTierIndex()
        {
            var def = RumorCatalog.Def;
            var chain = OfferChain();
            return chain != null
                ? Math.Min(chain.FragmentsBought, def.FragmentsRequired - 1)
                : 0;
        }

        /// <summary>Price of the fragment the current offer sells (board/confirm
        /// display; the purchase itself re-reads it).</summary>
        public static int FragmentPriceNow()
        {
            var def = RumorCatalog.Def;
            if (def == null || Core.State.Board?.RumorOffer == null) return 0;
            return def.FragmentCostAt(OfferChain()?.FragmentsBought ?? 0);
        }

        /// <summary>Abandons a collecting chain: money spent on its fragments is
        /// gone (the information was received), the chain leaves the ledger and
        /// frees a collection slot; its target becomes available to new chains
        /// again. The escape hatch for "tier 2 revealed the chassis — not
        /// interested".</summary>
        public static bool AbandonChain(string chainId)
        {
            var chain = Core.State.FindChain(chainId);
            if (chain == null || chain.Status != RumorStatus.Collecting) return false;

            Core.State.RumorChains.Remove(chain);
            // a pending fragment offer for this chain dies with it
            var offer = Core.State.Board?.RumorOffer;
            if (offer != null && offer.ChainId == chainId)
                Core.State.Board.RumorOffer = null;
            Core.Log($"[Rumor] Chain abandoned: {chain.TargetMechDefId} ({chain.FragmentsBought} fragment(s) bought)");
            return true;
        }

        /// <summary>Money already sunk into a chain (confirm dialog wording).</summary>
        public static int SpentOnChain(CantinaRumorDef def, RumorChain chain)
        {
            if (def == null || chain == null) return 0;
            var total = 0;
            for (var i = 0; i < chain.FragmentsBought; i++)
                total += def.FragmentCostAt(i);
            return total;
        }

        /// <summary>Display name of a chain's target (UIName with a raw-id
        /// fallback for unpaged defs) — toasts, decorations, single source.</summary>
        public static string TargetName(SimGameState sim, RumorChain chain)
        {
            if (chain == null || string.IsNullOrEmpty(chain.TargetMechDefId))
                return "unknown 'Mech";
            if (sim.DataManager.MechDefs.Exists(chain.TargetMechDefId))
            {
                var mechDef = sim.DataManager.MechDefs.Get(chain.TargetMechDefId);
                if (!string.IsNullOrEmpty(mechDef?.Description?.UIName))
                    return mechDef.Description.UIName;
            }
            return chain.TargetMechDefId;
        }

        /// <summary>Rendered offer titles, cached per offer (OfferId is a fresh
        /// Guid on every board refresh, so a new roll comes with the new
        /// offer). Without the cache the title re-rolled on every MakeOptions
        /// pass — page switches, Takes, staging round-trips — and the board
        /// body, Buy button and confirm dialog showed different variants of
        /// the same rumor (field note 17.12).</summary>
        private static readonly Dictionary<string, string> offerTitleCache =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Title of the offered fragment: random pick from the tier's
        /// pool, placeholders resolved from the target mechdef. Only paid-for
        /// placeholders are substituted (see placeholder white-list).</summary>
        public static string OfferTitle(SimGameState sim)
        {
            var def = RumorCatalog.Def;
            var offer = Core.State.Board?.RumorOffer;
            if (def == null || offer == null) return "";
            if (offerTitleCache.TryGetValue(offer.OfferId, out var cached))
                return cached;

            var tierIndex = OfferTierIndex();
            var tier = Tier(def, tierIndex);
            var title = tier?.Titles != null && tier.Titles.Length > 0
                ? tier.Titles[random.Next(tier.Titles.Length)]
                : "Rumor";
            var targetId = OfferChain()?.TargetMechDefId ?? offer.PendingTarget;
            return offerTitleCache[offer.OfferId] = Resolve(sim, title, targetId, tierIndex, def);
        }

        /// <summary>Rendered ledger lines, cached per chain state (id +
        /// fragments + status) — the title pools are random-picked per
        /// showing, and without the cache the body line and the Abandon
        /// button rolled two different variants of the same rumor (field
        /// note 17.12). The cache key changes on tier advance, so a
        /// newly-revealed tier gets a fresh roll.</summary>
        private static readonly Dictionary<string, string> ledgerLineCache =
            new Dictionary<string, string>();

        /// <summary>Ledger status line for a chain — same tier renderer, so the
        /// ledger can never leak more than the board did.</summary>
        public static string LedgerLine(SimGameState sim, RumorChain chain)
        {
            var def = RumorCatalog.Def;
            if (def == null) return "";
            var cacheKey = $"{chain.ChainId}:{chain.FragmentsBought}:{chain.Status}";
            if (ledgerLineCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var tierIndex = Math.Min(
                chain.Status == RumorStatus.Collecting
                    ? Math.Max(chain.FragmentsBought - 1, 0)
                    : def.FragmentsRequired - 1,
                def.FragmentsRequired - 1);
            var tier = Tier(def, tierIndex);
            var title = tier?.Titles != null && tier.Titles.Length > 0
                ? tier.Titles[random.Next(tier.Titles.Length)]
                : "Rumor";

            switch (chain.Status)
            {
                case RumorStatus.Collecting:
                    // no "ask in cantinas" suffix: the ×2 body line spacing turns any
                    // wrap into a tall gap, and the (n/N) progress already says
                    // the chain is collecting (field note 17.12)
                    return ledgerLineCache[cacheKey] = Resolve(sim, $"Rumor ({chain.FragmentsBought}/{def.FragmentsRequired}): {title}",
                        chain.TargetMechDefId, tierIndex, def);
                case RumorStatus.LeadIssued:
                    return ledgerLineCache[cacheKey] = Resolve(sim, $"Rumor hunt: {title} — travel to {{system}}",
                        chain.TargetMechDefId, def.FragmentsRequired - 1, def, chain.TargetSystemId);
                case RumorStatus.HuntSpawned:
                    return ledgerLineCache[cacheKey] = Resolve(sim, $"Rumor hunt: {title} — contract waiting on {{system}}",
                        chain.TargetMechDefId, def.FragmentsRequired - 1, def, chain.TargetSystemId);
                default:
                    return "";
            }
        }

        private static RumorRevealTier Tier(CantinaRumorDef def, int index)
        {
            if (def.RevealTiers == null || def.RevealTiers.Count == 0) return null;
            return def.RevealTiers[Math.Min(Math.Max(index, 0), def.RevealTiers.Count - 1)];
        }

        /// <summary>Substitutes the placeholders allowed at this tier:
        /// {weight} everywhere, {chassis} from tier 1, {variant}/{system} in
        /// the last tier only (earlier tiers render them empty — enforced leak
        /// protection independent of catalog validation).</summary>
        public static string Resolve(SimGameState sim, string text, string targetMechDefId,
            int tierIndex, CantinaRumorDef def, string systemIdOverride = null)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var isLast = def.FragmentsRequired - 1 <= tierIndex;

            var mechDef = string.IsNullOrEmpty(targetMechDefId)
                ? null
                : (sim.DataManager.MechDefs.Exists(targetMechDefId)
                    ? sim.DataManager.MechDefs.Get(targetMechDefId)
                    : null);
            var chassisName = mechDef?.Chassis?.Description?.Name ?? "";
            var variantName = mechDef?.Description?.UIName ?? targetMechDefId ?? "";
            var weight = mechDef?.Chassis?.weightClass == null
                ? ""
                : Capitalize(mechDef.Chassis.weightClass.ToString());
            var systemName = "";
            if (isLast && !string.IsNullOrEmpty(systemIdOverride))
                systemName = SystemName(sim, systemIdOverride);

            text = text.Replace("{weight}", tierIndex >= 0 ? weight : "");
            text = text.Replace("{chassis}", tierIndex >= 1 ? chassisName : "");
            text = text.Replace("{variant}", isLast ? variantName : "");
            text = text.Replace("{system}", isLast ? systemName : "");
            return text;
        }

        private static string SystemName(SimGameState sim, string systemId)
        {
            if (sim.StarSystemDictionary.TryGetValue(systemId, out var system))
                return system?.Name ?? systemId;
            return systemId;
        }

        private static string Capitalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return char.ToUpper(s[0]) + s.Substring(1).ToLower();
        }
    }
}
