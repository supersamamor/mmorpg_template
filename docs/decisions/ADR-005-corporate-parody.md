# ADR-005 — The game on this branch: a Philippine corporate and BPO parody

| Field | Value |
|-------|-------|
| Status | Accepted (direction); the working title and three features are open, see "Deferred" |
| Date | 2026-12-06 |
| Decided by | Project owner: "I want to extend and reskin/re-architect this template into a comedic, viral Philippine Corporate & BPO Parody MMORPG (working titles: Overtime Online, 9 to Die, or Cubicle Quest) featuring social/dating 'Duo-Radar' mechanics, a player-driven economy, and real-world payroll live-ops cycles." |
| Applies to | The branch `extend/job-based-mmorpg` only. `main` stays the neutral template (docs/FORKING.md) |

## Context
The template ships a small fantasy starter set ("Lumen Vale": three jobs, eight monsters, two maps, four NPCs) whose only purpose is to be the fixture for the engine and the reference for
new content. The owner wants a game made from it: a light office comedy set in a Philippine business district, with 13 jobs ("Replace generic fantasy classes with 13 standalone
corporate/BPO classes": Customer Service, Sales and Marketing, Billing and Collection, Accounts Payable, Project Accountant, QA, Procurement, Human Resource, Business Analyst, Software
Developer, Network Engineer, Project Manager, Company Nurse), a world of "Channeled city hub plazas (central business district, convenience stores, skywalks, pantries) + instanced
5-player dungeons", a daily attendance ("DTR") loop, security-guard NPCs, events on the payday calendar and duo bonds between two players.

FORKING.md says how a game is made from the template: fork, keep the ids, change the display names, add content and a theme. This ADR records that the fork is this branch, what the
setting is, the rules for names, and what of the request was declined or put off.

## Decision

1. **This branch is the game's fork.** `extend/job-based-mmorpg` is never merged into `main`. Engine fixes go to `main` first and are merged into this branch, never the other way.
   Generic primitives added here for the game (T-1001 to T-1009) may be taken back to `main` by hand, as engine work without the game's content.
2. **The setting** is a fictional business district, **Sinag Central**, and the offices around it. Players are employees; monsters are office and commute pests; consumables are
   coffee and snacks; quests are work; the currency is **pesos**.
3. **The working title stays open** (the owner named three candidates). No title string is put in content or in the client yet: `config/name` in `client/project.godot`, the package
   names in `client/export_presets.cfg` and `UiText` keep the template's values until the owner picks one (FORKING §4.8).
4. **Naming rules.**
   - Original names only. No real brand, company, product, government agency or real person, and nothing copied from another game. A real-sounding name that is needed (a store, a
     form, a tax office) is invented.
   - Humour is light, about office life everyone knows, and kind: no joke at the expense of a real group of people, no profanity.
   - A few Tagalog or Taglish words are welcome where they read naturally ("merienda", "sweldo", "baon", "OT", "Ate", "Kuya", "suki"); the English around them must be
     understandable on its own.
   - People are not monsters: what players fight is things and pests (a coffee spill, a jammed printer, a mosquito), never a kind of colleague or customer.
5. **Ids stay, display names change** (FORKING §3 and §4). Every id, file name and asset key keeps the template's name (`job.warden`, `monster.gel_slime`, `item.iron_blade`,
   `map.starter_meadow`, `model.monster.gel_slime`): saves, references, tests and the scripted client runs hold them. Only display fields change: `name`, `title`, `description`,
   dialogue text, quest step descriptions, `currency_name`. Each thing keeps the role it has in play (FORKING §2), so no number changes with a name. New things of the game get ids in
   the game's own words.
6. **Text limits.** Nothing in the loader limits a display string, so the limit is what the layout check draws (`run-e2e -Run ui`): a name of at most 24 characters with no word over
   15 letters (the samples are 24 wide letters for item rows and "Extraordinarily Long Monster Name" elsewhere), and for longer texts the longest string the template had in the same
   field (a dialogue line 158, a dialogue choice 39, an item description 147, a skill description 85, a job description 82, a status description 68, an outfit description 71, a quest
   description 66, a quest step 65). A skill name stays within 14 characters with no word over 9 letters, because the skill bar shrinks its font until the longest word fits.

### Old and new display names (T-1010)

| Id | Template name | Name on this branch | Role kept |
|----|---------------|---------------------|-----------|
| `job.wanderer` | Wanderer | Trainee | The starting job |
| `job.warden` | Warden | Customer Service | The tank; T-1011 added the brief's four skills to its tree (the template's four stay) |
| `job.spellbinder` | Spellbinder | Software Developer | The caster; its skill tree is replaced by T-1013 |
| `map.starter_meadow` | Starter Meadow | Sinag Plaza | The first map: a business-district plaza |
| `map.thistle_hollow` | Thistle Hollow | Basement Parking | The second, rougher map |
| `monster.gel_slime` | Gel Slime | Coffee Spill | The first, harmless target |
| `monster.mossling` | Mossling | Desk Plant | The second step; also what `skill.call_seedling` summons |
| `monster.sting_wasp` | Sting Wasp | Plaza Mosquito | Small fast flyer that attacks first |
| `monster.rock_beetle` | Rock Beetle | Jammed Printer | Armoured, slow, hard to hurt |
| `monster.thornback_boar` | Thornback Boar | Rogue Pushcart | The plaza's big threat |
| `monster.thistle_burr` | Thistle Burr | Traffic Cone | Tough and passive, the parking's first step |
| `monster.dewhare` | Dewhare | Basement Rat | Quick small beast |
| `monster.duskwing_moth` | Duskwing Moth | Lamp Moth | Large flyer that stuns, the parking's hardest |
| `npc.guide` | Odalys, Vale Guide | Ate Liza, Onboarding Buddy | First quests, save point, free resets |
| `npc.merchant` | Brannoc, Meadow Merchant | Kuya Ben, Store Clerk | Shop and storage |
| `npc.smith` | Tamsin, Vale Smith | Jopet, IT Asset Desk | Refining |
| `npc.trainer` | Captain Brannoc, Warden Trainer | TL Carmela, CS Team Lead | The job quest of `job.warden` |
| `shop.meadow_goods` | Meadow Goods | Suki Corner | The convenience store |
| `currency_name` | crowns | pesos | |
| `worlds.default_name` | Greenhollow | Sinag Central | The name of a server started without `--world-name` |

Items, skills, statuses, outfits and quests, by the same rule:

| Id | Template name | Name on this branch |
|----|---------------|---------------------|
| `item.bone_dirk` (`dagger`) | Bone Dirk | Letter Opener |
| `item.iron_blade` (`sword_1h`) | Iron Blade | Steel Ruler |
| `item.oak_staff` (`staff`) | Oak Staff | Loud Keyboard |
| `item.wooden_buckler` (shield) | Wooden Buckler | Clipboard |
| `item.leather_cap` | Leather Cap | Company Cap |
| `item.padded_vest` | Padded Vest | Aircon Jacket |
| `item.healing_draught` (HP) | Healing Draught | Warm Pandesal |
| `item.focus_tonic` (SP) | Focus Tonic | 3-in-1 Coffee |
| `item.swift_elixir` | Swift Elixir | Energy Drink |
| `item.antidote` | Antidote | Menthol Balm |
| `item.realign_tonic` (stat reset) | Realign Tonic | Rethink Tea |
| `item.blank_page` (skill reset) | Blank Page | Blank Resume |
| `item.temper_shard` (refine material) | Temper Shard | Upgrade Chip |
| `item.gelcap_card` | Gelcap Card | Spill Card |
| `item.warden_token` | Warden Token | CS Badge |
| `item.gel_glob` | Gel Glob | Coffee Grounds |
| `item.mossy_fiber` | Mossy Fiber | Dry Leaf |
| `item.wasp_stinger` | Wasp Stinger | Mosquito Wing |
| `item.beetle_shell` | Beetle Shell | Toner Cartridge |
| `item.boar_tusk` | Boar Tusk | Squeaky Wheel |
| `item.thistle_down` | Thistle Down | Reflector Strip |
| `skill.second_wind` | Second Wind | Coffee Break |
| `skill.return_home` | Return Home | Clock Out |
| `skill.twin_strike` | Twin Strike | Follow-Up |
| `skill.shockwave` | Shockwave | Reply All |
| `skill.iron_guard` | Iron Guard | Deep Breath (T-1010: Please Hold; renamed by T-1011, which adds Hold Please) |
| `skill.tough_body` | Tough Body | Night Shift |
| `skill.ember_bolt` | Ember Bolt | Hotfix |
| `skill.mana_font` | Mana Font | Hotspot |
| `skill.cleanse` | Cleanse | Debug |
| `skill.call_seedling` | Call Seedling | Plant Parent |
| `skill.venom_sting` (monster) | Venom Sting | Itchy Bite |
| `skill.dusting_scales` (monster) | Dusting Scales | Dust Cloud |
| `status.iron_skin` | Iron Skin | Composure (T-1010: Thick Skin; renamed by T-1011, which adds the passive Thick Skin) |
| `status.poison` | Poison | Itch |
| `status.swift` | Swift | Sugar Rush |
| `status.stun` | Stun | Stun (unchanged) |
| `outfit.harvest_garland` | Harvest Garland | Party Garland |
| `outfit.rain_cloak` | Rain Cloak | Rain Poncho |
| `quest.first_hunt` | First Hunt | Spill Duty |
| `quest.gear_up` | Gear Up | Onboarding |
| `quest.warden_trial` | The Warden's Trial | The CS Assessment |
| `quest.warden_oath` | The Warden's Oath | Contract Signing |

The names of faces, hairstyles, skin tones and hair colours in `content/appearance.yaml` fit any setting and are unchanged.

### The game's own ids (T-1011: Customer Service, Company Nurse, Project Accountant, Project Manager)

New things of the game have ids in the game's own words (point 5). A skill name follows point 6 (14 characters, no word over 9 letters), so six of the brief's names are
shortened; the id keeps the brief's words. "Biogesic" in the brief is a real brand (point 4): the blessing is "Gamot Bless" ("gamot": medicine).

| Id | Name on this branch | Brief name, if different | What it is |
|----|---------------------|--------------------------|------------|
| `job.company_nurse` | Company Nurse | | The healer; child of `job.wanderer` |
| `job.project_accountant` | Project Accountant | | The ward buffer; child of `job.wanderer` |
| `job.project_manager` | Project Manager | | The tempo support; child of `job.wanderer` |
| `skill.empathy_statement` | Empathy Line | Empathy Statement | Customer Service: area taunt and a shield on the caster |
| `skill.hold_please` | Hold Please | | Customer Service: a stun on one enemy |
| `skill.sup_call_takeover` | Sup Takeover | Sup Call Takeover | Customer Service: a share of an ally's damage goes to the caster |
| `skill.thick_skin` | Thick Skin | | Customer Service, passive: max HP, and DEF that stacks per hit taken |
| `skill.gamot_bless` | Gamot Bless | Biogesic Bless | Nurse: area heal that cures itch, burn and bleed |
| `skill.sick_leave` | Sick Leave | Med Cert - Sick Leave | Nurse: 3 seconds without damage on one ally |
| `skill.iv_drip_tether` | IV Drip Tether | | Nurse: a heal every second for 10 seconds |
| `skill.bedside_manner` | Bedside Manner | | Nurse, passive: a shield on the nurse when it uses a skill |
| `skill.budget_cap` | Budget Cap | | Accountant: a shield on the allies around |
| `skill.cost_reallocation` | Cost Realloc | Cost Reallocation | Accountant: SP to an ally, and more MATK |
| `skill.audit_trail` | Audit Trail | | Accountant: enemies in an area lose part of their DEF and MDEF (an armour shred; T-1030) |
| `skill.zero_variance` | Zero Variance | | Accountant, passive: the party's skills sometimes cost no SP |
| `skill.critical_path` | Critical Path | | Manager: cooldowns and cast times 25% shorter |
| `skill.scope_creep` | Scope Creep | | Manager: more ATK and speed, less DEF |
| `skill.clear_the_bottleneck` | Clear Blocker | Clear the Bottleneck | Manager: frees from stun, root and slow; faster movement |
| `skill.milestone_bonus` | Milestone Pay | Milestone Bonus | Manager, passive: 8% HP and SP to the party at a boss phase |
| `status.empathy_shield` | Empathy Shield | | The shield of Empathy Line |
| `status.on_hold` | On Hold | | The stun of Hold Please |
| `status.sup_call` | Sup Call | | The link of Sup Takeover |
| `status.thicker_skin` | Thicker Skin | | A stack of Thick Skin's DEF |
| `status.sick_leave` | Sick Leave | | Takes no damage |
| `status.iv_drip` | IV Drip | | Heals every second |
| `status.bedside_calm` | Calm Presence | | The shield of Bedside Manner |
| `status.budget_cap` | Budget Cap | | The shield of Budget Cap |
| `status.extra_budget` | Extra Budget | | The MATK of Cost Realloc |
| `status.audited` | Audited | | DEF and MDEF reduced by 10 + 8 per level percent |
| `status.zero_variance` | Zero Variance | | Held by the passive's aura |
| `status.critical_path` | Critical Path | | Shorter cooldowns and cast times |
| `status.scope_creep` | Scope Creep | | The berserk |
| `status.fast_lane` | Fast Lane | | The movement speed of Clear Blocker |
| `item.steel_clipboard` (`mace`) | Steel Clipboard | | Customer Service's weapon; its bearer's damage counts as threat |
| `item.noise_headset` (shield) | Noise-Cancel Headset | Noise-Canceling Headset | Customer Service's off hand |
| `item.giant_thermometer` (`staff`) | Giant Thermometer | Giant Thermometer Staff | The nurse's weapon |
| `item.first_aid_kit` (accessory) | First-Aid Kit | | The nurse's accessory |
| `item.giant_calculator` (`sword_2h`) | Giant Calculator | Giant Two-Handed Calculator & Ledger Shield | The accountant's weapon (two-handed: the ledger is in its description) |
| `item.blueprint_tube` (`spear`) | Blueprint Tube | Rolled-Up Blueprint Tube, Gantt Chart Banner | The manager's weapon (the banner is in its description) |
| `item.dual_stopwatches` (accessory) | Dual Stopwatches | | The manager's accessory |
| `quest.nurse_regularization` | Clinic Regularization | | Unlocks `job.company_nurse` |
| `quest.accountant_regularization` | Finance Regularization | | Unlocks `job.project_accountant` |
| `quest.manager_regularization` | PMO Regularization | | Unlocks `job.project_manager` |

The three quests are given by `npc.trainer` (TL Carmela) for now: a new NPC needs a marker in the map's authoring scene and a map export (docs/MAP_AUTHORING.md).

### The game's own ids (T-1012: Sales and Marketing, Quality Assurance, Accounts Payable, Procurement)

The four damage jobs, by the same rules. Seven of the brief's skill names are shortened to the skill-name limit (point 6); the id keeps the brief's words.
"BIR" in the brief is a real government agency (point 4): the passive is "Tax Exempt". Accounts Payable has three skills: the brief's fourth, Asset Appraisal
(refining and repairing other players' gear), is not content yet, because it needs the player refine service; its vending stall is a later task too.

| Id | Name on this branch | Brief name, if different | What it is |
|----|---------------------|--------------------------|------------|
| `job.sales_marketing` | Sales and Marketing | | The burst duelist; child of `job.wanderer` |
| `job.quality_assurance` | Quality Assurance | QA (Quality Assurance) | The marksman; child of `job.wanderer` |
| `job.accounts_payable` | Accounts Payable | | The bruiser who knows every price; child of `job.wanderer` |
| `job.procurement` | Procurement | | The thrower with the supplies; child of `job.wanderer` |
| `skill.cold_call` | Cold Call | | Sales: a blink behind the target and a strike that always crits |
| `skill.overpromise` | Big Promise | Overpromise | Sales: 10 seconds of ATK and attack speed, then 3 seconds of slowdown |
| `skill.viral_campaign` | Viral Campaign | | Sales: enemies around lose HIT, the caster gains FLEE |
| `skill.commission_driven` | Quota Driven | Commission Driven | Sales, passive: a crit shortens cooldowns, a kill restores SP |
| `skill.zero_tolerance_shot` | Zero Tolerance | Zero-Tolerance Shot | QA: a long aimed shot that ignores most DEF |
| `skill.defect_spotter` | Defect Spotter | | QA: a flag on an enemy; players near it crit more often |
| `skill.auto_fail_compliance` | Auto-Fail | Auto-Fail Compliance | QA: triple damage below 20% HP |
| `skill.eagle_eyed_calibration` | Eagle Eye | Eagle-Eyed Calibration | QA, passive: skill range and crit damage |
| `skill.filing_cabinet_ram` | Cabinet Ram | Filing Cabinet Ram | Accounts Payable: an area hit that pushes back and may stun, stronger with the weight carried |
| `skill.petty_cash_liquidation` | Petty Cash | Petty Cash Liquidation | Accounts Payable: a blow that costs pesos and ignores most DEF |
| `skill.tax_exemption` | Tax Exempt | BIR Tax Exemption | Accounts Payable, passive: cheaper shops, better sell prices, ATK for the party near |
| `skill.bulk_order_barrage` | Bulk Order | Bulk Order Barrage | Procurement: area damage on a spot, and a slow |
| `skill.canvass_and_bid` | Canvass & Bid | | Procurement: a hit and one of four debuffs by chance |
| `skill.emergency_restock` | Rush Restock | Emergency Restock | Procurement: a crate on the ground that serves three allies HP, SP and a buff |
| `skill.wholesale_master` | Wholesale Pro | Wholesale Master | Procurement, passive: consumables restore more and cool down sooner |
| `status.overpromise` | Overpromised | | The boost of Big Promise |
| `status.underdeliver` | Underdelivered | | The slowdown after it (tag `slow`) |
| `status.ad_fatigue` | Ad Fatigue | | HIT reduced (tag `blind`) |
| `status.trending` | Trending | | FLEE raised |
| `status.defect_flagged` | Defect Flagged | | The flag on the enemy; it carries the aura that holds the next one |
| `status.defect_spotted` | Defect in Sight | | CRIT raised, on the players near a flagged enemy |
| `status.tax_savings` | Tax Savings | | ATK raised, held by Tax Exempt's aura |
| `status.bulk_buried` | Buried in Boxes | | Movement slowed (tag `slow`) |
| `status.restocked` | Restocked | | ATK and MATK raised, from the crate |
| `status.scalded` | Scalded | | Canvass & Bid: fire damage every second (tag `burn`) |
| `status.paper_cut` | Paper Cut | | Canvass & Bid: damage every second through any DEF (tag `bleed`) |
| `status.sticky_floor` | Sticky Floor | | Canvass & Bid: movement slowed (tag `slow`) |
| `status.dented` | Dented | | Canvass & Bid: DEF reduced (tag `shred`) |
| `item.ring_light_daggers` (`dagger`) | Ring-Light Daggers | Dual Ring-Light Daggers | The weapon of Sales (one weapon slot: the pair is one item) |
| `item.megaphone` (accessory) | Megaphone | | The accessory of Sales |
| `item.laser_crossbow` (`bow`) | Laser-Pointer Crossbow | | QA's weapon: range 5, two-handed, no ammunition |
| `item.calibration_lens` (accessory) | Calibration Lens | | QA's accessory |
| `item.rubber_stamp_hammer` (`mace`) | Rubber Stamp Hammer | Rubber Stamp War-Hammer | Accounts Payable's weapon |
| `item.rolling_cabinet` (accessory) | Rolling File Cabinet | Rolling Filing Cabinet | Accounts Payable's accessory: heavy, and it raises the weight limit |
| `item.purchase_order_cannon` (`bow`) | Purchase-Order Cannon | | Procurement's weapon: range 4, two-handed, no ammunition |
| `item.crate_backpack` (accessory) | Supply Crate Backpack | | Procurement's accessory: raises the weight limit |
| `quest.sales_regularization` | Sales Regularization | | Unlocks `job.sales_marketing` |
| `quest.qa_regularization` | QA Regularization | | Unlocks `job.quality_assurance` |
| `quest.payables_regularization` | Payables Regularization | | Unlocks `job.accounts_payable` |
| `quest.procurement_regularization` | Supply Regularization | | Unlocks `job.procurement` |

These four quests are given by `npc.trainer` too, one step further into the same dialogue ("Any other teams?"), so no list of choices gets long.

## Declined

| Asked or suggested | Declined because |
|--------------------|------------------|
| Jobs and skills as Godot `.tres` resource classes | Content is server-side YAML validated against schemas (locked decision). A resource in the client would put rules and numbers in the client binary: hard rules 1 (the server is authoritative), 2 (no game content in code) and 11 (the client binary is hostile; it gets the display bundle only) |
| The Compatibility renderer, and Windows as a shipping platform | Locked: the Mobile renderer, Android and iOS (ADR-001). Desktop builds are for development only |
| A separate REST service for the duo system | A duo is game state between two characters, like a party or a guild. It will be a server-side service beside `PartyService` and `GuildService`, on the same WebSocket and the same database transactions (hard rule 10), not a second service with its own API and consistency problems |

## Deferred, each pending a decision

| Feature | Waits for |
|---------|-----------|
| Romance mode with an 18+ gate, and ceremonies | A legal and store-rating decision: the game collects no age today (docs/STORE_COMPLIANCE.md), and an age gate changes the stores' ratings and the privacy forms |
| Guild war | ARCHITECTURE §13 lists it for v2 |
| Hub channels (several copies of one plaza) | Population numbers: channels are worth their cost only when one copy of a hub is too full |

## Plan of phase 10 (docs/TASKS.md)
1. Engine primitives, generic and data-driven: T-1001 to T-1009 (done, in review).
2. The setting: T-1010 (this ADR and the re-themed base content).
3. The 13 jobs and their skills as YAML: T-1011 to T-1013. `job.warden` becomes Customer Service and `job.spellbinder` Software Developer; eleven jobs are new.
4. After that, each as its own task: the payday calendar and its events, the daily track (DTR), security guards, bosses, the duo bond, the instanced 5-player dungeons, and the
   rest of the request.

## Consequences
- Docs that describe the template's content (FORKING's role tables, the examples in ARCHITECTURE, BALANCING and VOCABULARY) still use the template's display names. They are correct
  for `main` and are read by id on this branch; FORKING §2 says so.
- The placeholder theme is unchanged: a Coffee Spill is still drawn as the placeholder blob and the Sinag Plaza as the placeholder meadow until the game has its own theme
  (FORKING §1). No art, icon or sound was added or renamed.
- Tests and the scripted client runs that assert a display string name the new one; those that use ids are unchanged.
- A string of the old setting that lives outside content stays generic on purpose: `BalanceDef.CurrencyName`'s default in C# is used only by a content set without `currency_name`.
