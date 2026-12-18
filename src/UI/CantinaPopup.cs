using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BattleTech;
using BattleTech.UI;
using BTCantinaMissions.Domain;
using UnityEngine.Events;

namespace BTCantinaMissions.UI
{
    /// <summary>Cantina UI via SGEventPanel: vertical options, H8 intercept for Take/Deliver.</summary>
    public static class CantinaPopup
    {
        private static readonly SimGameEventTracker eventTracker = new SimGameEventTracker();
        private static bool isTrackerReady = false;

        /// <summary>Max option buttons rendered at once — more would overflow the popup.</summary>
        private const int MAX_BUTTONS = 5;
        private static int currentPage = 0;
        private static string currentFlavor = "";

        /// <summary>Mode of the popup currently being shown: full board on cantina
        /// worlds, ledger (active jobs only) everywhere else.</summary>
        private static bool currentIsCantina;

        private static readonly string[] boardFlavor =
{
            "The cantina's notice board is cluttered with scribbled job offers.",
            "A wiry bartender nods at the board by the door — fresh work, fresh pay.",
            "Holo-ads flicker over a board thick with mercenary job slips.",
            "The smell of fried synth-protein hangs over a wall of contracts.",
            "Half the board is pin-up holos; the other half is honest work."
        };

        private static readonly string[] ledgerFlavor =
        {
            "A dog-eared contract ledger, updated with every HPG ping.",
            "Your fixer's confirmation chits, filed by date and payoff.",
            "Merc work never sleeps — the ledger keeps the receipts.",
            "The company's open contracts, far from any cantina wall."
        };

        private static readonly string[] rewardFlavor =
        {
            "The bartender slides a cred-chip across the counter.",
            "Payment lands in the company account with a satisfied chime.",
            "\"Pleasure doing business,\" the bartender grins.",
            "Somewhere in the back, a jukebox plays a victory tune."
        };

        private static readonly Random random = new Random();

        // ── v0.7 delivery staging ─────────────────────────────────────
        // In-place mode switch of the board popup (ARCHITECTURE.md §10): the
        // Deliver click turns the popup into a variant/unit picker instead of
        // queueing a separate event. Back / Leave / reopening resets it.
        private class DeliveryStage
        {
            public JobInstance Job;
            public bool IsMech;
            public readonly Dictionary<string, int> StagedParts = new Dictionary<string, int>();
            public int StagedTotal;
        }

        private static DeliveryStage stage;

        /// <summary>Event popup without the SIM_GAME_EVENT_RESOLVED autosave that
        /// QueueEventPopup attaches to every event (the board is not a real event).</summary>
        private class BoardPopupEntry : SimGameInterruptManager.EventPopupEntry
        {
            private static readonly SimGameInterruptManager.Entry[] NoSideEffects =
                new SimGameInterruptManager.Entry[0];

            public BoardPopupEntry(SimGameEventDef evt, EventScope scope, SimGameEventTracker tracker)
                : base(evt, scope, tracker) { }

            public override SimGameInterruptManager.Entry[] SideEffectEntries => NoSideEffects;
        }

        public static void Show()
        {
            var state = Core.State;
            var sim = UnityGameInstance.BattleTechGame.Simulation;

            var system = sim.CurSystem;
            currentIsCantina = system != null && system.Tags.Contains(Core.Settings.PlanetTag);

            if (Core.State.Board == null)
            {
                // could happen after loading a save without initialized board;
                // generate offers only on cantina worlds — the ledger works
                // with an empty board just fine
                Core.State.Board = new SystemBoard();
                if (currentIsCantina) BoardGenerator.RefreshBoard(system);
            }

            currentPage = 0;   // fresh open always starts at the first page
            currentFlavor = Flavor(currentIsCantina ? boardFlavor : ledgerFlavor);
            stage = null;      // stale staging never survives a reopen

            // ── Option stubs ──────────────────────────────
            // No more stubs than the popup can display: pagination renders at most
            // MAX_BUTTONS. Service hire buttons occupy the pool exactly like job
            // offers — forgetting them undersized the pool and pushed Leave out of
            // the visible buttons (field bug: Leave unavailable until both crews
            // were hired and the content shrank to fit).
            var slots = currentIsCantina ? state.Board.Slots.Count : 0;
            var services = currentIsCantina && state.Board?.ServiceSlots != null
                ? state.Board.ServiceSlots.Count
                : 0;
            var rumor = currentIsCantina && RumorService.Enabled && RumorService.OfferIsAlive()
                ? 1
                : 0;
            var rumorAbandons = RumorService.Enabled
                ? state.CollectingChains.Count
                : 0;
            var optionsCount = Math.Min(
                slots + services + rumor + rumorAbandons + state.ActiveJobs.Count + 1,
                MAX_BUTTONS);
            var options = new SimGameEventOption[optionsCount];
            for (int i = 0; i < optionsCount; i++)
            {
                options[i] = new SimGameEventOption
                {
                    Description = new BaseDescriptionDef($"cantina_option_{i}", $"cantina_option_{i}", "", ""),
                    RequirementList = null,
                    ResultSets = null
                };
            }

            // ── Build event ───────────────────────────────
            var desc = new BaseDescriptionDef("cantina_board", "Cantina Jobs", "", "uixTxrSpot_HiringHall");

            var evt = new SimGameEventDef(
                SimGameEventDef.EventPublishState.PUBLISHED,
                SimGameEventDef.SimEventType.UNSELECTABLE,
                EventScope.Company,
                desc,
                new RequirementDef { Scope = EventScope.Company },
                new RequirementDef[0],
                new SimGameEventObject[0],
                options,
                0, true, null);

            if (!isTrackerReady)
            {
                eventTracker.Init(
                    new EventScope[] { EventScope.Company },
                    0f, 0f,
                    SimGameEventDef.SimEventType.NORMAL,
                    sim);
                isTrackerReady = true;
            }

            sim.InterruptQueue.AddInterrupt(new BoardPopupEntry(evt, EventScope.Company, eventTracker), true);
        }

        /// <summary>Post-delivery reward popup: shows the full breakdown (CBills +
        /// rolled items). Queued behind the board popup — displayed after Leave.</summary>
        public static void ShowReward(JobInstance job, int cbills, string itemsBlock)
        {
            var sim = UnityGameInstance.BattleTechGame.Simulation;

            var body = new StringBuilder();
            body.AppendLine(UIColors.Wrap($"<i>{Flavor(rewardFlavor)}</i>", UIColor.LightGray));
            body.AppendLine();
            body.AppendLine();
            body.AppendLine("<b>Job completed:</b>");
            body.AppendLine();
            body.AppendLine($"  {job.ResolvedName}");
            body.AppendLine();
            body.AppendLine();
            body.AppendLine("<b>You receive:</b>");
            body.AppendLine();
            body.AppendLine($"  {UIColors.Wrap(SimGameState.GetCBillString(cbills), UIColor.Gold)}");
            if (!string.IsNullOrEmpty(itemsBlock))
                body.Append(itemsBlock);

            var desc = new BaseDescriptionDef("cantina_reward", "Cantina Reward", body.ToString(), "uixTxrSpot_HiringHall");
            var options = new SimGameEventOption[1];
            options[0] = new SimGameEventOption
            {
                Description = new BaseDescriptionDef("cantina_reward_continue", "Continue", "", ""),
                RequirementList = null,
                ResultSets = null
            };

            var evt = new SimGameEventDef(
                SimGameEventDef.EventPublishState.PUBLISHED,
                SimGameEventDef.SimEventType.UNSELECTABLE,
                EventScope.Company,
                desc,
                new RequirementDef { Scope = EventScope.Company },
                new RequirementDef[0],
                new SimGameEventObject[0],
                options,
                0, true, null);

            if (!isTrackerReady)
            {
                eventTracker.Init(
                    new EventScope[] { EventScope.Company },
                    0f, 0f,
                    SimGameEventDef.SimEventType.NORMAL,
                    sim);
                isTrackerReady = true;
            }

            sim.InterruptQueue.AddInterrupt(new BoardPopupEntry(evt, EventScope.Company, eventTracker), true);
        }

        private static string Flavor(string[] pool)
        {
            return pool[random.Next(pool.Length)];
        }

        /// <summary>Offered-job line: CollectItems shows the player's current inventory
        /// count instead of a dead 0/9 — what you see is what gets seeded on Take.
        /// v0.7: Deliver-mode parts/mech offers mirror the live family counts too.</summary>
        private static string OfferedDisplayString(JobInstance job)
        {
            var def = JobCatalog.GetDef(job.DefId);
            if (def?.ObjectiveType == ObjectiveType.CollectItems)
            {
                var have = ItemCatalog.GetInventoryCount(
                    UnityGameInstance.BattleTechGame.Simulation, def, job);
                if (have > 0)
                    return $"{job.ResolvedName} ({Math.Min(have, job.TargetCount)}/{job.TargetCount})";
            }
            else if (def?.ItemMode == ItemModeType.Deliver)
            {
                var sim = UnityGameInstance.BattleTechGame.Simulation;
                var have = 0;
                if (def.ObjectiveType == ObjectiveType.CollectMechParts)
                    have = FamilyInventory.CountParts(sim, job.ResolvedTarget);
                else if (def.ObjectiveType == ObjectiveType.CollectMech)
                    have = FamilyInventory.CountUnits(sim, job.ResolvedTarget);
                if (have > 0)
                    return $"{job.ResolvedName} ({Math.Min(have, job.TargetCount)}/{job.TargetCount})";
            }
            return job.DisplayString();
        }

        /// <summary>Deliver item jobs clamp progress at the target, hiding stock above it;
        /// surfaces the real count in the board body: "· 15 in stock".</summary>
        private static string StockSuffix(JobInstance job)
        {
            var def = JobCatalog.GetDef(job.DefId);
            if (def?.ObjectiveType != ObjectiveType.CollectItems || def.ItemMode != ItemModeType.Deliver)
                return "";

            var stock = ItemCatalog.GetInventoryCount(
                UnityGameInstance.BattleTechGame.Simulation, def, job);
            return stock > job.TargetCount
                ? UIColors.Wrap($" · {stock} in stock", UIColor.LightGray)
                : "";
        }

        /// <summary>Payment string for job lines: "¢320,000 + items" (gold c-bills,
        /// light-gray item note). Single source of reward formatting.</summary>
        private static string PaymentString(JobInstance job)
        {
            var reward = JobCatalog.GetDef(job.DefId)?.Reward;
            if (reward == null) return "";

            var scale = RewardService.EconomyScale(UnityGameInstance.BattleTechGame.Simulation);

            var sb = new StringBuilder();
            if (reward.CBills != 0)
            {
                var scaledCBills = UnityEngine.Mathf.RoundToInt(reward.CBills * scale);
                sb.Append(UIColors.Wrap(SimGameState.GetCBillString(scaledCBills), UIColor.Gold));
            }
            if (!string.IsNullOrEmpty(reward.ItemCollection))
            {
                if (sb.Length > 0) sb.Append(UIColors.Wrap(" + ", UIColor.LightGray));
                sb.Append(UIColors.Wrap("items", UIColor.LightGray));
            }
            return sb.ToString();
        }

        /// <summary>Reward suffix for a board listing line: "— ¢320,000 + items".</summary>
        private static string RewardSuffix(JobInstance job)
        {
            var payment = PaymentString(job);
            return payment.Length > 0 ? $" — {payment}" : "";
        }

        private static string BuildBody(CampaignState state)
        {
            var sb = new StringBuilder();

            sb.AppendLine(UIColors.Wrap($"<i>{currentFlavor}</i>", UIColor.LightGray));
            sb.AppendLine();
            sb.AppendLine();

            if (currentIsCantina)
            {
                var inTransit = UnityGameInstance.BattleTechGame.Simulation?.TravelState
                    != SimGameTravelStatus.IN_SYSTEM;

                if (state.ActiveJobs.Count >= Core.Settings.MaxActiveJobs)
                {
                    sb.AppendLine("<b>Available jobs (limit reached — deliver or abandon a job first):</b>");
                }
                else if (inTransit)
                {
                    sb.AppendLine("<b>Available jobs (in transit — land to take them):</b>");
                }
                else
                {
                    sb.AppendLine("<b>Available jobs:</b>");
                }

                sb.AppendLine();

                if (state.Board?.Slots.Count > 0)
                {
                    foreach (var job in state.Board.Slots)
                        sb.AppendLine($"  {OfferedDisplayString(job)}{RewardSuffix(job)}");
                }
                else
                {
                    sb.AppendLine("  No jobs available.");
                }

                // v0.8: offered services listed alongside jobs
                if (state.Board?.ServiceSlots != null && state.Board.ServiceSlots.Count > 0)
                {
                    sb.AppendLine();
                    foreach (var svc in state.Board.ServiceSlots)
                    {
                        var cfg = svc.GetConfig();
                        if (cfg != null)
                            sb.AppendLine($"  {cfg.DisplayName} crew available ({cfg.DurationDays} days, {SimGameState.GetCBillString(cfg.Cost)})");
                    }
                }

                // v0.10: rumor offer (chain start or next fragment of one chain)
                if (RumorService.Enabled && state.Board?.RumorOffer != null)
                {
                    var sim0 = UnityGameInstance.BattleTechGame.Simulation;
                    var rumorDef = RumorCatalog.Def;
                    var rumorChain = RumorService.OfferChain();
                    var rumorCost = RumorService.FragmentPriceNow();
                    sb.AppendLine();
                    sb.AppendLine($"  {UIColors.Wrap("Rumor:", UIColor.Gold)} {RumorService.OfferTitle(sim0)}" +
                        (rumorCost > 0 ? UIColors.Wrap($" — {SimGameState.GetCBillString(rumorCost)}", UIColor.Gold) : ""));
                    if (rumorDef != null && rumorChain != null)
                        sb.AppendLine(UIColors.Wrap(
                            $"    chain progress: {rumorChain.FragmentsBought}/{rumorDef.FragmentsRequired}", UIColor.LightGray));
                }

                // v0.8: active boosts info line
                var sim = UnityGameInstance.BattleTechGame.Simulation;
                if (sim?.TemporaryResultTracker != null)
                {
                    foreach (var kvp in Core.Settings?.Services ?? new Dictionary<string, ServiceConfig>())
                    {
                        if (RewardService.IsServiceActive(sim, kvp.Key))
                            sb.AppendLine($"  [{kvp.Value?.DisplayName} crew: {kvp.Value?.DurationDays} days active]");
                    }
                }

                sb.AppendLine();
                sb.AppendLine();
            }

            sb.AppendLine($"<b>Your active jobs (max. {Core.Settings.MaxActiveJobs})</b>:");
            sb.AppendLine();

            if (state.ActiveJobs.Count > 0)
            {
                foreach (var job in state.ActiveJobs)
                {
                    if (job.State == JobState.ReadyToDeliver)
                        sb.AppendLine(UIColors.Wrap($"  {job.DisplayString()} — READY", UIColor.Green) + StockSuffix(job));
                    else
                        sb.AppendLine($"  {job.DisplayString()} — in progress{StockSuffix(job)}");
                }
            }
            else
            {
                sb.AppendLine("  No active jobs.");
            }

            // v0.10: rumor chain status lines — same tier renderer as the board,
            // so the ledger can never leak more than the player paid to know.
            // Status, not a job: consumes no MaxActiveJobs (like the boosts line).
            if (RumorService.Enabled)
            {
                var simR = UnityGameInstance.BattleTechGame.Simulation;
                if (state.OpenRumors.Count() > 0) sb.AppendLine();
                foreach (var chain in state.OpenRumors)
                {
                    var line = RumorService.LedgerLine(simR, chain);
                    if (!string.IsNullOrEmpty(line))
                        sb.AppendLine(UIColors.Wrap($"  {line}", UIColor.LightGray));
                }
            }

            return sb.ToString();
        }

        public static void MakeOptions(SGEventPanel sgEventPanel)
        {
            if (stage != null)
            {
                MakeStagingOptions(sgEventPanel);
                return;
            }

            var state = Core.State;
            var atLimit = state.ActiveJobs.Count >= Core.Settings.MaxActiveJobs;
            var inTransit = UnityGameInstance.BattleTechGame.Simulation?.TravelState
                != SimGameTravelStatus.IN_SYSTEM;
            sgEventPanel.eventDescription.SetText(BuildBody(state));

            // Content entries in display order: board offers first, then active jobs.
            // Ledger mode (non-cantina worlds): offers are not shown and cannot be
            // taken — the board physically hangs on a cantina wall
            var entries = new List<OptionEntry>();
            foreach (var job in currentIsCantina ? state.Board.Slots : new List<JobInstance>())
            {
                entries.Add(new OptionEntry($"{((atLimit || inTransit) ? "[Take]" : UIColors.Wrap("[Take]", UIColor.Blue))} {job.ResolvedName}", !atLimit && !inTransit, arg =>
                {
                    var result = Core.State.TryTake(job.InstanceId);
                    Core.Log($"[Board] Take: {result}");
                    if (result == TakeResult.Success)
                    {
                        // seed progress with what the player already holds — AddProgress
                        // clamps at the target and flips the job to READY when it is enough
                        var sim = UnityGameInstance.BattleTechGame.Simulation;
                        var takenDef = JobCatalog.GetDef(job.DefId);
                        var have = ItemCatalog.GetInventoryCount(sim, takenDef, job);
                        if (have > 0) job.AddProgress(have);

                        // v0.7: Deliver-mode parts/mech jobs mirror the live family
                        // inventory instead of the (item-less) item seeding above
                        if (takenDef?.ItemMode == ItemModeType.Deliver)
                        {
                            if (takenDef.ObjectiveType == ObjectiveType.CollectMechParts)
                                job.SyncProgress(FamilyInventory.CountParts(sim, job.ResolvedTarget));
                            else if (takenDef.ObjectiveType == ObjectiveType.CollectMech)
                                job.SyncProgress(FamilyInventory.CountUnits(sim, job.ResolvedTarget));
                        }

                        MakeOptions(sgEventPanel);
                    }
                }));
            }
            // Contractor services (v0.8) — cantina worlds only, after board offers
            if (currentIsCantina && state.Board?.ServiceSlots != null)
            {
                foreach (var svc in state.Board.ServiceSlots)
                {
                    var entry = svc; // closure capture
                    var cfg = entry.GetConfig();
                    if (cfg == null) continue;
                    entries.Add(new OptionEntry(
                        $"{UIColors.Wrap("[Hire]", UIColor.Gold)} {cfg.DisplayName} Crew ({cfg.DurationDays} days) — {SimGameState.GetCBillString(cfg.Cost)}",
                        !inTransit, arg =>
                    {
                        ConfirmHireService(sgEventPanel, entry);
                    }));
                }
            }

            // Rumor fragment (v0.10) — cantina worlds only, after services.
            // A dead offer (its chain abandoned mid-refresh) renders as nothing.
            if (currentIsCantina && RumorService.Enabled && RumorService.OfferIsAlive())
            {
                var simR = UnityGameInstance.BattleTechGame.Simulation;
                var title = RumorService.OfferTitle(simR);
                var cost = RumorService.FragmentPriceNow();
                entries.Add(new OptionEntry(
                    $"{UIColors.Wrap("[Buy]", UIColor.Gold)} {title}" +
                    (cost > 0 ? UIColors.Wrap($" — {SimGameState.GetCBillString(cost)}", UIColor.Gold) : ""),
                    !inTransit, arg => ConfirmBuyRumor(sgEventPanel)));
            }

            // Collecting rumor chains (v0.10): Abandon escape hatch — tier 2
            // reveals the chassis, and the player may not like what they see.
            // Available in both cantina and ledger modes: it's notebook
            // management, not a cantina service. LedgerLine already carries
            // the progress ("Rumor (2/3): a Zeus").
            if (RumorService.Enabled)
            {
                foreach (var chain in state.CollectingChains)
                {
                    var closure = chain.ChainId;
                    entries.Add(new OptionEntry(
                        $"{UIColors.Wrap("[Abandon]", UIColor.Red)} {RumorService.LedgerLine(UnityGameInstance.BattleTechGame.Simulation, chain)}",
                        true, arg => ConfirmAbandonRumor(sgEventPanel, closure)));
                }
            }

            // Active jobs: Deliver for completed, Abandon for in-progress
            foreach (var job in state.ActiveJobs)
            {
                if (job.State == JobState.ReadyToDeliver)
                {
                    entries.Add(new OptionEntry($"{UIColors.Wrap("[Deliver]", UIColor.Green)} {job.DisplayString()}", true, arg =>
                        ConfirmDeliver(sgEventPanel, job)));
                }
                else
                {
                    entries.Add(new OptionEntry($"{UIColors.Wrap("[Abandon]", UIColor.Red)} {job.DisplayString()}", true, arg =>
                        ConfirmAbandon(sgEventPanel, job)));
                }
            }

            RenderEntries(sgEventPanel, entries,
                new OptionEntry("Leave", true, arg => { stage = null; sgEventPanel.Dismiss(); }),
                MakeOptions);
        }

        /// <summary>Shared paged renderer (board, parts stage, mech stage): content
        /// entries first, the always-visible Leave last, ring pagination when the
        /// popup pool (MAX_BUTTONS) cannot hold everything — staging lists CAN
        /// exceed it (variant count + footer), which crashed the unpaged renderers
        /// (field bug 22.09: ArgumentOutOfRangeException after staging [+1]).</summary>
        private static void RenderEntries(SGEventPanel sgEventPanel, List<OptionEntry> content,
            OptionEntry leaveEntry, Action<SGEventPanel> rerender)
        {
            // Leave is always the last button; on multi-page views the
            // "Switch page" navigation takes one slot, leaving pool - 2 content
            // buttons. Page capacity comes from the ACTUAL option pool — the
            // panel may hold fewer buttons than MAX_BUTTONS.
            var optionsList = sgEventPanel.optionsList;
            int pool = optionsList.Count;
            int fullPage = pool - 2;
            int pageCount = content.Count <= pool - 1
                ? 1
                : (content.Count + fullPage - 1) / fullPage;
            if (currentPage >= pageCount) currentPage = 0;
            int pageSize = pageCount == 1 ? pool - 1 : fullPage;
            int start = currentPage * pageSize;
            var index = 0;
            for (int i = start; i < content.Count && i < start + pageSize; i++)
                SetOption(optionsList[index++], content[i]);

            if (pageCount > 1)
            {
                SetOption(optionsList[index++], new OptionEntry(
                    $"Switch page ({currentPage + 1} of {pageCount})", true, arg =>
                {
                    currentPage = (currentPage + 1) % pageCount;
                    rerender(sgEventPanel);
                }));
            }

            SetOption(optionsList[index++], leaveEntry);

            // Hide the leftover stub buttons — their empty frames still stretch the popup
            for (int i = index; i < optionsList.Count; i++)
                optionsList[i].gameObject.SetActive(false);
        }

        // ── v0.7 staging renderers ────────────────────────────────────

        private static void MakeStagingOptions(SGEventPanel sgEventPanel)
        {
            if (stage.IsMech)
                MakeMechStageOptions(sgEventPanel);
            else
                MakePartsStageOptions(sgEventPanel);
        }

        private static void MakePartsStageOptions(SGEventPanel sgEventPanel)
        {
            var sim = UnityGameInstance.BattleTechGame.Simulation;
            var job = stage.Job;
            var parts = FamilyInventory.EnumerateParts(sim, job.ResolvedTarget);
            var sb = new StringBuilder();
            sb.AppendLine($"Deliver \"{job.ResolvedName}\"?");
            sb.AppendLine();
            sb.AppendLine($"Choose {job.TargetCount} part(s) of the family to hand over:");
            sb.AppendLine();
            foreach (var p in parts)
            {
                stage.StagedParts.TryGetValue(p.Id, out var staged);
                sb.AppendLine($"  {p.DisplayName} — staged {staged}, in stock {p.Total}");
            }
            sb.AppendLine();
            sb.Append($"Staged: {stage.StagedTotal}/{job.TargetCount}");
            sgEventPanel.eventDescription.SetText(sb.ToString());

            var content = new List<OptionEntry>();

            foreach (var p in parts)
            {
                stage.StagedParts.TryGetValue(p.Id, out var staged);
                var available = p.Total;
                var canStage = staged < available && stage.StagedTotal < job.TargetCount;
                var label = staged > 0
                    ? $"{UIColors.Wrap("[+]", UIColor.Blue)} {p.DisplayName} — staged {staged}/{available}"
                    : $"{UIColors.Wrap("[+]", UIColor.Blue)} {p.DisplayName} — {available} in stock";
                var closure = p.Id;
                content.Add(new OptionEntry(label, canStage, arg =>
                {
                    stage.StagedParts[closure] = stage.StagedParts.TryGetValue(closure, out var s) ? s + 1 : 1;
                    stage.StagedTotal++;
                    MakeStagingOptions(sgEventPanel);
                }));
            }

            if (stage.StagedTotal == job.TargetCount)
            {
                content.Add(new OptionEntry(
                    $"{UIColors.Wrap("[Deliver]", UIColor.Green)} Hand over {job.TargetCount} part(s) — {PaymentString(job)}",
                    true, arg =>
                    {
                        var selection = new Dictionary<string, int>(stage.StagedParts);
                        var instanceId = stage.Job.InstanceId;
                        stage = null;
                        var ok = RewardService.DeliverParts(instanceId, selection);
                        Core.Log($"[Board] Deliver parts: {(ok ? "success" : "failed")}");
                        if (ok) MakeOptions(sgEventPanel);
                    }));
            }
            else if (stage.StagedTotal > 0)
            {
                content.Add(new OptionEntry("Reset staging", true, arg =>
                {
                    stage.StagedParts.Clear();
                    stage.StagedTotal = 0;
                    MakeStagingOptions(sgEventPanel);
                }));
            }

            // staging is a mode of the board, not a separate screen — Back
            // returns to the board view; Leave stays always-visible via the
            // paged renderer even when the variant list overflows the pool
            content.Add(new OptionEntry("Back", true, arg =>
            {
                stage = null;
                currentPage = 0;
                MakeOptions(sgEventPanel);
            }));

            RenderEntries(sgEventPanel, content,
                new OptionEntry("Leave", true, arg => { stage = null; sgEventPanel.Dismiss(); }),
                MakeStagingOptions);
        }

        private static void MakeMechStageOptions(SGEventPanel sgEventPanel)
        {
            var sim = UnityGameInstance.BattleTechGame.Simulation;
            var job = stage.Job;
            var units = FamilyInventory.EnumerateDeliverableUnits(sim, job.ResolvedTarget);

            var sb = new StringBuilder();
            sb.AppendLine($"Deliver \"{job.ResolvedName}\"?");
            sb.AppendLine();
            sb.AppendLine("Select the 'Mech to hand over:");
            sb.AppendLine();
            if (units.Count == 0)
            {
                sb.AppendLine(UIColors.Wrap(
                    "  No deliverable units — the family 'Mech is mid-refit (readying).", UIColor.LightGray));
                sb.AppendLine(UIColors.Wrap("  Complete the refit and come back.", UIColor.LightGray));
            }
            else
            {
                foreach (var u in units)
                    sb.AppendLine($"  {u.DisplayName}");
                sb.AppendLine();
                sb.AppendLine(UIColors.Wrap(
                    "Active 'Mechs are stripped first — equipment returns to inventory.", UIColor.LightGray));
            }
            sb.AppendLine();
            sb.Append($"Payment: {PaymentString(job)}");
            sgEventPanel.eventDescription.SetText(sb.ToString());

            var content = new List<OptionEntry>();

            foreach (var u in units)
            {
                var closure = u.Key;
                var label = $"{UIColors.Wrap("[Deliver]", UIColor.Green)} {u.DisplayName}";
                content.Add(new OptionEntry(label, true, arg => ConfirmMechDelivery(sgEventPanel, job, closure, u.DisplayName)));
            }

            content.Add(new OptionEntry("Back", true, arg =>
            {
                stage = null;
                currentPage = 0;
                MakeOptions(sgEventPanel);
            }));

            RenderEntries(sgEventPanel, content,
                new OptionEntry("Leave", true, arg => { stage = null; sgEventPanel.Dismiss(); }),
                MakeStagingOptions);
        }

        /// <summary>Final yes/no for a whole-unit delivery — the unit leaves the
        /// company permanently, so the deduction is spelled out before it's final.</summary>
        private static void ConfirmMechDelivery(SGEventPanel sgEventPanel, JobInstance job, string unitKey, string unitName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Hand over {unitName}?");
            sb.AppendLine();
            sb.AppendLine("The 'Mech will leave your company permanently.");
            sb.AppendLine("Its equipment returns to your inventory.");
            sb.AppendLine();
            sb.Append("Payment: ");
            sb.Append(PaymentString(job));

            GenericPopupBuilder.Create("Deliver 'Mech", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Deliver", () =>
                {
                    var instanceId = job.InstanceId;
                    stage = null;
                    var ok = RewardService.DeliverMechUnit(instanceId, unitKey);
                    Core.Log($"[Board] Deliver mech: {(ok ? "success" : "failed")}");
                    if (ok) MakeOptions(sgEventPanel);
                })
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        /// <summary>Delivery confirmation: Deliver-mode item jobs consume the collected
        /// items, so the player gets a blocking yes/no (with the deduction spelled out)
        /// before the transfer is final. Parts/mech Deliver jobs switch the popup into
        /// the staging mode instead — the selection itself is the confirmation.
        /// Non-consuming jobs deliver directly — there is nothing to change one's mind about.</summary>
        private static void ConfirmDeliver(SGEventPanel sgEventPanel, JobInstance job)
        {
            var def = JobCatalog.GetDef(job.DefId);

            if (def?.ItemMode == ItemModeType.Deliver
                && (def.ObjectiveType == ObjectiveType.CollectMechParts
                    || def.ObjectiveType == ObjectiveType.CollectMech))
            {
                stage = new DeliveryStage
                {
                    Job = job,
                    IsMech = def.ObjectiveType == ObjectiveType.CollectMech
                };

                MakeStagingOptions(sgEventPanel);
                return;
            }

            var consumes = def?.ObjectiveType == ObjectiveType.CollectItems && def.ItemMode == ItemModeType.Deliver;
            if (!consumes)
            {
                DeliverJob(sgEventPanel, job);
                return;
            }

            var itemName = job.ResolvedTarget;
            var entry = def.FindItemTarget(job.ResolvedTarget);
            if (entry != null)
            {
                var dm = UnityGameInstance.BattleTechGame.Simulation.DataManager;
                itemName = ItemCatalog.LookupName(dm, job.ResolvedTarget, entry.ItemType) ?? itemName;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Deliver \"{job.ResolvedName}\"?");
            sb.AppendLine();
            sb.AppendLine($"{job.TargetCount} × {itemName} will be removed from your inventory.");
            sb.AppendLine();
            sb.Append("Payment: ");
            sb.Append(PaymentString(job));

            // button order matters: Enter clicks the LAST button (HandleEnterKeypress),
            // so the destructive action goes last — Esc cancels, Enter confirms.
            // Built-in nested fader, NOT AddFader(): the shared PopupRoot fader slot
            // already holds the event's dim — AddFader/EndFader would clear it on close.
            GenericPopupBuilder.Create("Deliver job", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Deliver", () => DeliverJob(sgEventPanel, job))
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        /// <summary>v0.10: abandon a collecting rumor chain — the escape hatch
        /// for an unwanted target revealed by an early tier. Money spent on
        /// fragments is gone; the slot frees and the target returns to the pool.</summary>
        private static void ConfirmAbandonRumor(SGEventPanel sgEventPanel, string chainId)
        {
            var sim = UnityGameInstance.BattleTechGame.Simulation;
            var def = RumorCatalog.Def;
            var chain = Core.State.FindChain(chainId);
            if (chain == null || chain.Status != RumorStatus.Collecting) return;

            var spent = RumorService.SpentOnChain(def, chain);
            var sb = new StringBuilder();
            sb.AppendLine($"Abandon this rumor?");
            sb.AppendLine();
            sb.AppendLine($"  {RumorService.LedgerLine(sim, chain)}");
            sb.AppendLine();
            sb.AppendLine($"  {chain.FragmentsBought} fragment(s) bought — {SimGameState.GetCBillString(spent)} spent — will not be refunded.");
            sb.AppendLine(UIColors.Wrap("  The information goes stale — no one will follow this trail again.", UIColor.LightGray));

            GenericPopupBuilder.Create("Abandon rumor", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Abandon", () =>
                {
                    var ok = RumorService.AbandonChain(chainId);
                    Core.Log($"[Rumor] Abandon: {(ok ? "success" : "failed")}");
                    if (ok) MakeOptions(sgEventPanel);
                })
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        /// <summary>Abandon confirmation: all progress is lost.</summary>
        private static void ConfirmAbandon(SGEventPanel sgEventPanel, JobInstance job)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Abandon \"{job.ResolvedName}\"?");
            sb.AppendLine();
            sb.AppendLine("All progress will be lost.");

            GenericPopupBuilder.Create("Abandon job", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Abandon", () => AbandonJob(sgEventPanel, job))
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        private static void DeliverJob(SGEventPanel sgEventPanel, JobInstance job)
        {
            var ok = RewardService.Deliver(job.InstanceId);
            Core.Log($"[Board] Deliver: {(ok ? "success" : "failed")}");
            if (ok) MakeOptions(sgEventPanel);
        }

        private static void AbandonJob(SGEventPanel sgEventPanel, JobInstance job)
        {
            var ok = Core.State.Abandon(job.InstanceId);
            Core.Log($"[Board] Abandon: {(ok ? "success" : "failed")}");
            if (ok) MakeOptions(sgEventPanel);
        }

        /// <summary>v0.8: confirm dialog for hiring a contractor crew.</summary>
        private static void ConfirmHireService(SGEventPanel sgEventPanel, ServiceEntry entry)
        {
            var cfg = entry.GetConfig();
            if (cfg == null) return;

            var sb = new StringBuilder();
            sb.AppendLine($"Hire a {cfg.DisplayName} crew for {cfg.DurationDays} days?");
            sb.AppendLine();
            sb.AppendLine($"  {cfg.StatName} +{cfg.Bonus}");
            sb.AppendLine($"  Cost: {SimGameState.GetCBillString(cfg.Cost)}");

            GenericPopupBuilder.Create("Hire crew", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Hire", () =>
                {
                    var ok = RewardService.HireService(entry.ServiceId);
                    Core.Log($"[Service] Hire: {(ok ? "success" : "failed")}");
                    if (ok) MakeOptions(sgEventPanel);
                })
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        /// <summary>v0.10: confirm dialog for buying a rumor fragment — money
        /// leaves the company and the chain advances (or starts), so a blocking
        /// yes/no with the price spelled out, same pattern as crew hires.</summary>
        private static void ConfirmBuyRumor(SGEventPanel sgEventPanel)
        {
            var sim = UnityGameInstance.BattleTechGame.Simulation;
            var def = RumorCatalog.Def;
            var chain = RumorService.OfferChain();
            var title = RumorService.OfferTitle(sim);
            var cost = RumorService.FragmentPriceNow();

            var sb = new StringBuilder();
            sb.AppendLine(chain == null
                ? "Buy this rumor and start following the trail?"
                : $"Buy the next fragment of this rumor? ({chain.FragmentsBought}/{def?.FragmentsRequired})");
            sb.AppendLine();
            sb.AppendLine($"  {title}");
            sb.AppendLine();
            sb.AppendLine($"  Cost: {SimGameState.GetCBillString(cost)}");
            if (chain == null && def != null && def.FragmentsRequired > 1)
                sb.AppendLine(UIColors.Wrap(
                    $"  Each fragment reveals more — the last one names the 'Mech and where to find it", UIColor.LightGray));

            GenericPopupBuilder.Create("Buy rumor", sb.ToString())
                .AddButton("Cancel", null)
                .AddButton("Buy", () =>
                {
                    try
                    {
                        var result = RumorService.BuyFragment(sim, out _, out _);
                        Core.Log($"[Rumor] Buy: {result}");
                        if (result == RumorService.BuyResult.Success)
                            MakeOptions(sgEventPanel);
                        else
                            Notifications.Show($"Cantina: purchase failed ({result})");
                    }
                    catch (Exception e)
                    {
                        Core.LogException("[Rumor] Buy crashed", e);
                        Notifications.Show("Cantina: purchase error — see log");
                        MakeOptions(sgEventPanel);
                    }
                })
                .CancelOnEscape()
                .IsNestedPopupWithBuiltInFader()
                .Render();
        }

        /// <summary>Wires the single Continue button of the reward popup.
        /// The body comes from the event's Description.Details (rendered by SetEvent).</summary>
        public static void MakeRewardOptions(SGEventPanel sgEventPanel)
        {
            var optionsList = sgEventPanel.optionsList;
            if (optionsList.Count == 0) return;
            SetOption(optionsList[0], "Continue", true, arg => { sgEventPanel.Dismiss(); });
            for (int i = 1; i < optionsList.Count; i++)
                optionsList[i].gameObject.SetActive(false);
        }

        private static void SetOption(SGEventOption option, OptionEntry entry)
        {
            // a button hidden as a page leftover must come back when a page shows it again
            option.gameObject.SetActive(true);
            SetOption(option, entry.Text, entry.Enabled, entry.Action);
        }

        private static void SetOption(SGEventOption option, string text, bool enabled, UnityAction<SimGameEventOption> action)
        {
            if (enabled)
            {
                option.description.SetText(text);
            }
            else
            {
                option.description.SetText(UIColors.Wrap(text, UIColor.MedGray));
            }
            option.button.enabled = enabled;
            option.OptionSelected.RemoveAllListeners();
            if (enabled) option.OptionSelected.AddListener(action);
        }

        private class OptionEntry
        {
            public readonly string Text;
            public readonly bool Enabled;
            public readonly UnityAction<SimGameEventOption> Action;

            public OptionEntry(string text, bool enabled, UnityAction<SimGameEventOption> action)
            {
                Text = text;
                Enabled = enabled;
                Action = action;
            }
        }
    }
}
