using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace BTCantinaMissions.Domain
{
    public enum JobState
    {
        Offered,          // on a board, not yet taken
        Taken,            // in player's active list, in progress
        ReadyToDeliver    // progress == target, waiting for delivery
    }

    /// <summary>Runtime instance of a cantina job.</summary>
    public class JobInstance
    {
        // [JsonProperty] is required on internal setters: JwTweaks LoadData uses
        // JsonConvert.PopulateObject, which skips non-public setters without it
        // (state silently resets to defaults on game load).
        [JsonProperty] public string InstanceId { get; internal set; }
        [JsonProperty] public string DefId { get; internal set; }
        [JsonProperty] public JobState State { get; internal set; }
        [JsonProperty] public int TargetCount { get; internal set; }
        [JsonProperty] public int Progress { get; internal set; }
        /// <summary>Target resolved from a pool (e.g. "locust", "MediumLaser", "unit_vtol").</summary>
        [JsonProperty] public string ResolvedTarget { get; internal set; }
        /// <summary>Def Name with {target} substituted from ResolvedTarget.</summary>
        [JsonProperty] public string ResolvedName { get; internal set; }
        /// <summary>System where this job was originally offered (flavor only).</summary>
        [JsonProperty] public string OriginSystemId { get; internal set; }

        public JobInstance() { }

        public JobInstance(string defId, string resolvedTarget, string resolvedName,
            int targetCount, string originSystemId)
        {
            InstanceId = Guid.NewGuid().ToString("N");
            DefId = defId;
            State = JobState.Offered;
            Progress = 0;
            ResolvedTarget = resolvedTarget;
            ResolvedName = resolvedName;
            TargetCount = targetCount;
            OriginSystemId = originSystemId;
        }

        public void Take()
        {
            if (State != JobState.Offered) return;
            State = JobState.Taken;
        }

        public void AddProgress(int amount)
        {
            if (State != JobState.Taken) return;
            Progress = Math.Min(Progress + amount, TargetCount);
            if (Progress >= TargetCount)
                State = JobState.ReadyToDeliver;
        }

        /// <summary>Syncs progress to an externally computed count (live inventory):
        /// sets the value and the state accordingly, both up and down.</summary>
        public void SyncProgress(int count)
        {
            if (State != JobState.Taken && State != JobState.ReadyToDeliver) return;
            Progress = Math.Min(Math.Max(count, 0), TargetCount);
            State = Progress >= TargetCount ? JobState.ReadyToDeliver : JobState.Taken;
        }

        /// <summary>Removes the job from the active list. Called by CampaignState.Deliver.</summary>
        public void Deliver()
        {
            if (State != JobState.ReadyToDeliver) return;
            // No state change — the job is removed from the list by the caller.
        }

        /// <summary>Display string: "Kill VTOLs (3/5)".</summary>
        public string DisplayString()
        {
            return $"{ResolvedName} ({Progress}/{TargetCount})";
        }
    }

    /// <summary>Per-system board: what's currently offered at this cantina.</summary>
    public class SystemBoard
    {
        /// <summary>Currently offered (Offered state) jobs on this board.</summary>
        [JsonProperty] public List<JobInstance> Slots { get; internal set; } = new List<JobInstance>();

        /// <summary>Contractor crews offered this refresh (v0.8). Cleared with Slots.</summary>
        [JsonProperty] public List<ServiceEntry> ServiceSlots { get; internal set; } = new List<ServiceEntry>();

        /// <summary>Rumor offer of this refresh (v0.10): chain start or next
        /// fragment. Single — rumors are special events, not commodities.
        /// Cleared with Slots.</summary>
        [JsonProperty] public RumorOffer RumorOffer { get; internal set; }

        public SystemBoard() { }

        /// <summary>Removes all offered slots (monthly refresh).</summary>
        public void ClearSlots()
        {
            Slots.Clear();
            ServiceSlots.Clear();
            RumorOffer = null;
        }

        /// <summary>Removes a specific job from the board (when taken by player).</summary>
        public bool RemoveSlot(string instanceId)
        {
            return Slots.RemoveAll(t => t.InstanceId == instanceId) > 0;
        }

        public bool RemoveService(string serviceId)
        {
            return ServiceSlots.RemoveAll(t => t.ServiceId == serviceId) > 0;
        }
    }

    /// <summary>Player's active job list + per-system boards.</summary>
    public class CampaignState
    {
        [JsonProperty] public int SchemaVersion { get; internal set; } = 1;

        /// <summary>Current global board.</summary>
        [JsonProperty] public SystemBoard Board { get; internal set; }

        /// <summary>Player's taken jobs (Taken / ReadyToDeliver). Removed on delivery.</summary>
        [JsonProperty] public List<JobInstance> ActiveJobs { get; internal set; } = new List<JobInstance>();

        /// <summary>Rumor chains (v0.10): up to Rumors.MaxCollectingChains
        /// collecting at once; LeadIssued/HuntSpawned chains may linger while
        /// new ones collect.</summary>
        [JsonProperty] public List<RumorChain> RumorChains { get; internal set; } = new List<RumorChain>();

        /// <summary>Chains currently collecting fragments.</summary>
        [JsonIgnore]
        public List<RumorChain> CollectingChains =>
            RumorChains.Where(c => c.Status == RumorStatus.Collecting).ToList();

        /// <summary>Unresolved chains (still walking toward a hunt).</summary>
        [JsonIgnore]
        public IEnumerable<RumorChain> OpenRumors =>
            RumorChains.Where(c => c.Status != RumorStatus.Resolved);

        /// <summary>Finds a chain by its id.</summary>
        public RumorChain FindChain(string chainId)
        {
            return RumorChains.FirstOrDefault(c => c.ChainId == chainId);
        }

        [JsonIgnore]
        public IEnumerable<JobInstance> InProgress =>
            ActiveJobs.Where(t => t.State == JobState.Taken);

        [JsonIgnore]
        public IEnumerable<JobInstance> Deliverable =>
            ActiveJobs.Where(t => t.State == JobState.ReadyToDeliver);

        /// <summary>Moves a job from a board to the player's active list.
        /// Checks MaxActiveJobs limit and duplicate (defId, resolvedTarget).</summary>
        public TakeResult TryTake(string instanceId)
        {
            // find on a board
            if (Board == null)
                return TakeResult.NotFound;
            JobInstance job = Board.Slots.FirstOrDefault(t => t.InstanceId == instanceId);

            if (job == null)
                return TakeResult.NotFound;

            // check limit
            var activeCount = ActiveJobs.Count(t => t.State == JobState.Taken || t.State == JobState.ReadyToDeliver);
            if (activeCount >= Core.Settings.MaxActiveJobs)
                return TakeResult.LimitReached;

            // check duplicate
            if (ActiveJobs.Any(t => t.DefId == job.DefId && t.ResolvedTarget == job.ResolvedTarget))
                return TakeResult.Duplicate;

            // move: board → player
            Board.RemoveSlot(instanceId);
            job.Take();
            ActiveJobs.Add(job);
            Core.Log($"[Board] Job taken: {job.ResolvedName}");
            return TakeResult.Success;
        }

        /// <summary>Delivers a completed job and removes it from the active list.</summary>
        public bool Deliver(string instanceId)
        {
            var job = FindActive(instanceId);
            if (job == null || job.State != JobState.ReadyToDeliver) return false;
            Core.Log($"[Board] Job delivered: {job.ResolvedName}");
            ActiveJobs.Remove(job);
            return true;
        }

        /// <summary>[v2] Player abandons a taken job, freeing the slot.</summary>
        public bool Abandon(string instanceId)
        {
            var job = FindActive(instanceId);
            if (job == null) return false;
            ActiveJobs.Remove(job);
            Core.Log($"[Board] Job abandoned: {job.ResolvedName}");
            return true;
        }

        /// <summary>Finds a job by instanceId in the player's active list.</summary>
        public JobInstance FindActive(string instanceId)
        {
            return ActiveJobs.FirstOrDefault(t => t.InstanceId == instanceId);
        }

        /// <summary>Finds a job by instanceId (offered).</summary>
        public JobInstance FindOffered(string instanceId)
        {
            if (Board == null)
                return null;

            return Board.Slots.FirstOrDefault(t => t.InstanceId == instanceId);
        }
    }

    /// <summary>Result of a Take attempt.</summary>
    public enum TakeResult
    {
        Success,
        NotFound,
        LimitReached,
        Duplicate
    }

    /// <summary>Life cycle of a rumor chain (v0.10).</summary>
    public enum RumorStatus
    {
        /// <summary>Fragments being bought; the collection slot is occupied.</summary>
        Collecting,
        /// <summary>All fragments bought, lead contract issued. The collection
        /// slot is already free — a new chain may start while this one flies.</summary>
        LeadIssued,
        /// <summary>Lead closed on arrival, hunt contract spawned on-site.</summary>
        HuntSpawned,
        /// <summary>Finished: hunt completed/expired, or the trail went cold.</summary>
        Resolved
    }

    /// <summary>A rumor chain about one specific 'Mech. Persisted in the
    /// CustomSaveBlock; carries everything the board, ledger and contract
    /// patches need to render and resolve it.</summary>
    public class RumorChain
    {
        [JsonProperty] public string ChainId { get; internal set; }
        /// <summary>The pinned target — rolled when the chain starts (first
        /// fragment bought) and never re-rolled.</summary>
        [JsonProperty] public string TargetMechDefId { get; internal set; }
        [JsonProperty] public int FragmentsBought { get; internal set; }
        [JsonProperty] public RumorStatus Status { get; internal set; }
        /// <summary>Lead's target system, resolved when the chain completes.</summary>
        [JsonProperty] public string TargetSystemId { get; internal set; }
        [JsonProperty] public string LeadGuid { get; internal set; }
        [JsonProperty] public string HuntGuid { get; internal set; }

        public RumorChain() { }

        public RumorChain(string targetMechDefId)
        {
            ChainId = $"rumor_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            TargetMechDefId = targetMechDefId;
            FragmentsBought = 0;
            Status = RumorStatus.Collecting;
        }
    }

    /// <summary>A rumor offer on a board refresh (v0.10): either a chain start
    /// (PendingTarget rolled at publish time) or the next fragment of a
    /// specific collecting chain (ChainId). Consumed by purchase or cleared at
    /// the next refresh.</summary>
    public class RumorOffer
    {
        [JsonProperty] public string OfferId { get; internal set; }
        /// <summary>Chain-start only: the rolled target this offer publishes.</summary>
        [JsonProperty] public string PendingTarget { get; internal set; }
        /// <summary>Fragment offer only: which chain the fragment belongs to
        /// (several chains may collect at once).</summary>
        [JsonProperty] public string ChainId { get; internal set; }

        public RumorOffer() { }

        public RumorOffer(string pendingTarget)
        {
            OfferId = $"rumorOffer_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            PendingTarget = pendingTarget;
        }

        public static RumorOffer ForChain(RumorChain chain)
        {
            return new RumorOffer(null) { ChainId = chain.ChainId };
        }
    }

    /// <summary>A contractor crew offered on the board (v0.8). Unlike jobs,
    /// services don't have progress — they're bought outright and the effect
    /// is applied via a native TemporarySimGameResult.</summary>
    public class ServiceEntry
    {
        [JsonProperty] public string ServiceId { get; internal set; }
        /// <summary>"MechTech" or "MedTech" — selects the config block.</summary>
        [JsonProperty] public string ServiceType { get; internal set; }

        public ServiceEntry() { }

        public ServiceEntry(string serviceType)
        {
            ServiceId = $"svc_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            ServiceType = serviceType;
        }

        /// <summary>Display: "Hire MechTech Crew (15 days)".</summary>
        public string DisplayName()
        {
            var cfg = GetConfig();
            if (cfg == null) return ServiceType;
            return $"Hire {cfg.DisplayName} Crew ({cfg.DurationDays} days)";
        }

        /// <summary>Cost display: "¢450,000".</summary>
        public string CostDisplay()
        {
            var cfg = GetConfig();
            return cfg == null ? "?" : BattleTech.SimGameState.GetCBillString(cfg.Cost);
        }

        internal ServiceConfig GetConfig()
        {
            return ServiceConfig.For(ServiceType);
        }
    }
}
