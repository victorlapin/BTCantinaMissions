# BTCantinaMissions

A job board — and bar-stool mech rumors — in the local cantina for HBS BattleTech (Unity + HarmonyX, ModTek).

<p align="center">
  <img src="img/Screenshot_1.jpg" alt="The cantina job board: offered jobs with rewards, pagination and active jobs" width="890"><br>
  <em>The job board on a cantina world — offers with payouts, page switcher, active jobs.</em>
</p>

<p align="center">
  <img src="img/Screenshot_2.jpg" alt="Abandon confirmation dialog over the board" width="890"><br>
  <em>Abandoning a job asks for confirmation — all progress is lost. Delivering a consuming job gets one too, spelling out exactly what leaves your inventory.</em>
</p>

<p align="center">
  <img src="img/Screenshot_3.jpg" alt="Salvage screen with cantina target highlighted" width="890"><br>
  <em>The salvage screen highlights cantina-collectible items with a cyan outline — including mech parts created by disassembling full mechs (CustomSalvage).</em>
</p>

<p align="center">
  <img src="img/Screenshot_4.png" alt="Cantina board with a mech rumor for sale" width="890"><br>
  <em>A mech rumor for sale on the board — the gold line is the bar talk (an Assault 'Mech, quiet on the nets) with its price. Each fragment bought reveals more: weight class first, the exact variant and its system last.</em>
</p>

The DLL is modpack-agnostic; job/reward definitions live in per-modpack packs
(`packs/<Name>/` in the repo). Releases are **self-contained drop-in zips per
supported modpack** (`BTCantinaMissions-<Pack>-v<version>.zip`); the RT pack
(the maintained one) ships with the release. Requirements below describe the RT
pack configuration. To support another modpack, copy `packs/RT` as a starting
point and retarget the pools — see `packs/RT/BALANCE.md` for the balancing
methodology.

Planets carrying the tag configured in `PlanetTag` get a cantina. The default is
the vanilla `planet_pop_large` (populous worlds — roughly a fifth of the systems
on a typical map), so the mod works on unmodified maps; modders wanting curated
placement can point `PlanetTag` at a custom tag instead.
By default the store button in the location bar (the one next to Hiring hall) is
**replaced** by a **Cantina** button. It is enabled everywhere: on cantina planets it
opens the full job board; anywhere else it opens your **contract ledger** — active
jobs with live progress, deliverable and abandonable from any world, but no new
offers (those are only posted on cantina worlds). The store itself stays reachable
through the left navigation menu (provided by IRTweaks).

Two settings change how you get in:

- `InterceptStoreButton: false` leaves the store button completely vanilla — for
  modpacks where the store has no alternative entry (no IRTweaks left menu).
- `CantinaHotkey` (e.g. `"F7"`) opens the board/ledger with a key press from the
  ship room view (the same scope where the location bar lives) — independent of
  the button.
Inside the board: small jobs — destroy specific units, collect and hand over
items, mechs, salvage parts or vehicles. Take a job, do the work out in the
field, come back and deliver it for C-Bills (and bonus items). The board
refreshes monthly.

## Requirements

| Mod | Status |
|---|---|
| [ModTek](https://github.com/BattletechModders/ModTek) | required |
| [JwTweaks](https://github.com/wmtorode/JwTweaks) (CustomSaveBlocks enabled) | **hard dependency** — mod state persists through its custom save blocks |
| [IRBTModUtils](https://github.com/BattletechModders/IRBTModUtils) | pulled in by JwTweaks — its AAR objective patch renders partial cantina progress as gold `RESULT`; without it those lines would read as red `FAILED` |
| [IRTweaks](https://github.com/BattletechModders/IRTweaks) (StreamlinedMainMenu enabled) | optional — required for the default store-button takeover (`InterceptStoreButton: true`): its left menu is the store's only remaining entrance. Packs that keep the store vanilla ship `InterceptStoreButton: false` + `CantinaHotkey` instead |
| [CustomSalvage](https://github.com/BattletechModders/CustomSalvage) | optional — improves chassis-family resolution for mech/part jobs |
| [LewdableTanks](https://github.com/BattletechModders/LewdableTanks) | optional — vehicles enter the hooks as fake mechs; enables chassis-family resolution for them (`VAssemblyVariant`) |
| [BTSimpleMechAssembly](https://github.com/mcb5637/BTSimpleMechAssembly) | optional — alternative chassis-family source for mech/part jobs |

Chassis-family resolution is a cascade: the `unit_chassis_*` unit tag first,
then CustomSalvage's AssemblyVariant, then (for LewdableTanks fake-vehicles)
`VAssemblyVariant` on the real vehicle chassis, then BTSimpleMechAssembly's
variant lookup, finally the chassis display name. A missing mod simply skips
its step; version drift in modpacks degrades gracefully with a log warning
instead of crashing.

## Gameplay

- The board is **global** (one per campaign), regenerated when you visit any cantina
  planet or at the start of each month. Taken jobs are never wiped by the refresh.
- Up to `MaxActiveJobs` jobs at once; duplicates of the same job/target are blocked at take time.
- Take / Deliver / Abandon straight from the board popup — it updates in place.
  Delivering a consuming job and abandoning ask for confirmation: a dialog over
  the board lists exactly what will be removed (and the payment) — **Enter**
  confirms, **Esc** cancels.
- **Esc** closes the board and reward popups.
- Job types:
  - **DestroyTagged** — kill N units matching a tag set (`unit_vtol`, `unit_mech&unit_light`,
    `unit_light&unit_turret`...) — mechs, vehicles and turrets alike.
  - **DestroyChassis** — kill N units of a specific chassis family ("Destroy 3 Locust",
    "Destroy 2 Scimitar") — mechs and vehicles (LewdableTanks); forcing the pilot to
    eject counts. Only units
    **destroyed by your own lance** count: allied and employer forces (MissionControl
    allies, base turrets) finishing your targets do not advance the job. Forcing a
    pilot to eject (including PanicSystem panic ejections) counts as a kill. Works in
    any **campaign** contract, regardless of mission outcome; skirmish never counts.
    Kill counting honors `ExcludedKillTags` (settings): units carrying a listed
    tag never count — the RT pack excludes UAV drones and battle armor, so cheap
    filler cannot farm jobs.
  - **DestroyFaction** (v0.9) — kill N units of a specific faction ("Destroy 6
    Kuritan units"). Attribution is by the **team the unit fought for** in the
    contract (the faction that fielded it), not by def tags — a unit eligible for
    several factions' spawn pools belongs to whichever side dropped it. Turrets
    count toward the faction of the base owner. The same player-lance-only rule,
    `ExcludedKillTags` filtering and any-contract scope apply as above. The target
    faction is picked per board from the **enemies of the system's owner that the
    system itself can field as contract targets** (`FactionSource: "OwnerEnemies"`
    — the Enemies list intersected with the live `ContractTargetIDList`, so the
    job is always completable where it is offered and follows ownership flips:
    WarTechIIC rewrites those lists as the war moves borders); packs can exclude
    factions via `ExcludedFactions` (both shipped packs exclude `Locals`).
  - **CollectItems** — obtain N of a specific component.
    `Acquire` mode: keep them, the reward pays for reaching the goal.
    `Deliver` mode: the items are removed from your inventory on delivery.
    Deliver progress **mirrors the live inventory**: it starts from what you
    already have in stock when you take the job (shown right on the board),
    follows every purchase, sale and installation, and is re-synced on every
    save load. Stock above the target shows as "· N in stock" — selling from a
    surplus keeps the job ready; dropping below the target sets it back with a
    red toast.
  - **CollectMech** — a unit of the given chassis family (e.g. any Locust;
    with LewdableTanks this includes vehicles — any Scimitar, Saracen, VTOL...).
    `Acquire` mode: keep the unit, the reward pays for reaching the goal.
    `Deliver` mode (the shipped packs): progress mirrors the live hangar —
    counted are active bays, stored chassis and units going through the refit
    queue, and selling, scrapping or readying keeps the counter honest in both
    directions (old saves re-sync on load). Delivery opens a unit picker on the
    board: choose a bay 'Mech or a stored chassis. Active 'Mechs are stripped
    first — **equipment always returns to your inventory**, the buyer takes the
    bare chassis. Units mid-refit count toward progress but cannot be handed
    over until the work order completes.
  - **CollectMechParts** — collect N salvage parts of the family (mech or
    vehicle). In `Deliver` mode the parts are consumed: delivery opens a staged
    picker where you mark parts variant by variant (mixed variants are fine —
    three parts of a Griffon need not share a variant), undamaged parts are
    taken first.
- Rewards: a base C-Bill amount (from the job def) plus an optional item
  collection roll, shown in a reward popup with a full breakdown. At payout
  time the C-Bill base is multiplied by the career's **Contract Payment**
  economy slider — the same `Finances.ContractPricePerDifficulty` coefficient
  the game uses for contract payouts (e.g. Cheapskate 50% pays half, Generous
  150% pays one and a half times; the base numbers are balanced against the
  Normal 100% baseline). Target counts and item rolls are **not** scaled —
  only C-Bills. Delivering items you no longer have is blocked.
- **Location-specific jobs**: some jobs only appear on cantinas located on planets
  with a certain tag — exotic hardware on `planet_other_blackmarket` worlds,
  electronics contracts on `planet_other_comstar` worlds.
- Toast notifications for progress, READY state and rewards (toggle in settings).
- **Combat feedback**: killing a cantina target shows a cyan floatie over the
  unit (`Cantina: Destroy VTOLs 3/5`, green `COMPLETE!` when done). After the
  mission, cantina results appear in the After Action Report's **objectives**
  list: completed jobs as green `SUCCESS`, partial progress as gold `RESULT`
  (the same styling DropCostsEnhanced uses for its cost lines). Floaties can
  be disabled with `CombatFloaties: false` — tracking and AAR lines are
  unaffected.
- **Salvage highlight**: collect-type job targets get a cyan outline on the
  salvage screen — making it obvious what to pick up. Works on initial salvage
  and on items added after CustomSalvage disassembly (full mech → parts).
  With `MechLabHighlight: true` the same outline appears in the **MechLab** —
  a visual reminder not to sell or install items the cantina wants.
- **Contractor crews** (v0.8): MechTech and MedTech teams occasionally appear
  on the cantina board as service entries. Each board refresh rolls
  independently for each crew type — sometimes they're there, sometimes not.
  Hiring pays a one-time C-Bill fee and applies a timed boost through the
  game's native `TemporarySimGameResult` system: repair/refit speed for
  MechTechs, pilot healing for MedTechs. While a boost is active, that crew
  type won't appear on boards again. The boost timer runs in real game days
  and is highlighted natively in the Argos UI (colored stat numbers).
- **Mech rumors** (v0.10): MW5-style treasure hunts sold piece by piece. With
  a low probability a board refresh posts a rumor offer (it takes a board
  slot, like crews). Buy fragments to assemble a trail — each fragment
  reveals more (weight class → chassis family → variant and system) and
  costs more. Collecting the final fragment issues a **lead**: a travel-only
  pointer contract visible on the starmap from anywhere; accepting it flies
  you there (60-day expiry — informants' info goes stale). The lead points to
  a system rolled from the target's difficulty band within a starmap radius
  of your current location (`Rumors.LeadMaxDistance`, default 150 units ≈ one
  region), so hunts stay a trip, not a career. On arrival the
  lead closes and a **hunt contract** spawns on the spot: an Assassinate
  whose enemy lance contains the exact 'Mech — its name in the contract
  title. Negotiation and salvage are fully normal (CustomSalvage parts, salvage
  shares): **the rumor buys access, not the 'Mech**. Any hunt outcome closes
  the chain; an unaccepted lead or hunt expiring ends it with a "trail went
  cold" toast. Up to two chains may collect at once (an unwanted chain never
  blocks new rumors; it can also be abandoned from the board or ledger —
  fragments already bought are not refunded). Chain status shows in the
  ledger on every world. Targets come from a pack-curated pool and pass the
  engine's own spawn gate (`MinAppearanceDate` + `RequiredToSpawnCompanyTags`,
  e.g. clantech-gated mechs never appear before the company discovers clantech)
  before a rumor is even posted; pool entries from optional content packages
  that aren't installed are skipped silently.

## Settings (`settings.json`)

A template with the pack's defaults ships inside each pack zip (repo:
`packs/<Pack>/settings.json`); it is only seeded on install and never
overwritten afterwards — local tweaks survive updates.

```jsonc
{
  "PlanetTag": "planet_pop_large",      // which planets have a cantina (vanilla tag:
                                      //   populous worlds, no map edits needed)
  "JobsPerBoard": 4,                  // jobs offered per board
  "MaxActiveJobs": 3,                 // concurrent active jobs
  "NotifyOnProgress": true,            // toasts on progress ticks
  "NotifyOnReady": true,               // green READY toast / red NOT READY toast
  "CombatFloaties": true,              // cyan floaties over cantina targets killed
                                      //   in combat ("Cantina: 3/5"); false = silent
                                      //   tracking (progress and AAR still work)
  "SalvageHighlight": true,            // cyan outline on cantina collectibles in the
                                      //   salvage screen (helps pick the right items)
  "MechLabHighlight": false,           // cyan outline on cantina collectibles in the
                                      //   MechLab (helps avoid selling/installing them)
  "DebugLogging": false,               // verbose log to .modtek/battletech.log
  "DumpStateOnSave": false,            // debug: state_dump.json next to the mod
  "CantinaHotkey": "",                 // optional KeyCode ("F7") opening the board/ledger
                                      //   from the ship room view; empty = disabled
  "InterceptStoreButton": true,        // replace the store button with the Cantina button;
                                      //   false keeps the store vanilla (use the hotkey)
  "DisplayNameTagOverrides": {         // display names for DestroyTagged tag targets;
    "unit_vtol": "VTOL",               // replaces the whole dictionary when present —
    "unit_legendary": "Legendary unit",  // include the defaults you want to keep;
    "unit_primitive": "Primitive unit"  // unlisted tags fall back to humanization
  },
  "ExcludedKillTags": [                // units carrying these tags never count toward
    "unit_uav",                        //   kill jobs — no progress, floaties or AAR
    "unit_battlearmor"                 //   lines (RT default: drones and battle armor;
                                       //   BTX ships [])
  },
  "ExcludedFactions": [                // faction ids never offered as DestroyFaction
    "Locals"                           //   targets (both shipped packs exclude Locals;
                                       //   non-real factions are always dropped)
  },
  "Services": {                        // v0.8: contractor crews on the board;
    "MechTech": {                      //   each type rolls independently at refresh
      "Bonus": 10,                     //   +10 to repair/refit speed
      "DurationDays": 15,              //   boost duration in game days
      "Cost": 450000,                  //   one-time hire fee
      "BoardChance": 0.4               //   probability of appearing on a refresh
    },
    "MedTech": {                       //   +5 to pilot healing speed
      "Bonus": 5,
      "DurationDays": 15,
      "Cost": 250000,
      "BoardChance": 0.3
    }
  },
  "Rumors": {                          // v0.10: mech rumors (see Gameplay);
                                      //   "Enabled": false switches the whole
                                      //   feature off (no offers, no hooks)
    "Enabled": true,
    "MaxCollectingChains": 2,          // chains collecting fragments at once
    "LeadContractId": "cantina_rumor_lead",   // ContractOverride ids of the mod's
    "HuntContractId": "cantina_rumor_hunt",   //   lead/hunt templates (contracts/)
    "EmployerFaction": "SelfEmployed", // both contracts' employer (the company
                                      //   hunts for itself)
    "TargetFactionFallback": "Pirates",// OpFor fallback when the target system
                                      //   has no live contract-target list
    "LeadMaxDistance": 150             // starmap-unit radius from the player's
                                      //   current system for lead targets; the
                                      //   roll prefers systems that also fit the
                                      //   target's difficulty band, then widens
                                      //   (nearby → band → anywhere). 0 = no cap
  }
}
```

## For modders: adding jobs

Jobs are `CantinaJobDef` JSON files (in the repo: `packs/<Pack>/jobs/`; in the
installed mod: `jobs/` at the mod root — the packaging step flattens the pack).
They are registered as a ModTek `CustomResourceTypes` entry in the pack's
`mod.json`:

```jsonc
{
  "Description": {
    "Id": "cantinaJob_collectItems",
    "Name": "Collect {target}",     // {target} is substituted from the pool
    "Icon": ""
  },
  "ObjectiveType": "CollectItems",  // DestroyTagged | DestroyChassis | DestroyFaction |
                                    //   CollectItems | CollectMech | CollectMechParts

  // Target pool — the generator picks one random entry per board slot.
  // Use the pool matching the objective type; single-entry pool = fixed target.
  "UnitTagPool": ["unit_vtol", "unit_light&unit_mech"],        // DestroyTagged, & = all tags
  "ChassisPool": ["locust", "stinger", "Scimitar"],            // DestroyChassis / CollectMech / CollectMechParts
  "ItemPool": [                                                // CollectItems — explicit catalog:
    { "Id": "Weapon_Laser_Medium", "ItemType": "Weapon" },     //   the ID prefix alone is not
    { "Id": "Gear_Engine_XL", "ItemType": "HeatSink" }         //   reliable for modded items
  ],
  "FactionSource": "OwnerEnemies",  // DestroyFaction only: "Static" (pick from FactionPool)
                                    //   or "OwnerEnemies" (pick from the system owner's
                                    //   enemies — local, always completable; FactionPool
                                    //   becomes the fallback)
  "FactionPool": ["Kurita"],        // DestroyFaction: static faction ids ("Kurita")

  "MinTargetCount": 5,              // random count range per instance
  "MaxTargetCount": 10,
  "ItemMode": "Acquire",            // Acquire | Deliver — Deliver consumes the
                                    //   target on handover; since v0.7 it applies
                                    //   to CollectItems, CollectMech and
                                    //   CollectMechParts alike

  "Reward": {
    "CBills": 150000,                        // fixed payout
    "ItemCollection": "CantinaReward_Tier1", // optional itemCollection CSV id
    "ItemCount": 1                           // weighted-random rolls from it (default 1)
  },

  "MinSystemDifficulty": 1,         // board eligibility per system
  "MaxSystemDifficulty": 20,
  "RequiredSystemTags": [],         // planet gate: the job only appears on cantinas
                                    // of systems carrying ALL of these tags
  "Weight": 8                       // weighted pick among eligible defs
}
```

`ItemType` is the vanilla `ComponentType` enum: `Weapon | AmmunitionBox | HeatSink |
JumpJet | Upgrade`.

`RequiredSystemTags` gates a job to specific worlds — all listed tags must be on
the star system for the job to enter its cantina board. Tags live in the star
system definitions (e.g. the InnerSphereMap data): examples from the shipped jobs
are `planet_other_blackmarket` (exotic hardware) and `planet_other_comstar`
(electronics contracts). Use it for regional/location flavor.

Destroy-units targets should be things the player can identify in combat by sight
(unit type, weight class, recognizable archetype like carriers). A tag's display
name is controllable: add a `DisplayNameTagOverrides` entry in `settings.json`
to map any specific tag to a proper human-readable name (unlisted tags fall back
to automatic humanization of the tag id). That fixes what the **board** says — but
the player still has to recognize the target on the field, so purely internal
spawn markers such as `unit_indirectFire` remain frustrating targets even with a
pretty name. One hard rule: never list a tag in `ExcludedKillTags` that a job
targets — the exclusion always wins over job matching, silently.

Reward collections are vanilla `ItemCollectionDef` CSVs (`packs/<Pack>/rewards/`;
`rewards/` in the installed mod) — `id, type, count, weight`. A roll grants one weighted-random entry per
`ItemCount`; missing or empty collections are not an error — the C-Bills still
pay out.

### For modders: configuring rumors

Rumors are driven by one `CantinaRumorDef` JSON per pack (`packs/<Pack>/rumors/`
in the repo; `rumors/` installed), registered as a `CantinaRumorDef`
`CustomResourceTypes` entry in the pack's `mod.json`:

```jsonc
{
  "BoardChance": 0.15,        // offer probability per board refresh — keep it
                              //   low: a rumor is a special event, not a commodity
  "FragmentsRequired": 3,     // fragments to complete a chain
  "CostPerFragment": [75000, 125000, 200000],  // escalating prices; the last
                              //   entry repeats; fallback: flat "FragmentCost"
  "TargetMechs": [            // MechDef ids — the curated pool; targets of
    "mechdef_atlas_AS7-D-HT"  //   unresolved chains are excluded at roll time
  ],
  "RevealTiers": [            // exactly FragmentsRequired entries; index 0 is
    {                         //   the first fragment
      "Titles": [             // random pick per showing, like board flavor
        "Rumor: something {weight} and mean"
      ],
      "Body": "Bar-talk flavor for the offer line."
    }
  ]
}
```

Tier titles carry a **placeholder white-list, enforced two ways** (a load-time
warning and empty substitution at render time): `{weight}` from tier 0,
`{chassis}` from tier 1, `{variant}` and `{system}` only in the last tier —
the reveal ladder cannot leak the variant before the player paid for it. Data
sources: `{weight}`/`{chassis}` from the chassisdef, `{variant}` from the
mechdef's `UIName`, `{system}` is rolled when the chain completes.

Every pool candidate passes the engine's own spawn gate before a rumor is
posted (`MinAppearanceDate` reached, all `RequiredToSpawnCompanyTags` in the
company tags — the same check as `CanRandomlySelectUnitDef`). Ids that don't
resolve in the installation (optional content packages) are skipped silently
— enable `DebugLogging` while curating to see who gets filtered and why.

Out of the box every `planet_pop_large` world has a cantina. For curated placement,
set `PlanetTag` to a custom tag and add it to the chosen star system definitions.

## Building from source

- .NET SDK, `dotnet build` (net472; targeting packs come from
  `Microsoft.NETFramework.ReferenceAssemblies`, so Visual Studio is not required).
  Use `-c Release` for shipping binaries; `-p:DeployDir=...` copies the DLL into
  the mod folder automatically after the build.
- Copy `CHANGEME.Directory.Build.Props` to `Directory.Build.Props` and point it at
  your game/mod folders (the build then deploys the DLL **plus the dev pack**
  — `packs/RT` by default, override with `-p:Pack=<Name>` — into the game mod
  folder, cleaning stale pack files first).
- Release artifacts: `python package.py [Pack ...]` builds the DLL and zips
  every pack (or the listed ones) into `dist/`. Packs are versioned in lockstep
  with the DLL — a `mod.json` version mismatch against `AssemblyVersion` fails
  the packaging.
- HarmonyX is referenced from `ModTek/lib`; private fields are accessed via
  [Krafs.Publicizer](https://github.com/pardeike/Publicizer) — `Assembly-CSharp`
  and `BTSimpleMechAssembly` are publicized (compile-time copies only; at runtime
  the original assemblies are used as-is). `InControl.dll` is a build-time-only
  reference (the `PlayerAction` type appears in `GenericPopupBuilder` signatures).

## Known limitations

- **Deliver staging** is minimal on purpose: parts are staged one click at a
  time (no "stage all" button), and **Esc** closes the whole board from the
  staging view — **Back** is the in-flow way out. Units going through a refit
  (readying) count toward CollectMech progress but cannot be delivered until
  the work order completes.
- **Destroy targets** are limited to traits the player can identify in combat
  (unit type, weight class, recognizable archetypes such as carriers) — by
  design; see the note for modders above.
- **JwTweaks** is a hard dependency for persistence: mod state survives
  saves/loads exclusively through its custom save blocks. The `CustomSaveBlocks`
  feature must be enabled — with it off, the board regenerates on every load
  and all job progress is lost. Startup checks the toggle in JwTweaks' mod.json
  and logs a loud warning when it is off (there is no in-game notice).
- **IRTweaks** matters only for the default setup (`InterceptStoreButton: true`):
  its left menu is the store's only entrance while the button is repurposed.
  Running this flag without IRTweaks' `StreamlinedMainMenu` leaves the store
  unreachable — a misconfiguration the mod does not compensate for.
- The monthly board refresh is anchored to the financial report and is skipped
  while in transit (the board regenerates on the next cantina arrival).
- English only, no localization.

## License

MIT — see [LICENSE](LICENSE).

## Status

v0.11 — **mech rumors, field-hardened** (full playthrough verified on the
RT pack). Hunt map now rolls from the target system's supported biomes — the
map, the list biome badge and the combat music all follow (vanilla picked the
first map for the type, urban on dead martian worlds). The hunt spawns after
the system's first contract fetch completes, so closing the lead immediately
on arrival no longer loses it to the list regeneration, and the command
center's contract list refreshes in place — the hunt shows up on top as a
priority contract instead of hiding at the bottom. The hunt template is
rebuilt on a proven procedural Assassinate skeleton (stable under
MissionControl/BiggerDrops), texts and the target substitution survive
save/load (post-load redecoration — the engine rebuilds contract overrides
from templates on every load), objectives name the exact 'Mech, and the hunt
pays zero C-Bills: the salvage is the payout. Lead targets roll within
`Rumors.LeadMaxDistance` (default 150 starmap units) of the player — a region
over, not half a map. Also fixes travel contracts having no engine guid (buy
callback crash, hunt never spawning).

v0.10 — **mech rumors**: MW5-style treasure hunts. Low-probability rumor
offers on cantina boards (one roll per refresh, taking a board slot like
contractor crews); buy fragments up a reveal ladder (weight → chassis →
variant + system) with escalating prices; collecting the chain issues a
travel-only lead contract (visible from anywhere, native travel flow, 60-day
expiry), and closing the lead on arrival spawns an Assassinate hunt with the
exact 'Mech in the enemy lance — name in the contract title, normal
negotiation and CustomSalvage salvage (the rumor buys access, not the 'Mech).
Up to two chains collect at once; unwanted chains can be abandoned; chain
status shows in the ledger everywhere; targets come from a pack-curated pool
gated by the engine's own spawn checks (`MinAppearanceDate`,
`RequiredToSpawnCompanyTags`). Whole feature switchable with
`Rumors.Enabled` in settings. Contract templates ship in `contracts/`
(lead: type-47 pointer; hunt: Assassinate with a Manual target lance),
pack pools in `packs/<Pack>/rumors/` (`CantinaRumorDef` custom resource).

v0.9 — faction kill jobs (**DestroyFaction**). "Destroy 6 Kuritan units":
kills are attributed by the team the unit fought for in the contract (not by
its def's faction tags — a unit in several factions' spawn pools belongs to
whoever fielded it; turrets count for the base owner's faction), with the
same player-lance-only rule and `ExcludedKillTags` filtering as the other
kill jobs. The target faction is picked per board from the enemies of the
cantina system's owner **narrowed to the system's live contract-target list**
(`FactionSource: "OwnerEnemies"` — guaranteed completable where offered, and
it follows ownership flips: WarTechIIC rewrites those lists as the war moves
borders); a def may instead ship a static `FactionPool`. New `ExcludedFactions`
setting (both shipped packs exclude `Locals`; non-real factions are dropped
automatically). The board shows the faction's demonym ("Kuritan").

v0.8.2 — field fix: a fresh career starting on a cantina world crashed at
sim attach. The game assigns the initial system via SetCurrentSystem(CurSystem,
force: true) — a forced self-set that bypasses the game's own no-op guard, so
the arrival hook ran in full during _OnAttachUXComplete and the "new jobs"
toast hit the ship room's not-yet-wired toast stack (NullReferenceException;
save loads were unaffected — their self-set is unforced). The hook now
classifies calls into normal arrivals (board + toast), unforced self-sets
(save load — keep the persisted board), and the initial forced self-set:
board is still generated for the starting cantina, the toast is skipped.

v0.8.1 — field fix: the Leave button could vanish from the cantina board while
contractor crews were offered. The popup's button pool is sized when the board
opens; the formula counted job offers and active jobs but not service hire
buttons (which displace job offers from their slots), so the pool came up
short — and the option-paging renderer laid entries out against the fixed
maximum button count instead of the actual pool, writing the page switch and
the Leave button past the end of the pool. On a board with both crews and two
jobs only three content buttons were visible and none of them was Leave;
hiring both crews shrank the content back into the pool and Leave reappeared.
The pool formula now counts service entries, and the paginator derives page
capacity from the real pool size.

v0.8 — contractor crews. MechTech and MedTech teams occasionally appear on the
cantina board as service entries, competing with jobs for board slots (each
successful roll takes one of the `JobsPerBoard` positions). Each crew type
rolls independently at every board refresh — sometimes both are there,
sometimes neither. Hiring pays a one-time C-Bill fee and applies a timed boost
through the game's native `TemporarySimGameResult` system (+10 repair/refit
speed for MechTechs, +5 pilot healing for MedTechs, 15 days). The boost timer
runs in real game days, persists through saves, and is highlighted natively
in the Argos UI (colored stat numbers). While a crew is working, that type
won't appear on boards again until the contract expires. Only offered on
cantina planets; the ledger (non-cantina worlds) shows active boosts but no
hire buttons.

**Disabling contractors**: if you don't want this feature, remove or empty
the `Services` section in `settings.json`. Setting `BoardChance` to `0` for
a specific type disables just that crew (e.g. keep MechTechs, drop MedTechs).
An already-hired boost runs its course regardless — it lives in the game's
native timer, not in the mod's state.

v0.7.2 — two post-release fixes. Glyphs: the progress arrow and long dash in
cantina AAR lines and the post-combat summary toast rendered as a missing-glyph
box (the game's font subset carries neither character) — progress now reads
`+2 (2/7)` and completions use a plain hyphen. Crash on init: vanilla fires
`OnNewQuarterBegin` from `InitCompanyStats` while a new career — or the prewarm
sim built at every game boot — is still being assembled, before the current
system exists; the month-boundary hook now bails out until the sim is complete
instead of throwing a NullReferenceException.

v0.7.1 — AAR fix: cantina results now show after **every** contract. They used
to appear only on flashpoint end screens — the Other Results panel the old hook
wrote to is dormant on contract reports (activating it yields an empty panel).
Entries are now appended to the report's objectives list through the same
mechanism DropCostsEnhanced uses; partial progress renders as gold `RESULT` —
a recolor provided by IRBTModUtils, which JwTweaks already depends on (install
requirements are unchanged). Flashpoint end screens no longer repeat the last
battle's cantina lines. Also new: the `ExcludedKillTags` setting — units carrying
a listed tag never count toward kill jobs (no progress, no floaties, no AAR
lines); the RT pack defaults exclude UAV drones and battle armor, BTX ships an
empty list.

v0.7 — Deliver for units and parts: the Collect 'Mech / 'Mech parts / vehicle
jobs now hand the goods over (Acquire → Deliver). A staged picker on the cantina
board selects which family variants (parts) or which unit (bay / storage) to
deliver; active 'Mechs are stripped first, so equipment always returns to your
inventory. Progress mirrors the live hangar: selling, scrapping, feeding parts
into an assembly, or readying a 'Mech keeps the counters honest in both
directions, and old saves re-sync on load. Vehicle delivery rewards were
rebalanced to a trade anchor (shop-sell value × ~1.5) — mech rewards already
cleared it and are unchanged.

v0.6.2 — crash fix: with an active mech-collect job, chassis-family matching
queried the MechDef store with every salvage item's id, and non-mech ids
(e.g. gear) threw KeyNotFoundException out of the list-population hook.
Non-mechdef ids are now filtered before lookup and the store is queried via
TryGet.

v0.6.1 — salvage-highlight fixes: outlines now survive salvage confirmation
(leftover widgets are created after the screen's own init hooks stop firing)
and CustomSalvage mech disassembly (the whole list is rebuilt mid-screen);
full-unit salvage cards (whole mechs/vehicles, mech parts) no longer pick up
a false highlight from a stale internal-component reference left by
CustomSalvage on their widgets.

v0.6 — on top of v0.5: combat feedback (cyan floaties over killed cantina
targets with live progress; cantina results in the After Action Report's
Other Results panel), cyan salvage-screen highlights on collectible items
(including CustomSalvage disassembly and post-confirmation rescan), and an
optional MechLab highlight (`MechLabHighlight: true`) marking cantina
collectibles in the MechLab inventory to prevent accidental selling.

v0.5 — on top of v0.4: kill attribution (only the player's own
lance counts; forced ejections — PanicSystem included — count too), LewdableTanks
integration (vehicle collect jobs, chassis families), DestroyChassis jobs,
assault tiers across all job families, a contract ledger mode (jobs viewable and
deliverable on any world), a travel gate on taking jobs, monthly-refresh hardening,
career Contract Payment scaling of C-Bill rewards, a per-modpack data pack layout
(`packs/<Name>/`, per-pack zips), an optional `CantinaHotkey` entry independent
of the store button, and joke content (Quicsell jobs and rewards, primitive
hunts, omni targets).

v0.4 — on top of the v0.3 functional core (board generation, all four job
types, persistence, rewards, notifications, paginated UI): inventory-tracking
hardening (all `AddItemStat`/`RemoveItemStat` overloads, stat-key id
normalization), Deliver progress mirrors the live inventory with an on-board
stock display, turret destroy targets, MRM/LBX ammo in reward rolls, confirm
dialogs for Deliver/Abandon (Enter confirms, Esc cancels), Esc closes the
board and reward popups.
