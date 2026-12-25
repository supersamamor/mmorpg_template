# Scripted client runs against a real local server (docs/MOBILE_BUILD.md §8). Exit code 0 means every run passed. Works in Windows PowerShell 5.1 and PowerShell 7 (Linux in CI).
#   .\client\run-e2e.ps1                                  play: login, map, walk, kill, drop, dropped socket, resume, background, logout (real content, headless)
#   .\client\run-e2e.ps1 -Run warp                        the warp to the second map (the farthest from the start: the nearest is the lift of -Run office), on a temporary content copy
#                                                         with weak monsters (real content kills a new character on the way)
#   .\client\run-e2e.ps1 -Run hill                        taps a raised cell on the sample hill; the server must walk the character to exactly that cell
#   .\client\run-e2e.ps1 -Run ui                        the UI shell: layouts for every screen shape and UI scale, gestures, hotbar, cost (more: -Windowed -Screenshot x.png -Resolution 1560x720 -ClientArgs "--set","debug_notch=1";
#                                                         -UiViews "playing,hud,kit" runs only the parts so named, to iterate in a minute: the run with no filter is the acceptance run)
#   .\client\run-e2e.ps1 -Run shots -Windowed -Screenshot "x-{0}.png"   pictures of the HUD's sample states (hud-quiet, hud-boss, hud-menu, hud-statuses, hud-worst; -UiViews picks some) at the
#                                                         window's size: -Resolution 844x390 -ClientArgs "--set","debug_notch=1" for a phone with a notch (not part of -Run all)
#   .\client\run-e2e.ps1 -Run bye                      the four live bye runs: resume_failed, replaced, shutdown, grace_expiry (each can be named alone)
#   .\client\run-e2e.ps1 -Run release                     exports a desktop RELEASE build and checks that it refuses ws:// and does not refuse wss://
#   .\client\run-e2e.ps1 -Run items                       kill, pick up the drop, equip it through the bag, see the hits get stronger, use a potion (content copy: weak monsters
#                                                         that always drop a dagger, a potion, a vest, a card and a temper shard; new characters start with nothing) (T-401),
#                                                         then wear the vest, socket the card (max HP up), refine the dagger once (hits up) (T-402)
#   .\client\run-e2e.ps1 -Run statuses                    use a Swift Elixir (Swift in the HUD), fight a slime until it casts Iron Guard (Iron Skin marker above it) (T-501;
#                                                         content copy: weak but tough slimes that cast Iron Guard, new characters start with a Swift Elixir)
#   .\client\run-e2e.ps1 -Run skills                      fight monsters that cast Mana Font (a cast bar over a monster) until the EXP brings skill points and a job to change to, then through the
#                                                         skill panel: learn a skill, change job, learn a ranged attack; press its skill bar slot, tap a monster, see the own cast bar, the hit and
#                                                         the cooldown sweep (T-502; content copy: weak monsters worth a lot of EXP, 3 skill points a job level)
#   .\client\run-e2e.ps1 -Run jobs                        the skill panel's job list (T-1031): every job that follows the starter job is listed, closed at first; fight until the server opens
#                                                         them all, see every row open and reachable by scrolling, then change to the last one through Change job and its confirmation
#                                                         (content copy: the skills run's, and no job asks for a quest; pictures with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run office                      T-1032: the nearest warp (the plaza's lift) to the office floor, which is safe all over; walk to the NPCs named by -OfficeNpcs
#                                                         (the receptionist and two team leads by default), talk to each, and ride back down (real content; with -Windowed -Screenshot x.png
#                                                         a picture at the arrival and at each desk, and the frame's draw calls and triangles in the log)
#                                                         T-1016: -OfficeNpcs npc.timekeeper -OfficeChoice "Time in" punches in at the Bundy clock; with a daily track from the server the run
#                                                         ends on the quest log's checklist page and claims the milestone the points reach (pictures -checklist and -checklist-claimed)
#                                                         T-1017: -OfficeChoice takes several choices separated by ';', picked in turn, and waits where a node makes the player wait:
#                                                         -OfficeNpcs npc.gatekeeper -OfficeChoice "sign the logbook;Done" signs in at the turnstile and wears the visitor vest (picture -picked)
#   .\client\run-e2e.ps1 -Run tour -TourStart "map.skywalk,58,13" -TourStops "stair@58,14;warp;entry@28,3"   the same from a start cell of the run's own (T-1020)
#   .\client\run-e2e.ps1 -Run tour -TourStops "a@12,12;warp;b@3,3"   T-1034: walk to each named cell in order ('warp' takes the nearest warp of the map the character is on) and, windowed
#                                                         with -Screenshot x.png, take a picture and the frame's draw calls and triangles at each: a look at a map's dressing from the
#                                                         game's camera (content copy: weak monsters, so the walk survives the fields; not part of -Run all)
#   .\client\run-e2e.ps1 -Run gear                        T-1041: a new character that starts with the pieces named by -GearItems (one for each of head_mid, head_low, garment and footgear
#                                                         by default) puts each on through the bag, is drawn with them, shows its face and its back, and takes each off (content copy: only the start
#                                                         items differ, which is server-only data; pictures -before, -front, -back and -off with -Windowed -Screenshot x.png; not part of -Run all)
#   .\client\run-e2e.ps1 -Run stats                       spend the new character's stat points through the stats panel (the server's costs, derived stats following), use the stat reset
#                                                         from the bag after its confirmation and see the points and stats come back; the skill reset has nothing to take back and is refused
#                                                         (T-503; real content: new characters start with 10 stat points, a Realign Tonic and a Blank Page; below level 10 a reset keeps the item)
#   .\client\run-e2e.ps1 -Run dialogue                    tap the guide (the server walks the character up), see the dialogue panel, pick choices through two nodes to the save point,
#                                                         finish, talk again and close it (T-601; real content)
#   .\client\run-e2e.ps1 -Run quests                      First Hunt end to end: the guide's marker, accept in the dialogue, kill slimes and pick up their globs until the tracker
#                                                         counts 5/5 and 3/3, open the quest log, talk to turn it in, see the globs go and the draughts and currency arrive
#                                                         (T-602; content copy: weak monsters, every slime drops a glob; quests and drops are server-only, the bundle hash is unchanged)
#   .\client\run-e2e.ps1 -Run autopilot                 tick First Hunt in the quest log, Start, watch the HUD indicator while the server plays it to the turn-in with no input from the client and says
#                                                         finished; then start another quest, stop it with a tap on the indicator, start again and end it by walking (T-605; the quests content copy)
#   .\client\run-e2e.ps1 -Run battle                      T-811: one kill by hand for skill points, learn Second Wind, stand by the slimes, pick a fight choice and press the HUD's Auto toggle;
#                                                         the server fights on its own (two kills, the heal cast, never out of the area) until a tap on the ground ends it (content copy: weak
#                                                         monsters with 60 HP worth 3000 EXP, support skills cast whenever HP is missing)
#   .\client\run-e2e.ps1 -Run party_battle                T-817: two dev-login clients form a party, stand by the slimes, each turns auto-battle on from the quest log, both see the two hit the
#                                                         same monster at least once, and each ends its run with a manual move (the battle content copy; no database)
#   .\client\run-e2e.ps1 -Run account                     register, create a character, enter the world, drop and resume, log out, sign out, sign in again and enter the world with
#                                                         the same character (T-701); another device changes the password: put out, signed in with the new one, changed back (T-710); delete the account, keep it, delete it again (T-703). Needs PostgreSQL: $env:GAME_TEST_DB_CONNECTION; it uses its own database, mmo_e2e, on that server
#   .\client\run-e2e.ps1 -Run worlds                      T-820: two worlds (two server processes, -Port and -WorldPort) on one database: sign in, pick world A on the server select, create a
#                                                         character and play it, go back, pick world B, see no characters, create one of the same name; another device plays it there and
#                                                         A's game ends (bye replaced, said, back to the select); B played from here and resumed there; the device remembers B. Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run saving                      a new account's character changes stats, quest, items, currency, gear, EXP and place; its server stops (and saves) and the next one has it
#                                                         all; that one is killed outright and the third has its interval saves (T-702). Needs PostgreSQL like account; about 3 minutes
#   .\client\run-e2e.ps1 -Run appearance                  make a character with looks other than the defaults on the creation screen, enter and see it drawn with them; a second client (always
#                                                         headless) logs in beside it and sees them too (T-706). Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run wardrobe                    earn the first quest's outfits (content copy: its step is only the talk), put one on through the bag's wardrobe, see it drawn; a second
#                                                         client (headless) sees it too; log out and in, it is still on; take it off (T-708). Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run kick                        a new account's character plays; the script kicks the account through the admin API (its own port, a credential made for
#                                                         the run); the client says so and goes to the sign-in screen, signs in again; the audit row is there (T-804). Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run moderation                  a new account's character plays; the script gives it an item through the admin API (it sees it), bans the account (bye banned,
#                                                         refused at sign-in), lifts the ban, and it signs in and plays with the item; the audit rows are there (T-806). Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run textured                  the textured test theme (tools/themegen --textured, generated before the import, never committed): characters whose parts share
#                                                         one atlas are one textured surface, dressed and in outfits too; a hairstyle with another image is a second one; job models
#                                                         load only when a character needs one (T-711)
#   .\client\run-e2e.ps1 -Run chat                        two accounts' characters on one map talk and whisper through the chat panel; the second reports a line and blocks the first;
#                                                         the script reads and closes the report and mutes the first through the admin API, whose next line is refused (T-901). Needs PostgreSQL like account
#   .\client\run-e2e.ps1 -Run party                       two dev-login characters form a party by name, talk on the party channel, share a slime's EXP by party_exp, and one leaves
#   .\client\run-e2e.ps1 -Run duo                         T-1019: two dev-login characters, no database: each saves a profile card that is looking for a duo, one finds the
#                                                         other on the discover list and asks, they bond; a shared kill and a check-in raise the affinity to the teleport's
#                                                         level; one walks off, the other teleports to it; Break Bond, and a new ask is refused while the wait runs (content
#                                                         copy: weak monsters, low level thresholds; pictures -card, -discover and -bonded with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run dungeon                     T-1020: two dev-login characters form a party beside the After-Hours Floor's door, walk in (one instance for the
#                                                         two), kill the boss that clears it, are put back outside when it closes, and the door then refuses the leader with the
#                                                         lockout's words (content copy: weak monsters, new characters start at the dungeon's exit, the first boss clears it,
#                                                         five seconds of cleared grace)
#   .\client\run-e2e.ps1 -Run queue                       T-1021: two dev-login characters queue for the After-Hours Floor from the queue panel. The first is the role in
#                                                         short supply and is told so; both confirm the found group, are taken in as one party, the first carries Hazard Pay
#                                                         (its mark on the HUD) and is paid the clear reward with 30% more, the second the plain reward (content copy: the
#                                                         dungeon run's, and the group is one damage dealer and one of any role from level 1, since a new character is a
#                                                         Trainee; pictures -roles, -waiting and -match with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run trial                       T-1021: the duo trial. The door of Coffee Break refuses a character without a bond; two characters bond, walk in
#                                                         (one instance), catch the Runaway Trolley, and the clear is their check-in for the day and pays the trial's reward
#                                                         (content copy: weak monsters, new characters start at the trial's exit, five seconds of cleared grace)
#   .\client\run-e2e.ps1 -Run overtime                    T-1023: the risk mode, one dev-login client, two runs on two servers. First: the switch is refused in the safe
#                                                         zone in words; outside, the confirmation states the risk and switches Overtime on (its mark on the HUD); kills
#                                                         drop loot that goes to the pouch while Burnout stacks; the pouch shows as a list; walking back into the safe
#                                                         zone banks it; switched off there, Burnout goes. Second: loot in the pouch, then the character attacks a monster
#                                                         the copy made deadly and dies: the pouch is lost and the mode is off (content copy: the quests run's, a stack
#                                                         every 4 s, a 2 s cooldown, +100% drops so every kill rolls pouch loot, and the start map's second herd hits to
#                                                         kill; pictures -confirm, -hud and -pouch with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run vending                     T-1024: the vending stall, three dev-login clients one after the other on one server. The seller fights until
#                                                         the job with the stall skill is open, changes to it, learns the skill, sells a start item at the shop for the
#                                                         fee, is refused outside the stall zone in words, opens a stall in it (two units, a price, a sign) and logs
#                                                         out. The buyer sees the stall of a player who is not there, is refused for lack of money, sells at the shop,
#                                                         and buys one unit at the server's price. The seller logs in again: the same character at its stall, still
#                                                         open; the price less the tax is collected; it closes the stall; then twelve stalls in view are measured.
#                                                         (content copy: the jobs run's, and the opening fee is 10 so one start item pays it; the skill, its job and
#                                                         the stall zone are read from the content; pictures -setup, -plaza, -stall, -buyer, -return and -many with
#                                                         -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run channels                    T-1025: channels of a hub map, three dev-login clients on one server. A channel holds two on the content copy:
#                                                         the leader and the mate fill channel 1, the third lands on channel 2 and sees neither; it is refused the
#                                                         full channel, its own and one that is not open. The leader and the mate form a party, the mate takes the
#                                                         lift off the map, the leader switches to channel 2 through the list in the full map's heading (the HUD's
#                                                         line follows) and is held by the cooldown; the third switches to channel 1; called back on the party
#                                                         channel, the mate lands on its leader's channel 2 (content copy: the weak monsters, and the start map's
#                                                         channels hold 2 of at most 3; pictures -map, -list and -party with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run war                         T-1026: a guild war end to end, four dev-login clients on one server, no database: two guilds given to the
#                                                         server for the run (--war-dev-guilds), a calendar that starts seconds before the war's schedule. Both
#                                                         leaders sign up through the war panel (Guild, Guild war); the guilds are paired; all four join and stand
#                                                         at their team's base; the leader and the foe meet on the middle capture point (contested: nobody's); the
#                                                         leader fights the foe down (who loses nothing and is put back at its base); the point is the leader's
#                                                         team's, the mate takes another, the score reaches the war's; everybody is paid once and put at the exit
#                                                         (content copy: two a side, a short sign-up, a low score to win, full PvP damage; pictures -panel, -fight
#                                                         and -result with -Windowed -Screenshot x.png)
#   .\client\run-e2e.ps1 -Run minimap                     T-812: a walker's mark moves on the corner map, and a second client in its party shows on it; the full map from the chat panel
#   .\client\run-e2e.ps1 -Run trade                       two new accounts' characters trade a draught and currency for a tonic through the trade window; the server stops itself, the next
#                                                         one has the swap; a second trade ends when one walks away, and nothing moved (T-903; needs PostgreSQL like account)
#   .\client\run-e2e.ps1 -Run guild                       a new account's character founds a guild through the guild panel, invites a second (it accepts), they talk on the guild channel,
#                                                         the leader writes the notice and promotes the second, which leaves; the last member disbands it (T-904; needs PostgreSQL like account)
#   .\client\run-e2e.ps1 -Run storage                     a new account's character opens its storage at the merchant, puts a stack and its coins in through the window, signs out; signed in
#                                                         again, a second character of the account sees them, is refused in words, and takes both out (T-818; needs PostgreSQL like account)
#   .\client\run-e2e.ps1 -Run reload                      a development server with --hot-reload on its own content copy (weak monsters); the client plays, the script changes a
#                                                         monster's display name in the copy, the server swaps the content in between ticks and says content_changed; the client shows
#                                                         "Content changed on the server. Restart the game to see it." and still plays (T-801)
#   .\client\run-e2e.ps1 -Run all                         play, warp, hill, ui, items, statuses, skills, jobs, office, stats, dialogue, quests, autopilot, battle, account, saving, appearance, wardrobe, kick, moderation, textured, chat, bye, release (account,
#                                                         saving, appearance, wardrobe, kick and moderation are skipped, and said so, when no database is configured)
#   .\client\run-e2e.ps1 -Run death -Monster monster.x    gets killed, drops the socket while dead, sees the death screen again, respawns
#   .\client\run-e2e.ps1 -EasyMonsters                    play with the whole warp leg on the weak-monster copy, as T-206 did
#   .\client\run-e2e.ps1 -Windowed -Screenshot shot.png   the same with the real renderer, saving a picture at the drop
param(
    [ValidateSet("play", "death", "warp", "hill", "ui", "items", "statuses", "skills", "jobs", "office", "tour", "gear", "stats", "dialogue", "quests", "autopilot", "battle", "account", "worlds", "saving", "appearance", "wardrobe", "kick", "moderation", "textured", "chat", "party", "party_battle", "minimap", "duo", "dungeon", "queue", "trial", "overtime", "vending", "channels", "vending", "channels", "war", "trade", "guild", "storage", "reload", "resume_failed", "replaced", "shutdown", "grace_expiry", "bye", "release", "shots", "all")] [string] $Run = "play",
    [string] $Monster = "",          # the monster to hunt (a content id, so it is an argument); empty means the nearest
    [string] $VendingNpc = "npc.merchant",   # vending: the NPC whose shop the two characters sell their start items at (a content id, so it is an argument)
    [string] $OfficeNpcs = "npc.receptionist,npc.finance_lead,npc.dev_lead",   # office: the NPCs to visit on the hub map, in order (content ids, so they are an argument)
    [string] $OfficeChoice = "",     # office: pick the dialogue choice whose text contains this where an NPC offers it (T-1016: "Time in" at the timekeeper fills the checklist's first entry)
    [string] $TourStops = "",        # tour: the stops in order, label@x,y cells and 'warp', separated by ';' (cells are data of the run, so they are an argument)
    [string] $GearItems = "item.blue_light_glasses,item.commute_mask,item.office_blanket,item.desk_tsinelas",   # gear: the pieces the new character starts with and puts on (content ids, so they are an argument)
    [string] $TourStart = "",        # tour: where the new character starts, "map id,x,y", instead of the content's start (T-1020: a tour of a map far from the plaza, such as a dungeon's door)
    [switch] $Windowed,              # real renderer instead of --headless
    [switch] $AudioTrace,           # log every sound played, skipped, stolen and crossfaded (audio_trace=1)
    [string] $Screenshot = "",
    [string] $UiViews = "",          # ui: run only the parts whose name contains one of these words, separated by commas (T-1046), e.g. "playing,hud,kit"; empty runs everything, which is the acceptance run.
                                     # shots: only the sample states named so, e.g. "hud-quiet,hud-boss"
    [int] $Port = 7790,
    [int] $WorldPort = 0,            # worlds: the second world's port (T-820); 0 is -Port + 1
    [int] $Seed = 206,
    [switch] $EasyMonsters,          # play: run the warp leg too, on a temporary content copy where a new character wins every fight
    [string] $Resolution = "1280x720",
    [string[]] $ClientArgs = @(),    # more arguments for the client, e.g. --set grace_seconds=30
    [string[]] $ServerArgs = @(),    # more arguments for the server, e.g. --calendar-now 2026-12-08T15:00:00Z (T-1015: the calendar at 23:00 Manila, the night shift). Without a
                                     # --calendar-now here every server of a run starts at $QuietCalendarNow (below), not on the real clock (T-1018)
    [string] $Godot = "",            # the Godot .NET console binary; default: $env:GODOT, then the winget install
    [int] $Repeat = 1,               # run each scenario this many times and print the count of each exit code (T-218)
    [string] $KeepLogs = "",         # keep each client run's stdout and stderr in this folder
    [int] $ExportTimeoutSeconds = 600,   # release: one export attempt (it builds the C# project first; a clean one takes about 1 minute here)
    [int] $ExportExitSeconds = 60,       # release: from every exported file written (and no longer growing) to Godot's exit (ADR-002 row 163)
    [int] $ExportAttempts = 3,           # release: an export that times out or hangs at exit is retried this many times in all (T-221)
    [int] $ImportTimeoutSeconds = 180,   # the import before the runs, per attempt (a clean one takes about 7 s); retried 3 times in all
    [int] $ClientExitSeconds = 30        # from the client's verdict line ([e2e] PASS/FAIL) to its exit (T-221)
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$client = Join-Path $root "client"
. (Join-Path $PSScriptRoot "godot-path.ps1")
$godot = Resolve-Godot $Godot

dotnet build (Join-Path $root "src/Game.Server") -v q --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "The server does not build." }
dotnet build (Join-Path $client "GameClient.csproj") -v q --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "The client does not build." }
& (Join-Path $client "mount-themes.ps1") | Out-Null   # res://themes (ARCHITECTURE §7.7)
# T-711: the textured test theme, written before the import (only files that changed), so the textured run and a textured measurement find it imported.
$texturedTheme = "textured-test"
$texturedOther = "model.char.hair_female_curls,model.char.hair_male_topknot"   # parts given another image than the atlas (not the default hairstyles) (asset keys: data for the run)
dotnet run --project (Join-Path $root "tools/themegen") -v q --nologo -- --textured $texturedTheme --other $texturedOther | Out-Host
if ($LASTEXITCODE -ne 0) { throw "The textured test theme could not be written." }
Import-GodotProject $godot $client -Force -TimeoutSeconds $ImportTimeoutSeconds

$script:temp = $null
$script:reloadTemp = $null
$script:itemsTemp = $null
$script:statusesTemp = $null
$script:skillsTemp = $null
# Every process this script starts (servers, the server exe under `dotnet run`, Godot and its game exe). Start-Process with redirection makes children
# inherit this script's handles, so anything left running keeps the caller's output pipe open and the caller waiting after the script has ended
# (ADR-002 row 190). The final cleanup stops whatever is still running and says so (T-221).
$script:started = New-Object Collections.ArrayList
function Register-Started($process) { if ($process) { [void]$script:started.Add($process) } }

# A temporary content copy where a new character wins every fight (monster stats do not change the bundle hash).
function Get-EasyContent {
    if ($script:temp) { return (Join-Path $script:temp "content") }
    $script:temp = Join-Path ([IO.Path]::GetTempPath()) ("t206-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:temp | Out-Null
    Copy-Item (Join-Path $root "content") (Join-Path $script:temp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:temp "themes") -Recurse   # the validator looks for it next to the content
    foreach ($file in Get-ChildItem (Join-Path $script:temp "content/monsters") -Filter *.yaml) {
        $text = [IO.File]::ReadAllText($file.FullName)
        $text = $text -replace 'max_hp: \d+', 'max_hp: 12' -replace '\batk: \d+', 'atk: 1' -replace 'aggressive: true', 'aggressive: false'
        [IO.File]::WriteAllText($file.FullName, $text)
    }
    return (Join-Path $script:temp "content")
}

# The items run's copy (T-401): the weak monsters, every kill drops a Bone Dirk and a Healing Draught (and for T-402 a Padded Vest, a Gelcap Card and a
# Temper Shard), and a new character starts with nothing, so the dagger it equips is the one it picked up. Drops and balance are server-only data: the
# bundle hash does not change.
function Get-ItemsContent {
    if ($script:itemsTemp) { return (Join-Path $script:itemsTemp "content") }
    $script:itemsTemp = Join-Path ([IO.Path]::GetTempPath()) ("t401-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:itemsTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:itemsTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:itemsTemp "themes") -Recurse
    foreach ($tier in @("tier1_supplies", "tier2_supplies", "tier3_supplies")) {
        # T-402 adds armour with a card slot, a card that fits it and the refine material, so the run can socket a card and refine.
        $text = "id: drop.$tier`nname: Items run drops`nentries:`n  - { item_id: item.bone_dirk, chance: 1 }`n  - { item_id: item.healing_draught, chance: 1 }`n" +
            "  - { item_id: item.padded_vest, chance: 1 }`n  - { item_id: item.gelcap_card, chance: 1 }`n  - { item_id: item.temper_shard, chance: 1 }`n"
        [IO.File]::WriteAllText((Join-Path $script:itemsTemp "content/drops/$tier.yaml"), $text)
    }
    $balance = Join-Path $script:itemsTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance) -replace '(?ms)^  start_items:\r?\n(    - .*?\r?\n)+', "  start_items: []`n"
    $text = $text -replace "refine_needs_service: true", "refine_needs_service: false"   # this run is about the bag, not the smith (T-601); server-only, the bundle hash is unchanged
    [IO.File]::WriteAllText($balance, $text)
    return (Join-Path $script:itemsTemp "content")
}

# The statuses run's copy (T-501): the weak monsters, but slimes with 400 HP that cast Iron Guard on themselves whenever their attack is due and it is ready
# (a status on a monster), and new characters start with one Swift Elixir only (a status on the own character, through the bag). Monster AI and
# start items are server-only data: the bundle hash does not change.
function Get-StatusesContent {
    if ($script:statusesTemp) { return (Join-Path $script:statusesTemp "content") }
    $script:statusesTemp = Join-Path ([IO.Path]::GetTempPath()) ("t501-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:statusesTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:statusesTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:statusesTemp "themes") -Recurse
    $slime = Join-Path $script:statusesTemp "content/monsters/gel_slime.yaml"
    $text = [IO.File]::ReadAllText($slime) -replace 'max_hp: \d+', 'max_hp: 400' -replace '(?m)^  chase_range: (\d+)', "  chase_range: `$1`n  skills:`n    - { skill_id: skill.iron_guard, level: 1, chance: 1 }"
    [IO.File]::WriteAllText($slime, $text)
    $balance = Join-Path $script:statusesTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance) -replace '(?ms)^  start_items:\r?\n(    - .*?\r?\n)+', "  start_items:`n    - { item_id: item.swift_elixir, quantity: 1 }`n"
    [IO.File]::WriteAllText($balance, $text)
    return (Join-Path $script:statusesTemp "content")
}

# The skills run's copy (T-502): the weak monsters, but with 60 HP so a cast has time to show, worth 3000 base and job EXP (one kill brings a few levels and the
# job's requirements), casting Mana Font whenever their attack is due (a cast bar over a monster), and 3 skill points a job level. Monster AI, EXP and the
# progression numbers are server-only data: the bundle hash does not change.
function Get-SkillsContent {
    if ($script:skillsTemp) { return (Join-Path $script:skillsTemp "content") }
    $script:skillsTemp = Join-Path ([IO.Path]::GetTempPath()) ("t502-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:skillsTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:skillsTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:skillsTemp "themes") -Recurse
    foreach ($file in Get-ChildItem (Join-Path $script:skillsTemp "content/monsters") -Filter *.yaml) {
        $text = [IO.File]::ReadAllText($file.FullName)
        $text = $text -replace 'max_hp: \d+', 'max_hp: 60' -replace '(?m)^base_exp: \d+', 'base_exp: 3000' -replace '(?m)^job_exp: \d+', 'job_exp: 3000'
        $text = $text -replace '(?m)^  skills:\r?\n(    .*\r?\n)+', ''
        $text = $text -replace '(?m)^  chase_range: (\d+)', "  chase_range: `$1`n  skills:`n    - { skill_id: skill.mana_font, level: 1, chance: 1 }"
        [IO.File]::WriteAllText($file.FullName, $text)
    }
    $balance = Join-Path $script:skillsTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance) -replace 'skill_points_per_job_level: "1"', 'skill_points_per_job_level: "3"'
    [IO.File]::WriteAllText($balance, $text)
    # T-1076: the Software Developer asks for its regularization quest and an unlock since then, as every office job; the run reaches it by levels alone
    # (base 10 and job 8, about five kills), as it reached the old base 5 / job 5. Requirements are server-only data: the bundle hash does not change.
    $developer = Join-Path $script:skillsTemp "content/jobs/spellbinder.yaml"
    $text = [IO.File]::ReadAllText($developer) -replace '(?m)^  quest_ids: .*\r?\n', '' -replace '(?m)^  requires_unlock: .*\r?\n', ''
    [IO.File]::WriteAllText($developer, $text)
    return (Join-Path $script:skillsTemp "content")
}

# The jobs run's copy (T-1031): the skills run's, and no job asks for a quest or an unlock, so levels alone open every job that follows the starter job and the
# panel's list can be seen with all of them open. Requirements are server-only data: the bundle hash does not change.
$script:jobsTemp = $null
function Get-JobsContent {
    if ($script:jobsTemp) { return (Join-Path $script:jobsTemp "content") }
    $script:jobsTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1031-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:jobsTemp | Out-Null
    Copy-Item (Get-SkillsContent) (Join-Path $script:jobsTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:jobsTemp "themes") -Recurse
    foreach ($file in Get-ChildItem (Join-Path $script:jobsTemp "content/jobs") -Filter *.yaml) {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(?m)^  quest_ids: .*\r?\n', '' -replace '(?m)^  requires_unlock: .*\r?\n', ''
        [IO.File]::WriteAllText($file.FullName, $text)
    }
    return (Join-Path $script:jobsTemp "content")
}

# The battle run's copy (T-811): the skills run's monsters (60 HP, 3000 EXP: one kill brings skill points), without their own skills, and the autopilot casts a
# supportive skill whenever any HP is missing, so the heal on the bar is used within the run. Monster AI, EXP and balance are server-only data: the bundle hash does not change.
$script:battleTemp = $null
function Get-BattleContent {
    if ($script:battleTemp) { return (Join-Path $script:battleTemp "content") }
    $script:battleTemp = Join-Path ([IO.Path]::GetTempPath()) ("t811-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:battleTemp | Out-Null
    Copy-Item (Get-SkillsContent) (Join-Path $script:battleTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:battleTemp "themes") -Recurse
    foreach ($file in Get-ChildItem (Join-Path $script:battleTemp "content/monsters") -Filter *.yaml) {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(?m)^  skills:\r?\n(    .*\r?\n)+', ''
        [IO.File]::WriteAllText($file.FullName, $text)
    }
    $balance = Join-Path $script:battleTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance) -replace 'support_below_percent: \d+', 'support_below_percent: 100'
    [IO.File]::WriteAllText($balance, $text)
    return (Join-Path $script:battleTemp "content")
}

# The duo run's copy (T-1019): the weak monsters, and the bond's levels start at 2, 10 and 1000 affinity, so one shared kill reaches level 2 and the check-in the
# teleport's level 3, while the revive's level 4 stays out of reach. The duo section is server-only data: the bundle hash does not change.
$script:duoTemp = $null
function Get-DuoContent {
    if ($script:duoTemp) { return (Join-Path $script:duoTemp "content") }
    $script:duoTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1019-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:duoTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:duoTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:duoTemp "themes") -Recurse
    $balance = Join-Path $script:duoTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $changed = $text -replace '\{ affinity: 200, name:', '{ affinity: 2, name:' -replace '\{ affinity: 600, name:', '{ affinity: 10, name:' -replace '\{ affinity: 1400, name:', '{ affinity: 1000, name:'
    if ($changed -eq $text) { throw "balance.yaml's duo levels changed: teach the duo run's content copy its new thresholds." }
    [IO.File]::WriteAllText($balance, $changed)
    return (Join-Path $script:duoTemp "content")
}

# The dungeon run's copy (T-1020): the weak monsters; a new character starts at the After-Hours Floor's exit (meeting room A on the office floor), so the party
# forms beside the door; the floor is cleared by its first boss, which stands one room in, and stays open five seconds after that. All of it is server-only data
# (balance.yaml's new_character, the map's instance rules): the bundle hash does not change.
$script:dungeonTemp = $null
function Get-DungeonContent {
    if ($script:dungeonTemp) { return (Join-Path $script:dungeonTemp "content") }
    $script:dungeonTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1020-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:dungeonTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:dungeonTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:dungeonTemp "themes") -Recurse
    $map = Join-Path $script:dungeonTemp "content/maps/after_hours_floor.yaml"
    $text = [IO.File]::ReadAllText($map)
    $exit = [regex]::Match($text, '(?ms)^exit:\s*\r?\n\s+map_id:\s*(\S+)\s*\r?\n\s+x:\s*(\d+)\s*\r?\n\s+y:\s*(\d+)')
    $grid = Get-Content (Join-Path $script:dungeonTemp "content/maps/after_hours_floor.grid.json") -Raw | ConvertFrom-Json
    $first = @($grid.spawns | Where-Object { $_.respawn_seconds -ge 3600 } | Sort-Object { $_.area.x + $_.area.y } | Select-Object -First 1)[0].monster_id
    $changed = $text -replace '(?m)^clear_monster_ids:.*$', "clear_monster_ids: [$first]" -replace '(?m)^cleared_grace_seconds:.*$', 'cleared_grace_seconds: 5'
    if (-not $exit.Success -or -not $first -or $changed -eq $text) { throw "after_hours_floor.yaml changed: teach the dungeon run's content copy its new shape." }
    [IO.File]::WriteAllText($map, $changed)
    $balance = Join-Path $script:dungeonTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $changed = $text -replace '(?m)^(\s+)start_map_id:.*$', "`${1}start_map_id: $($exit.Groups[1].Value)" -replace '(?m)^(\s+)start_x:.*$', "`${1}start_x: $($exit.Groups[2].Value)" -replace '(?m)^(\s+)start_y:.*$', "`${1}start_y: $($exit.Groups[3].Value)"
    if ($changed -eq $text) { throw "balance.yaml's new_character changed: teach the dungeon run's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $changed)
    $script:dungeonBoss = $first
    return (Join-Path $script:dungeonTemp "content")
}

# The queue run's copy (T-1021): the dungeon run's (weak monsters, new characters at the After-Hours Floor's exit, the first boss clears it, five seconds of
# cleared grace), and the floor's group is one damage dealer and one of any role from level 1: two new characters (Trainees, whose role is damage) fill it, and
# the first of them queues as the role in short supply. Server-only data (a map's queue): the bundle hash does not change.
$script:queueTemp = $null
function Get-QueueContent {
    if ($script:queueTemp) { return (Join-Path $script:queueTemp "content") }
    $script:queueTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1021q-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:queueTemp | Out-Null
    Copy-Item (Get-DungeonContent) (Join-Path $script:queueTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:queueTemp "themes") -Recurse
    $map = Join-Path $script:queueTemp "content/maps/after_hours_floor.yaml"
    $text = [IO.File]::ReadAllText($map)
    $changed = $text -replace '(?m)^(\s+)- \{ role: tank, count: 1 \}\s*$', '${1}- { role: damage, count: 1 }' -replace '(?m)^\s+- \{ role: healer, count: 1 \}\s*\r?\n', '' `
        -replace '(?m)^(\s+)- \{ role: any, count: 3 \}\s*$', '${1}- { role: any, count: 1 }' -replace '(?m)^(\s+)min_level: \d+\s*$', '${1}min_level: 1'
    $pay = [regex]::Match($changed, '(?ms)^clear_reward:\s*\r?\n\s+currency:\s*(\d+)')
    $percent = [regex]::Match([IO.File]::ReadAllText((Join-Path $script:queueTemp "content/balance.yaml")), '\{ kind: currency, percent: (\d+) \}')
    if ($changed -eq $text -or $changed -match 'role: (tank|healer)' -or -not $pay.Success -or -not $percent.Success) { throw "after_hours_floor.yaml's queue or balance.yaml's short_role_bonus changed: teach the queue run's content copy its new shape." }
    [IO.File]::WriteAllText($map, $changed)
    $script:queuePay = [long]$pay.Groups[1].Value
    $script:queueBonusPay = $script:queuePay + [long][math]::Floor($script:queuePay * [long]$percent.Groups[1].Value / 100)
    return (Join-Path $script:queueTemp "content")
}

# The trial run's copy (T-1021): the weak monsters; a new character starts at the duo trial's exit (the pantry on the office floor), beside its door; the trial
# stays open five seconds after its clear. Server-only data: the bundle hash does not change.
$script:trialTemp = $null
function Get-TrialContent {
    if ($script:trialTemp) { return (Join-Path $script:trialTemp "content") }
    $script:trialTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1021t-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:trialTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:trialTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:trialTemp "themes") -Recurse
    $trial = @(Get-ChildItem (Join-Path $script:trialTemp "content/maps") -Filter *.yaml | Where-Object { [IO.File]::ReadAllText($_.FullName) -match '(?m)^instance: duo\s*$' })[0]
    if (-not $trial) { throw "no map has instance: duo: the trial run has nothing to run." }
    $text = [IO.File]::ReadAllText($trial.FullName)
    $exit = [regex]::Match($text, '(?ms)^exit:\s*\r?\n\s+map_id:\s*(\S+)\s*\r?\n\s+x:\s*(\d+)\s*\r?\n\s+y:\s*(\d+)')
    $id = [regex]::Match($text, '(?m)^id:\s*(\S+)')
    $boss = [regex]::Match($text, '(?m)^clear_monster_ids:\s*\[\s*([^,\]\s]+)')
    $pay = [regex]::Match($text, '(?ms)^clear_reward:\s*\r?\n\s+currency:\s*(\d+)')
    $changed = $text -replace '(?m)^cleared_grace_seconds:.*$', 'cleared_grace_seconds: 5'
    if (-not $exit.Success -or -not $id.Success -or -not $boss.Success -or -not $pay.Success -or $changed -eq $text) { throw "$($trial.Name) changed: teach the trial run's content copy its new shape." }
    [IO.File]::WriteAllText($trial.FullName, $changed)
    $balance = Join-Path $script:trialTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $changed = $text -replace '(?m)^(\s+)start_map_id:.*$', "`${1}start_map_id: $($exit.Groups[1].Value)" -replace '(?m)^(\s+)start_x:.*$', "`${1}start_x: $($exit.Groups[2].Value)" -replace '(?m)^(\s+)start_y:.*$', "`${1}start_y: $($exit.Groups[3].Value)"
    if ($changed -eq $text) { throw "balance.yaml's new_character changed: teach the trial run's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $changed)
    $script:trialMap = $id.Groups[1].Value
    $script:trialExitMap = $exit.Groups[1].Value
    $script:trialBoss = $boss.Groups[1].Value
    $script:trialPay = [long]$pay.Groups[1].Value
    $script:trialGrid = $trial.FullName -replace '\.yaml$', '.grid.json'
    return (Join-Path $script:trialTemp "content")
}

# The overtime run's copy (T-1023): the quests run's (weak monsters, every slime drops a glob), and the first risk mode stacks its status every 4 seconds, takes a
# switch every 2 seconds and gives +100% drops (the cap), so every kill rolls pouch loot too. The start map's second herd (the first spawn that is not the hunted
# monster) is made deadly: it does not attack first, has HP to spare and kills in one hit. Risk modes, drops and monster stats are server-only data: the bundle
# hash does not change.
$script:overtimeTemp = $null
function Get-OvertimeContent {
    if ($script:overtimeTemp) { return (Join-Path $script:overtimeTemp "content") }
    $script:overtimeTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1023-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:overtimeTemp | Out-Null
    Copy-Item (Get-QuestsContent) (Join-Path $script:overtimeTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:overtimeTemp "themes") -Recurse
    $mode = @(Get-ChildItem (Join-Path $script:overtimeTemp "content/risk_modes") -Filter *.yaml)[0]
    if (-not $mode) { throw "content/risk_modes is empty: the overtime run has nothing to run." }
    $text = [IO.File]::ReadAllText($mode.FullName)
    $status = [regex]::Match($text, '(?m)^status_id:\s*(\S+)')
    $changed = $text -replace '(?m)^status_interval_seconds:.*$', 'status_interval_seconds: 4' -replace '(?m)^toggle_cooldown_seconds:.*$', 'toggle_cooldown_seconds: 2' -replace 'kind: drop_rate, percent: \d+', 'kind: drop_rate, percent: 100'
    if (-not $status.Success -or $changed -eq $text) { throw "$($mode.Name) changed: teach the overtime run's content copy its new shape." }
    [IO.File]::WriteAllText($mode.FullName, $changed)
    $balance = [IO.File]::ReadAllText((Join-Path $script:overtimeTemp "content/balance.yaml"))
    $startMap = [regex]::Match($balance, '(?m)^\s+start_map_id:\s*(\S+)').Groups[1].Value -replace '^map\.', ''
    $spawn = @((Get-Content (Join-Path $script:overtimeTemp "content/maps/$startMap.grid.json") -Raw | ConvertFrom-Json).spawns | Where-Object { $_.monster_id -ne "monster.gel_slime" })[0]
    if (-not $spawn) { throw "$startMap has no second herd: the overtime run has nothing to die to." }
    $file = Join-Path $script:overtimeTemp ("content/monsters/" + ($spawn.monster_id -replace '^monster\.', '') + ".yaml")
    $text = [IO.File]::ReadAllText($file)
    $changed = $text -replace 'max_hp: \d+', 'max_hp: 100000' -replace '\batk: \d+', 'atk: 5000'
    if ($changed -eq $text) { throw "$file changed: teach the overtime run's content copy its new shape." }
    [IO.File]::WriteAllText($file, $changed)
    $script:overtimeStatus = $status.Groups[1].Value
    $script:overtimeDeadly = $spawn.monster_id
    $script:overtimeGoal = "$($spawn.area.x + [int]($spawn.area.w / 2)),$($spawn.area.y + [int]($spawn.area.h / 2))"
    return (Join-Path $script:overtimeTemp "content")
}

# The war run's copy (T-1026): the game's one war made small and short, so four clients play it through in two minutes: two a side, a sign-up of 75 s, a
# match of five minutes at most that 30 points win, a respawn after 3 s, the result shown for 8 s, and damage between players at the formulas' full value
# (a new character fights another down in well under a minute). Which war, which map and when its schedule begins are read from the copy. Wars, a map's
# instance rules and balance.yaml's war section are server-only data: the bundle hash does not change.
$script:warTemp = $null
function Get-WarContent {
    if ($script:warTemp) { return (Join-Path $script:warTemp "content") }
    $script:warTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1026-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:warTemp | Out-Null
    Copy-Item (Join-Path $root "content") (Join-Path $script:warTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:warTemp "themes") -Recurse
    $war = @(Get-ChildItem (Join-Path $script:warTemp "content/wars") -Filter *.yaml)[0]
    if (-not $war) { throw "the content has no war: the war run has nothing to run." }
    $text = [IO.File]::ReadAllText($war.FullName)
    $changed = $text
    foreach ($pair in @(@('team_size', 2), @('min_fighters', 1), @('signup_seconds', 75), @('match_seconds', 300), @('score_to_win', 30), @('respawn_seconds', 3), @('respawn_protection_seconds', 2))) {
        $next = $changed -replace ("(?m)^" + $pair[0] + ":\s*\d+"), ($pair[0] + ": " + $pair[1])
        if ($next -eq $changed -and $changed -notmatch ("(?m)^" + $pair[0] + ": " + $pair[1] + "\s*$")) { throw "$($war.Name) has no $($pair[0]) any more: teach the war run's content copy its new shape." }
        $changed = $next
    }
    [IO.File]::WriteAllText($war.FullName, $changed)
    $script:warId = [regex]::Match($changed, '(?m)^id:\s*(\S+)').Groups[1].Value
    $mapId = [regex]::Match($changed, '(?m)^map_id:\s*(\S+)').Groups[1].Value
    $map = @(Get-ChildItem (Join-Path $script:warTemp "content/maps") -Filter *.yaml | Where-Object { [IO.File]::ReadAllText($_.FullName) -match ('(?m)^id:\s*' + [regex]::Escape($mapId) + '\s*$') })[0]
    if (-not $map) { throw "no map file for the war's map '$mapId'." }
    $mapText = [IO.File]::ReadAllText($map.FullName)
    $mapChanged = $mapText -replace '(?m)^cleared_grace_seconds:\s*\d+', 'cleared_grace_seconds: 8'
    if ($mapChanged -eq $mapText) { throw "$($map.Name) has no cleared_grace_seconds any more: teach the war run's content copy its new shape." }
    [IO.File]::WriteAllText($map.FullName, $mapChanged)
    $balance = Join-Path $script:warTemp "content/balance.yaml"
    $balanceText = [IO.File]::ReadAllText($balance)
    $balanceChanged = $balanceText -replace '(?m)^(\s+)pvp_damage_percent:\s*\d+', '${1}pvp_damage_percent: 100'
    if ($balanceChanged -eq $balanceText) { throw "balance.yaml has no war.pvp_damage_percent any more: teach the war run's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $balanceChanged)
    $script:warMap = $mapId
    return (Join-Path $script:warTemp "content")
}

# The channels run's copy (T-1025): the weak monsters (the mate walks to the lift past the field), and the start map's channels hold two characters of at most
# three channels, so three clients show the arrival rule. Which map that is comes from balance.yaml's new_character. A map's channels are server-only data: the
# bundle hash does not change.
$script:channelsTemp = $null
function Get-ChannelsContent {
    if ($script:channelsTemp) { return (Join-Path $script:channelsTemp "content") }
    $script:channelsTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1025-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:channelsTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:channelsTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:channelsTemp "themes") -Recurse
    $start = [regex]::Match([IO.File]::ReadAllText((Join-Path $script:channelsTemp "content/balance.yaml")), '(?m)^\s+start_map_id:\s*(\S+)').Groups[1].Value
    $map = @(Get-ChildItem (Join-Path $script:channelsTemp "content/maps") -Filter *.yaml | Where-Object { [IO.File]::ReadAllText($_.FullName) -match ('(?m)^id:\s*' + [regex]::Escape($start) + '\s*$') })[0]
    if (-not $map) { throw "no map file for the start map '$start': the channels run has nowhere to run." }
    $text = [IO.File]::ReadAllText($map.FullName)
    $changed = $text -replace '(?m)^channels:\s*\r?\n\s+players:\s*\d+\s*\r?\n\s+max:\s*\d+', "channels:`n  players: 2`n  max: 3"
    if ($changed -eq $text) { throw "$($map.Name) has no channels block any more: teach the channels run's content copy its new shape." }
    [IO.File]::WriteAllText($map.FullName, $changed)
    $script:channelsMap = $start
    return (Join-Path $script:channelsTemp "content")
}

# The vending run's copy (T-1024): the jobs run's (weak monsters worth 3000 EXP, three skill points a job level, no job asks for a quest or an unlock), and
# opening a stall costs 10, so the one start item a new character can sell at the shop pays it. The skill that opens the vending service and the job that has it
# are found in the content. The vending section is server-only data: the bundle hash does not change.
$script:vendingTemp = $null
function Get-VendingContent {
    if ($script:vendingTemp) { return (Join-Path $script:vendingTemp "content") }
    $script:vendingTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1024-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:vendingTemp | Out-Null
    Copy-Item (Get-JobsContent) (Join-Path $script:vendingTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:vendingTemp "themes") -Recurse
    $balance = Join-Path $script:vendingTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $changed = $text -replace '(?m)^  open_fee: \d+', '  open_fee: 10'
    if ($changed -eq $text) { throw "balance.yaml changed: teach the vending run's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $changed)
    $skill = @(Get-ChildItem (Join-Path $script:vendingTemp "content/skills") -Filter *.yaml | Where-Object { [IO.File]::ReadAllText($_.FullName) -match '(?m)^\s+service:\s*vending\s*$' })[0]
    if (-not $skill) { throw "no skill opens the vending service: the vending run has nothing to run." }
    $script:vendingSkill = [regex]::Match([IO.File]::ReadAllText($skill.FullName), '(?m)^id:\s*(\S+)').Groups[1].Value
    $job = @(Get-ChildItem (Join-Path $script:vendingTemp "content/jobs") -Filter *.yaml | Where-Object { [IO.File]::ReadAllText($_.FullName) -match ('skill_id:\s*' + [regex]::Escape($script:vendingSkill) + '\s') })[0]
    if (-not $job) { throw "no job has $script:vendingSkill: the vending run has nobody to open a stall." }
    $script:vendingJob = [regex]::Match([IO.File]::ReadAllText($job.FullName), '(?m)^id:\s*(\S+)').Groups[1].Value
    return (Join-Path $script:vendingTemp "content")
}

# The tour's copy when -TourStart is given (T-1020): the weak monsters, and a new character starts on the named cell. Server-only data: the bundle hash does not change.
$script:tourTemp = $null
$script:gearTemp = $null
function Get-TourContent {
    if ($script:tourTemp) { return (Join-Path $script:tourTemp "content") }
    $at = $TourStart -split ','
    if ($at.Count -ne 3) { throw "-TourStart is 'map id,x,y', for example 'map.skywalk,58,13'" }
    $script:tourTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1020-tour-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:tourTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:tourTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:tourTemp "themes") -Recurse
    $balance = Join-Path $script:tourTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $changed = $text -replace '(?m)^(\s+)start_map_id:.*$', "`${1}start_map_id: $($at[0].Trim())" -replace '(?m)^(\s+)start_x:.*$', "`${1}start_x: $($at[1].Trim())" -replace '(?m)^(\s+)start_y:.*$', "`${1}start_y: $($at[2].Trim())"
    if ($changed -eq $text) { throw "balance.yaml's new_character changed: teach the tour's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $changed)
    return (Join-Path $script:tourTemp "content")
}

# The gear run's copy (T-1041): the real content, but a new character starts with the pieces of -GearItems in its bag and nothing else. Start items are server-only data:
# the bundle hash does not change.
function Get-GearContent {
    if ($script:gearTemp) { return (Join-Path $script:gearTemp "content") }
    $ids = @($GearItems -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($ids.Count -eq 0) { throw "-GearItems names no item." }
    $script:gearTemp = Join-Path ([IO.Path]::GetTempPath()) ("t1041-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:gearTemp | Out-Null
    Copy-Item (Join-Path $root "content") (Join-Path $script:gearTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:gearTemp "themes") -Recurse   # the validator looks for it next to the content
    $balance = Join-Path $script:gearTemp "content/balance.yaml"
    $text = [IO.File]::ReadAllText($balance)
    $rows = ($ids | ForEach-Object { "    - { item_id: $_ }`n" }) -join ""
    $changed = $text -replace '(?ms)^  start_items:\r?\n(    - .*?\r?\n)+', "  start_items:`n$rows"
    if ($changed -eq $text) { throw "balance.yaml's start_items changed: teach the gear run's content copy its new shape." }
    [IO.File]::WriteAllText($balance, $changed)
    return (Join-Path $script:gearTemp "content")
}

# The quests run's copy (T-602): the weak monsters, and every Gel Slime drops one or two Gel Globs, so First Hunt's kill-and-collect takes a few minutes at
# most. Drops are server-only data: the bundle hash does not change.
$script:questsTemp = $null
function Get-QuestsContent {
    if ($script:questsTemp) { return (Join-Path $script:questsTemp "content") }
    $script:questsTemp = Join-Path ([IO.Path]::GetTempPath()) ("t602-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:questsTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:questsTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:questsTemp "themes") -Recurse
    $drops = Join-Path $script:questsTemp "content/drops/gel_slime.yaml"
    $text = [IO.File]::ReadAllText($drops) -replace '\{ item_id: item.gel_glob, chance: [0-9.]+', '{ item_id: item.gel_glob, chance: 1'
    [IO.File]::WriteAllText($drops, $text)
    return (Join-Path $script:questsTemp "content")
}

# The wardrobe run's copy (T-708): the weak monsters, and the first quest's step is only its talk, so a new character earns the outfits by accepting it and talking again.
# Objectives are server-only data: the bundle hash does not change.
$script:wardrobeTemp = $null
# The reload run's copy (T-801): the weak monsters, in a folder of its own, since the run edits it while the server watches it.
function Get-ReloadContent {
    if ($script:reloadTemp) { return (Join-Path $script:reloadTemp "content") }
    $script:reloadTemp = Join-Path ([IO.Path]::GetTempPath()) ("t801-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:reloadTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:reloadTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:reloadTemp "themes") -Recurse
    return (Join-Path $script:reloadTemp "content")
}

function Get-WardrobeContent {
    if ($script:wardrobeTemp) { return (Join-Path $script:wardrobeTemp "content") }
    $script:wardrobeTemp = Join-Path ([IO.Path]::GetTempPath()) ("t708-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $script:wardrobeTemp | Out-Null
    Copy-Item (Get-EasyContent) (Join-Path $script:wardrobeTemp "content") -Recurse
    Copy-Item (Join-Path $root "themes") (Join-Path $script:wardrobeTemp "themes") -Recurse
    $quest = Join-Path $script:wardrobeTemp "content/quests/first_hunt.yaml"
    $text = [IO.File]::ReadAllText($quest) -replace '(?m)^      - \{ type: (kill|collect),.*\r?\n', ''
    [IO.File]::WriteAllText($quest, $text)
    return (Join-Path $script:wardrobeTemp "content")
}

# The account run's connection string (T-701): $env:GAME_TEST_DB_CONNECTION with the database mmo_e2e.
function Get-E2EConnection {
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder.set_ConnectionString($env:GAME_TEST_DB_CONNECTION)
    $builder["Database"] = "mmo_e2e"
    return $builder.get_ConnectionString()
}

# The calendar instant of a scripted run's server when the caller gives none (T-1018): Tuesday 2026-11-10, 10:00 in Manila (UTC+8). Read against content/schedules/*.yaml:
# 10:00 is outside schedule.night_shift (22:00 to 06:00), the 10th is no day of schedule.danger_days (12 to 14, 27 to 29) or schedule.payday (15, 30), and November is not
# schedule.december. The clock runs on from there, so a run would have to last twelve hours to reach the night shift. A new schedule must be checked against this instant.
$QuietCalendarNow = "2026-11-10T02:00:00Z"

function Start-GameServer([switch] $Reload, [switch] $Easy, [switch] $Items, [switch] $Statuses, [switch] $Skills, [switch] $Jobs, [switch] $Quests, [switch] $Wardrobe, [switch] $Battle, [switch] $Duo, [switch] $Dungeon, [switch] $Queue, [switch] $Trial, [switch] $Overtime, [switch] $Vending, [switch] $Channels, [switch] $War, [switch] $Tour, [switch] $Gear, [string[]] $Extra = @(), [int] $NetPort = 0) {
    $log = [IO.Path]::GetTempFileName()
    $arguments = @("run", "--no-build", "--project", "src/Game.Server", "--")
    if ($Reload) { $arguments += @((Get-ReloadContent), "--hot-reload") }
    elseif ($Wardrobe) { $arguments += (Get-WardrobeContent) }
    elseif ($Battle) { $arguments += (Get-BattleContent) }
    elseif ($Duo) { $arguments += (Get-DuoContent) }
    elseif ($Dungeon) { $arguments += (Get-DungeonContent) }
    elseif ($Queue) { $arguments += (Get-QueueContent) }
    elseif ($Trial) { $arguments += (Get-TrialContent) }
    elseif ($Overtime) { $arguments += (Get-OvertimeContent) }
    elseif ($Vending) { $arguments += (Get-VendingContent) }
    elseif ($Channels) { $arguments += (Get-ChannelsContent) }
    elseif ($War) { $arguments += (Get-WarContent) }
    elseif ($Tour) { $arguments += (Get-TourContent) }
    elseif ($Gear) { $arguments += (Get-GearContent) }
    elseif ($Quests) { $arguments += (Get-QuestsContent) }
    elseif ($Items) { $arguments += (Get-ItemsContent) }
    elseif ($Statuses) { $arguments += (Get-StatusesContent) }
    elseif ($Jobs) { $arguments += (Get-JobsContent) }
    elseif ($Skills) { $arguments += (Get-SkillsContent) }
    elseif ($Easy) { $arguments += (Get-EasyContent) }
    $arguments += @("--seed", "$Seed", "--net-port", "$(if ($NetPort) { $NetPort } else { $Port })") + $Extra + $ServerArgs
    # T-1018: a scripted run does not depend on the day it is run on. Unless the caller pinned the calendar, the server's calendar starts at a moment when no schedule of
    # content/schedules is active, so no live event, scheduled NPC or scheduled monster is there by accident of the clock (a run started in December had the Pamasko Rush on, one
    # started after 22:00 Manila the night differential, and -Run ui's cramped HUD check does not expect an event's chat lines). A caller's own --calendar-now wins.
    if (($Extra + $ServerArgs) -notcontains "--calendar-now") { $arguments += @("--calendar-now", $QuietCalendarNow) }
    $process = Start-Process dotnet -PassThru -NoNewWindow -WorkingDirectory $root -RedirectStandardOutput $log -RedirectStandardError "$log.err" -ArgumentList $arguments
    $null = $process.Handle
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Select-String -Path $log -Pattern "Gateway listening" -Quiet)) {
        if ((Get-Date) -gt $deadline -or $process.HasExited) { Get-Content $log, "$log.err"; throw "The server did not start." }
        Start-Sleep -Milliseconds 200
    }
    Write-Host (Select-String -Path $log -Pattern "Content hash:").Line
    Register-Started $process
    # Windows; on Linux Stop-ProcessTree finds it with ps
    $child = Get-StartedProcesses $process | Where-Object { $_.Name -notmatch '^conhost' } | Select-Object -First 1
    $child = $(if ($child) { Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue } else { $null })
    if ($child) { $null = $child.Handle; Register-Started $child }
    return [pscustomobject]@{ Process = $process; Child = $child; Log = $log }
}

# Stop-ProcessTree (godot-path.ps1) stops the whole tree by process id and creation time: `dotnet run` starts the server as a child, and Godot's console wrapper the game exe.
function Stop-GameServer($server) {
    if (-not $server) { return }
    Stop-ProcessTree $server.Process
    if ($server.Child -and -not $server.Child.HasExited) { Stop-ProcessTree $server.Child }   # in case the tree lookup missed it
    $null = $server.Process.WaitForExit(10000)
    if ($server.Child) { $null = $server.Child.WaitForExit(10000) }
    Remove-Item $server.Log, "$($server.Log).err" -ErrorAction SilentlyContinue
}

# Starts Godot with the client's arguments (after `--`) and returns the process and its log file. Godot writes to stderr even when all is well,
# so its output goes to files and success is judged by the exit code, never by stderr.
function Start-GodotClient([string[]] $UserArgs, [string] $Binary = $godot, [string[]] $EngineArgs = @(), [switch] $Headless) {
    $log = [IO.Path]::GetTempFileName()
    $arguments = @()
    if ($Binary -eq $godot) { $arguments += @("--path", "`"$client`"") }
    $arguments += $EngineArgs
    if ($Headless -or -not $Windowed) { $arguments += "--headless" }
    $arguments += "--"
    $arguments += $UserArgs
    $process = Start-Process $Binary -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err" -ArgumentList $arguments
    $null = $process.Handle
    $engine = Get-GodotEngineProcess $Binary $process
    Register-Started $process
    Register-Started $engine
    return [pscustomobject]@{ Process = $process; Engine = $engine; Log = $log; Position = 0L }
}

# Prints the client's new [e2e]/[client] lines until it exits (or $TimeoutSeconds passes, which stops it and fails with 124). $OnTick runs about every 0.3 s with
# the lines that arrived; a line "[e2e] @ name" is a request to the script and is passed on as $OnMarker. Once the client has printed its verdict
# ("[e2e] PASS" or "[e2e] FAIL"), it has $ClientExitSeconds to exit; if it has not, it is stopped and the run fails with 125 (CLIENT HUNG AT EXIT, T-221).
function Wait-GodotClient($run, [int] $TimeoutSeconds, [scriptblock] $OnMarker = $null, [scriptblock] $OnTick = $null) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $text = New-Object Text.StringBuilder
    $verdictAt = $null
    $engineExitAt = $null
    $stuck = $null
    $held = $null
    while ($true) {
        $exited = $run.Process.HasExited
        $stream = [IO.File]::Open($run.Log, "Open", "Read", "ReadWrite")
        try {
            $null = $stream.Seek($run.Position, "Begin")
            $reader = New-Object IO.StreamReader($stream)
            $chunk = $reader.ReadToEnd()
            $run.Position = $stream.Position
        } finally { $stream.Dispose() }
        foreach ($line in ($chunk -split "`r?`n")) {
            if ($line -match "^\[(e2e|client|audio)\]|ERROR|Unhandled") {
                if ($line -match "EditorSettings not instantiated") { continue }   # Godot 4.7.2's harmless line at exit
                Write-Host $line
                [void]$text.AppendLine($line)
                if ($OnMarker -and $line -match "^\[e2e\] @ (\S+)") { & $OnMarker $Matches[1] }
                if (-not $verdictAt -and $line -match "^\[e2e\] (PASS|FAIL)") { $verdictAt = $clock.Elapsed.TotalSeconds }
            }
        }
        if ($OnTick) { & $OnTick }
        if ($exited) { break }
        # The game exe has exited but Godot's console wrapper has not: it waits for every process in its job (docs/MOBILE_BUILD.md §8.5). The game's
        # own exit code is the result; the wrapper is stopped.
        if ($run.Engine -and $run.Engine.HasExited) {
            if (-not $engineExitAt) { $engineExitAt = $clock.Elapsed.TotalSeconds }
            elseif ($clock.Elapsed.TotalSeconds - $engineExitAt -ge 2) {
                Write-Host "[run-e2e] the client exited (exit code $($run.Engine.ExitCode)) but its console wrapper was held by a leftover process; stopped it"
                if ($env:GODOT_STUCK_HOOK) { & $env:GODOT_STUCK_HOOK $run.Process.Id | Out-Null }
                Stop-ProcessTree $run.Process
                $null = $run.Process.WaitForExit(10000)
                $held = $run.Engine.ExitCode
                break
            }
        }
        $stuck = $null
        if ($verdictAt -and ($clock.Elapsed.TotalSeconds - $verdictAt) -gt $ClientExitSeconds) {
            $stuck = 125
            Write-Host ("[run-e2e] CLIENT HUNG AT EXIT: it printed its verdict at {0:0.0} s but had not exited {1} s later; stopped it" -f $verdictAt, $ClientExitSeconds)
        } elseif ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds) {
            $stuck = 124
            Write-Host "[run-e2e] the client did not finish in $TimeoutSeconds s"
        }
        if ($stuck) {
            if ($env:GODOT_STUCK_HOOK) { & $env:GODOT_STUCK_HOOK $run.Process.Id | Out-Null }
            Stop-ProcessTree $run.Process
            $null = $run.Process.WaitForExit(10000)
            break
        }
        Start-Sleep -Milliseconds 300
    }
    if ($stuck) { $code = $stuck }
    elseif ($null -ne $held) { $code = $held }
    else {
        $null = $run.Process.WaitForExit(10000)   # it has exited; bounded anyway
        $code = $run.Process.ExitCode
    }
    if ($KeepLogs) {
        New-Item -ItemType Directory -Force -Path $KeepLogs | Out-Null
        $stem = Join-Path $KeepLogs ("run-{0:yyyyMMdd-HHmmss-fff}-code{1}" -f (Get-Date), $code)
        Copy-Item $run.Log "$stem.out"
        Copy-Item "$($run.Log).err" "$stem.err"
    }
    Remove-Item $run.Log, "$($run.Log).err" -ErrorAction SilentlyContinue
    return [pscustomobject]@{ Code = $code; Text = $text.ToString() }
}

function Get-RunClientArgs([string[]] $Mode, [string[]] $Extra) {
    $list = @($Mode) + @("--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e")
    if ($Monster) { $list += @("--e2e-monster", $Monster) }
    if ($Screenshot) { $list += @("--screenshot", $Screenshot) }
    if ($AudioTrace) { $list += @("--set", "audio_trace=1") }
    return $list + $Extra + $ClientArgs
}

$engineArgs = @("--resolution", $Resolution)

# One run with one server. Returns the client's exit code.
function Invoke-Scenario([string] $Name) {
    Write-Host "== $Name =="
    $server = $null
    try {
        switch ($Name) {
            "play" {
                $server = Start-GameServer -Easy:$EasyMonsters
                # The warp leg goes to the next hunting map, across the field: the farthest warp, not the lift beside the start (T-1032).
                $extra = @("--e2e-warp-far"); if (-not $EasyMonsters) { $extra += "--e2e-skip-warp" }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e" $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "death" {
                $server = Start-GameServer -Easy:$EasyMonsters
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-death" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "ui" {
                $server = Start-GameServer -Easy
                $extra = @(); if ($UiViews) { $extra += @("--e2e-ui-views", "`"$UiViews`"") }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-ui" $extra) -EngineArgs $engineArgs
                # About 300 s of layout matrix since the rank editor (T-810); T-1024 added the stall window twice (the client then ran about 500 s) and raised 480 to 720.
                # T-1046: 583 to 698 s of the 720 before it, depending on the machine's load. The kit gallery, four HUD states (quiet, busy, the Menu sheet, the status
                # sheet: 48 combinations each, about 10 s a state) and the Menu sheet's tiles brought the client's part to 813 and 817 s, measured headless twice: 720 became 1200.
                # The skill panel's and the shop's states brought it to 890 s; the bag's ten states and the storage's seven (about 150 s more) to 1092 s on a loaded machine,
                # too close to 1200 to be an honest limit: 1200 became 1500.
                # -UiViews runs a few named parts in about a minute while working on one; this run with no filter stays the acceptance run.
                return (Wait-GodotClient $run 1500).Code
            }
            "shots" {
                # T-1046: pictures of named sample states (the HUD quiet, in a boss fight, with the Menu open, ...) at the window's size: no layout matrix, about a
                # minute. Needs -Windowed and -Screenshot <path>; "{0}" in the path stands for the state's name. Not part of -Run all.
                $server = Start-GameServer -Easy
                $extra = @("--e2e-ui-shots"); if ($UiViews) { $extra += @("--e2e-ui-views", "`"$UiViews`"") }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-ui" $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "items" {
                $server = Start-GameServer -Items
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-items" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "statuses" {
                $server = Start-GameServer -Statuses
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-statuses" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 300).Code
            }
            "skills" {
                $server = Start-GameServer -Skills
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-skills" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 400).Code
            }
            "jobs" {
                $server = Start-GameServer -Jobs
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-jobs" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "stats" {
                $server = Start-GameServer
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-stats" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "textured" {
                $server = Start-GameServer
                $extra = @("--e2e-textured", $texturedOther, "--e2e-textured-dress", "item.bone_dirk,item.leather_cap,item.padded_vest,item.wooden_buckler", "--set", "theme=$texturedTheme")
                $run = Start-GodotClient (Get-RunClientArgs @() $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "dialogue" {
                $server = Start-GameServer
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-dialogue" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "quests" {
                $server = Start-GameServer -Quests
                $extra = @(); if (-not $Monster) { $extra += @("--e2e-monster", "monster.gel_slime") }   # the hunt counts gel slimes only
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-quests" $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "autopilot" {
                # T-605: the quests content copy (weak monsters, every slime drops globs); the server plays the ticked quest, the client only shows it.
                $server = Start-GameServer -Quests
                $extra = @(); if (-not $Monster) { $extra += @("--e2e-monster", "monster.gel_slime") }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-autopilot" $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 900).Code
            }
            "battle" {
                # T-811: the battle content copy; the server fights, the client only starts it, shows it and ends it.
                $server = Start-GameServer -Battle
                $extra = @(); if (-not $Monster) { $extra += @("--e2e-monster", "monster.gel_slime") }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-battle" $extra) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 600).Code
            }
            "account" {
                # T-701: needs PostgreSQL. The server gets a database of its own (mmo_e2e), which it creates and migrates, so the developer's data is untouched.
                # Its connection string goes through the environment, never the command line or the output.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                try { $server = Start-GameServer } finally { $env:GAME_DB_CONNECTION = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-account" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "worlds" {
                # T-820: two worlds on one database, as ADR-004 runs them: two server processes with their own --world-id, port and public address. The heartbeat is 1 s, so the
                # cross-world bye replaced comes within about a second of the other login. World names have no spaces (Start-Process does not quote arguments).
                $second = if ($WorldPort) { $WorldPort } else { $Port + 1 }
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $holder = @{ Beta = $null }
                try {
                    $server = Start-GameServer -Extra @("--world-id", "e2e-alpha", "--world-name", "Alderglen", "--public-address", "ws://127.0.0.1:$Port/ws", "--world-heartbeat-ms", "1000")
                    $holder.Beta = Start-GameServer -NetPort $second -Extra @("--world-id", "e2e-beta", "--world-name", "Brightmoor", "--public-address", "ws://127.0.0.1:$second/ws", "--world-heartbeat-ms", "1000")
                }
                finally { $env:GAME_DB_CONNECTION = $null }
                try {
                    $run = Start-GodotClient (Get-RunClientArgs "--e2e-worlds" @("--e2e-world-ids", "e2e-alpha", "e2e-beta")) -EngineArgs $engineArgs
                    return (Wait-GodotClient $run 240).Code
                }
                finally { Stop-GameServer $holder.Beta }
            }
            "saving" {
                # T-702: three servers on one database, one after the other. The first stops itself (the client is done changing things well before), the second is killed.
                # Weak monsters, so the new character wins the fight that earns it EXP.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $holder = @{ Servers = @(); Next = 0; Killed = $false }
                try {
                    $holder.Servers += Start-GameServer -Easy -Extra @("--duration", "80")
                    $run = Start-GodotClient (Get-RunClientArgs "--e2e-saving" @("--set", "shutdown_retry_seconds=3")) -EngineArgs $engineArgs
                    $result = Wait-GodotClient $run 420 -OnMarker {
                        param($marker)
                        if ($marker -eq "kill-server") {
                            Write-Host "[run-e2e] killing the second server outright, starting a third"
                            Stop-GameServer $holder.Servers[1]
                            $holder.Servers += Start-GameServer -Easy -Extra @("--save-interval", "1")
                        }
                    } -OnTick {
                        if ($holder.Servers.Count -eq 1 -and $holder.Servers[0].Process.HasExited) {
                            $code = $holder.Servers[0].Process.ExitCode
                            Select-String -Path $holder.Servers[0].Log -Pattern "Every character is saved|NOT SAVED" | ForEach-Object { Write-Host "[run-e2e] first server: $($_.Line)" }
                            Write-Host "[run-e2e] the first server has stopped (exit code $code); starting a second one"
                            $holder.Servers += Start-GameServer -Easy -Extra @("--save-interval", "1")
                        }
                    }
                    if ($holder.Servers.Count -ne 3) { Write-Host "[run-e2e] expected three servers, had $($holder.Servers.Count)"; return 1 }
                    if ($holder.Servers[0].Process.ExitCode -ne 0) { Write-Host "[run-e2e] the first server did not stop cleanly"; return 1 }
                    return $result.Code
                }
                finally {
                    $env:GAME_DB_CONNECTION = $null
                    foreach ($one in $holder.Servers) { if (Test-Path $one.Log) { Stop-GameServer $one } }
                }
            }
            "appearance" {
                # T-706: a database like account. The first client asks for the second (the marker names the looks it must see) and waits for it to come and go.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                try { $server = Start-GameServer } finally { $env:GAME_DB_CONNECTION = $null }
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-appearance" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 240 -OnMarker {
                    param($marker)
                    if ($marker -like "watch:*") {
                        Write-Host "[run-e2e] starting the second client"
                        $holder.Second = Start-GodotClient @("--e2e-appearance-watch", $marker.Substring(6), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-watcher") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the first client never asked for the second"; return 1 }
                $second = Wait-GodotClient $holder.Second 60
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the second client failed (exit code $($second.Code))"; return 1 }
                return $result.Code
            }
            "wardrobe" {
                # T-708: a database like account, and the wardrobe content copy. The first client asks for the second (the marker names the outfit it must see) and waits for it.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                try { $server = Start-GameServer -Wardrobe } finally { $env:GAME_DB_CONNECTION = $null }
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-wardrobe" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 300 -OnMarker {
                    param($marker)
                    if ($marker -like "watch-outfit:*") {
                        Write-Host "[run-e2e] starting the second client"
                        $holder.Second = Start-GodotClient @("--e2e-wardrobe-watch", $marker.Substring(13), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-watcher") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the first client never asked for the second"; return 1 }
                $second = Wait-GodotClient $holder.Second 60
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the second client failed (exit code $($second.Code))"; return 1 }
                return $result.Code
            }
            "kick" {
                # T-804: a database like account, and the admin API on the next port with a service credential made for this run. The credential goes through the
                # environment and the request headers only: never the command line or the output. The client asks for the kick with a marker naming its username.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $adminPort = $Port + 1
                $bytes = New-Object byte[] 32
                [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
                $credential = [Convert]::ToBase64String($bytes)
                $env:GAME_ADMIN_CREDENTIAL = $credential
                try { $server = Start-GameServer -Extra @("--admin-port", "$adminPort") } finally { $env:GAME_DB_CONNECTION = $null; $env:GAME_ADMIN_CREDENTIAL = $null }
                $deadline = (Get-Date).AddSeconds(10)
                while (-not (Select-String -Path $server.Log -Pattern "Admin API listening" -Quiet)) {
                    if ((Get-Date) -gt $deadline) { Get-Content $server.Log | Select-Object -Last 20; throw "The admin API did not start." }
                    Start-Sleep -Milliseconds 100
                }
                $admin = "http://127.0.0.1:$adminPort/admin/v1"
                $headers = @{ "Authorization" = "Bearer $credential"; "X-Staff-Id" = "e2e-staff"; "X-Staff-Name" = "E2E%20Staff"; "X-Staff-Role" = "support"; "X-Request-Id" = "e2e-kick" }
                $reason = "e2e: the admin API kick run"
                $holder = @{ Account = $null; Kick = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-kick" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 180 -OnMarker {
                    param($marker)
                    if ($marker -like "kick:*") {
                        try {
                            $found = Invoke-RestMethod -Uri "$admin/accounts?name=$($marker.Substring(5))" -Headers $headers
                            $holder.Account = @($found.items)[0].id
                            $body = @{ account_id = $holder.Account; reason = $reason } | ConvertTo-Json
                            $holder.Kick = Invoke-RestMethod -Method Post -Uri "$admin/commands/kick" -Headers $headers -ContentType "application/json" -Body $body
                            Write-Host "[run-e2e] kicked the account through the admin API: outcome $($holder.Kick.outcome), audit row $($holder.Kick.audit_id), $($holder.Kick.result.sessions_ended) session(s) ended"
                        } catch { Write-Host "[run-e2e] the admin API call failed: $($_.Exception.Message)" }
                    }
                }
                if (-not $holder.Kick) { Write-Host "[run-e2e] the account was never kicked"; return 1 }
                $audit = Invoke-RestMethod -Uri "$admin/audit?target=$($holder.Account)" -Headers $headers
                $row = @($audit.items) | Where-Object { $_.id -eq $holder.Kick.audit_id } | Select-Object -First 1
                if (-not $row -or $row.action -ne "kick" -or $row.reason -ne $reason -or $row.staff_id -ne "e2e-staff" -or $row.request_id -ne "e2e-kick" -or -not $row.before.online) {
                    Write-Host "[run-e2e] the audit row is missing or wrong"; return 1
                }
                Write-Host "[run-e2e] audit row $($row.id): $($row.action) of account $($row.target_id) by $($row.staff_id) ($($row.staff_role)), before online=$($row.before.online) on $($row.before.map), after sessions_ended=$($row.after.sessions_ended)"
                if (Select-String -Path $server.Log -Pattern ([regex]::Escape($credential)) -Quiet) { Write-Host "[run-e2e] THE CREDENTIAL IS IN THE SERVER LOG"; return 1 }
                return $result.Code
            }
            "moderation" {
                # T-806: as kick, with a gm. The client asks by markers: give it an item, ban it, lift the ban; it checks what it sees, the script checks the audit rows.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $adminPort = $Port + 1
                $bytes = New-Object byte[] 32
                [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
                $credential = [Convert]::ToBase64String($bytes)
                $env:GAME_ADMIN_CREDENTIAL = $credential
                try { $server = Start-GameServer -Extra @("--admin-port", "$adminPort") } finally { $env:GAME_DB_CONNECTION = $null; $env:GAME_ADMIN_CREDENTIAL = $null }
                $deadline = (Get-Date).AddSeconds(10)
                while (-not (Select-String -Path $server.Log -Pattern "Admin API listening" -Quiet)) {
                    if ((Get-Date) -gt $deadline) { Get-Content $server.Log | Select-Object -Last 20; throw "The admin API did not start." }
                    Start-Sleep -Milliseconds 100
                }
                $admin = "http://127.0.0.1:$adminPort/admin/v1"
                $headers = @{ "Authorization" = "Bearer $credential"; "X-Staff-Id" = "e2e-gm"; "X-Staff-Name" = "E2E%20GM"; "X-Staff-Role" = "gm" }
                $holder = @{ Account = $null; Character = $null; Done = @() }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-moderation" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 240 -OnMarker {
                    param($marker)
                    try {
                        if ($marker -like "moderation-give:*") {
                            $found = Invoke-RestMethod -Uri "$admin/accounts?name=$($marker.Substring(16))" -Headers $headers
                            $holder.Account = @($found.items)[0].id
                            $holder.Character = @((Invoke-RestMethod -Uri "$admin/characters?account=$($holder.Account)" -Headers $headers).items)[0].id
                            $item = (Get-ChildItem (Join-Path $root "content/items") -Filter *.yaml | Where-Object { Select-String -Path $_.FullName -Pattern '^kind:\s*material' -Quiet } | Select-Object -First 1 | Get-Content | Select-String '^id:\s*(\S+)').Matches[0].Groups[1].Value   # any material the content has
                            $body = @{ character_id = $holder.Character; item_id = $item; quantity = 2; reason = "e2e: a lost reward restored" } | ConvertTo-Json
                            $given = Invoke-RestMethod -Method Post -Uri "$admin/commands/give_item" -Headers $headers -ContentType "application/json" -Body $body
                            Write-Host "[run-e2e] gave $item x2 through the admin API: outcome $($given.outcome), audit row $($given.audit_id), entries $($given.result.entry_ids)"
                            $holder.Done += "give_item"
                        }
                        elseif ($marker -like "moderation-ban:*") {
                            $body = @{ account_id = $holder.Account; minutes = 60; reason = "e2e: the ban run" } | ConvertTo-Json
                            $banned = Invoke-RestMethod -Method Post -Uri "$admin/commands/ban" -Headers $headers -ContentType "application/json" -Body $body
                            Write-Host "[run-e2e] banned the account for 60 minutes: outcome $($banned.outcome), audit row $($banned.audit_id), until $($banned.result.until)"
                            $holder.Done += "ban"
                        }
                        elseif ($marker -like "moderation-unban:*") {
                            $body = @{ account_id = $holder.Account; reason = "e2e: lifted" } | ConvertTo-Json
                            $lifted = Invoke-RestMethod -Method Post -Uri "$admin/commands/unban" -Headers $headers -ContentType "application/json" -Body $body
                            Write-Host "[run-e2e] lifted the ban: outcome $($lifted.outcome), audit row $($lifted.audit_id)"
                            $holder.Done += "unban"
                        }
                    } catch { Write-Host "[run-e2e] the admin API call failed: $($_.Exception.Message)" }
                }
                if (($holder.Done -join ",") -ne "give_item,ban,unban") { Write-Host "[run-e2e] the script did not get every step done: $($holder.Done -join ', ')"; return 1 }
                $rows = @((Invoke-RestMethod -Uri "$admin/audit?target=$($holder.Account)" -Headers $headers).items) + @((Invoke-RestMethod -Uri "$admin/audit?target=$($holder.Character)" -Headers $headers).items)
                $actions = @($rows | ForEach-Object { $_.action } | Sort-Object)
                if (($actions -join ",") -ne "ban,give_item,unban") { Write-Host "[run-e2e] the audit rows are wrong: $($actions -join ', ')"; return 1 }
                Write-Host "[run-e2e] audit rows: $(@($rows | Sort-Object id | ForEach-Object { "$($_.id) $($_.action) by $($_.staff_id)" }) -join '; ')"
                if (Select-String -Path $server.Log -Pattern ([regex]::Escape($credential)) -Quiet) { Write-Host "[run-e2e] THE CREDENTIAL IS IN THE SERVER LOG"; return 1 }
                return $result.Code
            }
            "chat" {
                # T-901: a database like account and the admin API like moderation. The speaker asks for the listener by a marker naming its character; once both have talked,
                # whispered, reported and blocked, the speaker asks the script to announce (the listener's signal), read and close the report, and mute the speaker.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $adminPort = $Port + 1
                $bytes = New-Object byte[] 32
                [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
                $credential = [Convert]::ToBase64String($bytes)
                $env:GAME_ADMIN_CREDENTIAL = $credential
                try { $server = Start-GameServer -Extra @("--admin-port", "$adminPort") } finally { $env:GAME_DB_CONNECTION = $null; $env:GAME_ADMIN_CREDENTIAL = $null }
                $deadline = (Get-Date).AddSeconds(10)
                while (-not (Select-String -Path $server.Log -Pattern "Admin API listening" -Quiet)) {
                    if ((Get-Date) -gt $deadline) { Get-Content $server.Log | Select-Object -Last 20; throw "The admin API did not start." }
                    Start-Sleep -Milliseconds 100
                }
                $admin = "http://127.0.0.1:$adminPort/admin/v1"
                $support = @{ "Authorization" = "Bearer $credential"; "X-Staff-Id" = "e2e-support"; "X-Staff-Name" = "E2E%20Support"; "X-Staff-Role" = "support" }
                $gm = $support.Clone(); $gm["X-Staff-Id"] = "e2e-gm"; $gm["X-Staff-Role"] = "gm"
                $holder = @{ Second = $null; Account = $null; Report = $null; Closed = $null; Muted = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-chat" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 360 -OnMarker {
                    param($marker)
                    try {
                        if ($marker -like "chat-second:*") {
                            Write-Host "[run-e2e] starting the listener"
                            $holder.Second = Start-GodotClient @("--e2e-chat-listen", $marker.Substring(12), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-listener") -EngineArgs $engineArgs -Headless
                        }
                        elseif ($marker -like "chat-sync:*") {
                            $body = @{ text = "E2E chat check"; reason = "e2e: the chat run's signal" } | ConvertTo-Json
                            $null = Invoke-RestMethod -Method Post -Uri "$admin/commands/announce" -Headers $gm -ContentType "application/json" -Body $body
                            $holder.Account = @((Invoke-RestMethod -Uri "$admin/accounts?name=$($marker.Substring(10))" -Headers $support).items)[0].id
                            $reports = @((Invoke-RestMethod -Uri "$admin/chat-reports?status=open&account=$($holder.Account)" -Headers $support).items)
                            $holder.Report = $reports | Where-Object { $_.sender_account_id -eq $holder.Account } | Select-Object -First 1
                            if ($holder.Report) {
                                Write-Host "[run-e2e] report $($holder.Report.id): channel $($holder.Report.channel), sender $($holder.Report.sender_character_id), reporter $($holder.Report.reporter_character_id)"
                                $body = @{ report_id = $holder.Report.id; reason = "e2e: looked at, nothing more to do" } | ConvertTo-Json
                                $holder.Closed = Invoke-RestMethod -Method Post -Uri "$admin/commands/close_report" -Headers $support -ContentType "application/json" -Body $body
                                Write-Host "[run-e2e] closed the report: outcome $($holder.Closed.outcome), audit row $($holder.Closed.audit_id)"
                            }
                            $body = @{ account_id = $holder.Account; minutes = 5; reason = "e2e: the chat run" } | ConvertTo-Json
                            $holder.Muted = Invoke-RestMethod -Method Post -Uri "$admin/commands/mute" -Headers $support -ContentType "application/json" -Body $body
                            Write-Host "[run-e2e] muted the speaker for 5 minutes: outcome $($holder.Muted.outcome), audit row $($holder.Muted.audit_id)"
                        }
                    } catch { Write-Host "[run-e2e] the admin API call failed: $($_.Exception.Message)" }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the speaker never asked for the listener"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the listener failed (exit code $($second.Code))"; return 1 }
                if (-not $holder.Report) { Write-Host "[run-e2e] no open report of the speaker's line"; return 1 }
                if ($holder.Report.text -ne "e2esaid hi there" -or $holder.Report.channel -ne "map") { Write-Host "[run-e2e] the report holds the wrong line"; return 1 }
                if (-not $holder.Closed -or $holder.Closed.outcome -ne "done" -or -not $holder.Muted -or $holder.Muted.outcome -ne "done") { Write-Host "[run-e2e] closing the report or muting failed"; return 1 }
                $open = @((Invoke-RestMethod -Uri "$admin/chat-reports?status=open&account=$($holder.Account)" -Headers $support).items)
                if ($open.Count -ne 0) { Write-Host "[run-e2e] the report is still open"; return 1 }
                $rows = @((Invoke-RestMethod -Uri "$admin/audit?target=$($holder.Report.id)" -Headers $support).items) + @((Invoke-RestMethod -Uri "$admin/audit?target=$($holder.Account)" -Headers $support).items)
                $actions = @($rows | ForEach-Object { $_.action } | Sort-Object)
                if (($actions -join ",") -ne "close_report,mute") { Write-Host "[run-e2e] the audit rows are wrong: $($actions -join ', ')"; return 1 }
                if (@($rows | Where-Object { ($_.before | ConvertTo-Json -Compress) + ($_.after | ConvertTo-Json -Compress) -match "e2esaid" }).Count -gt 0) { Write-Host "[run-e2e] a line is in an audit row"; return 1 }
                Write-Host "[run-e2e] audit rows: $(@($rows | Sort-Object id | ForEach-Object { "$($_.id) $($_.action) by $($_.staff_id)" }) -join '; ')"
                if (Select-String -Path $server.Log -Pattern "e2esaid" -Quiet) { Write-Host "[run-e2e] A PLAYER'S LINE IS IN THE SERVER LOG"; return 1 }
                if (Select-String -Path $server.Log -Pattern ([regex]::Escape($credential)) -Quiet) { Write-Host "[run-e2e] THE CREDENTIAL IS IN THE SERVER LOG"; return 1 }
                Write-Host "[run-e2e] the server log holds no line a player wrote"
                return $result.Code
            }
            "guild" {
                # T-904: a database like account. The founder asks for the member by a marker naming its character; the member says map lines until the invite comes.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                try { $server = Start-GameServer } finally { $env:GAME_DB_CONNECTION = $null }
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-guild" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 300 -OnMarker {
                    param($marker)
                    if ($marker -like "guild-second:*") {
                        Write-Host "[run-e2e] starting the member"
                        # T-905: the member sells at the meadow's merchant (content/npcs/) for the coins it deposits.
                        $holder.Second = Start-GodotClient @("--e2e-guild-join", $marker.Substring(13), "--e2e-guild-ids", "npc.merchant", "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-member") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the founder never asked for the member"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the member failed (exit code $($second.Code))"; return 1 }
                $lines = @(Select-String -Path $server.Log -Pattern "\[guild\] guild \d+ (founded|disbanded)")
                Write-Host "[run-e2e] guild log lines: $(@($lines | ForEach-Object { ($_.Line -split '\[guild\] ')[1] }) -join '; ')"
                if ($lines.Count -ne 2) { Write-Host "[run-e2e] expected a founding and a disbanding on the server log, found $($lines.Count)"; return 1 }
                $moves = @(Select-String -Path $server.Log -Pattern "\[guild\] storage (deposit|withdraw) by .* landed")
                Write-Host "[run-e2e] guild storage moves on the server log: $($moves.Count)"
                if ($moves.Count -ne 6) { Write-Host "[run-e2e] expected three deposits and three withdrawals to land, found $($moves.Count)"; return 1 }
                if (Select-String -Path $server.Log -Pattern "e2esaid" -Quiet) { Write-Host "[run-e2e] A PLAYER'S LINE IS IN THE SERVER LOG"; return 1 }
                if (Select-String -Path $server.Log -Pattern "\[guild\].*(failed|could not)" -Quiet) { Write-Host "[run-e2e] the guild service logged a failure"; return 1 }
                return $result.Code
            }
            "storage" {
                # T-818: a database like account; one client, one account, two of its characters. The storage NPC is the meadow's merchant (content/npcs/, content/dialogue/).
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                try { $server = Start-GameServer } finally { $env:GAME_DB_CONNECTION = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-storage" @("--e2e-storage-ids", "npc.merchant")) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 180
                $moves = @(Select-String -Path $server.Log -Pattern "\[storage\] (deposit|withdraw) by .* landed")
                Write-Host "[run-e2e] storage moves on the server log: $($moves.Count)"
                if ($result.Code -eq 0 -and $moves.Count -ne 4) { Write-Host "[run-e2e] expected two deposits and two withdrawals to land, found $($moves.Count)"; return 1 }
                if (Select-String -Path $server.Log -Pattern "\[storage\].*(could not|not made|not undone)" -Quiet) { Write-Host "[run-e2e] the storage service logged a failure"; return 1 }
                return $result.Code
            }
            "party" {
                # T-902: two dev-login clients, no database. The expected EXP comes from content/: the Gel Slime's base and job EXP through formulas.yaml party_exp for a party of two,
                # split evenly with the odd point to the leader (listed first). The script knows the formula's shape, so a changed party_exp stops it here instead of passing wrongly.
                $slime = Get-Content (Join-Path $root "content/monsters/gel_slime.yaml") -Raw
                $baseExp = [long]([regex]::Match($slime, '(?m)^base_exp:\s*(\d+)').Groups[1].Value)
                $jobExp = [long]([regex]::Match($slime, '(?m)^job_exp:\s*(\d+)').Groups[1].Value)
                $formula = ([regex]::Match((Get-Content (Join-Path $root "content/formulas.yaml") -Raw), '(?m)^party_exp:\s*(.+)$').Groups[1].Value).Trim()
                if ($formula -ne "floor(exp * (100 + (share_count - 1) * 10) / 100)") { Write-Host "[run-e2e] party_exp changed ($formula): teach the party run its new shape"; return 1 }
                $basePool = [long][math]::Floor($baseExp * (100 + (2 - 1) * 10) / 100)
                $jobPool = [long][math]::Floor($jobExp * (100 + (2 - 1) * 10) / 100)
                $leader = @(([long][math]::Ceiling($basePool / 2)), ([long][math]::Ceiling($jobPool / 2)))
                $ally = @(($basePool - $leader[0]), ($jobPool - $leader[1]))
                Write-Host "[run-e2e] party: a Gel Slime ($baseExp base, $jobExp job) for two: $basePool and $jobPool, leader $($leader -join '/'), ally $($ally -join '/')"
                $server = Start-GameServer
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-party", "e2e-ally", "$($leader[0])", "$($leader[1])", "--e2e-monster", "monster.gel_slime") @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 360 -OnMarker {
                    param($marker)
                    if ($marker -like "party-second:*") {
                        Write-Host "[run-e2e] starting the ally"
                        $holder.Second = Start-GodotClient @("--e2e-party-join", $marker.Substring(13), "$($ally[0])", "$($ally[1])", "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-ally") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the leader never asked for the ally"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the ally failed (exit code $($second.Code))"; return 1 }
                if (Select-String -Path $server.Log -Pattern "e2esaid" -Quiet) { Write-Host "[run-e2e] A PLAYER'S LINE IS IN THE SERVER LOG"; return 1 }
                return $result.Code
            }
            "duo" {
                # T-1019: two dev-login clients, no database (the server keeps cards and bonds in memory), the duo content copy. The asker asks for the partner by a marker
                # naming its character; windowed with -Screenshot, pictures of the card, the discover list and the bond.
                $server = Start-GameServer -Duo
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-duo", "e2e-duomate") @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 480 -OnMarker {
                    param($marker)
                    if ($marker -like "duo-second:*") {
                        Write-Host "[run-e2e] starting the partner"
                        $holder.Second = Start-GodotClient @("--e2e-duo-join", $marker.Substring(11), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-duomate") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the asker never asked for the partner"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the partner failed (exit code $($second.Code))"; return 1 }
                $lines = @(Select-String -Path $server.Log -Pattern "\[duo\] bond \d+ (made|broken)")
                Write-Host "[run-e2e] duo log lines: $(@($lines | ForEach-Object { ($_.Line -split '\[duo\] ')[1] }) -join '; ')"
                if ($result.Code -eq 0 -and $lines.Count -ne 2) { Write-Host "[run-e2e] expected one bond made and one broken on the server log, found $($lines.Count)"; return 1 }
                if (Select-String -Path $server.Log -Pattern "\[duo\].*(failed|could not|not stored)" -Quiet) { Write-Host "[run-e2e] the duo service logged a failure"; return 1 }
                if (Select-String -Path $server.Log -Pattern "e2e-duomate" -SimpleMatch | Where-Object { $_.Line -match '\[duo\]' }) { Write-Host "[run-e2e] A NAME IS IN A DUO LOG LINE"; return 1 }
                return $result.Code
            }
            "dungeon" {
                # T-1020: two dev-login clients, no database, the dungeon content copy. The door and the dungeon are read from the content: the warp on the map the
                # After-Hours Floor's exit names that leads into it. The leader asks for the ally by a marker naming its character.
                $server = Start-GameServer -Dungeon
                $content = Get-DungeonContent
                $exitMap = [regex]::Match((Get-Content (Join-Path $content "maps/after_hours_floor.yaml") -Raw), '(?ms)^exit:\s*\r?\n\s+map_id:\s*map\.(\S+)').Groups[1].Value
                $door = @((Get-Content (Join-Path $content "maps/$exitMap.grid.json") -Raw | ConvertFrom-Json).warps | Where-Object { $_.target_map_id -eq "map.after_hours_floor" })[0]
                if (-not $door) { Write-Host "[run-e2e] no warp on $exitMap leads into the After-Hours Floor"; return 1 }
                $target = @("$($door.cell.x)", "$($door.cell.y)", "map.after_hours_floor")
                Write-Host "[run-e2e] dungeon: the door is $exitMap $($door.cell.x),$($door.cell.y); cleared by $script:dungeonBoss"
                $holder = @{ Second = $null }
                $run = Start-GodotClient ((Get-RunClientArgs (@("--e2e-dungeon", "e2e-ally") + $target) @()) + @("--e2e-monster", $script:dungeonBoss)) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 420 -OnMarker {
                    param($marker)
                    if ($marker -like "dungeon-second:*") {
                        Write-Host "[run-e2e] starting the ally"
                        $holder.Second = Start-GodotClient (@("--e2e-dungeon-join", $marker.Substring(15)) + $target + @("--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-ally")) -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the leader never asked for the ally"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the ally failed (exit code $($second.Code))"; return 1 }
                $lines = @(Select-String -Path $server.Log -Pattern "private instance \d+ (opened|closed)")
                Write-Host "[run-e2e] dungeon log lines: $(@($lines | ForEach-Object { ($_.Line -split '\] ', 2)[1] }) -join '; ')"
                if ($result.Code -eq 0 -and -not ($lines | Where-Object { $_.Line -match 'closed \(cleared\)' })) { Write-Host "[run-e2e] the server log has no instance closed as cleared"; return 1 }
                if ($result.Code -eq 0 -and @($lines | Where-Object { $_.Line -match 'opened' }).Count -ne 1) { Write-Host "[run-e2e] expected one instance opened for the party"; return 1 }
                return $result.Code
            }
            "queue" {
                # T-1021: two dev-login clients, no database, the queue content copy. The first queues from the panel and asks for the second by a marker once it waits.
                $server = Start-GameServer -Queue
                $null = Get-QueueContent
                $dungeon = "map.after_hours_floor"
                Write-Host "[run-e2e] queue: $dungeon, cleared by $script:dungeonBoss; the clear pays $script:queuePay, with the short-role bonus $script:queueBonusPay"
                $holder = @{ Second = $null }
                $run = Start-GodotClient ((Get-RunClientArgs @("--e2e-queue", "e2e-ally", $dungeon, "$script:queueBonusPay") @()) + @("--e2e-monster", $script:dungeonBoss)) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 420 -OnMarker {
                    param($marker)
                    if ($marker -like "queue-second:*") {
                        Write-Host "[run-e2e] starting the second to queue"
                        $holder.Second = Start-GodotClient @("--e2e-queue-join", $marker.Substring(13), $dungeon, "$script:queuePay", "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-ally") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the first never asked for the second"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the second failed (exit code $($second.Code))"; return 1 }
                $lines = @(Select-String -Path $server.Log -Pattern "\[queue\] ")
                Write-Host "[run-e2e] queue log lines: $(@($lines | ForEach-Object { ($_.Line -split '\[queue\] ')[1] }) -join '; ')"
                if ($result.Code -eq 0 -and -not ($lines | Where-Object { $_.Line -match 'a group of 2 enters .*; 1 with the short-role bonus' })) { Write-Host "[run-e2e] the server log has no group of two entering with one bonus"; return 1 }
                if (Select-String -Path $server.Log -Pattern "\[queue\].*(failed|could not)" -Quiet) { Write-Host "[run-e2e] the queue service logged a failure"; return 1 }
                if ($lines | Where-Object { $_.Line -match 'e2e' }) { Write-Host "[run-e2e] A NAME IS IN A QUEUE LOG LINE"; return 1 }
                return $result.Code
            }
            "overtime" {
                # T-1023: one dev-login client, no database, the overtime content copy; a server for each of the two runs, so the second starts with nothing of the first.
                $null = Get-OvertimeContent
                Write-Host "[run-e2e] overtime: the status is $script:overtimeStatus; $script:overtimeDeadly near $script:overtimeGoal kills"
                $hunted = @(); if (-not $Monster) { $hunted += @("--e2e-monster", "monster.gel_slime") }
                $server = Start-GameServer -Overtime
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-overtime", $script:overtimeStatus) $hunted) -EngineArgs $engineArgs
                $first = (Wait-GodotClient $run 420).Code
                if ($first -ne 0) { return $first }
                Stop-GameServer $server
                $server = Start-GameServer -Overtime
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-overtime-death", $script:overtimeDeadly, "--e2e-overtime-goal", $script:overtimeGoal) $hunted) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 420).Code
            }
            "vending" {
                # T-1024: three dev-login clients one after the other, no database, the vending content copy, one server: the stall stands on it between them.
                $null = Get-VendingContent
                Write-Host "[run-e2e] vending: $script:vendingSkill on $script:vendingJob; the shop is $VendingNpc"
                $hunted = @(); if (-not $Monster) { $hunted += @("--e2e-monster", "monster.gel_slime") }
                $server = Start-GameServer -Vending
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-vending", $script:vendingSkill, "--e2e-vending-job", $script:vendingJob, "--e2e-vending-npc", $VendingNpc) $hunted) -EngineArgs $engineArgs
                $first = (Wait-GodotClient $run 600).Code
                if ($first -ne 0) { Write-Host "[run-e2e] the seller failed to open its stall (exit code $first)"; return $first }
                if (-not (Select-String -Path $server.Log -Pattern "stays in the world as its stall: logout" -Quiet)) { Write-Host "[run-e2e] the server did not keep the stall at the logout"; return 1 }
                $buyerArgs = @("--e2e-vending-buy", $VendingNpc, "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-buyer")
                if ($Screenshot) { $buyerArgs += @("--screenshot", $Screenshot) }
                $run = Start-GodotClient ($buyerArgs + $ClientArgs) -EngineArgs $engineArgs
                $second = (Wait-GodotClient $run 300).Code
                if ($second -ne 0) { Write-Host "[run-e2e] the buyer failed (exit code $second)"; return $second }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-vending-return", $script:vendingSkill) @()) -EngineArgs $engineArgs
                $third = (Wait-GodotClient $run 300).Code
                $lines = @(Select-String -Path $server.Log -Pattern "\[stall\] \{")
                Write-Host "[run-e2e] stall log lines: $(@($lines | ForEach-Object { ($_.Line -split '\[stall\] ')[1] }) -join '; ')"
                if ($third -eq 0 -and $lines.Count -ne 1) { Write-Host "[run-e2e] expected one sale on the server log, found $($lines.Count)"; return 1 }
                if ($lines | Where-Object { $_.Line -match 'e2e' }) { Write-Host "[run-e2e] A NAME IS IN A STALL LOG LINE"; return 1 }
                if (-not (Select-String -Path $server.Log -Pattern "is back at the stall of" -Quiet)) { Write-Host "[run-e2e] the seller's second login did not return to its stall"; return 1 }
                return $third
            }
            "channels" {
                # T-1025: three dev-login clients, no database, the channels content copy, one server. The leader asks for the mate and then for the third by markers.
                $null = Get-ChannelsContent
                Write-Host "[run-e2e] channels: $script:channelsMap holds 2 a channel, 3 channels at most"
                $server = Start-GameServer -Channels
                $holder = @{ Second = $null; Third = $null }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-channels", "e2e-mate", "--e2e-channels-third", "e2e-third") @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 600 -OnMarker {
                    param($marker)
                    if ($marker -like "channels-second:*") {
                        Write-Host "[run-e2e] starting the mate"
                        $holder.Second = Start-GodotClient @("--e2e-channels-join", $marker.Substring(16), "--e2e-channels-role", "mate", "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-mate") -EngineArgs $engineArgs -Headless
                    }
                    elseif ($marker -like "channels-third:*") {
                        Write-Host "[run-e2e] starting the third"
                        $holder.Third = Start-GodotClient @("--e2e-channels-join", $marker.Substring(15), "--e2e-channels-role", "third", "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-third") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second -or -not $holder.Third) { Write-Host "[run-e2e] the leader never asked for the mate and the third"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the mate failed (exit code $($second.Code))"; return 1 }
                $third = Wait-GodotClient $holder.Third 120
                if ($third.Code -ne 0) { Write-Host "[run-e2e] the third failed (exit code $($third.Code))"; return 1 }
                $opened = @(Select-String -Path $server.Log -Pattern "\] channel \d+ opened")
                Write-Host "[run-e2e] channel log lines: $(@($opened | ForEach-Object { $_.Line.Trim() }) -join '; ')"
                if ($result.Code -eq 0 -and -not ($opened | Where-Object { $_.Line -match [regex]::Escape("[$script:channelsMap] channel 2 opened") })) { Write-Host "[run-e2e] the server never opened channel 2 of $script:channelsMap"; return 1 }
                if (Select-String -Path $server.Log -Pattern "e2esaid" -Quiet) { Write-Host "[run-e2e] A PLAYER'S LINE IS IN THE SERVER LOG"; return 1 }
                return $result.Code
            }
            "war" {
                # T-1026: four dev-login clients, no database, the war content copy, one server. The two guilds are the server's for this run (--war-dev-guilds:
                # the first name of each leads it), and its calendar starts fifteen seconds before the war's schedule (the sample's: Saturday 8 PM in Manila),
                # so the sign-up opens while the clients log in. The leader asks for the three others by a marker.
                $null = Get-WarContent
                Write-Host "[run-e2e] war: $script:warId on $script:warMap, two a side"
                $server = Start-GameServer -War -Extra @("--war-dev-guilds", "Owls=e2e,e2e-mate;Shift=e2e-foe,e2e-foe2", "--calendar-now", "2026-12-26T11:59:45Z")
                $others = New-Object System.Collections.ArrayList
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-war", "e2e-foe") @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 600 -OnMarker {
                    param($marker)
                    if ($marker -like "war-others:*") {
                        Write-Host "[run-e2e] starting the mate, the foe and the foe's mate"
                        foreach ($other in @(@("mate", "e2e-mate"), @("foe", "e2e-foe"), @("foe-mate", "e2e-foe2"))) {
                            $null = $others.Add(@{ Role = $other[0]; Run = (Start-GodotClient @("--e2e-war-join", $other[0], "--server", "ws://127.0.0.1:$Port/ws", "--name", $other[1]) -EngineArgs $engineArgs -Headless) })
                        }
                    }
                }
                if ($others.Count -ne 3) { Write-Host "[run-e2e] the leader never asked for the others"; return 1 }
                foreach ($other in $others) {
                    $ended = Wait-GodotClient $other.Run 180
                    if ($ended.Code -ne 0) { Write-Host "[run-e2e] the $($other.Role) failed (exit code $($ended.Code))"; return 1 }
                }
                $lines = @(Select-String -Path $server.Log -Pattern "\[war\]")
                Write-Host "[run-e2e] war log lines:"
                $lines | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
                if ($result.Code -ne 0) { return $result.Code }
                if (@($lines | Where-Object { $_.Line -match 'match \d+ ended, guild \d+ won' }).Count -ne 1) { Write-Host "[run-e2e] the server did not log one match with a winner"; return 1 }
                if (@($lines | Where-Object { $_.Line -match 'reward: match \d+ character' }).Count -ne 4) { Write-Host "[run-e2e] the server did not log one reward for each of the four fighters"; return 1 }
                if ($lines | Where-Object { $_.Line -match 'e2e|Owls|Shift' }) { Write-Host "[run-e2e] A NAME IS IN A WAR LOG LINE"; return 1 }
                return 0
            }
            "trial" {
                # T-1021: two dev-login clients, no database (the server keeps bonds in memory), the trial content copy. The door, the trial and where its monster
                # stands are read from the content.
                $server = Start-GameServer -Trial
                $null = Get-TrialContent
                $exitName = $script:trialExitMap -replace '^map\.', ''
                $door = @((Get-Content (Join-Path (Get-TrialContent) "maps/$exitName.grid.json") -Raw | ConvertFrom-Json).warps | Where-Object { $_.target_map_id -eq $script:trialMap })[0]
                $spawn = @((Get-Content $script:trialGrid -Raw | ConvertFrom-Json).spawns | Where-Object { $_.monster_id -eq $script:trialBoss })[0]
                if (-not $door -or -not $spawn) { Write-Host "[run-e2e] no warp on $exitName leads into $script:trialMap, or it does not place $script:trialBoss"; return 1 }
                $target = @("$($door.cell.x)", "$($door.cell.y)", $script:trialMap, "$script:trialPay")
                $goal = @("--e2e-goal", "$($spawn.area.x + $spawn.area.w)", "$($spawn.area.y)")
                Write-Host "[run-e2e] trial: the door is $exitName $($door.cell.x),$($door.cell.y); cleared by $script:trialBoss near $($goal[1]),$($goal[2]); pays $script:trialPay"
                $holder = @{ Second = $null }
                $run = Start-GodotClient ((Get-RunClientArgs (@("--e2e-trial", "e2e-duomate") + $target) @()) + @("--e2e-monster", $script:trialBoss) + $goal) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 420 -OnMarker {
                    param($marker)
                    if ($marker -like "trial-second:*") {
                        Write-Host "[run-e2e] starting the partner"
                        $holder.Second = Start-GodotClient (@("--e2e-trial-join", $marker.Substring(13)) + $target + @("--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-duomate")) -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the asker never asked for the partner"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the partner failed (exit code $($second.Code))"; return 1 }
                $lines = @(Select-String -Path $server.Log -Pattern "private instance \d+ (opened|closed)")
                Write-Host "[run-e2e] trial log lines: $(@($lines | ForEach-Object { ($_.Line -split '\] ', 2)[1] }) -join '; ')"
                if ($result.Code -eq 0 -and -not ($lines | Where-Object { $_.Line -match 'closed \(cleared\)' })) { Write-Host "[run-e2e] the server log has no instance closed as cleared"; return 1 }
                if ($result.Code -eq 0 -and @($lines | Where-Object { $_.Line -match 'opened' }).Count -ne 1) { Write-Host "[run-e2e] expected one instance opened for the duo"; return 1 }
                return $result.Code
            }
            "minimap" {
                # T-812: two dev-login clients, no database. The walker sees its mark move on the corner map as it walks, invites the ally and sees it as a party mark; windowed with
                # -Screenshot, a picture of the corner map and of the full map.
                $server = Start-GameServer
                $holder = @{ Second = $null }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-minimap", "e2e-mapally") @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 240 -OnMarker {
                    param($marker)
                    if ($marker -like "minimap-second:*") {
                        Write-Host "[run-e2e] starting the ally"
                        $holder.Second = Start-GodotClient @("--e2e-minimap-join", $marker.Substring(15), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-mapally") -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the walker never asked for the ally"; return 1 }
                $second = Wait-GodotClient $holder.Second 120
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the ally failed (exit code $($second.Code))"; return 1 }
                return $result.Code
            }
            "party_battle" {
                # T-817: two dev-login clients, no database, the battle content copy. The leader asks for the ally by a marker naming its character; both fight on the server's own.
                $server = Start-GameServer -Battle
                $holder = @{ Second = $null }
                $extra = @(); if (-not $Monster) { $extra += @("--e2e-monster", "monster.gel_slime") }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-party-battle", "e2e-fighter") $extra) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 420 -OnMarker {
                    param($marker)
                    if ($marker -like "partybattle-second:*") {
                        Write-Host "[run-e2e] starting the ally"
                        $holder.Second = Start-GodotClient (@("--e2e-party-battle-join", $marker.Substring(19), "--server", "ws://127.0.0.1:$Port/ws", "--name", "e2e-fighter") + $extra) -EngineArgs $engineArgs -Headless
                    }
                }
                if (-not $holder.Second) { Write-Host "[run-e2e] the leader never asked for the ally"; return 1 }
                $second = Wait-GodotClient $holder.Second 360
                if ($second.Code -ne 0) { Write-Host "[run-e2e] the ally failed (exit code $($second.Code))"; return 1 }
                return $result.Code
            }
            "trade" {
                # T-903: a database like account; two servers one after the other, as saving does. The first stops itself (a clean stop: every character is saved) once the trade is
                # long done; the clients sign in again by themselves on the second, which must have the swap. The trader asks for the partner by a marker naming its character.
                $env:GAME_DB_CONNECTION = Get-E2EConnection
                $holder = @{ Servers = @(); Second = $null }
                try {
                    $holder.Servers += Start-GameServer -Extra @("--duration", "150")
                    $ids = @("--e2e-trade-ids", "item.healing_draught", "item.realign_tonic", "npc.merchant")   # a start stack, a start single, the meadow's merchant (content/balance.yaml, npcs/)
                    $run = Start-GodotClient (Get-RunClientArgs @("--e2e-trade") (@("--set", "shutdown_retry_seconds=3") + $ids)) -EngineArgs $engineArgs
                    $result = Wait-GodotClient $run 480 -OnMarker {
                        param($marker)
                        if ($marker -like "trade-second:*") {
                            Write-Host "[run-e2e] starting the partner"
                            $holder.Second = Start-GodotClient (@("--e2e-trade-join", $marker.Substring(13), "--server", "ws://127.0.0.1:$Port/ws", "--set", "shutdown_retry_seconds=3") + $ids) -EngineArgs $engineArgs -Headless
                        }
                    } -OnTick {
                        if ($holder.Servers.Count -eq 1 -and $holder.Servers[0].Process.HasExited) {
                            Select-String -Path $holder.Servers[0].Log -Pattern "Every character is saved|NOT SAVED|\[trade\]" | ForEach-Object { Write-Host "[run-e2e] first server: $($_.Line)" }
                            Write-Host "[run-e2e] the first server has stopped (exit code $($holder.Servers[0].Process.ExitCode)); starting a second one"
                            $holder.Servers += Start-GameServer
                        }
                    }
                    if (-not $holder.Second) { Write-Host "[run-e2e] the trader never asked for the partner"; return 1 }
                    $second = Wait-GodotClient $holder.Second 240
                    if ($second.Code -ne 0) { Write-Host "[run-e2e] the partner failed (exit code $($second.Code))"; return 1 }
                    if ($holder.Servers.Count -ne 2) { Write-Host "[run-e2e] expected two servers, had $($holder.Servers.Count)"; return 1 }
                    if ($holder.Servers[0].Process.ExitCode -ne 0) { Write-Host "[run-e2e] the first server did not stop cleanly"; return 1 }
                    $lines = @(Select-String -Path $holder.Servers[0].Log -Pattern "\[trade\] \{")
                    if ($lines.Count -ne 1) { Write-Host "[run-e2e] expected one trade log line on the first server, found $($lines.Count)"; return 1 }
                    if (@(Select-String -Path $holder.Servers[1].Log -Pattern "\[trade\] \{").Count -ne 0) { Write-Host "[run-e2e] the walked-away trade wrote a trade line"; return 1 }
                    if ($lines[0].Line -match "e2e-trade-|Ta[a-z]{10}|Tb[a-z]{10}") { Write-Host "[run-e2e] A NAME IS IN THE TRADE LOG LINE"; return 1 }
                    Write-Host "[run-e2e] trade log line: $(($lines[0].Line -split '\[trade\] ')[1])"
                    return $result.Code
                }
                finally {
                    $env:GAME_DB_CONNECTION = $null
                    foreach ($one in $holder.Servers) { if (Test-Path $one.Log) { Stop-GameServer $one } }
                }
            }
            "reload" {
                # T-801: the server watches its own content copy; on the client's marker the script renames a monster (a display name, so the bundle hash changes).
                $server = Start-GameServer -Reload
                $holder = @{ Edited = $null }
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-reload" @()) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 180 -OnMarker {
                    param($marker)
                    if ($marker -eq "reload-edit") {
                        $file = Get-ChildItem (Join-Path (Get-ReloadContent) "monsters") -Filter *.yaml | Sort-Object Name | Select-Object -First 1
                        $text = [IO.File]::ReadAllText($file.FullName)
                        $name = [regex]::Match($text, '(?m)^name:\s*(.+?)\s*$').Groups[1].Value
                        [IO.File]::WriteAllText($file.FullName, ($text -replace '(?m)^name:.*$', "name: $name Reloaded"))
                        $holder.Edited = "$($file.Name): '$name' to '$name Reloaded'"
                        Write-Host "[run-e2e] renamed a monster in the watched copy: $($holder.Edited)"
                    }
                }
                if (-not $holder.Edited) { Write-Host "[run-e2e] the client never asked for the edit"; return 1 }
                $swapped = @(Select-String -Path $server.Log -Pattern "\[reload\] \[\S+\] content 1 swapped in")
                $swapped | ForEach-Object { Write-Host "[run-e2e] server: $(($_.Line -split 'INFO  ')[1])" }
                $told = Select-String -Path $server.Log -Pattern "\[reload\] told 1 session" -Quiet
                $hash = [regex]::Match((Get-Content $server.Log -Raw), "content 1 validated .* content hash ([0-9a-f]{64})").Groups[1].Value
                $seen = [regex]::Match($result.Text, "content_changed, new hash ([0-9a-f]{64})").Groups[1].Value
                Write-Host "[run-e2e] server's new hash $hash; the client was told $seen"
                if ($swapped.Count -lt 1 -or -not $told -or -not $hash -or $hash -ne $seen) { Write-Host "[run-e2e] the server did not swap, tell or hash as expected"; return 1 }
                if (Select-String -Path $server.Log -Pattern "\[reload\] (REFUSED|NEEDS A RESTART)" -Quiet) { Write-Host "[run-e2e] the server refused the reload"; return 1 }
                return $result.Code
            }
            "hill" {
                # Weak monsters, so nothing on the way to the hill gets in the way (T-220).
                $server = Start-GameServer -Easy
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-hill" @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "warp" {
                $server = Start-GameServer -Easy
                $run = Start-GodotClient (Get-RunClientArgs "--e2e-warp" @("--e2e-warp-far")) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 300).Code
            }
            "office" {
                # Real content: the lift is the warp nearest to where a new character starts, and the way to it and the floor itself have nothing to fight.
                $server = Start-GameServer
                $officeArgs = @("--e2e-office", $OfficeNpcs)
                if ($OfficeChoice) { $officeArgs += @("--e2e-office-choice", "`"$OfficeChoice`"") }
                $run = Start-GodotClient (Get-RunClientArgs $officeArgs @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 300).Code
            }
            "gear" {
                # T-1041. Real content with other start items; the pieces are an argument.
                $server = Start-GameServer -Gear
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-gear", $GearItems) @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 180).Code
            }
            "tour" {
                # T-1034. Weak monsters, so the walk through the fields does not end at the respawn cell.
                if (-not $TourStops) { throw "-Run tour needs -TourStops, for example 'start@12,12;warp;arrival@2,7'" }
                $server = Start-GameServer -Easy:(-not $TourStart) -Tour:([bool]$TourStart)
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-tour", $TourStops) @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 900).Code
            }
            "resume_failed" {
                # The server forgets a dropped character after 2 s; the client's first retry comes after 5 s.
                $server = Start-GameServer -Extra @("--net-grace-period-ms", "2000")
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-bye", "resume_failed") @("--set", "backoff_initial_seconds=5", "--set", "backoff_cap_seconds=6", "--set", "backoff_jitter=0")) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 120).Code
            }
            "replaced" {
                $server = Start-GameServer
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-bye", "replaced") @()) -EngineArgs $engineArgs
                return (Wait-GodotClient $run 120).Code
            }
            "grace_expiry" {
                # pings every second keep "last heard" fresh, so the deadline (5 s grace + 1 s margin) is 5 s or more after the kill.
                $server = Start-GameServer
                $holder = @{ Server = $server }
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-bye", "grace_expiry") @("--set", "grace_seconds=5", "--set", "grace_margin_seconds=1", "--set", "ping_interval_seconds=1",
                        "--set", "backoff_initial_seconds=0.5", "--set", "backoff_cap_seconds=1", "--set", "connect_timeout_seconds=2")) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 120 -OnMarker {
                    param($marker)
                    if ($marker -eq "kill-server") { Write-Host "[run-e2e] killing the server"; Stop-GameServer $holder.Server; $holder.Server = $null }
                }
                $server = $holder.Server
                return $result.Code
            }
            "shutdown" {
                # The first server stops itself after 20 s (bye shutdown); the script starts a second one on the same port for the client's retry.
                $holder = @{ Server = (Start-GameServer -Extra @("--duration", "20")); Second = $null }
                $server = $holder.Server
                $run = Start-GodotClient (Get-RunClientArgs @("--e2e-bye", "shutdown") @("--set", "shutdown_retry_seconds=3")) -EngineArgs $engineArgs
                $result = Wait-GodotClient $run 150 -OnTick {
                    if (-not $holder.Second -and $holder.Server.Process.HasExited) {
                        Write-Host "[run-e2e] the first server has stopped (exit code $($holder.Server.Process.ExitCode)); starting a second one"
                        $holder.Second = Start-GameServer
                    }
                }
                $server = $holder.Second
                Stop-GameServer $holder.Server
                if (-not $holder.Second) { Write-Host "[run-e2e] the server never stopped by itself"; return 1 }
                if ($holder.Server.Process.ExitCode -ne 0) { Write-Host "[run-e2e] the first server did not stop cleanly"; return 1 }
                return $result.Code
            }
        }
    }
    finally {
        Stop-GameServer $server
    }
}

# The desktop release export through Invoke-GodotStep. Before each attempt every file of the last export goes (a stale build must never pass for this
# one, ADR-002 row 163); the output is complete when every expected file exists, was written by this attempt and has stopped growing. An attempt that
# times out, or hangs for $ExportExitSeconds after writing every file, is stopped and retried (the build it wrote is not trusted).
function Invoke-ReleaseExport([string] $Preset, [string] $Exe, [string[]] $Expected) {
    $release = @{ Folder = (Split-Path -Parent $Exe); Stem = [IO.Path]::GetFileNameWithoutExtension($Exe); Name = [IO.Path]::GetFileName($Exe); Since = [datetime]::UtcNow }
    $before = {
        $old = { @(Get-ChildItem $release.Folder -File | Where-Object { $_.Name -eq $release.Name -or $_.Name -like "$($release.Stem).*" }) }
        # A client stopped a moment ago may still hold the exe for a second or two, so the delete is retried for up to 10 s.
        for ($try = 0; $try -lt 20 -and (& $old).Count -gt 0; $try++) {
            & $old | Remove-Item -Force -ErrorAction SilentlyContinue
            if ((& $old).Count -gt 0) { Start-Sleep -Milliseconds 500 }
        }
        if ((& $old).Count -gt 0) { throw "could not delete the old export: $((& $old | ForEach-Object Name) -join ', ')" }
        $release.Since = [datetime]::UtcNow.AddSeconds(-1)
    }
    $written = {
        $sizes = foreach ($file in $Expected) {
            $item = Get-Item $file -ErrorAction SilentlyContinue
            if (-not $item -or $item.LastWriteTimeUtc -lt $release.Since) { return $null }
            $item.Length
        }
        return ($sizes -join ",")
    }
    return Invoke-GodotStep -Godot $godot -Step "release export" -Arguments @("--headless", "--path", "`"$client`"", "--export-release", "`"$Preset`"", "`"$Exe`"") `
        -TimeoutSeconds $ExportTimeoutSeconds -ExitSeconds $ExportExitSeconds -Attempts $ExportAttempts -BeforeAttempt $before -Output $written -KeepLogs $KeepLogs
}

# A desktop release export must refuse ws:// (a release template: OS.IsDebugBuild() is false) and must not refuse wss://.
function Invoke-Release {
    Write-Host "== release =="
    $linux = ($PSVersionTable.PSVersion.Major -ge 6) -and $IsLinux
    $preset = if ($linux) { "Linux (release check)" } else { "Windows Desktop (release check)" }
    $output = if ($linux) { "exports/linux/game-client.x86_64" } else { "exports/windows/game-client.exe" }
    $exe = Join-Path $client $output
    $console = if ($linux) { $exe } else { [IO.Path]::ChangeExtension($exe, ".console.exe") }
    $folder = Split-Path -Parent $exe
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    # A stale build from an earlier run must never pass for this one (ADR-002 row 163): Invoke-ReleaseExport deletes every file of the last export first.
    $expected = @($exe, $console) + $(if ($linux) { @() } else { @([IO.Path]::ChangeExtension($exe, ".pck")) }) | Select-Object -Unique
    try { $export = Invoke-ReleaseExport -Preset $preset -Exe $exe -Expected $expected }
    catch { Write-Host "[run-e2e] the release export did not run: $($_.Exception.Message)"; return 1 }
    if (-not $export.Ok) {
        $export.Output | Where-Object { $_ -match "ERROR|error" } | Select-Object -Last 20 | ForEach-Object { Write-Host $_ }
        Write-Host "[run-e2e] the release export failed: $($export.Outcome)"
        return 1
    }
    Write-Host ("[run-e2e] release export: exit code 0 after {0:0} s (attempt {1})" -f $export.Seconds, $export.Attempts)
    Write-Host "[run-e2e] exported $preset to $output"

    # 1. ws:// is refused, and --set cannot turn it back on.
    $refuse = Start-GodotClient @("--exit-on-refusal", "--server", "ws://127.0.0.1:$Port/ws", "--set", "allow_cleartext=true") -Binary $console
    $a = Wait-GodotClient $refuse 60
    $refused = ($a.Code -eq 0) -and ($a.Text -match "release build") -and ($a.Text -match "CleartextRefused") -and ($a.Text -match "refusal screen for the server address")
    Write-Host "[run-e2e] release build, ws://: $(if ($refused) { 'refused, as it must (exit code 0, refusal screen shown)' } else { 'NOT REFUSED' })"

    # 2. wss:// is not refused: the client gets past the check and starts (it has nowhere to connect, so it is stopped after a few seconds).
    $secure = Start-GodotClient @("--autologin", "--server", "wss://127.0.0.1:9/ws") -Binary $console
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $seen = $false
    $b = Wait-GodotClient $secure 8 -OnTick { }
    if ($b.Text -match "release build, cleartext refused; renderer") { $seen = $true }
    Write-Host "[run-e2e] release build, wss://: $(if ($seen -and $b.Text -notmatch 'address refused') { 'passes the address check, as it must' } else { 'WRONGLY REFUSED' })"
    return $(if ($refused -and $seen) { 0 } else { 1 })
}

$runs = switch ($Run) {
    "bye" { @("resume_failed", "replaced", "shutdown", "grace_expiry") }
    "all" { @("play", "warp", "hill", "ui", "items", "statuses", "skills", "jobs", "office", "stats", "dialogue", "quests", "autopilot", "battle", "account", "worlds", "saving", "appearance", "wardrobe", "kick", "moderation", "textured", "chat", "party", "party_battle", "minimap", "duo", "dungeon", "queue", "trial", "overtime", "vending", "channels", "war", "trade", "guild", "storage", "reload", "resume_failed", "replaced", "shutdown", "grace_expiry", "release") }
    default { @($Run) }
}
# The account, saving and appearance runs need a database. Named alone they fail without one; in `all` they are skipped, and the last line says so: skipped is not passed.
$skipped = @()
$databaseRuns = @("account", "worlds", "saving", "appearance", "wardrobe", "kick", "moderation", "chat", "trade", "guild", "storage")
if (@($runs | Where-Object { $databaseRuns -contains $_ }).Count -gt 0 -and -not $env:GAME_TEST_DB_CONNECTION) {
    if ($Run -ne "all") { throw "The $Run run needs a PostgreSQL server: set `$env:GAME_TEST_DB_CONNECTION." }
    $skipped = $databaseRuns
    $runs = @($runs | Where-Object { $databaseRuns -notcontains $_ })
    Write-Host "== $($databaseRuns -join ', ') == SKIPPED: no database (`$env:GAME_TEST_DB_CONNECTION is not set)"
}
$failed = @()
try {
    foreach ($name in $runs) {
        $codes = @{}
        for ($i = 1; $i -le $Repeat; $i++) {
            $code = if ($name -eq "release") { Invoke-Release } else { Invoke-Scenario $name }
            Write-Host "[run-e2e] $name exit code: $code$(if ($Repeat -gt 1) { " (run $i of $Repeat)" })"
            $codes["$code"] = 1 + [int]$codes["$code"]
            if ($code -ne 0 -and $failed -notcontains $name) { $failed += $name }
        }
        if ($Repeat -gt 1) { Write-Host "[run-e2e] $name exit codes: $(($codes.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name) x$($_.Value)" }) -join ', ')" }
    }
}
finally {
    foreach ($process in $script:started) {
        if (-not $process.HasExited) {
            Write-Host "[run-e2e] stopping a leftover process: $($process.ProcessName) (pid $($process.Id))"
            Stop-ProcessTree $process
            $null = $process.WaitForExit(10000)
        }
    }
    if ($script:temp) { Remove-Item $script:temp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:itemsTemp) { Remove-Item $script:itemsTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:skillsTemp) { Remove-Item $script:skillsTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:battleTemp) { Remove-Item $script:battleTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:duoTemp) { Remove-Item $script:duoTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:dungeonTemp) { Remove-Item $script:dungeonTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:queueTemp) { Remove-Item $script:queueTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:trialTemp) { Remove-Item $script:trialTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:overtimeTemp) { Remove-Item $script:overtimeTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:vendingTemp) { Remove-Item $script:vendingTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:channelsTemp) { Remove-Item $script:channelsTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:warTemp) { Remove-Item $script:warTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:tourTemp) { Remove-Item $script:tourTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:gearTemp) { Remove-Item $script:gearTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:jobsTemp) { Remove-Item $script:jobsTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:statusesTemp) { Remove-Item $script:statusesTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:wardrobeTemp) { Remove-Item $script:wardrobeTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:questsTemp) { Remove-Item $script:questsTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:reloadTemp) { Remove-Item $script:reloadTemp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($failed.Count -gt 0) { Write-Host "[run-e2e] FAILED: $($failed -join ', ')"; exit 1 }
Write-Host "[run-e2e] all passed: $($runs -join ', ')$(if ($skipped.Count -gt 0) { "; SKIPPED: $($skipped -join ', ')" })"
exit 0
