using System;
using System.Collections.Generic;

namespace BTCantinaMissions.Domain
{
    /// <summary>One reveal tier of a rumor chain: a pool of titles (random pick
    /// per showing, like board flavor) and one body. Placeholders are
    /// white-listed by tier index — {weight} from the first tier, {chassis}
    /// from the second, {variant}/{system} only in the last. Enforced by
    /// RumorCatalog validation at load time, so an over-eager template cannot
    /// leak the variant before the player paid for it.</summary>
    public class RumorRevealTier
    {
        public string[] Titles;
        public string Body;
    }

    /// <summary>Static definition of the rumor system, loaded from a
    /// CantinaRumorDef JSON (ModTek custom resource). One def per pack: the
    /// target pool is pack-curated, the reveal tiers are one global text pool —
    /// no per-mech message overrides (design decision 04.12). No Description
    /// block: unlike CantinaJobDef entities, this is a singleton config — the
    /// file itself is the identity (catalog keys by manifest entry id).</summary>
    public class CantinaRumorDef
    {
        /// <summary>Chance [0..1] for a rumor offer to appear at each board
        /// refresh — one roll covers both chain starts and next fragments, in
        /// the same cantina or anywhere else (pacing gate is the low chance,
        /// not travel rules). Kept low on purpose: a rumor is a special event,
        /// not a commodity.</summary>
        public double BoardChance = 0.15;

        /// <summary>Fragments needed to complete a chain and issue the lead.</summary>
        public int FragmentsRequired = 3;

        /// <summary>Escalating fragment prices — the last entry repeats beyond
        /// the list. Fallback when unset: flat FragmentCost.</summary>
        public List<int> CostPerFragment;
        public int FragmentCost = 100000;

        /// <summary>MechDef ids the chain can target (pack-curated pool).
        /// Targets of unresolved chains are excluded at roll time, and every
        /// candidate must pass the spawnability check (MinAppearanceDate +
        /// RequiredToSpawnCompanyTags, engine semantics from
        /// TagSetQueryExtensions.CanRandomlySelectUnitDef) before the rumor is
        /// published on a board.</summary>
        public List<string> TargetMechs;

        /// <summary>Reveal tiers; index 0 = first fragment. Must have exactly
        /// FragmentsRequired entries (validated at load).</summary>
        public List<RumorRevealTier> RevealTiers;

        /// <summary>Price of the fragment being bought (0-based index).</summary>
        public int FragmentCostAt(int fragmentIndex)
        {
            if (CostPerFragment != null && CostPerFragment.Count > 0)
                return CostPerFragment[Math.Min(fragmentIndex, CostPerFragment.Count - 1)];
            return FragmentCost;
        }
    }
}
