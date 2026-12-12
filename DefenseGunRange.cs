using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DroneAutomation
{
    /// <summary>
    /// Makes the drone gun's shots travel as far as Auto-Defense picks targets.
    ///
    /// MachineGunWeapon._fireWeapon takes the length of its raycast from the MaxRange passive on the
    /// drone item, and that lookup counts every module fitted to the drone. Vanilla's Stun module sets
    /// MaxRange to 2 and its Medic module sets it to 4 (their OWN reach), so with either one fitted the
    /// gun's shots ended 2 or 4 m out while Auto-Defense went on firing at targets 15 m away. And the
    /// Antenna widened targeting to 24 m while the gun kept its 15.
    ///
    /// Only the number the gun uses is replaced, and only while DefenseCore is firing: the item and its
    /// passives are untouched, so the Stun and Medic modules keep their vanilla reach.
    /// </summary>
    internal static class DefenseGunRange
    {
        // Firing is synchronous on the main thread, so one static set around the call is enough.
        private static float current;

        /// <summary>Fire one shot that travels up to this many metres.</summary>
        public static void Fire(DroneWeapons.MachineGunWeapon _weapon, EntityAlive _target, float _metres)
        {
            current = _metres;
            try { _weapon.Fire(_target); }
            finally { current = 0f; }
        }

        /// <summary>Called from inside _fireWeapon with the range vanilla worked out.</summary>
        public static float Resolve(float _vanilla) => current > 0f ? current : _vanilla;

        /// <summary>Patched by hand, not by attribute: if a game update moves this code, the gun falls
        /// back to vanilla's range with a warning instead of taking every module down with it.</summary>
        public static void Install(Harmony _harmony)
        {
            try
            {
                MethodInfo fire = AccessTools.Method(typeof(DroneWeapons.MachineGunWeapon), "_fireWeapon");
                if (fire == null) { Warn("the drone gun's firing method was not found"); return; }
                _harmony.Patch(fire, transpiler: new HarmonyMethod(typeof(DefenseGunRange), nameof(Transpile)));
            }
            catch (Exception e) { Warn(e.GetBaseException().Message); }
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> _code)
        {
            var code = new List<CodeInstruction>(_code);
            // Looked up by name at run time: the compiler would bake in the number from the game build
            // this was compiled against, and enum values can shift between builds. Convert, not a cast:
            // the enum is byte-backed, and unboxing a byte as an int throws.
            int maxRange = Convert.ToInt32(Enum.Parse(typeof(PassiveEffects), nameof(PassiveEffects.MaxRange)));
            for (int i = 0; i < code.Count; i++)
            {
                if (!code[i].LoadsConstant(maxRange)) continue;
                for (int j = i + 1; j < code.Count; j++)
                {
                    if (!(code[j].operand is MethodInfo m) || m.DeclaringType != typeof(EffectManager)) continue;
                    if (m.Name != nameof(EffectManager.GetValue) || m.ReturnType != typeof(float)) break;
                    code.Insert(j + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DefenseGunRange), nameof(Resolve))));
                    return code;
                }
            }
            Warn("the drone gun's range lookup was not found");
            return code;
        }

        private static void Warn(string _why) =>
            Log.Warning("[DroneAutomation] Auto-Defense: could not set the drone gun's range (" + _why
                        + "). A fitted Stun or Medic module will cut its shots short.");
    }
}
