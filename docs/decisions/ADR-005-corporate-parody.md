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
   - **Ordinary monsters are things and pests** (a coffee spill, a jammed printer, a mosquito), never a kind of colleague or customer. **Bosses may be people**
     (the owner, 2026-12-07: "bosses can be people"): a boss, and what is only ever met as part of a boss fight, may be an office archetype (the micromanager,
     "Karen", "Marites", the ghosting trainee, the godchildren at Christmas). An archetype is never a real person: no real name, no likeness of anyone. In content
     a person has `race: humanoid` and is always `boss: true`; a test holds both. (Amended by T-1018. Until then the rule read, for everything players fight:
     "People are not monsters: what players fight is things and pests (a coffee spill, a jammed printer, a mosquito), never a kind of colleague or customer.")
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
| `job.spellbinder` | Spellbinder | Software Developer | The caster; T-1013 added the brief's four skills to its tree (the template's four stay) |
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
| `npc.trainer` | Captain Brannoc, Warden Trainer | TL Carmela, CS Team Lead | The job quest of `job.warden`; points to the lift for every other team (T-1032) |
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

The three quests were given by `npc.trainer` (TL Carmela) until T-1032 gave each team a desk on `map.office_floor` (below).

### The game's own ids (T-1012: Sales and Marketing, Quality Assurance, Accounts Payable, Procurement)

The four damage jobs, by the same rules. Seven of the brief's skill names are shortened to the skill-name limit (point 6); the id keeps the brief's words.
"BIR" in the brief is a real government agency (point 4): the passive is "Tax Exempt". Accounts Payable had three skills in T-1012; the brief's fourth, Asset Appraisal,
came with the player refine service (T-1022, "Asset Appraisal" below); its fifth, the vending stall, with T-1024 ("The plaza stall" below).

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
| `skill.asset_appraisal` | Appraisal | Asset Appraisal | Accounts Payable (T-1022): opens the refine service anywhere, with a better chance per level, and puts the caster's name on what it refines |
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

These four quests were given by `npc.trainer` too until T-1032 (below).

### The game's own ids (T-1013: Software Developer, Billing and Collection, Human Resource, Business Analyst, Network Engineer)

The five magic and control jobs, by the same rules. Nine of the brief's skill names are shortened or changed to the skill-name limit (point 6); the id keeps
the brief's words. "Compliance" has ten letters, so the aura is "Policy Aura". "CAT6" is a cable category, not a brand, and stays; "Stack Overflow" is kept as the name of the error (a call stack that outgrows its memory), which is what the passive does. `job.spellbinder` keeps
its id, its requirements (base level 5, job level 5, no quest) and its four template skills; the brief's four are added to its tree, as T-1011 did for
`job.warden`. Its keyboard staff is the template's `item.oak_staff` ("Loud Keyboard").

| Id | Name on this branch | Brief name, if different | What it is |
|----|---------------------|--------------------------|------------|
| `job.billing_collection` | Billing and Collection | | The drain caster; child of `job.wanderer` |
| `job.human_resources` | Human Resource | Human Resource (HR) | The debuffer; child of `job.wanderer` |
| `job.business_analyst` | Business Analyst | Business Analyst (BA) | The tactician; child of `job.wanderer` |
| `job.network_engineer` | Network Engineer | | The trapper; child of `job.wanderer` |
| `skill.deploy_on_friday` | Friday Deploy | Deploy on Friday | Developer: a blast on a spot that lands 3 seconds after the cast |
| `skill.infinite_loop` | Infinite Loop | | Developer: a hit that jumps to up to 6 more enemies, a fifth weaker each jump |
| `skill.hard_reboot` | Hard Reboot | | Developer: a backward blink, the caster's debuffs removed, a decoy left behind |
| `skill.stack_overflow` | Stack Overflow | | Developer, passive: MATK for each cast up to 4 stacks; the 5th cast stuns the caster for 1.5 seconds |
| `skill.thirty_day_past_due` | 30d Past Due | 30-Day Past Due | Billing: a shadow bleed that stacks 5 times |
| `skill.garnish_assets` | Garnish Assets | | Billing: 6 seconds of damage on one enemy that restores the caster's HP and SP |
| `skill.final_demand_letter` | Final Demand | Final Demand Letter | Billing: a hit that grows with the bleed's stacks and below 25% HP, and removes the stacks |
| `skill.compound_interest` | Daily Interest | Compound Interest | Billing, passive: each tick of the caster's damage over time stacks MATK |
| `skill.notice_to_explain` | NTE | NTE - Notice to Explain | HR: ends an enemy's cast; no skills from it for 5 seconds |
| `skill.performance_improvement_plan` | PIP | PIP - Performance Improvement Plan | HR: less ATK, attack speed and movement speed on one enemy |
| `skill.mandatory_seminar` | Seminar Day | Mandatory Seminar | HR: enemies on a spot sleep until damaged |
| `skill.compliance_aura` | Policy Aura | Compliance Aura | HR, passive: debuffed enemies near the caster take up to 12% more damage |
| `skill.requirement_gathering` | Req Gathering | Requirement Gathering | Analyst: an enemy loses its newest buff and takes up to 20% more damage |
| `skill.gap_analysis` | Gap Analysis | | Analyst: a trap on a spot that stuns enemies which move or cast in it |
| `skill.user_acceptance_testing` | UAT | User Acceptance Testing / UAT | Analyst: for 12 seconds up to 15% of each hit by the allies near lands again |
| `skill.root_cause_analysis` | Root Cause | Root Cause Analysis | Analyst, passive: an interrupt or a weakness hit stacks the party's crit damage |
| `skill.firewall` | Firewall | | Network: a burning barrier on a spot for 6 seconds |
| `skill.ping_spike` | Ping Spike | Ping Spike 999ms | Network: a hidden trap that roots and slows the first enemy to step in |
| `skill.cat6_whip_lash` | Whip Lash | CAT6 Whip Lash | Network: a hit that pulls an enemy to the caster and stuns it |
| `skill.redundant_routing` | Backup Route | Redundant Routing | Network, passive: once every 180 seconds a killing blow leaves the caster alive |
| `skill.rubber_duck_squeak` (monster) | Squeak | | The decoy's taunt on the enemies around it |
| `status.call_stack` | Call Stack | | A stack of Stack Overflow's MATK |
| `status.blue_screen` | Blue Screen | | The self-stun of Stack Overflow (tag `stun`) |
| `status.past_due` | Past Due | | The stacking shadow bleed (tag `bleed`) |
| `status.garnished` | Garnished | | The drain of Garnish Assets |
| `status.accrued_interest` | Accrued Interest | | A stack of Daily Interest's MATK |
| `status.notice_served` | Notice Served | | The silence of NTE |
| `status.on_pip` | On a PIP | | ATK, attack speed and movement speed reduced (tag `slow`) |
| `status.seminar_doze` | Dozing Off | | The sleep of Seminar Day; damage ends it |
| `status.non_compliant` | Non-Compliant | | Takes more damage, held by Policy Aura |
| `status.requirements_gathered` | Fully Scoped | | Takes more damage, from Req Gathering |
| `status.uat_link` | UAT Link | | The echo of UAT |
| `status.insight` | Insight | | A stack of Root Cause's crit damage |
| `status.packet_loss` | Packet Loss | | The root of Ping Spike (tag `root`) |
| `status.lagging` | Lagging | | The slow of Ping Spike (tag `slow`) |
| `status.failover` | Failover | | The cheat-death of Backup Route, held by its aura |
| `item.dual_monitor_cape` (accessory) | Dual-Monitor Cape | | The Software Developer's accessory |
| `item.invoice_chains` (`knuckle`) | Overdue Invoice Chains | | Billing's weapon |
| `item.barcode_scanner` (accessory) | Barcode Scanner | | Billing's accessory |
| `item.employee_handbook` (`staff`) | Employee Handbook | Employee Handbook Grimoire | HR's weapon |
| `item.red_ink_pen` (accessory) | Red Ink Pen | | HR's accessory |
| `item.process_flowchart` (`staff`) | Process Flowchart | Process Flowchart Grimoire | The analyst's weapon; its swings are wind |
| `item.laser_stylus` (accessory) | Laser Stylus | | The analyst's accessory |
| `item.cat6_whip` (`spear`) | CAT6 Cable Whip | | The network engineer's weapon: one-handed, range 2 |
| `item.router_shield` (shield) | Router Shield | | The network engineer's off hand |
| `monster.rubber_duck` | Rubber Duck | | Hard Reboot's decoy: summoned only, no EXP, no drops |
| `quest.billing_regularization` | Billing Regularization | | Unlocks `job.billing_collection` |
| `quest.hr_regularization` | HR Regularization | | Unlocks `job.human_resources` |
| `quest.analyst_regularization` | Analyst Regularization | | Unlocks `job.business_analyst` |
| `quest.network_regularization` | Network Regularization | | Unlocks `job.network_engineer` |
| `quest.dev_regularization` | Bug Bash | | Unlocks `job.spellbinder` (T-1076: 5 Lamp Moths, given by `npc.dev_lead`; the job asked for no quest before) |

These four quests were given by `npc.trainer` as well until T-1032.

### The office floor and its people (T-1032)

The owner asked (2026-12-07) for map work that fits "corporate jobs in the real world". `map.office_floor` is the first map of the game's own: one open-plan floor,
a safe hub with no monsters, reached by a lift from the west edge of Sinag Plaza (the plaza's warp at cell 1,10; the floor's two lift cells at 23,34 and 24,34). Each
team has a desk there, and its lead gives and takes the team's regularization quest; TL Carmela keeps Customer Service on the plaza and points to the lift.

| Id | Name on this branch | Where on the floor (cell) | What it is |
|----|---------------------|---------------------------|------------|
| `map.office_floor` | Sinag Tower, 12F | | The office hub: 48 x 36 cells, all of it a safe zone; a character sent back to it stands in the lift lobby (24,31) |
| `npc.receptionist` | Ate Joy, Front Desk | Reception counter in the lift lobby (20,28) | Says where each team sits and where the lift is |
| `npc.clinic_nurse` | Nurse Tessa, Company Clinic | Clinic, north-west corner (4,4) | `quest.nurse_regularization` |
| `npc.hr_officer` | Ma'am Luz, Human Resource | HR office, north wall (15,3) | `quest.hr_regularization` |
| `npc.pmo_lead` | Ma'am Trish, PMO Lead | PMO desk at the north end of the main aisle (23,3) | `quest.manager_regularization` |
| `npc.network_lead` | Kuya Jun, Network Team | Server racks, north-east corner (41,3) | `quest.network_regularization` |
| `npc.sales_lead` | Sir Migs, Sales and Marketing | First pod from the west (5,16) | `quest.sales_regularization` |
| `npc.qa_lead` | TL Bea, Quality Assurance | Second pod from the west (15,16) | `quest.qa_regularization` |
| `npc.dev_lead` | TL Paolo, Software Development | First pod east of the main aisle (31,16) | `quest.dev_regularization` ("Bug Bash", T-1076; until then `job.spellbinder` asked for base 5, job 5 and no quest) |
| `npc.analyst_lead` | Ate Sheila, Business Analysis | Easternmost pod (41,16) | `quest.analyst_regularization` |
| `npc.finance_lead` | Sir Arnel, Project Accounting | Finance counter, south-west corner (4,25) | `quest.accountant_regularization` |
| `npc.payables_lead` | Ma'am Cora, Accounts Payable | Finance counter (7,25) | `quest.payables_regularization` |
| `npc.billing_lead` | Kuya Dindo, Billing and Collection | Finance counter (10,25) | `quest.billing_regularization` |
| `npc.procurement_lead` | Kuya Rodel, Procurement | Supply pallets beside finance (16,24) | `quest.procurement_regularization` |

Each has a dialogue `dialogue.<npc>_intro`. The floor also has two glass meeting rooms, an IT asset counter by the server racks (nobody stands at it: Jopet works
the plaza), a pantry with three tables in the south-east, and a cell beside the reception counter (21,29) kept for the time clock, where Manong Dado stands since T-1016 (below). The floor is a
blockout of boxes in palette colours (`tools/mapgen/office_floor.py`); its people reuse the two placeholder NPC models, so half of them still wear the template's
helm. Music and ambience are the plaza's keys for now: the theme's sound budget (8 MB, `themes/default/audio/sounds.yaml`) has room for one more music loop, and which
map gets it is the owner's choice.

### The skywalk and its commuters (T-1033)

The second map of the game's own, and its first hunting ground above level 12: `map.skywalk`, the elevated walkway between the tower, the station and the mall at
rush hour. It is reached by stairs from the west edge of Sinag Plaza (the plaza's warp at cell 1,19, beside the tower's annex) and by a stairwell in the west
wall of Basement Parking (1,11). The middle of the walkway is closed for repairs, so the way from one lane to the other is through the station concourse and the
mall bridge, or over a narrow maintenance catwalk under the hole. What is fought there is what a commute throws at people: things and pests, never commuters.
Each monster gives one of the thirteen jobs' tools something to do.

| Id | Name on this branch | Level | What it is |
|----|---------------------|-------|------------|
| `map.skywalk` | Sinag Skywalk | | The hunting map for levels 12 to 22: 64 x 22 cells, a safe landing at each end; a character sent back to it stands on the west landing (4,11) |
| `monster.stray_umbrella` | Stray Umbrella | 12 | Blown about by the wind: fast, hard to hit, folds after a few hits; minds its own business |
| `monster.rush_pigeon` | Rush-Hour Pigeon | 13 | Weak alone and never alone: six share a stretch of the lane and attack on sight (area skills) |
| `monster.wet_floor_sign` | Wet Floor Sign | 15 | Nobody mopped. Only hits back; its Wet Floor slows (the Manager's Clear Blocker) |
| `monster.exhaust_cloud` | Exhaust Cloud | 16 | Drifts up from the street and attacks from three cells away; its Smog Puff burns (the Nurse's Gamot Bless); water hurts it most |
| `monster.runaway_trolley` | Runaway Trolley | 17 | Its Trolley Charge winds up for a second and throws the target three cells back (HR's NTE stops the wind-up) |
| `monster.cable_tangle` | Cable Tangle | 19 | Earphones, chargers and one mystery cable; its Cable Snag roots (Clear Blocker) and scratches (Gamot Bless) |
| `monster.broken_turnstile` | Broken Turnstile | 20 | Bolted to the floor and plated: no pull or push moves it, plain hits bounce (Audit Trail, Zero Tolerance, Petty Cash) |
| `monster.stuck_escalator` | Stuck Escalator | 22 | The map's elite, a party fight and not a boss: Safety Cover soaks hits (the Analyst's Req Gathering strips it), Step Slam has a long wind-up (NTE) |
| `skill.wet_floor_splash` (monster) | Wet Floor | | The sign's splash: water damage and `status.sticky_floor` |
| `skill.smog_puff` (monster) | Smog Puff | | The cloud's puff, four cells: fire damage and `status.scalded` |
| `skill.trolley_charge` (monster) | Trolley Charge | | The trolley's ram: a hit and a knockback of three cells |
| `skill.cable_snag` (monster) | Cable Snag | | The tangle's loop, two cells: `status.packet_loss` and `status.paper_cut` |
| `skill.turnstile_spin` (monster) | Arm Spin | | The turnstile's arms, on everyone beside it |
| `skill.step_slam` (monster) | Step Slam | | The escalator's slam, two cells around it; may stun |
| `skill.safety_cover` (monster) | Safety Cover | | The escalator's shield on itself |
| `status.safety_cover` | Safety Cover | | A shield of 12% of the bearer's max HP for 10 seconds; a buff, so a buff strip removes it |
| `item.umbrella_rib` | Bent Umbrella Rib | | The umbrella's material (every one of these eight is a material to sell, in no shop) |
| `item.pigeon_feather` | Pigeon Feather | | The pigeon's |
| `item.mop_head` | Soggy Mop Head | | The sign's |
| `item.sooty_filter` | Sooty Air Filter | | The cloud's |
| `item.trolley_caster` | Trolley Caster | | The trolley's |
| `item.tangled_earphones` | Tangled Earphones | | The tangle's |
| `item.turnstile_arm` | Turnstile Arm | | The turnstile's |
| `item.escalator_step` | Escalator Step | | The escalator's |

The slow, the burn, the bleed and the root are the statuses the jobs of T-1012 and T-1013 already apply (`status.sticky_floor`, `status.scalded`,
`status.paper_cut`, `status.packet_loss`): a cleanse works by tag, so a monster's use of them needed nothing new. Their names are the players' ("Paper Cut" from a
cable is the one that reads oddly; a status of the monsters' own is a later choice). Each monster also drops from the shared supply table of the Hollow's
(`drop.tier3_supplies`), and four of them the Upgrade Chip a little more often; no new equipment. The map is a blockout in palette colours over a dim street
(`tools/mapgen/skywalk.py`), and the eight monsters are the placeholder models recoloured and rescaled (`variant_of` in the theme's manifest): a pigeon is
still the wasp's body and an escalator a four-legged beast until the game has its own art. Music and ambience are the plaza's keys, as on the office floor.

### The payday calendar's events (T-1015)

The owner's brief: "Graveyard Shift Buff (10 PM - 6 AM): +20% Night Differential EXP/Gold" and "Petsa de Peligro: Side-Hustle Surge ... Raket bounty quests, 1-Gold
Tipid Meal street-food buffs, free map teleports, +50% Duo Affinity, and Sweldo IOU Tokens redeemable on the 15th & 30th". The schedules are T-1014's
(`schedule.night_shift` "Graveyard Shift", `schedule.danger_days` "Petsa de Peligro", `schedule.payday` "Sweldo Day"); these are the things that are on with them
(ARCHITECTURE §6.13). Names follow point 6; an event's two announcements are one line of at most 80 characters each.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `event.night_differential` | Night Differential | On the night shift: +20% EXP and job EXP (kills and quest rewards) and +20% quest pay. "Gold" is pesos here, and monsters drop none, so the pay is a quest's currency reward |
| `event.side_hustle_surge` | Side-Hustle Surge | On the danger days: Kuya Ben's raket bounties and Tipid Meals, and +50% affinity, which nothing reads until the duo bond exists (T-1019) |
| `quest.raket_mop_shift` | Raket: Mop Shift | Repeatable bounty: 8 Coffee Spills, then tell Kuya Ben. 1 Sweldo IOU |
| `quest.raket_bug_spray` | Raket: Bug Spray | Repeatable bounty from base level 4: 8 Plaza Mosquitoes. 2 Sweldo IOUs |
| `quest.raket_pigeon_patrol` | Raket: Pigeon Patrol | Repeatable bounty from base level 12: 6 Rush-Hour Pigeons on the skywalk. 3 Sweldo IOUs |
| `shop.street_food` | Kuya Ben's Tipid Tray | His second shop, open on the danger days only: the Tipid Meal at 1 peso |
| `item.tipid_meal` | Tipid Meal | Rice, one fishball and plenty of sauce: Busog for five minutes. No shop buys it back |
| `status.busog` | Busog | Full on a budget: HP regeneration +25% |
| `item.sweldo_iou` | Sweldo IOU | What a bounty pays, signed in pencil. Worth nothing at a shop until payday; it can be traded like any item, so a player short this week may sell it to one who can wait |
| `item.sweldo_envelope` | Sweldo Envelope | What Ma'am Cora (Accounts Payable, 12F) gives for an IOU on Sweldo Day, one or five at a time. Any store buys it for 80 pesos |

No NPC and no map cell was added: the bounties and the tray are behind one more choice of Kuya Ben at Suki Corner ("What's on for Petsa de Peligro?"), the redemption
three more of Ma'am Cora. "Free map
teleports" is left out: the game has no paid teleport (its warps are doors, lifts and stairs, and they cost nothing), so there is nothing to make free; it comes back
with whatever task adds a paid one. The four new icons are the generator's coloured squares, like every icon so far.

### The DTR: the daily checklist (T-1016)

The owner's brief: "15-25 minute daily checklist awarding KPI Points (chests at 25, 50, 75, 100 KPI): Time-In at Bundy Clock, Morning Coffee Run, Clear the Inbox (30
mobs), Duo Check-In, 1 Dungeon Run, Audit/Upgrade 1 item. Daily reset at 12:00 Noon PH Time ... + 2 weekly PTO Vouchers for missed-day catch-up." It is a **daily
track** on top of quests (ARCHITECTURE §6.14), not a second quest system; the reset is T-1014's calendar (noon, Asia/Manila, weeks from Monday). Every name below is
content: the engine knows a track, its points, a milestone and a voucher.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `track.dtr` | DTR | The Daily Time Record: six daily tasks that add up to 100 points (25, 25, 25, 10, 5 and 10: T-1019 added the Duo Check-In and T-1020 the Dungeon Run; before them, four of 25), four chests, two vouchers a week. Its points are "KPI Points", its voucher the "PTO Voucher" |
| `npc.timekeeper` | Manong Dado, Bundy Clock | Stands at the time clock beside the front desk of 12F (21,29: the cell T-1032 kept). "Time in for today." starts the day's tasks (six since T-1020); a dropped task is taken again from him |
| `dialogue.timekeeper_intro` | Manong Dado at the Bundy clock | The punch-in, the dropped tasks, and how the DTR and the vouchers work, in his words |
| `quest.dtr_time_in` | Time-In | "Time-In at Bundy Clock": done on the spot when he hands the DTR over (a `reach` of his own cell) |
| `quest.dtr_coffee_run` | Morning Coffee Run | Ask Kuya Ben on the plaza for the floor's order, bring it up to Ate Joy. Two talks; nothing is bought |
| `quest.dtr_clear_inbox` | Clear the Inbox | "Clear the Inbox (30 mobs)": 30 Coffee Spills. A kill objective names one monster, so the reports are about the plaza's spills, which every level can clear |
| `quest.dtr_upgrade` | Audit and Upgrade | "Audit/Upgrade 1 item": one refine try with Jopet at the IT Asset Desk, whether the Upgrade Chip takes or not |
| milestone at 25 | Kape Chest | 1 Warm Pandesal, 20 pesos |
| milestone at 50 | Merienda Chest | 1 3-in-1 Coffee, 30 pesos |
| milestone at 75 | Overtime Chest | 2 Warm Pandesal, 40 pesos, 60 EXP and 40 job EXP |
| milestone at 100 | Perfect DTR Chest | 1 Upgrade Chip (tomorrow's upgrade), 60 pesos, 100 EXP and 60 job EXP |

"Bundy clock" is the everyday Philippine word for an office time clock, used as a common noun; no maker or product is named. "Duo Check-In" joined with the duo
bond (T-1019, below) and "1 Dungeon Run" (`quest.dtr_dungeon_run`, Dungeon Run) with the dungeons (T-1020, below): the six entries' points are 25, 25, 25 for
the three anybody can do alone, 10 for the upgrade, 5 for the check-in and 10 for the dungeon run. A day of chests is 150 pesos, a few snacks and 160 EXP: less than one bounty day of T-1015. No art was added: Manong
Dado wears the second placeholder NPC model, and the clock is one more box of the floor's blockout.

### The security guards (T-1017)

The owner's brief: "Security Guard NPCs: Turnstile Gatekeeper (lanyard check, 5-second logbook dialogue, cosmetic orange "VISITOR" vest for 10 minutes), Bag Inspector
(15-minute "Cleared Inspection" +5% Defense), Roving Patrol Guard (one-shots monsters kited into safe plaza zones), Graveyard Watchman (22:00-06:00, cheap coffee and
snacks)". No guard is code: each is an NPC, a dialogue and a few definitions over generic primitives (ARCHITECTURE §6.15). Every name below is content.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `npc.gatekeeper` | Manong Rey, Turnstile Guard | Stands behind the turnstile lane of 12F (26,29). Walking into the lane in front of the lift (cells 22 to 27 of row 30, a `checkpoint` zone) opens his check; so does talking to him |
| `dialogue.gatekeeper_check` | Manong Rey at the turnstile | "Here is my company ID." is offered while a Company ID is worn. "I'll sign the logbook." takes five seconds (`min_ms`) and gives the Visitor status for ten minutes. Nobody is stopped: walking on ends it |
| `item.company_id` | Company ID | The lanyard: an accessory with no stats and no price. Ate Joy at the front desk hands it out ("I need a company ID.") |
| `status.visitor_pass` | Visitor | Ten minutes of the orange vest. It does nothing else, and like every status it ends when its bearer leaves the map |
| `outfit.visitor_vest` | Visitor Vest | The body piece the Visitor status shows. Nobody owns it, so no wardrobe lists it |
| `npc.bag_inspector` | Ate Mylene, Bag Inspection | At the entrance of Basement Parking (3,9), beside the ramp from the plaza |
| `dialogue.bag_inspector_intro` | Ate Mylene, bag inspection | "Go ahead, inspect my bag." gives Cleared Inspection; it can be taken again at any time |
| `status.cleared_inspection` | Cleared Inspection | DEF +5% for fifteen minutes, in the basement (a status ends with a change of map) |
| `npc.patrol_guard` | Kuya Dodong, Roving Guard | Stands in the plaza's safe zone (16,12). The plaza's map says `safe_zone_monsters: slay` and names him: a monster that enters the zone dies for nothing, and he is shown dealing with it |
| `dialogue.patrol_guard_intro` | Kuya Dodong on his round | He explains the plaza's rule; the rule is the server's |
| `npc.night_watchman` | Mang Caloy, Graveyard Watch | On the plaza (9,12) only on the Graveyard Shift (`schedule.night_shift`, 10 PM to 6 AM) |
| `dialogue.night_watchman_intro` | Mang Caloy on the graveyard watch | Opens his thermos |
| `shop.night_thermos` | Mang Caloy's Thermos | Open only while he is there |
| `item.barako_cup` | Kapeng Barako | 25 SP for 25 pesos ("barako" is a kind of strong coffee, a common noun) |
| `item.boiled_peanuts` | Nilagang Mani | 45 HP for 15 pesos (boiled peanuts) |
| `item.night_crackers` | Midnight Crackers | 15 HP and 8 SP for 8 pesos |

"Manong", "Mang", "Kuya" and "Ate" are how people address a guard, an elder, an older brother and an older sister. The patrol guard does not patrol: an NPC of this
engine stands on its cell, so he is "roving" in title and stands where the plaza's rule is his to show. The vest is the placeholder coat in the palette's amber, and the
four guards wear the second placeholder NPC model with a blue tint (`model.npc.guard`, a variant: no new file); seven icons are the generator's coloured squares. The
thermos is cheaper per point than the day's shop on purpose and smaller per use (a Warm Pandesal is 80 HP for 40 pesos, a 3-in-1 Coffee 40 SP for 60), and only there at
night. Cleared Inspection is free and small; the basement's monsters are the reason to pass by Ate Mylene.

### The boss roster (T-1018)

The owner's brief: "Iconic Bosses: The Un-Muted Micromanager, Karen (Destroyer of CSAT), Sir/Ma'am "As Per My Last Email", Friday 4:59 PM Urgent Revision, EDSA
Gridlock Leviathan, The Ghosting Trainee (AWOL), Marites (Queen of the Pantry), BIR Tax-Season Dragon, The Sudden Scope Creep, Horde of 15 Inaanaks (December 13th
Month Pay event)". Each is a monster with `boss: true`, skills from the engine's effects and **phases** (ARCHITECTURE §6.6: at a share of its HP a boss uses skills
on itself, once per fight). Point 4 was amended for them (the owner, 2026-12-07: "bosses can be people"): five of the nine and the inaanaks are office archetypes,
nobody real; four are things. A name follows point 6 (24 characters), so seven of the brief's names are shortened. "EDSA" is a real avenue and "BIR" a real agency
(point 4): the leviathan's avenue is **Dagsa Avenue** and the dragon's bureau the **Bureau of Resibo**, both invented ("dagsa": a rush of people; "resibo": a
receipt). "Karen" and "Marites" are everyday slang for a kind of customer and a kind of colleague and stay; "Mamser" is how a guard or a vendor says "Ma'am/Sir"
to anyone, which is the brief's "Sir/Ma'am" in one word; "inaanak" is a godchild, "aguinaldo" the gift a godchild is given at Christmas, "namamasko po" what a
godchild says at the door, "chismis" gossip, "kulit" pestering.

| Id | Name on this branch | Brief name | Level | What it is, and the job tool that answers it |
|----|---------------------|------------|-------|-----------------------------------------------|
| `monster.ghosting_trainee` | Ghosting Trainee, AWOL | The Ghosting Trainee (AWOL) | 15 | A person. Answers from six cells away; Seen-Zone blinks it five cells off and leaves it untouchable for 3 s (HR's NTE during the 0.8 s wind-up, the Analyst's strip); Sudden Reply brings it back behind its target. Phases at 60% and 30%: Go AWOL (untouchable, its debuffs gone) |
| `monster.marites` | Marites, Pantry Queen | Marites (Queen of the Pantry) | 17 | A person. Chismis chains between players within three cells of each other and leaves Burning Ears, a burn (the Nurse's Gamot Bless; standing apart). Phases at 66% and 33%: Spill the Tea, two Loose Rumors (area skills) |
| `monster.unmuted_micromanager` | Un-Muted Micromanager | The Un-Muted Micromanager | 19 | A person. A taunt fails on it 85 times in 100. While it hovers, everyone within three cells is Being Watched and gains a stack of Micromanaged every two seconds, a slow (the Manager's Clear Blocker; the strip ends the hovering); Quick Sync is a zone to step out of. Phases at 60% and 30%: Unmuted Rant |
| `monster.karen` | Karen, Destroyer of CSAT | Karen (Destroyer of CSAT) | 20 | A person. Attacks on sight. Escalated hits back whoever strikes her from one cell away (ranged jobs, NTE during the 1.2 s cast, the strip). Phases at 70% and 35%: Get Manager, who heals her with Store Credit, 1.5 s a cast (NTE, or kill it) |
| `monster.per_my_last_email` | Mamser Per My Last Email | Sir/Ma'am "As Per My Last Email" | 22 | A person. Writes from five cells away; every skill is a long cast (1.8 s; CC Everyone 2.5 s, unlocked by the first phase, chains within four cells): NTE, the Analyst's Gap Analysis, standing apart. Phases at 65% and 30%: FWD FWD FWD (magic damage around it, and it ends the casts near it) |
| `monster.urgent_revision` | 4:59 PM Urgent Revision | Friday 4:59 PM Urgent Revision | 24 | A thing: a document. Attacks on sight. An enrage clock in four phases (80, 60, 40, 20%): each adds a stack of Final Final, 12% attack speed and 10% ATK and speed (the strip takes all four; HR's PIP) |
| `monster.sudden_scope_creep` | The Sudden Scope Creep | | 25 | A thing: a creeper. Phases at 75, 50 and 25%: One More Thing, a stack of Scope Grown (ATK and DEF), 4% of its HP back and two Change Requests (area skills; the strip). Feature Creep roots (Clear Blocker) |
| `monster.gridlock_leviathan` | Dagsa Gridlock Leviathan | EDSA Gridlock Leviathan | 27 | A thing: traffic grown into one animal. `immovable`. Rush Hour pulls everyone within six cells to it; Bumper Jam is a slow field (Clear Blocker). Phases at 50% and 25%: Gridlock, the pull again and a root |
| `monster.tax_season_dragon` | Tax-Season Dragon | BIR Tax-Season Dragon | 30 | A thing: a dragon. Attacks on sight. Red Tape is a shield of a tenth of its HP (the strip); Late Penalty leaves Surcharge, a burn that stacks to five (Gamot Bless). Phases at 70, 40 and 15%: the shield and the breath at once, twice; then Final Notice, more ATK and attack speed to the end |
| `monster.christmas_inaanak` | Christmas Inaanak | Horde of 15 Inaanaks | 15 | People: fifteen godchildren in one spawn area, there only in December (`schedule_id: schedule.december`). Weak alone, attack on sight; Namamasko Po stacks Kulit, a slow (Clear Blocker; area skills, chains, zones) |
| `monster.manager_on_duty` | Manager on Duty | | 18 | A person, summoned by Karen for 30 s: `boss: true`, so auto-battle leaves it alone; no EXP, no drops |
| `monster.loose_rumor` | Loose Rumor | | 15 | A thing, summoned by Marites for 20 s; no EXP, no drops |
| `monster.change_request` | Change Request | | 20 | A thing, summoned by the Scope Creep for 25 s; no EXP, no drops |
| `event.pamasko_rush` | Pamasko Rush | (December 13th Month Pay event) | | On `schedule.december`: the client's list of events and two announcements say the horde is there. No bonus |

The skills (26, all monsters'): `skill.seen_zone` Seen-Zone, `skill.sudden_reply` Sudden Reply, `skill.go_awol` Go AWOL; `skill.chismis` Chismis,
`skill.spill_the_tea` Spill the Tea; `skill.hover` Hover, `skill.quick_sync` Quick Sync, `skill.unmuted_rant` Unmuted Rant; `skill.escalate` Escalate,
`skill.one_star_review` 1-Star Review, `skill.get_the_manager` Get Manager, `skill.store_credit` Store Credit; `skill.per_my_last` Per My Last,
`skill.cc_everyone` CC Everyone, `skill.fwd_fwd_fwd` FWD FWD FWD; `skill.final_final` Final Final, `skill.need_by_eod` Need by EOD; `skill.one_more_thing` One
More Thing, `skill.feature_creep` Feature Creep; `skill.rush_hour` Rush Hour, `skill.bumper_jam` Bumper Jam, `skill.total_gridlock` Gridlock; `skill.red_tape`
Red Tape, `skill.late_penalty` Late Penalty, `skill.final_notice` Final Notice; `skill.namamasko` Namamasko Po.
The statuses (12): `status.left_on_read` Left on Read (takes no damage), `status.burning_ears` Burning Ears (tag `burn`), `status.hovering` Hovering (the aura's
bearer), `status.watched` Being Watched (held by the aura), `status.micromanaged` Micromanaged (tag `slow`, 5 stacks), `status.escalated` Escalated,
`status.final_final` Final Final (4 stacks), `status.scope_grown` Scope Grown (3 stacks), `status.red_tape` Red Tape (the shield), `status.surcharge` Surcharge
(tag `burn`, 5 stacks), `status.deadline_fury` Deadline Fury, `status.kulit` Kulit (tag `slow`, 10 stacks). The root, the slow of the jam and the dent are the
players' own (`status.packet_loss`, `status.sticky_floor`, `status.dented`).
The trophies (one per boss, a material to sell, in no shop): `item.unsent_resignation` Unsent Resignation (260 pesos), `item.chipped_royal_mug` Chipped Royal
Mug (300), `item.broken_mute_button` Broken Mute Button (340), `item.one_star_survey` One-Star Survey (380), `item.printed_email_thread` Printed Email Thread
(440), `item.final_v9_printout` Final-v9 Printout (500), `item.signed_change_order` Signed Change Order (540), `item.bent_license_plate` Bent License Plate
(620), `item.official_receipt_scale` Official Receipt Scale (760); the inaanak's is `item.thank_you_drawing` Thank-You Drawing (40, one time in two). Each
boss also drops Upgrade Chips (4 times in 10) and Warm Pandesal, and from the shared `drop.tier3_supplies`; no equipment.

**Where they stand (T-1020).** T-1018 stood all nine on `map.skywalk` until the dungeons existed, on a loading bay it added south of the catwalk. T-1020 moved
each into one of two party dungeons ("The dungeons" below) and took the bay away again: the skywalk is back to 64 x 22 cells and is a hunting map. No boss of the
nine stands on a shared map any more. The December horde stays where T-1018 put it, on the **station annex** west of the concourse (1,1 to 12,5): it is a seasonal
event on an open map, fifteen weak monsters for whoever passes, not a fight a party books a dungeon for.

| Boss | Dungeon | Cells (north-west of its 2 x 2) | Respawn |
|------|---------|----------------------------------|---------|
| Ghosting Trainee, AWOL | After-Hours Floor, room 1 (the dark cubicles) | 13,1 | none within an instance (7200 s; an instance lives 1800) |
| Marites, Pantry Queen | After-Hours Floor, room 2 (the pantry) | 25,1 | as above |
| Un-Muted Micromanager | After-Hours Floor, room 3 (the meeting room) | 23,14 | as above |
| Karen, Destroyer of CSAT | After-Hours Floor, room 4 (the help desk) | 11,14 | as above |
| Mamser Per My Last Email | After-Hours Floor, the executive hall: **its death clears the floor** | 24,27 | as above |
| 4:59 PM Urgent Revision | Dagsa Underpass, room 1 | 17,2 | as above |
| Dagsa Gridlock Leviathan | Dagsa Underpass, room 2 (the long tunnel) | 6,2 | as above |
| The Sudden Scope Creep | Dagsa Underpass, room 3 (the works) | 7,15 | as above |
| Tax-Season Dragon | Dagsa Underpass, the Bureau of Resibo's hall: **its death clears the underpass** | 6,29 | as above |
| Christmas Inaanak x 15 | `map.skywalk`, the annex, 1,1 to 12,5 | 3 min each, in December |

To move a boss: change its row of `spawns` in `tools/mapgen/dungeons.py`, run the script, `.\client\export-maps.ps1 -Map <map>`, and change `Dungeons` in
`DungeonContentTests`. Marites is in a pantry now and the Micromanager in a meeting room. They are drawn by the placeholder
models (`variant_of`): the people are the NPC model in a tint, the things the blob, the sprout, the boar and the moth; twenty-two icons are the generator's
coloured squares. **Sizes (T-1043, the size ladder of D-1042):** every boss but the Inaanak is big. The people stand 4.4 to 5.3 cells tall (2.5 to 3.0
player-heights; the placeholder at a scale of 2.1 to 2.45), the Manager on Duty 3.5; the four things have a body in the rules (`hit_radius`: 3 x 3 cells, the
Dragon 5 x 5) and their placeholders fill it (scale 3.37 to 4), standing lower than the ladder says until the real models of T-1036. Each stands against the
north wall of a room of at least 11 x 9 cells that is a camera zone (the cells above moved with that). ARCHITECTURE §4 "Hit radius" and §7.2 "Camera zones". The client has no boss HP bar: a boss reads as one by its size, its outline
and its name plate.

### The dungeons (T-1020)

The owner's brief: "instanced 5-player dungeons", and on the daily checklist "1 Dungeon Run". A dungeon is a map with `instance: party` (ARCHITECTURE §5.3.1):
every party that walks in gets the place to itself. Two were built, with the scripts' boxes and the placeholder models; both names are invented.

| Id | Name | Entered from | What it is |
|----|------|--------------|------------|
| `map.after_hours_floor` | After-Hours Floor | The back door of meeting room A on 12F (`map.office_floor` 30,1; the way out arrives at 30,5, inside the room) | Sinag Tower after closing time: an entry room, the dark cubicles, the pantry, a meeting room, the help desk, a store room and the executive hall, in an S. The five people of the roster keep it, each where the office would have them. Wet Floor Signs, Runaway Trolleys, Cable Tangles and Broken Turnstiles on the way |
| `map.dagsa_underpass` | Dagsa Underpass | The amber stair head on the skywalk's east landing (`map.skywalk` 58,15; the way out arrives at 58,13, on the landing) | The pedestrian tunnel under Dagsa Avenue, the leviathan's avenue, with the Bureau of Resibo's hall at its far end. The four things of the roster keep it. Exhaust Clouds, Broken Turnstiles, Cable Tangles and Stuck Escalators on the way |
| `quest.dtr_dungeon_run` | Dungeon Run | Manong Dado, with the day's other tasks | "1 Dungeon Run": be inside either dungeon when its last boss falls |

The rules, all on the two map files: five characters; thirty minutes from the first step inside; closed after two minutes with nobody in it; cleared by the last
boss alone (the daily checklist is the brief's "15-25 minute" list, and five party fights in a row are not that: the four on the way are worth their trophies and
may be walked past where they do not attack on sight); open one more minute for the drops; and once cleared, **once a day**: whoever was inside starts no other
run of that dungeon until the noon reset. A player who dies inside comes back in the entry room, which is a safe zone. Nothing scales with the party: a dungeon is
as hard for two as for five. The same plan of rooms serves both (the second mirrored), because the theme pack had room for little more than two small scenes
(ARCHITECTURE §9); the trash is the existing roster's, and no monster, item or sound was made. What a dungeon still lacks is in ARCHITECTURE §5.3.1 "Known
limits": no indicator of the time left, no boss HP bar, no gear tier to measure the fights against.

### The duo bond (T-1019)

The owner's brief: "Profile cards (playstyle, shift hours, voice-chat preference, department tags, Looking for Duo), affinity progression unlocking 'Carpool / Sabay
Uwi' (teleport to partner's map channel), shared EXP buffs, Duo Revive; NO shared bank/auto-unlocked gear; instant Break Bond button", and later: "remove romance mode
for now". So a duo is two colleagues who team up (ARCHITECTURE §6.16), and every name below is content (`balance.yaml` `duo` and three definitions). The wording
rule of this task: **plain and friendly, never romantic**: no hearts, no dates, no couples; a bond's levels are about sharing a desk, lunch and the ride home.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `duo.levels` | Seatmates, Lunch Buddies, Carpool Crew, Work Besties | The bond's four levels, at 0, 200, 600 and 1400 affinity (2 a shared kill, 40 the daily check-in, 120 points a day) |
| `duo.playstyles` | Chill lang, Grind mode, Quest runner, Boss hunter, Explorer | "Playstyle" on a profile card (`playstyle.*`) |
| `duo.shifts` | Day shift, Mid shift, Night shift, Weekends, Flexi | "Shift hours": when a player usually plays (`shift.*`). A choice, not a clock time |
| `duo.voices` | Yes, Sometimes, No | "Voice-chat preference" (`voice.*`). The game has no voice chat: it says whether a player is happy to talk elsewhere |
| `duo.tags` | Customer Service, Clinic, Finance, Projects, Sales, QA, Procurement, IT, HR | "Department tags" (`dept.*`), after the thirteen jobs' departments; up to three a card |
| `status.duo_tandem` | Tandem | The "shared EXP buff": 5% more EXP from kills while the two are near each other, from level 2 |
| `duo.teleport` | Sabay Uwi | The brief's "Carpool / Sabay Uwi" ("going home together"): a teleport to where the partner stands, from level 3, ten minutes apart |
| `skill.duo_revive` | Duo Revive | The brief's name: the fallen partner gets up where it lies with 30% HP, from level 4, fifteen minutes apart |
| `quest.dtr_duo_check_in` | Duo Check-In | The DTR's fifth task: stand near your duo and tap Check in. 10 KPI Points (the upgrade keeps 15 of its 25) |
| the client's words | Duo, Looking for Duo, Ask, Team up, Check in, Break Bond | The panel's own words (`UiText`), in the same register |

"Teleport to partner's map channel": there are no map channels (ADR-005 "Deferred": hub channels), so Sabay Uwi goes to the partner's cell on its map. "Shared EXP
buffs" is one small status, not a second party bonus. Nothing is shared but the bond itself. No art was added but two generated placeholder icons.

### Asset Appraisal (T-1022)

The brief: "Asset Appraisal (refine +1 to +10 and repair player gear, stamping crafter name)", the fourth skill of **Accounts Payable** (its kit: Filing Cabinet Ram,
Petty Cash Liquidation, BIR Tax Exemption, Asset Appraisal). It is on `job.accounts_payable`, after Tax Exempt level 2, five levels. The name is "Appraisal": the brief's is
15 characters and the skill-name limit is 14 (point 6); the id keeps the brief's words.

- **What it does.** Casting it (1.5 s, 12 SP, 5 s cooldown) opens the IT asset desk's refine service on the caster, anywhere, with no NPC; the bag opens as at the desk. The
  steps, the Upgrade Chips they use and what a failure does are the desk's (`content/refine.yaml`, unchanged). Knowing the skill adds 2 percentage points per level to the chance
  of a refine opened through it (`refine_bonus`; +10 at level 5, which is the table's `skill_bonus_cap`), never past 100%, and never at the desk.
- **The name on the item.** A refine through the skill that succeeds puts the caster's character on the item: its owner's bag and a trade window show "Refined by <name>". The
  item stores the character's id, not its name: a character name is something a player typed (point 3, real people; it went through the name rules when the character was made),
  and it is personal data on somebody else's item, so it is resolved when shown and gone with the character (STORE_COMPLIANCE §2 and §6 point 3e). The next successful skill refine
  by someone else replaces it. The words "Refined by" are the game's; nothing here is typed by a player.
- **Not built, and why.** *Other players' gear*: v1 refines the caster's own items only, so today the stamp reaches others by trade, drop or the guild storage; refining an item
  another player hands over needs a two-sided window like the trade's and is a task of its own. *"+1 to +10"*: the refine table ends at +7, and +8 to +10 are balance numbers
  (chances, materials, what +10 armour and weapons do to the roster), so a balance task. *"Repair"*: gear has no durability, so there is nothing to repair.
- **Art.** One generated placeholder icon (`icon.skill.asset_appraisal`); the cast uses the existing buff effect and sound keys.

### Overtime (T-1023)

The owner's brief: "Overtime (OT) Risk-Reward Mode: Optional post-stamina farming toggle (+50% rare drop rate, stacking Burnout debuff; dying loses unbanked OT
loot)". Built as a generic risk mode (ARCHITECTURE §6.17); the names are content.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `risk_mode.overtime` | Overtime | The toggle. +50% drops from the character's own kills while it is on |
| `status.burnout` | Burnout | The stacking debuff: one stack a minute on overtime, ten at most; each takes 3% of ATK and MATK and 2% of DEF |
| (the mode's `pouch_name`) | Unbanked OT loot | The pouch: what was picked up on overtime and is lost on death |

What the brief says and what was built instead: "post-stamina" (the game has no stamina, and none was added: Overtime is switched on any time outside a safe
zone); "rare drop rate" (drop tables have no rarity: every entry is raised, as a live event's `drop_rate` does). "Banked" is walking into a safe zone: the plaza,
the office floor, a dungeon's entry room. Burnout has a tag of its own, so no cleanse of the game takes it: rest (off overtime, in a safe zone) is the only cure.
The lost loot is destroyed, not dropped. The texts follow point 6: the names within 24 characters, the description within a quest description's 66, Burnout's
within a status description's 68; the confirmation's `risk_text` is a new field, 85 characters, drawn wrapped in the panel (the layout run draws 102).

### The guild war (T-1026)

The owner's brief: "20v20/30v30 Guild Wars (Hostile Takeover turf battles)". Built as a generic war (ADR-007, ARCHITECTURE §6.19); the names are content.

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `war.hostile_takeover` | Hostile Takeover | The war: two guilds, 20 a side, three meeting rooms to hold |
| `map.boardroom_floor` | The Boardroom Floor | The top floor of Sinag Tower on the night of a bid: a lobby at each end (the bases), three meeting rooms down the middle (the capture points) |
| `schedule.takeover_bid` | Takeover Bid | Saturday and Sunday, 8 PM to 9 PM |
| `status.gardening_leave` | Gardening Leave | The respawn protection: four seconds of taking no damage, fresh from the lobby. It shows Sick Leave's icon (the theme pack has no room for another) |

"Hostile takeover", "boardroom", "bid" and "gardening leave" are ordinary business words, no company's. The teams are **Blue ●** and **Orange ■** in the
client's words: a colour and a shape, never a guild's or a company's name. The rewards are pesos and Healing Draughts ("signing bonus" and "severance pay"
only in the YAML's comments). "30v30" is not built: 30 a side is a load error until a phone has been measured with that crowd (ADR-007 point 4). "Turf":
nothing stays owned between wars. The texts follow point 6: the names within 24 characters, the war's description (71) within a job description's 82, the
status's (55) within a status description's 68.

### The plaza stall (T-1024)

The owner's brief: "AFK Plaza Vending Stall capability" (in Accounts Payable's kit) and a "player-driven economy". Built as generic vending (ARCHITECTURE §6.18):
a skill opens the `vending` service, a stall opens in a map's `stall` zone, and it goes on selling after its owner has logged out. The names are content and
client words.

| Id | Name on this branch | Brief name, if different | What it is |
|----|---------------------|--------------------------|------------|
| `skill.plaza_vending_stall` | Plaza Stall | AFK Plaza Vending Stall | Accounts Payable's fifth skill, one level, after one level of Tax Exempt: opens the stall window |
| (the `stall` zone of `map.starter_meadow`) | (the stalls' row of Sinag Plaza) | | Six cells along the south edge of the welcome court |
| `model.prop.vending_stall` | (no name: the stall beside its seller) | | A variant of the loot bag, bigger and yellow: a sack of wares, until the game's theme has a stall |
| "Stall signs": `general`, `gear`, `supplies`, `materials`, `cards` | Sari-Sari, Gear, Supplies, Materials, Cards | | What a stall's sign says: a closed list, no free text |

What the brief says and what was built: "AFK" is the stall standing on after a logout, for one shift (eight hours); the seller is not kept "online" for
anything else. "Sari-Sari" (the corner variety store) is the one Tagalog word, and the sign beside it is the plain English list, so it reads on its own. The
skill name is within a skill name's 14 characters and its description (81) within 85. Prices are the players' own: the game sets only the limits, the fee
("a permit") and the tax. There is no stall title a player types: a title would be user-generated text in the world, and the closed list needs no moderation.

### Gear for the four empty slots (T-1041)

One item for each equipment slot that had none (the owner, on the equipment design D-1040: "one item per empty slot to start, as a separate content task"). Any job wears them;
each has one small flat modifier, no card slot and no refining (BALANCING §12). The design's working names were placeholders.

| Id | Name | Slot | What it is |
|----|------|------|------------|
| `item.blue_light_glasses` | Anti-Rad Specs | `head_mid` | The "anti-rad" glasses of everyone who stares at a monitor all shift. Suki Corner sells them |
| `item.commute_mask` | Rush-Hour Mask | `head_low` | A pleated mask for the ride home. The Lamp Moth drops it |
| `item.office_blanket` | Cubicle Kumot | `garment` | The fleece blanket ("kumot") kept at the desk against the aircon, worn as a shawl. Suki Corner sells it |
| `item.desk_tsinelas` | Under-Desk Tsinelas | `footgear` | The slippers kept under the desk. The Basement Rat drops them |

### The rooftop and the server room (T-1065)

The hunting map for levels 22 to 35 (the owner, 2026-12-24: "add a task for a level 22-35 map", then "rooftop, roster as proposed"): before it nothing above
the skywalk's 22 could be hunted alone. `map.tower_rooftop` ("Sinag Tower Rooftop", 44 x 29) is the tower's roof (aircon condensers in rows, two water tanks,
antenna masts, a helipad) with the chilled server-room wing on its east side (a cable corridor, racks in rows, the helpdesk's hall, the UPS bay, the core room).
It is reached by the office floor's fire stairs (a door in the server corner, cell 46,1) and comes out of a hatch on the roof's south parapet beside a safe
landing, where a character is sent back to (4,24). What is fought is what breaks on a roof and in a server room: things and pests, never staff.

| Id | Name on this branch | Level | What it is |
|----|---------------------|-------|------------|
| `monster.rooftop_crow` | Rooftop Crow | 22 | Packs of two or three on the helipad; Swoop blinks it behind its target |
| `monster.drip_tray` | Drip Tray | 24 | The condensate tray under the units; its Drip leaves a puddle that slows (Sticky Floor) and stings |
| `monster.satellite_dish` | Loose Satellite Dish | 25 | Ranged; its Signal Beam chains to two more people within three cells |
| `monster.aircon_compressor` | Runaway Compressor | 27 | Cold Surge: a wind-up, a blink through its target, a two-cell ram and Cold Draft (a slow). The brief's "Runaway Aircon Compressor" is 25 letters |
| `monster.tank_overflow` | Water Tank Overflow | 28 | Tanky and passive; while it Overflows everyone within two cells is Soaked (+15% damage taken) |
| `monster.feral_lan_cable` | Feral LAN Cable | 29 | Cable Lasso pulls from five cells, roots (Packet Loss) and bleeds (Paper Cut) |
| `monster.server_rack` | Overheating Server Rack | 31 | `immovable`; its Hot Aisle (an aura) stacks a burn, Thermal Buildup, every second one stays within two cells |
| `monster.ticket_queue` | Sentient Ticket Queue | 32 | New Ticket: each hit it lands adds a stack of Micromanaged (the existing stacking slow) |
| `monster.blue_screen_bot` | Blue Screen Bot | 34 | Fatal Error: a stun, Not Responding, that the next hit taking HP breaks |
| `monster.ups_battery` | UPS Battery Bank | 33 | Elite, rare, a fight for three: a shield topped up every 2.5 s unless hit without pause; a blast on its last HP |
| `monster.legacy_mainframe` | The Legacy Mainframe | 35 | Elite, rare, a fight for four: Lock-In pulls the one holding its threat and adds Technical Debt; Batch Job; cheats death once |
| `item.rooftop_feather`, `item.compressor_coil`, `item.copper_patch_cord`, `item.thermal_paste`, `item.burnt_capacitor` | Rooftop Feather, Compressor Coil, Copper Patch Cord, Thermal Paste, Burnt Capacitor | | The five materials (in no shop), shared by the monsters; `drop.tier4_supplies` is the shared table |

Every mechanic is built from what the engine had (T-1002 to T-1008, `immovable`): no new effect type, status rule or vocabulary term. Two of the brief's
words needed a reading: a monster cannot **taunt** (a taunt acts on monsters only, T-1004), so the mainframe's "taunt" is a pull of the one it fights, who is the
one holding its threat, with a stacking debt on them; and Blue Screen (the Software Developer's own stun) does not break on damage and is left so: the bot's
stun is its own status, Not Responding, with the player's picture. The new statuses borrow pictures of existing ones of the same kind, so the map adds five icons
(the materials) and no other. Models are recoloured, rescaled existing rigs until D-1066 and T-1036. Music by kind (T-1049): `music.map.field`.

### The gear tiers for levels 22 to 50 (T-1071)

Two tiers of gear above the level-10 job gear (the owner, 2026-12-25: "add gear tier"), named after what the rooftop, the server room and the station line
(#1069) are made of: tools and fittings, never a person or a brand. Names follow point 6 (24 characters, no word over 15 letters); every display name is new
in the game (the brief's example "Aircon Jacket+" was not used: the Aircon Jacket is the store's body piece, and a requisition's piece has a name of its own).
The seller is an existing NPC, Kuya Rodel of Procurement ("three quotations, minimum"), whose catalogue and requisition forms fit his desk.

| Tier | Weapons | Armour | Requisitions | Rare |
|------|---------|--------|--------------|------|
| 22-35 | Twin Box Cutters, Rack Rail Blade, Printing Calculator, Embosser Mace, Ergonomic Keyboard, Antenna Pike, Label-Gun Crossbow, Binder Clip Knuckles | Facilities Hard Hat, Server Room Fleece, Safety Shoes, Rack Panel Shield | Cold Aisle Parka, Anti-Static Drape, Safety Goggles, Server Room Keycard | Acid-Proof Respirator (UPS Battery Bank), Core Memory Pin (The Legacy Mainframe) |
| 35-50 | Ticket Punch Daggers, Track Gauge Blade, Boom Gate Greatsword, Station Bell Mace, Signal Lamp Staff, Overhead Wire Lance, Fare Scanner Bow, Strap Handle Knuckles | Conductor Cap, Hi-Vis Rail Vest, Platform Boots, Barrier Gate Shield | Night Line Overcoat, Commuter Poncho, Signal Lens Visor, Stored-Value Card | Cooling Fan Mask (The Legacy Mainframe) |

The station's materials take the owner-approved names of #1069: Punched Ticket, Door Seal Rubber, Rail Grease, Pantograph Shoe, Signal Lens. The shop is the
**Procurement Catalogue**; a requisition is "Req: <piece>" in the quest log. Numbers: BALANCING §16.

### The station and the train depot (T-1069)

The hunting map for levels 35 to 50 (the owner approved the roster of D-1070): `map.central_station` ("Sinag Central Station": the full name, Sinag Central
Station and Train Depot, is longer than point 6's 24 characters; 48 x 30) is the station the skywalk leads to, entered by a door at the skywalk's far east end
(63,11). A concourse with the ticket gates and the departures board, three platforms between the tracks with the hall south of them, and the train depot east
of a fence (maintenance bays, the signal yard, a siding with a derailed coach). The door comes out on a safe landing on the concourse (respawn 3,24). What is
fought is what breaks in a station: things and pests, never staff or passengers.

| Id | Name on this branch | Level | What it is |
|----|---------------------|-------|------------|
| `monster.demagnetized_pass` | Demagnetized Pass | 36 | Tap Through blinks it behind its target; Low Balance drains SP (Demagnetized) |
| `monster.ticket_machine` | Ticket Vending Machine | 37 | `immovable`, ranged; Coin Spray chains to two more within three cells |
| `monster.closing_door` | Closing Train Door | 39 | Door Slam knocks a line back; Pinch, a short stun the next hit breaks |
| `monster.overstuffed_backpack` | Overstuffed Backpack | 41 | Tanky and passive; Shove knocks back; Lost Property pulls in all within four and claims them (threat) |
| `monster.platform_rat` | Platform Rat | 42 | One rat model in packs of three or four; Gnaw bleeds |
| `monster.maintenance_cart` | Rogue Maintenance Cart | 44 | Runaway charges through its target and knocks it on; Winch pulls |
| `monster.third_rail_spark` | Third-Rail Spark | 46 | Arc Jump chains (wind); Scorch burns |
| `monster.signal_light` | Signal Light | 47 | Proceed hastens the monsters near it; a hit throws it to Stop, an aura that lowers the damage of players near it, until its next Proceed |
| `monster.track_switch` | Track Switch | 49 | Points Change: the switch and its target trade places; Live Rails, a zone that burns |
| `monster.derailed_coach` | Derailed Coach Car | 48 | Elite, rare, a fight for three, `immovable` with a 3 x 3 body: a buffer that recharges unless it is hit; Rerail cheats death once |
| `monster.last_trip` | The Last Trip | 50 | Elite, rare, a fight for four: Last Call charges along the platform; Fare Evader stacks extra damage taken on the one it fights |

As on the rooftop, every mechanic is built from what the engine had: no new effect type, status rule or vocabulary term for the monsters. Readings of the
brief: the switch's **swap** is a pull and then a blink to the target's far side (the engine has no swap); the Signal Light's **alternating aura** is two
statuses, Proceed (a trigger on being damaged turns it into Stop) and Stop (an aura of Red Signal), and its Proceed skill turns it back; The Last Trip's
**punishing the threat holder** is its debt on whoever it fights, who is the one holding its threat, as the mainframe's. The new statuses borrow pictures of
existing ones of the same kind. The materials are T-1071's (they drop here now); `drop.tier5_supplies` is the shared table. The office theme draws the eleven
with their Meshy models and places five hero props in the map's diorama (departures board, ticket booth, parked train car, signal gantry, depot crane); the
default theme keeps recoloured, rescaled placeholder rigs. Music by kind (T-1049): `music.map.field`. Numbers: BALANCING §18.

### The job roles (T-1021)

A job's `role` is what it fills in the dungeon queue (ARCHITECTURE §5.3.2), read from its skills. The brief names two: "Customer Service tanks and Company Nurse
healers".

| Job | Id | Role (`role`) | Why |
|-----|----|---------------|-----|
| Customer Service | `job.warden` | `tank` | Taunts, guards and takes the hits (Empathy Statement, Hold Please, Thick Skin) |
| Company Nurse | `job.company_nurse` | `healer` | Heals, tethers and gets people back on shift |
| Project Accountant | `job.project_accountant` | `support` | Wards on the party (Budget Cap, Cost Reallocation) |
| Project Manager | `job.project_manager` | `support` | The tempo banner and the cleared bottleneck |
| Human Resource | `job.human_resources` | `support` | Debuffs and the compliance aura |
| Business Analyst | `job.business_analyst` | `support` | Marks where the team should hit |
| Sales and Marketing | `job.sales_marketing` | `damage` | Burst duelist |
| Billing and Collection | `job.billing_collection` | `damage` | Drain caster |
| Accounts Payable | `job.accounts_payable` | `damage` | Bruiser |
| Quality Assurance | `job.quality_assurance` | `damage` | Marksman |
| Procurement | `job.procurement` | `damage` | Thrower |
| Software Developer | `job.spellbinder` | `damage` | Area caster |
| Network Engineer | `job.network_engineer` | `damage` | Trapper |
| Trainee | `job.wanderer` | `damage` | Before a first job; the default |

Two jobs can fill the two named slots of a dungeon's group (one tank, one healer, three of any role), which is why those two are the roles the queue is usually
short of, as the brief expects. A fork that wants a second tank or healer changes one line of a job's file.

### The dungeon queue, Hazard Pay and Coffee Break (T-1021)

The owner's brief: "Urgent Hiring / Hazard Pay Queue Bonus (+30% Gold/Loot) dynamically applied to under-queued roles (especially Customer Service tanks and
Company Nurse healers)"; and "10-minute daily 2-player ... trials (Coffee Break / Duo Check-In)".

| Id | Name on this branch | What it is |
|----|---------------------|------------|
| `queue.short_role_bonus` (`balance.yaml`) | Hazard Pay ("Urgent hiring: +30% pay and loot on this run.") | The brief's name. 30% more `currency` and `drop_rate` for whoever queued as a role in short supply, on the run it is matched into |
| `map.coffee_break` | Coffee Break | The brief's name for the duo trial: the pantry's back rooms at break time, behind the service door in the pantry of 12F (`map.office_floor` 46,32; the way out arrives at 44,31). Two bonded players, ten minutes, once a day. Coffee Spills, Jammed Printers and Wet Floor Signs on the way; catching the Runaway Trolley clears it and is the day's Duo Check-In |
| `clear_reward` of the two dungeons and the trial | (no name: "Clear reward paid.") | 80 pesos for the After-Hours Floor, 100 for the Dagsa Underpass, 30 for Coffee Break, to each player inside at the clear |
| the client's words | Queue, Dungeon queue, Any dungeon, Queue up, Leave queue, Enter, Tank, Healer, Damage, Support | The panel's own words (`UiText`), plain as the party's |

"+30% Gold": monsters drop no currency in this game, so the pay that is raised is the dungeon's clear reward (added by this task, so that the bonus means
something) and the currency of a quest turned in inside the run. "+30% Loot" is one more roll of the drops, at 30% of each chance, of every kill the carrier took
part in, and what it drops is the carrier's. Both are cut at the live events' cap together with them (ARCHITECTURE §5.3.2). "Urgent Hiring" is the bonus's own
line of text. No monster, model, icon or sound was made: the trial's four monsters are the roster's, and its scene is the dungeons' script with a plan of its own.

### The thirteen jobs

All are children of `job.wanderer` (Trainee).

| # | Job of the brief | Id | Role | Added by |
|---|------------------|----|------|----------|
| 1 | Customer Service | `job.warden` | Tank | The template's job, re-themed by T-1010; brief skills T-1011 |
| 2 | Sales and Marketing | `job.sales_marketing` | Burst duelist | T-1012 |
| 3 | Billing and Collection | `job.billing_collection` | Drain caster | T-1013 |
| 4 | Accounts Payable | `job.accounts_payable` | Bruiser and trader | T-1012 |
| 5 | Project Accountant | `job.project_accountant` | Ward buffer | T-1011 |
| 6 | Quality Assurance | `job.quality_assurance` | Marksman | T-1012 |
| 7 | Procurement | `job.procurement` | Thrower with supplies | T-1012 |
| 8 | Human Resource | `job.human_resources` | Debuffer | T-1013 |
| 9 | Business Analyst | `job.business_analyst` | Tactician | T-1013 |
| 10 | Software Developer | `job.spellbinder` | Area caster | The template's job, re-themed by T-1010; brief skills T-1013 |
| 11 | Network Engineer | `job.network_engineer` | Trapper | T-1013 |
| 12 | Project Manager | `job.project_manager` | Tempo support | T-1011 |
| 13 | Company Nurse | `job.company_nurse` | Healer | T-1011 |

## Declined

| Asked or suggested | Declined because |
|--------------------|------------------|
| Jobs and skills as Godot `.tres` resource classes | Content is server-side YAML validated against schemas (locked decision). A resource in the client would put rules and numbers in the client binary: hard rules 1 (the server is authoritative), 2 (no game content in code) and 11 (the client binary is hostile; it gets the display bundle only) |
| The Compatibility renderer, and Windows as a shipping platform | Locked: the Mobile renderer, Android and iOS (ADR-001). Desktop builds are for development only |
| A separate REST service for the duo system | A duo is game state between two characters, like a party or a guild. It is a server-side service beside `PartyService` and `GuildService` (T-1019: `DuoService`, ARCHITECTURE §6.16), on the same WebSocket and the same database transactions (hard rule 10), not a second service with its own API, its own login and consistency problems |
| Shared bank and auto-unlocked gear for a duo | The owner's own rule ("NO shared bank/auto-unlocked gear"): a bond shares nothing. Its levels unlock a small EXP status, a teleport to the partner and a revive of the partner; there is nothing to split or steal when it is broken (T-1019) |

## Removed for now by the owner

| Feature | Why |
|---------|-----|
| Romance mode with an 18+ gate, and ceremonies | The owner, with T-1019: "remove romance mode for now". The duo system is **Looking for Duo only**: two players who team up. No romance mode, no ceremonies, and no romantic wording anywhere in the game (names, texts, UI). It was listed here as deferred, pending a legal and store-rating decision (the game collects no age, docs/STORE_COMPLIANCE.md); it is not planned now, and bringing it back would need that decision first |

## Deferred, each pending a decision

| Feature | Waits for |
|---------|-----------|
| Guild war | ARCHITECTURE §13 lists it for v2 |
| Hub channels (several copies of one plaza) | Population numbers: channels are worth their cost only when one copy of a hub is too full |

## Plan of phase 10 (docs/TASKS.md)
1. Engine primitives, generic and data-driven: T-1001 to T-1009 (done, in review).
2. The setting: T-1010 (this ADR and the re-themed base content).
3. The 13 jobs and their skills as YAML: T-1011 to T-1013. `job.warden` becomes Customer Service and `job.spellbinder` Software Developer; eleven jobs are new.
4. The first map of the game's own, the office floor with a desk per team: T-1032; the two template maps dressed as a plaza and a car park: T-1034.
5. The first hunting ground above level 12, the skywalk with its eight commute monsters: T-1033.
6. The payday calendar (T-1014) and its first two events, the night differential and the side-hustle surge (T-1015).
7. The daily track (DTR) with its first four tasks, its chests and the PTO Vouchers: T-1016.
8. The security guards, as data over six small primitives: T-1017.
9. The art direction of the game's own theme, on record before any model is made: T-1037 (ADR-006).
10. The boss roster, ten bosses as data over one new primitive, phases: T-1018. They stood on the skywalk until the dungeons existed.
11. The duo bond: profile cards, Looking for Duo, affinity and its three unlocks, Break Bond, and the DTR's fifth task: T-1019.
12. The instanced 5-player dungeons, private map instances per party with the nine bosses moved into two of them, and the DTR's sixth task: T-1020.
13. The dungeon queue with the short-role bonus (Hazard Pay), the jobs' roles, the dungeons' clear rewards and the duo trial (Coffee Break): T-1021.
14. Overtime, the risk mode with Burnout and the unbanked pouch: T-1023.
15. The plaza stall: vending from the bag in a stall zone, selling on after a logout, with a fee and a tax: T-1024.
16. After that, each as its own task: more events of the calendar and the rest of the request.

## Consequences
- Docs that describe the template's content (FORKING's role tables, the examples in ARCHITECTURE, BALANCING and VOCABULARY) still use the template's display names. They are correct
  for `main` and are read by id on this branch; FORKING §2 says so.
- The placeholder theme is unchanged: a Coffee Spill is still drawn as the placeholder blob and the Sinag Plaza as the placeholder meadow until the game has its own theme
  (FORKING §1). No art, icon or sound was added or renamed. T-1032's office floor is a blockout in the same placeholder look, and so is T-1033's skywalk,
  whose monsters are recoloured placeholder models and whose nine icons are the generator's coloured squares. T-1018's bosses are the same placeholder models again, bigger.
  **The art direction of the game's own theme is [ADR-006](ADR-006-chibi-hand-painted-art.md)** (T-1037): chibi, hand-painted, replacing ADR-003's storybook toon for the game. Point 4's
  naming rules hold for art too: no words, logos, real brands or protected emblems on a model.
- Tests and the scripted client runs that assert a display string name the new one; those that use ids are unchanged.
- A string of the old setting that lives outside content stays generic on purpose: `BalanceDef.CurrencyName`'s default in C# is used only by a content set without `currency_name`.
