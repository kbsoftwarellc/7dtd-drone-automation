# Drone Automation Mods

A pack of installable junk-drone modules for 7 Days to Die **V3.2 to V3.5** that automate chores while the drone follows you. Each module is a separate craftable drone attachment, unlocked by a looted schematic (like the vanilla drone mods), and each does the work **as if you did it yourself** — your loot stage, perks and tool bonuses apply, and each target takes about the time it would take you by hand.

Split out of the [Loot Vacuum](../LootVacuum) mod, whose placeable storage-vacuum block stays there.

## Modules

- **Auto-Loot** (`modRoboticDroneAutoLootMod`) — opens zombie loot bags and containers and picks up dropped items, into the drone's storage. A mobile version of the Loot Vacuum block: bags and dropped items within 15m, block containers within 8m, 6m vertical. It leaves anything you throw alone — a rock, a molotov, a grenade — while it is in the air, while it is burning or ticking, and for `ThrownGraceSeconds` after it lands. **Anything that needs a lockpick it leaves for you** (from 0.14.0): safes, ATMs, police car trunks, locked chests. Pick the lock or break it open and it loots them like any other container.
- **Auto-Salvage** (`modRoboticDroneAutoSalvageMod`) — wrenches nearby salvageable blocks (cars, sinks, machines) one downgrade step at a time into the drone bag. **Unclaimed ground only** — never inside anyone's land claim, so it can't wreck your base or a neighbour's — and **never inside a trader area** (the game reports one as unclaimed, so that has to be its own rule). It also never touches the **switches, buttons, valve handles, relays, pressure plates and quest triggers** a POI needs in order to work — those are salvage-tagged like any other metal fitting, and wrenching one breaks that POI for the life of the save. It leaves **workstations** alone by default too: a forge or workbench is something you use, and may still hold your materials, and **working vending machines** — the ones you can still buy from or rent — while their broken shells stay salvageable. It counts as **holding a wrench** while it works out what a block pays, so the bonuses vanilla gates on holding one — Hacker's candy, the Scavenger Gloves — reach it the way they reach you (`CountAsHoldingSalvageTool`). Wrenching is loud, so each broken stage adds **the same heat a hand-swing would**: strip a POI with the drone and you draw screamers on the same clock as doing it yourself. Reach is kept small by default because it destroys blocks. Configurable via `SalvageWorkstations`, `SalvageInPOIs`, `SalvageSwitches`, `SalvageVendingMachines`, `HeatMultiplier`, `CountAsHoldingSalvageTool` and an `<exclude block="..."/>` deny-list (names take `*` as a wildcard).

  **It takes nothing until you pick what** (from 0.12.0). Hold **E** on the drone → **Talk** → **Automation modules…** → **Auto-Salvage** and switch on the kinds of thing it may take: **Vehicles**, **Appliances and electrics**, **Lights**, **Sinks, toilets and pipes**, **Furniture, decor and signs**, **Emptied containers**, **Everything else** — and **More…** for **Salvage all of it** / **Salvage nothing** in one click. The groups are the game's own creative-menu categories (`FilterTags`), so blocks from overhauls and POI mods sort themselves.

  **One thing at a time, from the same menu.** The **More…** page also has **Never take the last thing it took again**, **Tell me what it took** and **Undo my last skip**. A menu row can't show a block's name, so the drone answers in chat — *"Auto-Salvage will leave burntSedan\* alone"* — and the skip works on that whole kind (every sedan variant), exactly like `/das skip 1`. Until something is picked the drone says so, once a session, the first time it passes something it could have taken. Server ops who want the old take-everything start can set `StartTargets="all"`.

  **Exceptions by name, with `/das`.** Pointing at the thing you want spared does not work — by the time you notice, it is a pile of scrap — so the interface starts from what it just did: `/das last` lists the last 20 things it salvaged, `/das skip 3` leaves that kind alone from then on even inside a picked group, `/das allow <name>` takes one kind whose group is off (or undoes a skip), `/das list *vending*` names every salvageable block on **your** server (read from the running game, so overhauls and POI mods are covered), `/das what` names the block you are looking at and says why the drone would or would not take it, `/das undo` drops your most recent skip, and `/das rules` shows everything that decides it. The drone also speaks up the first time it takes a new kind of thing, so players find the command without reading anything. **Menu choices and `/das` rules are per player** — on a server, nobody's choice changes anybody else's drone — and the `<exclude>` list in `droneautomation.xml` binds everyone. Rules are saved with the world, not the mod folder, so a mod update cannot lose them.
- **Auto-Harvest** (`modRoboticDroneAutoHarvestMod`) — reaps grown crops in **your own land claim** and replants the seed, into the drone bag. A crop is only reaped if its replant stage can be resolved, so a plot is never left empty. Self-seeding crops — ones a mod such as Self Seed Farming makes grow back on their own, with no seed dropped — are reaped too, and get the same seedling the game would put back.
- **Auto-Repair** (`modRoboticDroneAutoRepairMod`) — repairs damaged blocks in **your own land claim**, paying the repair materials out of the drone's bag. Only repairs a block it can pay for in full.
- **Auto-Plant** (`modRoboticDroneAutoPlantMod`) — sows young crops from the drone bag onto empty farm plots in **your own land claim**. A "seed" is any bag item that resolves to a growing-plant block (e.g. `plantedCorn1`) — the same block Auto-Harvest deposits when it reaps, so the pair runs a self-sustaining farm. Only plants on the empty cell above a farm plot, never on invalid ground.
- **Auto-Defense** (`modRoboticDroneAutoDefenseMod`) — turns the drone into a **bodyguard**: it fires its own machine gun at the nearest hostile it can hit as it follows you, or stands **sentry** over the spot you park it on, and **turns to face what it is shooting** (from 0.13.0 — before that it only saw the half of the world facing you, so zombies coming up behind it were ignored). Kills are credited to you, and it never targets you, your allies, party members or traders. This drives the combat rig the junk drone has always carried but never used — the vanilla drone ships a `MachineGunWeapon` and an `Attack` state that The Fun Pimps left disconnected — so the drone's own hitscan and muzzle flash apply. Higher-quality modules fire faster and reach farther; per-shot damage is a flat bonus set on the module.

  **It needs ammo** (from 0.11.0). Every shot spends one round of **Robotic Turret Ammo** (`ammoJunkTurretRegular`, then Shells, then AP - the three the vanilla drone's unused gun was written to take), loaded from the drone's bag into the drone's own magazine (62 rounds on a Q1 drone, up to 92 on Q6). It tops the magazine up between fights and goes quiet for about four seconds to reload when it runs dry mid-fight. It says in chat when it loads its last magazine and when it is out; the talk menu shows **plenty / low / empty**, and `/das ammo` gives the exact count. Its shots make the heat a vanilla auto turret's would, so a sentry drone draws screamers like a turret does. `RequireAmmo="0"` restores the free gun; `AmmoItems`, `MagazineSize`, `ReloadSeconds` and `HeatMultiplier` tune it.

### Enhancement modules

These have no automation of their own — they **improve the other modules**. Each uses one of the drone's limited mod slots, so slotting one trades against fitting another automation core.

- **Overclock** (`modRoboticDroneOverclockMod`) — speeds up every installed automation module (cuts each core's per-action time). Boost scales with its own Quality 1-6.
- **Wide-Band Antenna** (`modRoboticDroneAntennaMod`) — widens the working range (horizontal + vertical) of every installed automation module. Boost scales with its own Quality 1-6.

Scope rules are deliberate: Auto-Salvage is destructive so it stays off claimed ground; Auto-Harvest, Auto-Repair and Auto-Plant only ever act inside your own claim.

## Parking the drone

Tell the drone to **hold position** with the vanilla "stay" command and the block modules work the ground around the spot you parked it on, instead of around you. Its owner still has to be online, but no longer has to be standing there — so a drone parked in the farm keeps reaping and replanting while you're out looting, and one parked in the base keeps repairing it. Send it back to following and it goes back to working around you. Auto-Loot always works around the drone itself.

A drone that is **following** you only works blocks while it's actually with you (`MaxOwnerDistance`, 25m by default) — otherwise a drone left behind somewhere would keep working around you from across the map.

**Auto-Defense** ignores all of this on purpose: it works around the drone itself and fights whether the drone is following or parked, and even while you have its storage open (from its magazine; it reloads from the bag once you close it) — a bodyguard that stops shooting when you step away or open a container isn't much of one. A parked drone becomes a stationary turret guarding that spot.

Install a module in a junk drone like any other drone mod. Modules stack with each other and with the vanilla cargo mod.

## Patrol

Hold **E** on the drone → **Talk** → **Patrol around me** (right under Follow me / Stay here, from
0.13.0). The drone roams up to 20 m around you, flying from spot to spot and facing where it is going.
With **Auto-Defense** fitted (switched on, with rounds) it is also hunting: when it sees a zombie or
other hostile within 28 m of you, it flies at it, stops about 6 m off and shoots it, then goes back to
roaming. Without Auto-Defense it only roams, and comes back to you when a hostile shows up.
**Stop patrolling** on the same page turns it off; it starts off. Any drone does it — it is an order,
not a module — and like the module switches it is per player.

To talk to it while it roams, look at it: it waits while you look straight at it from within 8 m,
so you can walk up to it. The drone stays on Follow the whole time, so it still teleports back to you if it ends up 32 m away
and still teleports along with you. It holds still while you have its menu or bag open, stops while
you ride a vehicle or swim, and doesn't go looking for fights while you crouch (it still shoots what
comes into its reach). It doesn't pathfind: it only flies to spots it has a clear line to and only
chases what it can see. `<patrol>` in `droneautomation.xml` sets the roam radius, the chase radius,
how close it gets, the heights and the speeds, and `Hunt="0"` turns the hunting off.

## Switching a module off, and its settings

You don't have to pull a module out to stop it. Hold **E** on the drone, pick **Talk**, then
**Automation modules…** — every module gets a row showing whether it is ON or OFF
(**`Auto-Loot: ON - change settings`**), and clicking it opens that module's own page: its ON/OFF
switch first, then whatever settings it has — the salvage groups on Auto-Salvage's page, the ammo
state on Auto-Defense's. The module stays in its slot and keeps its quality while switched off; it
just stops acting until you switch it back on. If Auto-Defense is low on or out of ammo, the list
says so too, so you never have to go looking.

A function whose module isn't fitted reads **`Auto-Loot: no module installed`** instead of offering a
switch, so the menu can't be mistaken for a settings screen — these are still modules you have to find
the schematic for, craft and fit. No dialog requirement can see an entity's mod slots, so the drone
publishes what it's carrying onto its owner and the menu reads that; the nearest drone within 8m is
the one describing itself.

The switch is remembered across relogs and server restarts, and it is **per player, not per drone**:
if you run two drones, switching Auto-Harvest off switches it off on both. (The "no module installed"
rows *are* per drone — they describe whichever drone you're standing at.)

Why the talk menu and not a keybind or the radial wheel: both of those are client-side
(`InitLocalActivationCommands` and key bindings never run on the server), so either would mean
shipping a client DLL and ending this mod's "clients install nothing" rule. The wheel's own **Talk**
entry opens an XML dialog, and the server pushes its patched `dialogs.xml` and `buffs.xml` to every
vanilla client — so the menu is reachable from a server-side mod, one click deeper than the wheel.

## How it works

Everything runs server-side via one Harmony postfix on `EntityDrone.OnUpdateEntity`. The drone already carries an `OwnerID`, a `Bag` and a lock, and `World.cs` exempts drones from the chunk-loaded check, so a module ticks wherever the drone follows you, with nothing new synced. Each target is paced off the owner's real action time and banked against a `MaxCatchupSeconds` cap so a reload cannot burst.

## Unlocking

Each module recipe is `learnable` — hidden until you find and read its schematic, which drops from the same loot as the vanilla drone-mod schematics. Then craft it at a workbench.

## Levels

A module's Quality (1-6) scales its reach and speed — and for the enhancement modules, how big a boost they give. Quality comes from two places:

- **Crafting**, scaled by your **Robotics** crafting skill, on the same curve the junk drone itself uses: below Robotics 80 you get the Q1 baseline, then Q2 at 80, Q3 at 85, Q4 at 90, Q5 at 95 and Q6 at 100. Robotics is a crafting skill, so it goes up by reading **Tech Planet** magazines, not by spending perk points — though `perkElectrocutioner` and `perkTurrets` both raise how often those magazines drop. (The skill only changes the *quality* of what you craft — you still need the schematic to unlock the recipe at all.)
- **Traders**, rolled by their `modsTier3` stage: Q2 from stage 45, Q3 from 50, Q4 from 55, Q5 from 60, Q6 from 65. Early game a trader only ever offers Q1.

Both of those need the module's effects to be *tiered*, or the game never rolls a quality at all and every generated copy is Quality 0 — see `mod/Config/item_modifiers.xml`. That was a real bug up to 0.7.2, which is why trader-bought modules were always the weakest tier.

**Not from loot.** Drone mods cannot drop as loot in V3 — The Fun Pimps commented every `modRoboticDrone*Mod` out of the vanilla loot tables, and these modules follow the same rule. Only the *schematics* drop.

## A broken drone

From 0.14.0, a drone broken down to 1 health does no work: every module stops until you repair it, then they all start again by themselves. You can still open its storage while it is broken, and nothing in it is lost.

## Multiplayer

Works in single-player, on a host, and on a dedicated server, and it is **server-side only**. The drone's bag and loot containers are client-authoritative, so every module pauses while the owner has the drone's storage open, and refuses locked or other-player targets. There is no custom network packet.

If a module is not acting, set `Debug="1"` on the `<droneautomation>` line in `mod/droneautomation.xml` (off by default) and watch the log for `[DroneAutomation][drone <id>]` — it says, throttled, exactly which check is stopping it.

## Install

**Server-side only.** Copy the `DroneAutomation` folder into the server's `Mods/`. A **dedicated server keeps EasyAntiCheat on** — it does not gate mod DLLs on anti-cheat (`Mod.LoadAssemblies` only runs that check when `GameManager.IsDedicatedServer` is false). Clients install nothing and keep EAC on too — `item_modifiers`, `items`, `recipes` and `loot` are all `_sendToClients: true`, so the server ships the patched copies.

Single-player and hosted games install it the same way, but must launch with **EAC off**: there the server runs inside your own EAC-protected game process.

Names and menu text reach joining players too: the server sends its `Localization.csv` to each client as it connects, so nobody sees raw key names and nobody installs a text modlet. (Earlier versions of this page said the opposite. Checked on game 3.2.0 with a client that had no copy of the mod.)

## Languages

English, Russian and Simplified Chinese (the Simplified Chinese by [catgodcx](https://forums.nexusmods.com/profile/194393089-catgodcx/)). Item names, descriptions, stat labels and the **Automation modules…**
menu all come from `mod/Config/Localization.csv`; the `/das` chat replies are English only.

To add a language, add a column to that file named the way the game names it — `schinese`,
`tchinese`, `german`, `japanese`, `koreana`, `russian` and so on, exactly as in the header of the
game's own `Data/Config/Localization.csv`. A column under any other name is ignored, and a language
with no column shows English.

## Config

`mod/droneautomation.xml`, one section per module. Same pacing knobs as the Loot Vacuum block.

## Build

```
DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build -c Release
```

Builds the DLL, refreshes `mod/`, and syncs into the game's `Mods/DroneAutomation`. Set `GAME_DIR` (or `-p:GameDir=...`) if the game isn't in one of the usual Steam paths; the deploy step is skipped when it isn't found. Then `./package.sh` for a release zip. Pass `-p:SkipDeploy=true` to build without touching a live `Mods/` folder.

**[BUILD.md](BUILD.md)** has the full build-from-scratch instructions, the prerequisites (SDK version, game version, referenced game assemblies with their hashes), and the per-release SHA-256 table. Every released DLL is byte-for-byte reproducible from its commit, so anyone can confirm the binary published on Nexus Mods was built from this source.

### XML validation

```
python3 tools/validate_xml.py
```

Resolves every xpath in `mod/Config/` against the game's shipped `Data/Config` and fails if one matches nothing. `package.sh` runs it before zipping.

This exists because **the game does not fail a bad patch** — it drops it and logs one `WRN XML patch ... did not apply` line that nobody reads. That's how trader stock shipped broken for three versions. Run it before every release.

### Game-version compatibility

```
GAME_BUILDS=~/7dtd-servers python3 tools/check_game_versions.py
```

Reads `GAME_VERSIONS`, finds a game build for each version it claims, and resolves every external
member the DLL binds to against all of them — so a renamed method, or a field that became a
property, is caught here instead of as a per-tick `MissingMethodException` on someone's server. A
claimed version with no build available is a failure, not a pass: an unchecked claim is the bug this
exists for. `package.sh` runs it before zipping.

**Compile against the oldest version you claim to support.** Not a style preference — it is the
direction the runtime resolves in:

| a reference on… | resolves on newer builds? | resolves on older builds? |
|---|---|---|
| a **derived** type | yes, the runtime walks up to the base | yes |
| a **base** type introduced later | yes | **no — the type isn't there** |

v0.7.3 is what that costs. Built against a newer game, its calls to `AddItem` and `TryStackItem`
were emitted against `InventoryBase` — a class 3.0.1 introduced above the inventory types. On 3.0.0
that type does not exist, so auto-loot threw the first time it ran, while the build, `refcheck`
against 3.1 and a 3.1 boot test all passed. The same source built against 3.0.0 resolves on all
three.

`tools/refcheck.py` is still there for checking a single build by hand.

---

By **tehAon** — [more of my 7 Days to Die mods](https://next.nexusmods.com/profile/tehAon). MIT licensed.
