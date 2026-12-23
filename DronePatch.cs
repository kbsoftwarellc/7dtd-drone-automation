using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;
using TehAon.Compat;

namespace DroneAutomation
{
    /// <summary>
    /// Single entry point for every drone module. Runs server-side off EntityDrone.OnUpdateEntity;
    /// the drone already carries an OwnerID, a Bag and an EntityLockContext, and World.cs exempts
    /// drones from the chunk-loaded check, so it ticks wherever it follows you - or wherever you
    /// parked it.
    ///
    /// Each installed module gets its own paced core, held per-drone in a weak table so despawned
    /// drones do not leak. Owner resolution, the bag lock check and the choice of work anchor
    /// (parked spot vs owner) are shared by all modules.
    /// </summary>
    [HarmonyPatch(typeof(EntityDrone), nameof(EntityDrone.OnUpdateEntity))]
    public static class DroneModulePatch
    {
        private static readonly ConditionalWeakTable<EntityDrone, VacuumCore> autoLootCores =
            new ConditionalWeakTable<EntityDrone, VacuumCore>();
        private static readonly ConditionalWeakTable<EntityDrone, SalvageCore> salvageCores =
            new ConditionalWeakTable<EntityDrone, SalvageCore>();
        private static readonly ConditionalWeakTable<EntityDrone, HarvestCore> harvestCores =
            new ConditionalWeakTable<EntityDrone, HarvestCore>();
        private static readonly ConditionalWeakTable<EntityDrone, RepairCore> repairCores =
            new ConditionalWeakTable<EntityDrone, RepairCore>();
        private static readonly ConditionalWeakTable<EntityDrone, PlantCore> plantCores =
            new ConditionalWeakTable<EntityDrone, PlantCore>();
        private static readonly ConditionalWeakTable<EntityDrone, DefenseCore> defenseCores =
            new ConditionalWeakTable<EntityDrone, DefenseCore>();

        /// <summary>How close the owner has to be for a drone to describe itself to the talk menu.</summary>
        private const float MenuPublishRange = 8f;

        /// <summary>Ticks before an unrefreshed menu claim is up for grabs again (~2s at 20 ticks/s).</summary>
        private const ulong MenuClaimStaleTicks = 40UL;

        /// <summary>Which drone currently speaks for an owner's talk menu. See PublishFittedModules.</summary>
        private struct MenuClaim
        {
            public int DroneId;
            public ulong Tick;
            public float DistSq;
        }

        // Keyed by owner entity id, so it is bounded by player count rather than drone count. An entry
        // for a player who logs off is a few bytes and is reused verbatim when they come back.
        private static readonly Dictionary<int, MenuClaim> menuClaims = new Dictionary<int, MenuClaim>();

        private static ulong lastDebugTick;

        /// <summary>What the drone being ticked is doing on patrol, for the Debug log; null = patrol off.</summary>
        private static string patrolNote;
        private static ulong lastErrorTick;

        /// <summary>
        /// Nothing a module does is worth taking the server down for. This runs off
        /// EntityDrone.OnUpdateEntity, so an escaping exception would throw once per drone per tick,
        /// forever - one malformed block from any other mod would be enough. Swallow it, log it
        /// (throttled, or the log becomes the outage), and let the drone try again next tick.
        /// </summary>
        public static void Postfix(EntityDrone __instance)
        {
            try
            {
                Run(__instance);
            }
            catch (System.Exception e)
            {
                ulong now = GameTimer.Instance.ticks;
                if (now < lastErrorTick || now - lastErrorTick >= 200UL)
                {
                    lastErrorTick = now;
                    TehAon.Compat.GameLog.Error($"[DroneAutomation][drone {__instance?.entityId}] module tick failed: {e}");
                }
            }
        }

        private static void Run(EntityDrone __instance)
        {
            patrolNote = null;

            // World.OnUpdateEntity runs this loop on clients too, for remote entities.
            ConnectionManager cm = SingletonMonoBehaviour<ConnectionManager>.Instance;
            if (cm == null || !cm.IsServer) return;

            if (__instance == null) return;
            if (__instance.bag == null) { Debug(__instance, "no bag"); return; }

            ItemValue droneItem = __instance.OriginalItemValue;
            ItemValue autoLoot    = GetModule(droneItem, DroneAutomationMod.AutoLootModuleName);
            ItemValue autoSalvage = GetModule(droneItem, DroneAutomationMod.AutoSalvageModuleName);
            ItemValue autoHarvest = GetModule(droneItem, DroneAutomationMod.AutoHarvestModuleName);
            ItemValue autoRepair  = GetModule(droneItem, DroneAutomationMod.AutoRepairModuleName);
            ItemValue autoPlant   = GetModule(droneItem, DroneAutomationMod.AutoPlantModuleName);
            ItemValue autoDefense = GetModule(droneItem, DroneAutomationMod.AutoDefenseModuleName);

            // Enhancement meta-modules have no core; they only scale the others, so they never
            // trip the early-out below on their own.
            ItemValue overclock = GetModule(droneItem, DroneAutomationMod.OverclockModuleName);
            ItemValue antenna   = GetModule(droneItem, DroneAutomationMod.AntennaModuleName);

            World world = GameManager.Instance?.World;
            if (world == null) return;

            EntityPlayer owner = VacuumCore.ResolveOwner(world, __instance.OwnerID, out PersistentPlayerData ownerData);
            if (owner == null) { Debug(__instance, "owner not resolved from OwnerID=" + (__instance.OwnerID?.ReadablePlatformUserIdentifier ?? "null")); return; }

            // Everything the talk menu needs is done up here, BEFORE the "no modules" early-out.
            // That early-out used to sit above owner resolution, which is exactly the drone the menu
            // most needs to describe: an empty drone is the one whose rows have to read "no module
            // installed". A drone with nothing fitted still has a talk menu, so it still has to keep
            // the menu's switch buffs seated and still has to publish what it is carrying.
            PrimeToggleBuffs(owner);
            PublishFittedModules(owner, __instance, autoLoot, autoSalvage, autoHarvest, autoRepair, autoPlant, autoDefense);

            // The talk menu's one-shot salvage requests ("never take the last thing again" and so
            // on). Answered here, ahead of every early-out, so a press is never left waiting.
            SalvageMenu.Poll(owner);

            // The drone's bag is client-authoritative over NetPackageBag, exactly like a loot bag. The
            // same lock is held while its talk menu is open, which is what pauses patrol.
            bool bagLocked = LockManager.Instance.IsLockedServer(__instance);
            DroneBoost boost = BuildBoost(overclock, antenna);

            // Patrol is a talk-menu order, not a module, so it runs on a drone with nothing fitted
            // too - it only roams then. Before Auto-Defense, so a fight's turn toward its target is
            // the one that sticks. Ticked even when off, so it lets go of vanilla's leash.
            bool patrolOn = owner.Buffs != null && owner.Buffs.GetCustomVar(DroneAutomationMod.PatrolCVar) != 0f;
            PatrolCore patrol = PatrolCore.For(__instance);
            patrol.Tick(__instance, owner, patrolOn, bagLocked, FightReach(__instance, owner, autoDefense, boost));
            patrolNote = patrolOn ? patrol.Doing : null;

            if (autoLoot == null && autoSalvage == null && autoHarvest == null && autoRepair == null && autoPlant == null && autoDefense == null)
            {
                Debug(__instance, "no automation module; mods=[" + DescribeMods(droneItem) + "]");
                return;
            }

            // A module the owner has switched off in the drone's talk menu is treated as absent for
            // this pass: the mod stays in its slot, keeps its quality, and costs nothing to put back.
            // Deliberately applied AFTER the hardware check above, so a drone whose every module is
            // switched off still reports that it HAS modules - "switched off" and "none installed"
            // are different problems and the debug log has to be able to tell them apart.
            if (IsSwitchedOff(owner, DroneAutomationMod.LootOffCVar))    autoLoot    = null;
            if (IsSwitchedOff(owner, DroneAutomationMod.SalvageOffCVar)) autoSalvage = null;
            if (IsSwitchedOff(owner, DroneAutomationMod.HarvestOffCVar)) autoHarvest = null;
            if (IsSwitchedOff(owner, DroneAutomationMod.RepairOffCVar))  autoRepair  = null;
            if (IsSwitchedOff(owner, DroneAutomationMod.PlantOffCVar))   autoPlant   = null;
            if (IsSwitchedOff(owner, DroneAutomationMod.DefenseOffCVar)) autoDefense = null;

            if (autoLoot == null && autoSalvage == null && autoHarvest == null && autoRepair == null && autoPlant == null && autoDefense == null)
            {
                Debug(__instance, "every installed module is switched off in the drone's talk menu");
                return;
            }

            // Broken down: 1 health and smoking until its owner repairs it. IsDead() is never true for a drone.
            if (__instance.Health <= 1)
            {
                Debug(__instance, "broken down, waiting for a repair");
                return;
            }

            bool didSomething = false;
            string harvestDetail = null;

            // Auto-Defense fires the drone's own machine gun at nearby hostiles. It works around the
            // drone itself and fires from a magazine, so it runs BEFORE the bag-lock check below - the
            // drone keeps laying down covering fire while you have its storage open, and only refills
            // the magazine from the bag once you close it - and independently of the parked /
            // near-owner gates that bound the block modules: a parked drone stands sentry, a following
            // one guards you.
            if (autoDefense != null)
            {
                DefenseCore core = defenseCores.GetValue(__instance, _ => new DefenseCore(DroneAutomationMod.DefenseSettings));
                didSomething |= core.Tick(__instance, owner, ItemCompat.Quality(autoDefense), boost, bagLocked);
            }

            // Every module below reads or writes the bag, so pause them all while its owner has it open.
            if (bagLocked)
            {
                Debug(__instance, didSomething ? "acted this pass" : "bag locked (owner has it open)");
                return;
            }

            // Where the block modules do their work. A drone told to hold position (the vanilla
            // "stay" command) works the ground it was parked on; otherwise it works around its owner.
            //
            // This is what makes the base modules worth having: Auto-Harvest, Auto-Plant and
            // Auto-Repair tend a base, but an owner-anchored bubble only fires while you're standing
            // in it - exactly when you don't need the help. Park the drone in the farm and it keeps
            // reaping while you're out looting.
            bool parked = __instance.OrderState == EntityDrone.Orders.Stay;
            if (parked && !DroneAutomationMod.WorkWhileParked)
            {
                Debug(__instance, "parked, and WorkWhileParked is off");
                return;
            }

            Vector3 scanCenter = parked ? __instance.SentryPos : owner.position;

            // A FOLLOWING drone must actually be with its owner before it works BLOCKS. Those modules
            // act around the owner but deposit into the drone's bag, and drones are exempt from the
            // chunk-loaded check, so an abandoned drone would otherwise keep harvesting and salvaging
            // around the player from across the map. A parked drone is exempt - working away from its
            // owner is why you parked it. Auto-Loot is exempt too: it works around itself, so it has
            // nothing to exploit.
            bool mayWorkBlocks = parked || IsNearOwner(__instance, owner);

            if (autoLoot != null)
            {
                VacuumCore core = autoLootCores.GetValue(__instance, _ => new VacuumCore(DroneAutomationMod.AutoLootSettings));
                didSomething |= core.Tick(world, owner, ownerData, __instance.OwnerID, new BagSink(__instance.bag), __instance.position, ItemCompat.Quality(autoLoot), boost);
            }

            if (!mayWorkBlocks)
            {
                Debug(__instance, "following, but too far from owner to work blocks");
            }
            else
            {
                if (autoSalvage != null)
                {
                    SalvageCore core = salvageCores.GetValue(__instance, _ => new SalvageCore(DroneAutomationMod.SalvageSettings));
                    didSomething |= core.Tick(world, owner, ownerData, __instance, scanCenter, ItemCompat.Quality(autoSalvage), boost);
                }

                if (autoHarvest != null)
                {
                    HarvestCore core = harvestCores.GetValue(__instance, _ => new HarvestCore(DroneAutomationMod.HarvestSettings));
                    didSomething |= core.Tick(world, owner, ownerData, __instance, scanCenter, ItemCompat.Quality(autoHarvest), boost);
                    harvestDetail = core.LastScan;
                }

                if (autoRepair != null)
                {
                    RepairCore core = repairCores.GetValue(__instance, _ => new RepairCore(DroneAutomationMod.RepairSettings));
                    didSomething |= core.Tick(world, owner, ownerData, __instance, scanCenter, ItemCompat.Quality(autoRepair), boost);
                }

                if (autoPlant != null)
                {
                    PlantCore core = plantCores.GetValue(__instance, _ => new PlantCore(DroneAutomationMod.PlantSettings));
                    didSomething |= core.Tick(world, owner, ownerData, __instance, scanCenter, ItemCompat.Quality(autoPlant), boost);
                }
            }

            Debug(__instance, didSomething
                ? "acted this pass"
                : "active, nothing in range/afforded yet" + (harvestDetail != null ? "  ||  harvest: " + harvestDetail : ""));
        }

        /// <summary>
        /// Combines the installed enhancement meta-modules into one multiplier bundle. Each is
        /// quality-scaled (a Q6 module boosts more than a Q1), and an absent module contributes the
        /// identity, so a drone with neither gets DroneBoost.None and behaves exactly as before.
        /// </summary>
        private static DroneBoost BuildBoost(ItemValue _overclock, ItemValue _antenna)
        {
            if (_overclock == null && _antenna == null) return DroneBoost.None;

            float speed = _overclock != null ? DroneAutomationMod.OverclockSettings.SpeedMult(ItemCompat.Quality(_overclock)) : 1f;
            float reach = _antenna != null ? DroneAutomationMod.AntennaSettings.ReachMult(ItemCompat.Quality(_antenna)) : 1f;
            return new DroneBoost(speed, reach);
        }

        /// <summary>
        /// How far Auto-Defense can shoot right now, for patrol to know whether to go hunting and how
        /// close to get: 0 when it is not fitted, switched off, or has no rounds in its magazine or bag.
        /// </summary>
        private static float FightReach(EntityDrone _drone, EntityPlayer _owner, ItemValue _autoDefense, DroneBoost _boost)
        {
            if (_autoDefense == null || IsSwitchedOff(_owner, DroneAutomationMod.DefenseOffCVar)) return 0f;

            DefenseSettings settings = DroneAutomationMod.DefenseSettings;
            if (DefenseCore.AmmoState(_drone, settings) == DefenseCore.AmmoEmpty) return 0f;
            return QualityScale.Reach(settings.Range, settings.LowQualityReach, ItemCompat.Quality(_autoDefense)) * _boost.ReachMult;
        }

        /// <summary>
        /// True when the drone is close enough to its owner to work blocks around them, or when the
        /// check is disabled (MaxOwnerDistance = 0). A following drone is normally right beside you -
        /// vanilla teleports it back when it falls behind - so this only ever fires for a drone that
        /// has been left somewhere.
        /// </summary>
        private static bool IsNearOwner(EntityDrone _drone, EntityPlayer _owner)
        {
            float max = DroneAutomationMod.MaxOwnerDistance;
            if (max <= 0f) return true;
            return (_drone.position - _owner.position).sqrMagnitude <= max * max;
        }

        /// <summary>
        /// True when the drone's owner has switched this module off from the talk menu.
        ///
        /// The menu writes the flag as a player CVar, because that is the only server-side state a
        /// vanilla client can change: the dialog's AddBuff action net-syncs, the server re-applies the
        /// buff (NetPackageAddRemoveBuff.ProcessPackage), and the buff's ModifyCVar effect runs on
        /// both ends. So the client sees its menu row flip instantly and the server - here - reads the
        /// same value a tick later, with no custom packet and nothing to install client-side.
        /// </summary>
        private static bool IsSwitchedOff(EntityPlayer _owner, string _cvar)
        {
            return _owner.Buffs != null && _owner.Buffs.GetCustomVar(_cvar) != 0f;
        }

        /// <summary>
        /// Make sure every buff the talk menu can add is already sitting on the owner, so that a menu
        /// click takes AddBuff's STACKING branch instead of its first-add branch.
        ///
        /// This is the fix for "the row only flips on the second click". EntityBuffs.AddBuff, given a
        /// buff the entity does not have, appends a BuffValue and fires nothing; onSelfBuffStart is
        /// raised later, when the buff first ticks. But the dialog redraws its rows exactly once per
        /// click (XUiC_DialogResponseList.Update rebuilds only while IsDirty, and OnPressResponse is
        /// the only thing that sets it) and a row's requirement is evaluated only during that rebuild,
        /// in XUiC_DialogResponseEntry.CurrentResponse. So a CVar written on buff start arrives after
        /// the only redraw and every row lags a click behind. When the buff is already present AddBuff
        /// instead calls FireEvent(onSelfBuffStack) inline, before it returns, so the CVar is written
        /// before Dialog.SelectResponse switches the statement and the rebuild sees the new value.
        ///
        /// Re-adding a buff that is already here would ALSO stack it - which would fire the effect and
        /// flip the player's switch from under them - hence the HasBuff guard. And priming is only
        /// harmless because these buffs deliberately have no onSelfBuffStart effect; adding one back to
        /// Config/buffs.xml would turn this method into a switch-flipper.
        ///
        /// Server-side AddBuff net-syncs to the clients attached to the entity (EntityBuffs.AddBuffNetwork),
        /// so the player's own client ends up holding the same buffs and its click stacks locally too.
        /// A buff lost for any reason (death cleanup, an old save) is simply re-seated on the next tick.
        /// </summary>
        private static void PrimeToggleBuffs(EntityPlayer _owner)
        {
            EntityBuffs buffs = _owner.Buffs;
            if (buffs == null) return;

            string[] names = DroneAutomationMod.ToggleBuffs;
            for (int i = 0; i < names.Length; i++)
            {
                if (!buffs.HasBuff(names[i])) buffs.AddBuffCompat(names[i]);
            }
        }

        /// <summary>
        /// Tell the owner's talk menu which modules the drone in front of them is actually carrying,
        /// so a function with no module reads "no module installed" instead of offering a switch for
        /// hardware that isn't there.
        ///
        /// The menu cannot work this out for itself: a dialog requirement can only test player state
        /// (CVars, quests, skills), and nothing in the dialog even carries the respondent's entity id,
        /// so the drone has to push the answer onto the player. Which is also why this is inherently
        /// "the drone you are standing at" and not "this drone" - see the range and claim rules below.
        ///
        /// Free to call every tick. EntityBuffs.SetCustomVar compares before it stores and only sends
        /// a NetPackageModifyCVar when the value actually CHANGES, so a drone whose loadout is stable
        /// costs one dictionary lookup per flag and no network traffic at all. It reaches the client
        /// because on a dedicated server a player entity is remote, which is what that method's
        /// netSync gate tests. (Do not "fix" that with _forceSendToClients: true - it bypasses the
        /// changed check and would put six packets per drone per tick on the wire. It is also not
        /// callable here: see PublishOne.)
        /// </summary>
        private static void PublishFittedModules(EntityPlayer _owner, EntityDrone _drone,
            ItemValue _loot, ItemValue _salvage, ItemValue _harvest,
            ItemValue _repair, ItemValue _plant, ItemValue _defense)
        {
            // You have to be standing at a drone to hold E on it, so anything further away is not the
            // drone whose menu is about to open and must not overwrite the flags.
            float distSq = (_drone.position - _owner.position).sqrMagnitude;
            if (distSq > MenuPublishRange * MenuPublishRange) return;

            // With more than one drone in range the flags would otherwise ping-pong every tick - two
            // drones with different loadouts each "correcting" the other, and every flip is a real
            // packet because the value genuinely changed. So the nearest drone claims the owner's menu
            // and keeps it until something is strictly nearer, or until it stops reporting (parked out
            // of range, despawned, picked up) and the claim goes stale.
            ulong now = GameTimer.Instance.ticks;
            MenuClaim claim;
            bool held = menuClaims.TryGetValue(_owner.entityId, out claim)
                        && now >= claim.Tick && now - claim.Tick <= MenuClaimStaleTicks;
            if (held && claim.DroneId != _drone.entityId && distSq >= claim.DistSq) return;

            claim.DroneId = _drone.entityId;
            claim.Tick    = now;
            claim.DistSq  = distSq;
            menuClaims[_owner.entityId] = claim;

            PublishOne(_owner, DroneAutomationMod.LootMissingCVar,    _loot);
            PublishOne(_owner, DroneAutomationMod.SalvageMissingCVar, _salvage);
            PublishOne(_owner, DroneAutomationMod.HarvestMissingCVar, _harvest);
            PublishOne(_owner, DroneAutomationMod.RepairMissingCVar,  _repair);
            PublishOne(_owner, DroneAutomationMod.PlantMissingCVar,   _plant);
            PublishOne(_owner, DroneAutomationMod.DefenseMissingCVar, _defense);

            // The ammo row: 0 hides it, so a drone without Auto-Defense, or a server with ammo
            // switched off, shows the menu exactly as it was. Same changed-only network cost as above.
            int ammo = _defense == null ? DefenseCore.AmmoNoRow : DefenseCore.AmmoState(_drone, DroneAutomationMod.DefenseSettings);
            _owner.SetCVar(DroneAutomationMod.DefenseAmmoCVar, ammo);
        }

        /// <summary>
        /// Deliberately EntityAlive.SetCVar and not Buffs.SetCustomVar. SetCustomVar GAINED a fifth
        /// parameter (_forceSendToClients) in V3.1, so a call compiled against 3.0.0 - which is what
        /// this mod builds against, per BUILD.md - emits a four-argument signature that does not exist
        /// on 3.1 and throws MissingMethodException every tick there. tools/check_game_versions.py
        /// caught exactly that. SetCVar is a two-argument wrapper that is byte-identical in 3.0.0 and
        /// 3.1, null-guards Buffs itself, and forwards with the same netSync default.
        ///
        /// Note this is the reverse of the usual compile-against-the-oldest rule: an added OPTIONAL
        /// parameter is a source-compatible change that is NOT binary compatible, and it breaks the
        /// old build on the NEW game.
        /// </summary>
        private static void PublishOne(EntityPlayer _owner, string _cvar, ItemValue _module)
        {
            _owner.SetCVar(_cvar, _module == null ? 1f : 0f);
        }

        private static ItemValue GetModule(ItemValue _droneItem, string _moduleName)
        {
            if (_droneItem == null) return null;

            int count = ModSlots.Count(_droneItem);
            for (int i = 0; i < count; i++)
            {
                ItemValue mod = ModSlots.At(_droneItem, i);
                if (mod == null || mod.IsEmpty() || mod.ItemClass == null) continue;
                if (mod.ItemClass.Name == _moduleName) return mod;
            }
            return null;
        }

        private static string DescribeMods(ItemValue _droneItem)
        {
            if (_droneItem == null) return "null";

            StringBuilder sb = new StringBuilder();
            int count = ModSlots.Count(_droneItem);
            for (int i = 0; i < count; i++)
            {
                ItemValue mod = ModSlots.At(_droneItem, i);
                if (mod == null || mod.IsEmpty()) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(mod.ItemClass?.Name ?? "?");
            }
            return sb.ToString();
        }

        /// <summary>Throttled to once every ~2s across all drones, so it does not flood the log.</summary>
        private static void Debug(EntityDrone _drone, string _msg)
        {
            if (!DroneAutomationMod.Debug) return;

            ulong now = GameTimer.Instance.ticks;
            if (now >= lastDebugTick && now - lastDebugTick < 40UL) return;
            lastDebugTick = now;

            Log.Out($"[DroneAutomation][drone {_drone.entityId}] {_msg}" + (patrolNote != null ? "  ||  patrol: " + patrolNote : ""));
        }
    }
}
