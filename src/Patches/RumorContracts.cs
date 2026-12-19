using System;
using BattleTech;
using BattleTech.UI;
using BTCantinaMissions.Domain;
using HarmonyLib;
using HBS;

namespace BTCantinaMissions.Patches
{
    /// <summary>H10: decorates our contract templates at AddContract time.
    /// AddContract works on a COPY of the DataManager template, so mutations
    /// are safe — the stored template stays clean for the next chain. Runs for
    /// our own spawns (PendingLead/PendingHunt context) AND for save restores
    /// (contract bits re-run through AddContract with FromSave=true), so the
    /// decoration replays automatically across save/load.</summary>
    [HarmonyPatch(typeof(SimGameState), nameof(SimGameState.AddContract))]
    public static class SimGameState_AddContract_RumorPatch
    {
        public static bool Prepare() => RumorService.Enabled;

        public static void Postfix(SimGameState __instance, SimGameState.AddContractData contractData,
            Contract __result)
        {
            try
            {
                if (__result == null || contractData == null) return;
                var rumors = Core.Settings?.Rumors;
                if (rumors == null) return;

                if (contractData.ContractName == rumors.LeadContractId)
                    DecorateLead(__instance, __result);
                else if (contractData.ContractName == rumors.HuntContractId)
                    DecorateHunt(__instance, __result);
            }
            catch (Exception e)
            {
                Core.LogException("[H10] Rumor contract decoration failed", e);
            }
        }

        internal static void DecorateLead(SimGameState sim, Contract contract)
        {
            var chain = MatchChain(RumorService.PendingLead, sim, contract);
            if (chain == null) return;

            var systemName = sim.StarSystemDictionary.TryGetValue(chain.TargetSystemId, out var system)
                ? system?.Name ?? chain.TargetSystemId
                : chain.TargetSystemId;
            var variant = RumorService.TargetName(sim, chain);

            // Type-47 contracts created via AddTravelContract keep the JSON's
            // travelOnly flag — the template must carry it (see ARCHITECTURE
            // rumors section); texts are plain fields, safe to swap on the copy.
            contract.Override.contractName = "Rumor Lead";
            contract.Override.shortDescription =
                $"The informants were right — a trail worth following. A {variant}-class signature " +
                $"has been tracked to {systemName}. Head there and see it for yourself.";
            contract.Override.longDescription =
                "Every fragment of bar talk, every paid whisper points the same way. " +
                $"The trail leads to {systemName}.";
            Core.Debug($"[H10] Lead decorated: {variant} on {systemName}");
        }

        internal static void DecorateHunt(SimGameState sim, Contract contract, bool rerollMap = true)
        {
            var chain = MatchChain(RumorService.PendingHunt, sim, contract);
            if (chain == null) return;

            var variant = RumorService.TargetName(sim, chain);

            // Target lance: the Flyswatter-pattern Manual lance — real target in
            // slot 0, mechDef_None filler slots after it (19.12: substituting
            // the fillers too spawned four copies of the target; and the old
            // hand-made template lacked lanceSpawner blocks, NRE-ing Tagged
            // escorts in RequestLance). Escort lances stay Tagged.
            var substituted = false;
            var targetTeam = contract.Override.targetTeam;
            if (targetTeam?.lanceOverrideList != null)
            {
                foreach (var lance in targetTeam.lanceOverrideList)
                {
                    if (lance?.lanceDefId != LanceSpawnerGameLogic.LanceDef_Manual) continue;
                    if (lance.unitSpawnPointOverrideList == null) continue;
                    foreach (var unit in lance.unitSpawnPointOverrideList)
                    {
                        if (unit == null) continue;
                        if (unit.unitDefId == UnitSpawnPointGameLogic.MechDef_None) continue;
                        unit.unitDefId = chain.TargetMechDefId;
                        substituted = true;
                    }
                }
            }
            if (!substituted)
                Core.LogWarning("[H10] Hunt template has no Manual lance to substitute — check contracts/cantina_rumor_hunt.json");

            contract.Override.contractName = $"Rumor Hunt: {variant}";
            contract.Override.shortDescription =
                $"The whispers were true. A {variant} is here — the 'Mech every cantina " +
                "gossip sold you piece by piece. Bring it down and it is ours to salvage.";

            // A private hunt: nobody is paying the company — the salvage IS the
            // payout (the rumor bought access; the 'Mech is taken, not awarded).
            // Zero the cash side of the negotiation; the explicit
            // salvagePotential (16) keeps the salvage side fully negotiable.
            contract.Override.contractRewardOverride = 0;
            contract.SetInitialReward(0);
            if (rerollMap) RumorService.RerollHuntMap(sim, contract);
            // mapMood (music/ambience follows it) was baked in the Contract
            // constructor from the vanilla first-map pick — recompute from the
            // final mapPath; on the redeco pass the path is the serialized
            // martian one, so old hunts heal on load too
            contract.mapMood = Contract.GetMood(contract.mapPath, null);
            Core.Debug($"[H10] Hunt decorated: {variant}");
        }

        /// <summary>Own-spawn context first; save-restore contracts match by
        /// their persisted guid (AddContract restores with the same guid it
        /// saved, so decoration replays after load). Null-safe: travel
        /// contracts have no engine guid.</summary>
        private static RumorChain MatchChain(RumorChain pending, SimGameState sim, Contract contract)
        {
            if (pending != null) return pending;
            var guid = contract.GUID;
            return Core.State.RumorChains?.Find(
                c => c.LeadGuid == guid || c.HuntGuid == guid);
        }
    }

    /// <summary>H11: our lead closing on arrival spawns the hunt. Exactly the
    /// WIIC hireContract pattern — Prefix captures the breadcrumb's override id
    /// and guid, Postfix matches it to a LeadIssued chain and spawns the
    /// Assassinate into the current system. Status guard doubles as the
    /// idempotency fence.</summary>
    [HarmonyPatch(typeof(SimGameState), "FinishCompleteBreadcrumbProcess")]
    public static class SimGameState_FinishCompleteBreadcrumbProcess_RumorPatch
    {
        public static bool Prepare() => RumorService.Enabled;

        private static string capturedGuid;

        public static void Prefix(SimGameState __instance)
        {
            capturedGuid = null;
            try
            {
                // string property, no ToString: vanilla travel contracts carry
                // a null guid and null.ToString() threw here on every vanilla
                // breadcrumb completion (caught, but noisy and capture-losing)
                capturedGuid = __instance.ActiveTravelContract?.GUID;
            }
            catch (Exception e)
            {
                Core.LogException("[H11] breadcrumb capture failed", e);
            }
        }

        public static void Postfix(SimGameState __instance)
        {
            try
            {
                if (string.IsNullOrEmpty(capturedGuid)) return;
                // Chain lookup is the gate: a guid not belonging to one of our
                // LeadIssued chains (vanilla breadcrumbs, other mods') is a no-op.
                // The in-place list refresh lives in RumorService.SpawnHunt now
                // (the spawn may be deferred past the initial contracts fetch).
                RumorService.OnLeadCompleted(__instance, capturedGuid);
            }
            catch (Exception e)
            {
                Core.LogException("[H11] hunt spawn failed", e);
            }
        }
    }
}
