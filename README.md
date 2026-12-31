# RouteBuilder

Builds leveling routes for WoW Forever in RestedXP (RXPGuides) format, one guide per zone, from
QuestieDB's quest data. The aim is every quest a character can do in the zone, in an order that keeps
running to a minimum. What comes out is a base to play-test and correct, not a finished guide.

## Setting up

You need the .NET 8 SDK and, for the first download, git (without git it downloads a zip instead).

    dotnet build -c Release
    dotnet run -c Release -- update

`update` fetches QuestieDB into a `QuestieDB` folder next to where you run it and runs QuestieDB's own
export script (it ships its own Lua for Windows and Linux). Run it again whenever you want newer data.
With git it fetches only the newest QuestieDB commit; a `QuestieDB` folder left by an earlier zip
download is replaced by a git copy, so later updates are quick. If git fails it says why, then falls
back to the zip.

## Building a guide

    dotnet run -c Release -- zones --faction Horde
    dotnet run -c Release -- build --zone "Tirisfal Glades" --faction Horde
    dotnet run -c Release -- build --zone "Tirisfal Glades" --race Undead --class Paladin
    dotnet run -c Release -- build --zone all --faction Alliance

A zone takes a minute or two at the default effort. `--effort` takes a number from 0.01 to 100 and
scales how long the search runs: `--effort 0.2` is good for test builds while you edit a zone file
(a few seconds, with a route up to about 10% longer), and values above 1 rarely find a shorter route.
Each build writes two files into `guides`:

* `<Zone> (<who>).lua` - the zone's guide (see "One guide per zone"). See "Getting the guides into the
  game" below.
* `<Zone> (<who>).report.txt` - what went in, what was left out and why, and what to check in game.
* `<Zone> (<who>).meta.json` - a short summary of the guide (levels, sections, quests) that `link` reads to
  suggest next zones. It is not packed into the addon.

The console also lists any other guide files of the same zone still in `guides` (other level ranges,
for instance); delete the ones a build replaces, or the addon loads both.

Without `--race`/`--class` you get one route for the whole faction. Quests everyone can do are ordered
first; class and race quests are slotted into that order and tagged (`<< Paladin`, `<< Undead`), so they
only show for those characters. With `--race` and `--class` the whole order is tuned for that one
character, which is shorter for them (the faction report lists each class's total, so you can compare).

Other options: `--out`, `--data`, `--zone-file`, `--start-level`, `--min-level`, `--max-level`,
`--no-hearth`, `--effort` and `--rxp <folder>`.

To break a zone into smaller guides, build it once per level range:

    dotnet run -c Release -- build --zone Durotar --faction Horde --min-level 1 --max-level 5
    dotnet run -c Release -- build --zone Durotar --faction Horde --min-level 6 --max-level 10

Each range holds the zone's quests of those levels (both ends included), is planned from the range's
lowest level, and is written as `<Zone> <min>-<max> (<who>).lua`, so the ranges sit side by side.
Quests near the top that need a level the range does not quite reach stay in, behind a short "grind
to level N" step. A quest whose prerequisite sits in an earlier range only shows once that
prerequisite is done, so play the ranges in order.
`--rxp` points at a RestedXP `Guides` folder (inside the addon, best its `forever` folder). RouteBuilder
reads the objective numbers RestedXP uses and flags or fixes the ones where the database disagrees, and
copies in RestedXP's training, vendor and flight-path steps for the zone:

* Each one is placed next to the quest step it comes after in RestedXP's guide (or the one before it,
  when RestedXP does both at one NPC), so it moves with that step if the route changes. If our guide
  does not have that quest, the nearest one RestedXP does around it is used.
* Only steps for this faction, on this zone's maps, and from a RestedXP guide whose level range the
  route is in at that point. A step without a `.goto` counts as being wherever its guide last sent you, and
  steps for other classic seasons (`#season 2`: Season of Discovery runes) and softcore-only steps are left out. A build for one race and class takes only the steps for it.
* RestedXP's own conditions come along (`.money`, `.xp`, class tags), so its "train if you can afford
  it" variants still choose themselves in game. Hardcore-only variants are left out.
* `--no-rxp-steps` leaves them out. The report says how many were added, and the console ends each build
  with a line saying how many came from the lock, from RestedXP and from the zone file.
* If the `--rxp` folder is not there, or has no RestedXP guides in it, the build stops and says so. On
  Windows, leave the `\` off the end of a quoted folder (`"D:\...\Guides\forever"`, not `"...\forever\"`).
* The ones placed are saved in the lock file (next section), so later builds keep them where they are, with
  or without `--rxp`, and you can move them by hand.

### The quest's description on each objective step

Every step that completes a quest objective (it has a `.complete` line) starts with the quest's own short
description from QuestieDB (its objectives text), in a light tan colour:

    step
        >>|cFFE6BBADKill 10 Kobold Vermin, then return to Marshal McBride.|r
        .goto Elwynn Forest,47.6,34.8
        .complete 7,1

* A step that works on several quests gets one line per quest, in the order they first appear in it.
* If every `.complete` line for a quest in the step has the same tag (`<< Druid`), its line gets that tag too.
* `fill` does the same to the guides it fills: their own objective steps and the ones it adds. Lines put there
  before (by an earlier run, or by the older add_objectives script) are replaced, so they are never doubled.
* `--no-quest-text` (on `build` and `fill`) leaves them out.

## Keeping the route between builds

Every build saves its step order in `locks/<Zone> (<who>).json` (the level range is in the name too, when
you give one). The next build of the same guide follows that order instead of planning from scratch, so
adding a fix to a zone file does not reshuffle the whole route:

* Steps that are still there keep their place and their spot.
* New steps (a quest you `include`d, a new objective) are slotted in where they cost least.
* A new step that a saved step needs (a quest the lock never did, an objective it did along the way) is
  slotted in ahead of it; the saved step stays where it is.
* A saved step that needs one coming later in the lock (after a new `pre` or `pickupAfter`) waits and goes
  in right after it, and so do the steps that need it. Nothing else moves.
* Only the new steps are fine-tuned afterwards. The console says how many steps were kept, added and held
  back (`ROUTEBUILDER_DEBUG=1` also lists the held-back ones and what they wait for).

A build that keeps a saved order takes a second or two. To plan a guide from scratch again (after a big
change, or to see whether the planner finds something shorter), build with `--fresh`; that also replaces
the saved order. Deleting the file does the same. The file has one line per step and can be reordered by hand.

Training, vendor and flight-path steps are lines of their own in the file, written out in full:

    "turnin:790 @1411:-4109.22,-397.61  TurnIn Sarkoth",
    {"lines":[".goto 1411/1,-4107.11,-604.18",">>Talk to |cRXP_FRIENDLY_Hraug|r",".vendor",".target Hraug"],"tag":"Warlock","from":"RestedXP: 1-6 Durotar"},
    "accept:804 @1411:-4109.22,-397.61  Accept Sarkoth",

* Each one goes in the guide right after the step above it in the file, so moving the line moves the step.
  If the guide no longer has that step, it goes by the nearest one around it that it does have.
* They come from RxpToLock or from a build with `--rxp`. You can also write your own the same way: `lines`
  are RestedXP lines as in a guide (with a `.goto` for where), `tag` is who sees it (leave it out for
  everyone), `text` is an optional instruction line, and `from` is only a note.
* A build with `--rxp` does not add a second copy of a step the file already has, wherever it stands.
  Delete a line to drop that step (with `--rxp`, the build would add it back in RestedXP's place;
  `--no-rxp-steps` stops that).
* Hand-written steps tied to a quest step belong in the zone file's `steps` instead; they are not saved here.

Guides built before this existed have no saved order. To keep the route of one you already have, build
once with `--order-from`, pointing at that guide, with the same options it was built with:

    dotnet run -c Release -- build --zone Durotar --faction Horde --order-from "guides/Durotar (Horde).lua"

From then on the saved order in `locks` is used.

## Starting from a RestedXP guide (RxpToLock)

`RxpToLock` is a second, small program in this folder. It reads RestedXP guide files and saves their step
order (pickups, objectives, hand-ins) as the zone's lock file. The next build follows RestedXP's order
for every quest both have and slots in the zone's quests RestedXP skips. Quests RouteBuilder does not count
as part of the zone (RestedXP's guides visit other zones too) are left out. Run it from this folder, with
the options of the build you will run next:

    dotnet run --project RxpToLock -c Release -- --zone Durotar --faction Horde "<RXPGuides>\Guides\forever\Horde-01-12_Durotar.lua"
    dotnet run -c Release -- build --zone Durotar --faction Horde --rxp "<RXPGuides>\Guides\forever"

* It lists the quests it left out as belonging elsewhere, the zone's quests RestedXP does not do, and any
  objective numbers RouteBuilder does not have.
* Pass the RestedXP folder with `--rxp` when building, so objective numbers match RestedXP's.
* `--race` and `--class` take only the steps RestedXP shows that character. Without them every class's
  and race's steps are taken, for a faction guide.
* `--guides "1-6 Durotar,6-10 Durotar"` takes only those guides (by their `#name`) from the files.
* RestedXP's guides hold two routes in one file: steps marked `#softcore` (which die on purpose to skip a walk,
  `.deathskip`) and steps marked `#hardcore`. RouteBuilder plans walking, so it follows the hardcore route and leaves
  the softcore-only steps out.
* A hearth RestedXP uses before its guide has you set the hearthstone (back to where the character started, such
  as "Hearth to the Valley of Trials") is kept as a step of its own. Later hearths are RouteBuilder's own.
* Setting the hearthstone is only taken from a step on this zone's maps, in a guide that does its quests.
* Of all the guides in the files, it follows the ones that are about this zone: those named after it ("1-6 Mulgore")
  and any doing at least a fifth as many of its steps as the busiest one, in order of their starting levels. Guides
  that only pass through (a class quest in the capital, a hand-in on the way to the next zone) are listed and left
  out; the build slots in what they had.
* A guide RestedXP only offers some characters (its header says `<< Human Mage`, as the AoE mage guides do) is
  that character's route, so a faction lock does not follow it; it is listed as "Not followed". A lock for one
  race and class (`--race`, `--class`) follows it when it is theirs. With `--rxp`, the build still takes its
  training and vendor steps, shown only to those characters.
* Where RestedXP offers a pickup early "if you are already level N" (`.xp <N`) and plans it again later, the
  later one is used.
* RestedXP's own grind steps (`.xp 5+1740 >>Grind to ...`) go in too, and the lock is marked `"levels": "RestedXP"`.
  The build then trusts RestedXP's level timing: the pickups it keeps in RestedXP's places get no "be level N"
  check of RouteBuilder's (whose experience figures for new Forever quests are estimates). Quests RestedXP does not
  do, which RouteBuilder slots in, still get one where needed. Building with `--fresh` drops the mark.
* RestedXP's training, vendor and flight-path steps for this zone go in too, in RestedXP's places (on this
  zone's maps, from the guides that do its quests).
* If the files have nothing for the zone, the lock that is there is left alone.
* A lock that was already there is kept as `.bak`. The new one is an ordinary lock from then on: edit it,
  or build with `--fresh` to go back to RouteBuilder's own plan.
* Distances are still measured in straight lines, so a RestedXP order usually comes out a little longer
  in the report than RouteBuilder's own plan; RestedXP plans around terrain and grinding, which RouteBuilder
  does not see.

## One guide per zone

Each zone is one guide, named for the levels it covers ("1-13 Durotar"), that starts at the top.

* A zone planned in several parts ("the rest is planned from level 20") keeps them in the same guide: at the
  end of a part, a step waits for the level the next part is planned from (`.xp 20`), with "come back to
  this guide then". `link` suggests where to go meanwhile.
* Steps that depend on quests from other zones hide themselves unless you have those quests.

Splitting a zone by quest hub is still there for a zone file to turn on (it is off because without terrain
the hub sections did not play as well as one route):

* `"sections": true` divides the route where it arrives at a new main quest hub (four or more pickups) a
  couple of levels further on. The guide then starts at the section for your level by itself (level jumps
  at its top; you can still scroll back). Sections are named after the town when the zone file names it
  under `hubs`, otherwise after the busiest quest giver there.
* `"split": true` as well makes each section and each part a guide of its own, listed under a heading such
  as "1 - 12 Durotar" and chained with `#next`. A step that needs a quest from an earlier one hides itself
  unless you did that quest (`.isQuestTurnedIn`, `.isOnQuest`); played in order, these always pass.
* The settings `SectionHubPickups`, `SectionMinSteps` and `SectionLevelStep` set how big a hub has to be,
  how many steps a section has at least, and how many levels apart sections start.
* Either way it is one .lua file per zone, and one lock file: the zone is planned as one route and only
  divided when it is written out.

## Suggesting the next zone (link)

    dotnet run -c Release -- link

Run this after building. It reads the `.meta.json` of every guide in `guides` and writes into each guide
the zones that suit its end level best:

* At the end of the zone's last guide, a step listing up to three zones, and `#next` in that guide's
  header, so RestedXP loads the best one when you complete that step (for a zone split into guides, the
  one for the section you would start at).
* At the end of each earlier part ("the rest of this zone is planned from level N"), the same for the
  level you are at there.
* Zones are ranked by how many levels of quest experience they still hold for a player of that level,
  starting from the section they would start at, with less counted for quests five or more levels below
  you (as the game does). Quests carried from this zone that are handed in there count in its favour
  ("2 quests from here hand in there"), and a zone across the sea counts for a little less.
* Only guides that are built are considered, so build the zones you want suggested first. A guide made
  for one race and class is suggested over the faction's guide of the same zone for that character.
* `"suggest": false` in a zone file keeps that zone out of everyone's suggestions (for a starting zone
  others cannot reach, say). `LinkSuggestions`, `LinkMinLevels` and `LinkOtherContinent` in settings.json
  change how many are listed, the least worth listing, and the sea crossing's weight.
* Running it again replaces the suggestions. Building a guide again takes them out of that guide until
  you link again (Rebuild-All.ps1 does that for you).

## Rebuilding every zone (Rebuild-All.ps1)

`Rebuild-All.ps1` runs RxpToLock and then the build for every zone of both factions, and packs the addon
at the end:

    .\Rebuild-All.ps1 -Rxp "D:\World of Warcraft\_classic_beta_\Interface\AddOns\RXPGuides\Guides\forever"

* It reads every RestedXP guide file in that folder (not its subfolders; `-Recurse` adds them). A zone
  RestedXP's guides do not cover keeps its lock as it was; one with no lock yet is planned by RouteBuilder
  alone. Riverglades, Shen'dralas and Mount Hyjal (Forever zones RestedXP has no guides for yet) are built
  that way for both factions.
* `-Faction Horde` or `-Zone "Durotar","Mulgore"` narrows it down; `-NoRxpToLock` builds from the locks as
  they are; `-Fresh` plans every zone from scratch; `-Update` fetches QuestieDB first; `-NoLink` skips
  the next-zone suggestions; `-NoAddon` skips Make-Addon.ps1.
* After the builds it runs `link` over every guide in `guides` (also ones built before this run), then
  Make-Addon.ps1.
* The console shows a line or two per zone and a summary of zones with problems; everything else goes to
  `rebuild.log`.

## Filling in a finished guide set (fill)

`fill` works the other way round from `build`. It takes a set of guides that are already laid out the way you
want them (one guide per level range, such as "15-21 The Barrens & Stonetalon Mountain", wandering through
whatever zones and cities it likes, chained with `#next`) and keeps every step exactly as written. All it does
is add the quests the set misses:

    dotnet run -c Release -- fill --from "D:\Guides\Forever" --out filled

* **Both factions in one folder.** Each guide's `<< Horde` / `<< Alliance` line says whose it is. Each faction's
  `#next` chain is followed on its own, so a Horde and an Alliance guide may have the same name. A guide written
  for both (no faction line, its faction-only lines tagged, like the Skyborne starter) is filled once per faction:
  the other faction's steps are left out of the planning, quests it does only for the other faction are not
  missed ones, and every new step is tagged with its faction.
* **Starter guides.** A guide with `#defaultfor Orc,Troll` gets no quests only other races (or classes those
  races cannot be) can take. Prerequisites count only when a guide leading to this one (through `#next`) hands
  them in, not a starter guide for another race that ends in the same place.
* **What counts as missed.** No guide of that faction in the folder picks it up, does or hands it in, and it is
  either a **starter**, at a level inside the guide's range (from its name), picked up in the zones the guide
  does objectives in (never the capital cities) or picked up elsewhere and handed in where the guide quests or
  goes, with objectives or a quest after it (the Undead paladins' "Diplomatic Incident" from Tirisfal Glades,
  handed in at the Sepulcher), or a **follow-up**: next in the chain of a quest the guide or
  the guides before it do, or one fill adds. A follow-up can be anywhere on the same continent: other zones,
  cities, wherever the chain goes. Elite quests (an elite, rare or boss target: group quests), dungeon quests,
  quests started from an item, quests that cannot be taken with one the set does, breadcrumbs to a quest the
  set already picks up, and another race's version of a quest the set does (the tauren "Call of Earth" for an
  orc guide) are left out.
* **Chains into other zones.** A part of a quest in a zone or city the guide goes to anyway goes next to a step
  there. A part somewhere the guide never goes is a **trip**: there and back, where it adds least (the report
  says "trip to ..."). When a quest's objectives and hand-in are all somewhere the guide does not go, and the
  chain does not come back, it is picked up now and **finished in a later guide** (on this guide's `#next`
  path) that goes there, if that guide starts at most 3 levels above the quest; otherwise it is a trip now, so
  the quest is not outlevelled. Its steps in the later guide only show while it is in the quest log.
* **Where it goes.** The pickup, objectives and hand-in each go between two existing steps, where they add
  least walking, in that order, and only where the route is in that zone (next to a step there). A pickup comes after whatever the quest needs (handed in earlier in the set,
  or a missed quest added before it), and only where the player is high enough: at least its required
  level, and at most one level below the quest. The player's level at each step is worked out from the
  guide's range, pinned to the guide's own `.xp` grind steps. Escorts and timed quests get their objective
  straight after the pickup, and a timed quest's hand-in comes no further along the route than half its time
  on foot (30 minutes when the database only says it is timed).
* **Class and race steps.** A run of steps tagged for some classes or races (`step << Priest/Mage/Warlock`
  followed by `step << !Warlock`) counts as part of the route when every character does one of them; nothing
  new goes in the middle of such a run, or straight after a run only some characters do. `#defaultfor`
  and the guide's own `<<` line (`<< Alliance Hunter`: a guide for hunters only) limit "every character" to
  the ones the guide is for, and quests only other characters can take are left out. Steps with `.dungeon`
  (`.dungeon WC`, `.dungeon !WC`) are treated the same way, and do not count toward the guide's zones.
* Guides written as `RegisterGuide([[ ... ]])` and as `RegisterGuide([=[ ... ]=])` are both read (by `fill`,
  RxpToLock and the build's `--rxp`). `fill` always writes them with `[[ ... ]]`.
* **Missing pickups.** A quest the guides do or hand in (`.complete`, `.turnin`) but never pick up (`.accept`)
  gets a pickup in front of the first step that needs it: right there when its giver is next to that step
  (with that step's tag), otherwise where it adds least before it. The report lists these under "Pickup was
  missing", with the reason when one cannot be put in: it starts from an item, its giver is out of reach, a
  quest it needs is not done first, or the guides pick up a quest with the same name (another version of it,
  or a wrong quest ID in the guide: worth a look). Steps marked `#optional` or `<< skip`, dungeon steps, and
  quests the guides `.abandon` do not count. Run fill on the whole folder: a quest picked up in a guide that
  is not in it looks like a missing pickup.
* **Picked up, not finished.** A quest that would be added but cannot be finished in the guide (its hand-in or
  part of it on another continent or where the database has no spawn, or the guide never gets you high enough
  for its objectives) still gets its pickup, after everything else. A step at the end of the guide lists those
  quests with the reason, one checkbox each (tagged for its class or race). Later guides on the same `#next`
  path finish them when they can, and the list then says where. Such a pickup only goes in on the way: at most
  500 yd of extra walking. Not for quests started from an item, timed
  quests, escorts or elite ones.
* **Sticky drop quests** (`RouteBuilder sticky --from <guides> --out <folder>`, its own command, no QuestieDB
  needed). A pickup step for a quest that starts from a dropped item (A Talking Head, Owatanka's Tailspike) is usually
  `#completewith next`, so it closes as soon as the next step is done; if the quest you are killing those mobs for
  finishes first, the dropped quest is gone from the guide. This makes each such step `#sticky` with `#completewith`
  the step where that other quest is handed in (a `#label` is put on it if it has none), and does the same for the
  dropped quest's own steps before that point (its hand-in at the Shallow Grave), so they still show if the item drops
  late. The same goes for an "as you go" objective step (`#completewith next` with `.complete 818,2` or
  `.collect item,count,818`) that no later step the guide waits on does again before the hand-in: it stays on screen
  until that quest's own hand-in, so you do not reach the hand-in without the items and nothing saying where to get
  them. Every guide is copied to `--out`; `sticky.report.txt` lists each change, and the steps it left as they were
  (the quest is handed in in a later guide, so there is no step in this one to stop at).
  With `--until-done` the steps get a plain `#sticky` instead, with no end label: each stays on screen until it is
  done or the guide ends (skip it by hand if it is not going to happen), also when the quest is handed in in a later
  guide, and the dropped quest's own steps anywhere later in the guide are made sticky too. For a guide that does as
  many quests as it can.
* **No elite or dungeon quests** (`fill --no-elite`). Before filling, takes out of the guides every elite quest (an
  objective only elites, rare elites or bosses give: Besseleth's Fang, Gallywix's Head; a rare that is not elite does
  not count, nor a friendly quest NPC that happens to be elite), every dungeon quest (its zone is a dungeon, or its
  targets only spawn in one: Wailing Caverns, Blackfathom Deeps, Gnomeregan), every quest the guide itself marks
  `.group` (not `.group 0` or one tagged for some classes), and the quests that cannot be picked up without one of
  those (Hinott's Assistance after Mission: Possible But Not Probable). A step that only did those goes, its `#label`
  moving to the next step; in a step that does more, only their lines go (and their IDs in `.isOnQuest` checks).
  `Removed quests.txt` in `--out` lists every change and why. Your own files are not changed; with `--report-only`
  it lists what would go.
* **Report only.** `fill --report-only` writes no guides at all. It reads yours, works out the same things, and
  writes `Missing steps (Horde).txt` (and Alliance) into `--out` (default `report`), guide by guide in route order:
  quests with no `.accept` (with the step the pickup would go after, or why not), no `.turnin` (with the hand-in NPC),
  no `.complete` for their objectives (or for some of them: `.complete 1234,2`; `.collect item,count,quest` counts),
  handed in before they are picked up, and the new quests that fit the guide with where each step would go, then
  the RXP steps themselves (`.accept`, `.complete`, `.turnin`, with `.goto` and quest text), grouped by the step they
  go after, ready to paste. Plus the
  `Not covered` list. For adding by hand, keeping your guides exactly as you wrote them.
* **Not covered.** Next to the guides, `Not covered (Horde).txt` and `Not covered (Alliance).txt` list every
  quest of that faction up to the guides' top level that no guide does, even after fill, by zone and level,
  each with why: what the guide that looked at it says, what the zone model of the guide at its level and for
  its race said, or why no guide looked at it ("picked up in Silverpine Forest at level 11; the guides there
  are 22-24", "a dungeon or battleground quest", "needs a profession skill", "starts from an item"). For adding
  by hand. Seasonal, repeatable and helper quests are only counted. `--faction Horde` writes only the Horde one.
* **Layout.** Every line inside a step is written indented by four spaces; `step` lines and the guide's header
  lines are at the margin.
* **Timed quests and escorts.** Nothing new goes in while a timed quest or an escort the guide does is under
  way: from its pickup to its hand-in (for an escort, to the step that finishes it).
* **Zones.** A new step only goes where the player is in that zone on both sides, counting every step anyone
  does, also class steps and `#completewith` pins (so not between a city visit and the flight back).
* `--max-detour <yards>` (default: no limit): a quest that would add more walking than this is left out.
  `--max-detour none` (or `0`) is no limit.
* Per zone, in `zones/<zone>.json`: `"fillMaxDetour": 3000` sets the limit for guides that do most of
  their quest steps in that zone (it wins over `--max-detour`; `0` = no limit). Quest IDs in the zone file's
  `include` list skip the detour limit and the elite check in every guide that quests in that zone; they
  still need a place in the route where the player is high enough. `exclude` wins over `include`.
* `--group <name>` (default "RouteBuilder Forever"): the filled guides are listed in RestedXP under this
  name plus " (Horde)" or " (Alliance)", so they do not clash with the originals. Names and `#next` stay.
* `--faction Horde` fills only that faction's guides.
* The files in `--from` are never changed. Each file in `--out` starts with a comment saying how many quests
  were added, and a `.report.txt` next to it lists, for each guide, what was added (after which step, and how
  much walking it adds) and every candidate left out, with the reason.
* Zone files (`zones/<zone>.json`) are used: the corrections of the guide's main zone, and the `include` and
  `exclude` lists of all its zones.
* Pack the result with `.\Make-Addon.ps1 -GuidesPath filled`.

## Getting the guides into the game

`Make-Addon.ps1` packs everything in `guides` into a small addon of its own, which lists RestedXP as a
dependency. Nothing inside the RestedXP addon has to be edited.

    .\Make-Addon.ps1

It writes `addon\RXPGuides_ZoneRoutes`. Copy that `RXPGuides_ZoneRoutes` folder into your game's
`Interface\AddOns` folder, next to `RXPGuides`. Run the script and copy the folder again after every
build; the folder is rebuilt from scratch each time.

* Close the game completely and start it again when the addon is new or a guide file was added or
  removed. When only the contents of existing guides changed, `/reload` is enough.
* If Windows refuses to run the script, start it as
  `powershell -ExecutionPolicy Bypass -File .\Make-Addon.ps1`.
* If the game lists the addon as out of date, pass the game's interface number, for example
  `.\Make-Addon.ps1 -Interface 16001`. The default is the list RestedXP's own `.toc` uses.

## How a zone is planned

* **Which quests.** Everything that starts or ends in the zone (or its capital city) for the faction,
  within the zone's level range. Repeatable, holiday, profession, reputation and dungeon quests are left
  out; escorts, exploration and other scripted quests are planned like any other. The report lists every quest left out with the reason.
* **Quests that leave the zone** are picked up and carried. The last step of the guide lists what is
  still in the log and where each one goes, and `link` adds the zones that suit your level best.
* **Quests that arrive from another zone** get a hand-in step that only shows if you have the quest.
  The same goes for quests whose prerequisite is in another zone: their steps show once that is done.
* **Level.** The plan assumes you arrive at the zone's lowest quest level and tracks experience as it
  goes. If the zone covers more levels than its own quests give, the guide is cut into parts with a
  level check between them ("the rest is planned from level 18; come back then").
* **Hubs.** Whenever you are at a quest hub, everything you can pick up or hand in there is part of
  that stop. Nothing on offer is left for a later visit. A quest more than three levels above you is
  not "on offer" yet: it is picked up on a later visit, close to when you can do it (`PickupAhead`,
  `AheadCost` in settings).
* **Finishing what you pick up.** Carrying a picked-up quest whose objectives are not done yet costs a
  little per yard (`Open`), so the plan picks up a group of quests, does them, and hands them in before
  moving on, instead of leaving a starting area with its quests half done.
* **Loops.** Objective steps get a `#loop` of waypoints over the spawns. The spawns are split into groups,
  about one per 120 yards across (`LoopSpacing`, at most `LoopMaxPoints`), and each waypoint goes on the
  busiest spawn of its group, so the arrow leads through the thick of the mobs rather than round the edge.
  The loop starts at the waypoint nearest to where you come from. A patch under 110 yards across
  (`LoopSingleSpan`) gets one pin at its busiest spot instead. When the chosen spot holds fewer
  than the objective needs (five Lazy Peons that each sleep somewhere else), the loop takes in the
  objective's other known spawn points, nearest first (`SpreadRange`).
* **Doing things together.** Objectives next to each other in the route whose mobs or objects share an
  area become one step. An objective whose area you pass through earlier (after picking it up) is also
  shown "as you go" at those stops, with RestedXP's `#completewith`; its own step later finishes whatever
  is left and skips itself if nothing is. "As you go" is only offered once you are at the level the plan
  waits for, and at most `MaxAsYouGo` of them are on screen at once (`OverlapRadius`, `OverlapShare`).
* **Early hand-ins.** When a stop (or a training or vendor step) is within reach of a quest giver whose quest is
  already finished but handed in further down the guide (a RestedXP order does that now and then), the guide
  offers the hand-in there too: "Turn in X while you are here". It only shows once the quest is complete, and
  the hand-in planned later skips itself.
* **Passing by.** When a finished quest's hand-in lies on or just off the way between two stops, the
  plan hands it in on the way rather than carrying it past. "On the way" is judged in straight lines
  (`PassRadius`, `PassDetour` and `PassMiss` in settings), so a road that bends through a town is not seen.
* **Quest log.** Forever's 40 slots are checked for every race/class combination.
* **Checks.** The finished guide is replayed as each race/class combination that exists (classic's,
  plus Forever's, such as Undead Paladin, Orc Mage and Skyborne; more are picked up from the quest data); anything out of order
  (hand-in before pickup, a prerequisite skipped, a step shown to the wrong class) is reported.

## Zone files: where your corrections go

QuestieDB is missing prerequisites and some objectives for the quests that are new in Forever. The
report's "Worth checking in game" section lists them. Fixes go in `zones/<Zone name>.json`, so they
survive the next build. The smallest useful file is one fix:

    {
      "quests": {
        "784": { "pre": [786] }      // quest 784 is not offered until 786 is handed in
      }
    }

**`docs/zone-files.md` is the full reference**: every key, what it does, what happens when it is left
out, how to find the IDs and coordinates, and worked examples. `zones/Tirisfal Glades.json` is a
complete real file.

## Settings

The numbers the router's judgement rests on are in `src/Tuning.cs`, each with a comment. To change one
without recompiling, put it in a `settings.json` in the folder you run from, for example:

    { "HubRadius": 110, "VisitGap": 2, "RefineRounds": 2, "Seeds": 8 }

## What it does not know

* Distances are straight lines. It has no idea about cliffs, rivers, caves or which floor an NPC is on.
* Levels are an estimate: quest experience for new Forever quests is guessed from classic quests of the
  same level, and kill experience is a rough share of the kills each objective needs.
* Prerequisites for new quests are only as good as the database plus your zone file.
* It plans one zone at a time. Linking zones into one leveling path is up to you, using the list at
  the end of each guide.
* Flight paths, boats, vendors, training and gear are not planned.

## Data and licences

Quest data comes from QuestieDB (GPL-3.0), downloaded by `update` and not included here. Guides built
from it carry a note saying so. RestedXP's guides are only read for objective numbers when you pass
`--rxp`; nothing from them is copied into the output.
