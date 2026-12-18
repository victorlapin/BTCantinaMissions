using System.Collections.Generic;

namespace BTCantinaMissions
{
    public class Settings
    {
        public string PlanetTag = "planet_pop_large";
        public int JobsPerBoard = 4;
        public int MaxActiveJobs = 3;
        public bool NotifyOnProgress = true;
        public bool NotifyOnReady = true;

        /// <summary>Show combat floaties over killed cantina targets ("Cantina:
        /// Destroy VTOLs 3/5"). false = silent tracking, progress still applies.</summary>
        public bool CombatFloaties = true;

        /// <summary>Blue outline on cantina collectible items in the salvage
        /// screen. false = no highlighting during salvage selection.</summary>
        public bool SalvageHighlight = true;

        /// <summary>Blue outline on cantina collectibles in the MechLab
        /// inventory — helps avoid selling/installing cantina targets.</summary>
        public bool MechLabHighlight = false;
        public bool DebugLogging = false;
        public bool DumpStateOnSave = false;

        /// <summary>Keyboard shortcut opening the cantina board/ledger from the ship
        /// room (a UnityEngine KeyCode name, e.g. "F7"). Empty = disabled. Primary
        /// entry for modpacks where the store button must stay vanilla.</summary>
        public string CantinaHotkey = "";

        /// <summary>Replace the location-bar store button with the Cantina button
        /// (RT pack default: the store stays reachable via IRTweaks' left menu).
        /// false leaves the store button vanilla — pair with CantinaHotkey.</summary>
        public bool InterceptStoreButton = true;

        /// <summary>Display names for unit tags (DestroyTagged targets). A value in
        /// settings.json replaces the whole dictionary — include the defaults you
        /// want to keep. Tags not listed fall back to humanization (strip "unit_",
        /// capitalize).</summary>
        public Dictionary<string, string> DisplayNameTagOverrides = new Dictionary<string, string>
        {
            {"unit_vtol", "VTOL"},
            {"unit_legendary", "Legendary unit"},
            {"unit_primitive", "Primitive unit"}
        };

        /// <summary>Units carrying any of these tags never count toward cantina
        /// kill jobs (DestroyTagged and DestroyChassis alike) — no progress, no
        /// floaties, no AAR lines. The RT pack ships ["unit_uav", "unit_battlearmor"]
        /// to keep StrategicOperations drones and battle-armor swarms from farming
        /// jobs; BTX ships an empty list. Don't target a listed tag in a job —
        /// the exclusion always wins.</summary>
        public List<string> ExcludedKillTags = new List<string>();

        /// <summary>Faction ids never offered as DestroyFaction targets. Applied to
        /// both FactionSource modes (OwnerEnemies candidates and static FactionPool
        /// entries); non-real factions (Unknown, NoFaction...) are always dropped
        /// regardless. Packs list ids that are technically real but unwanted on
        /// cantina boards (e.g. "Locals").</summary>
        public List<string> ExcludedFactions = new List<string>();

        /// <summary>Contractor crew services on the cantina board (v0.8).
        /// Each type appears as a board entry when its BoardChance roll succeeds
        /// at refresh time, competing with jobs for slots. Hiring applies a
        /// native TemporarySimGameResult boost; while active, that type doesn't
        /// roll again.</summary>
        public Dictionary<string, ServiceConfig> Services = new Dictionary<string, ServiceConfig>
        {
            {"MechTech", new ServiceConfig
            {
                DisplayName = "MechTech",
                StatName = "MechTechSkill",
                Bonus = 10,
                DurationDays = 15,
                Cost = 450000,
                BoardChance = 0.4
            }},
            {"MedTech", new ServiceConfig
            {
                DisplayName = "MedTech",
                StatName = "MedTechSkill",
                Bonus = 5,
                DurationDays = 15,
                Cost = 250000,
                BoardChance = 0.3
            }}
        };

        /// <summary>Mech rumors (v0.10): MW5-style rumor chains sold on cantina
        /// boards — collect fragments, receive a travel lead, hunt the exact
        /// 'Mech. Disabled wholesale by Enabled=false (roll, purchase, hooks and
        /// patches all gate on it — the board never offers rumors and existing
        /// chains freeze; they still resolve if their contracts run).</summary>
        public RumorSettings Rumors = new RumorSettings();
    }

    /// <summary>Mod-level rumor configuration (pack-independent). Target pool,
    /// fragment prices, reveal texts and the offer chance live in the pack's
    /// CantinaRumorDef; everything here wires the feature to the mod's own
    /// contract templates and factions.</summary>
    public class RumorSettings
    {
        /// <summary>Master switch — like Services, the whole feature can be
        /// turned off per pack.</summary>
        public bool Enabled = true;

        /// <summary>How many chains may collect fragments at the same time.
        /// A successful board roll picks uniformly between fragment offers of
        /// each collecting chain and (while below the cap) a new chain start.</summary>
        public int MaxCollectingChains = 2;

        /// <summary>ContractOverride id of the lead (TravelOnly pointer)
        /// template, shipped in the mod's contracts/ folder.</summary>
        public string LeadContractId = "cantina_rumor_lead";

        /// <summary>ContractOverride id of the hunt (Assassinate with a Manual
        /// target lance) template.</summary>
        public string HuntContractId = "cantina_rumor_hunt";

        /// <summary>Employer faction for both contracts. SelfEmployed = the
        /// company hunts for itself, which is exactly what a bought rumor is.</summary>
        public string EmployerFaction = "SelfEmployed";

        /// <summary>OpFor fallback when the target system exposes no live
        /// contract targets (ContractTargetIDList empty).</summary>
        public string TargetFactionFallback = "NoFaction";

        /// <summary>Straight-line cap (starmap units) from the player's current
        /// system for lead targets. On a 2888-system map an unrestricted roll
        /// is a 48-day trip half a map away (field bug 18.12); the median hop
        /// is ~13 units, so 150 ≈ a region over. The cap widens in steps when
        /// the preferred band+radius pool is empty. 0 = no cap.</summary>
        public float LeadMaxDistance = 150f;
    }

    /// <summary>Per-type contractor configuration. StatName is a game constant,
    /// not a user-facing setting.</summary>
    public class ServiceConfig
    {
        public string DisplayName = "MechTech";
        public string StatName = "MechTechSkill";
        public int Bonus = 10;
        public int DurationDays = 15;
        public int Cost = 450000;
        /// <summary>Chance [0..1] for this service to appear at each board refresh.</summary>
        public double BoardChance = 0.4;

        internal static ServiceConfig For(string serviceType)
        {
            ServiceConfig cfg = null;
            Core.Settings?.Services?.TryGetValue(serviceType, out cfg);
            return cfg;
        }
    }
}
