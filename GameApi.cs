// SPDX-License-Identifier: MIT
// SHARED-CANONICAL: GameApi -- edit 7dtd-mods/shared/GameApi.cs, then `tools/sync_shared.py --write`.
// Version-tolerant wrappers for the game methods V3.5.0 re-signed. Call GameLog.Error / GameLog.Exception,
// never Log.Error / Log.Exception directly, in any mod that claims 3.5. Proven 2026-12-02 on 3.4 b10 + 3.5 b10.
// Callers in shared/: RadialSlices, ToolTurn, ChoreSettings, XUiReplay. A mod carrying any of them must carry
// this file too, or a sync leaves it unable to compile. GameBuffs.AddBuffCompat (12-05) covers AddBuff the same way.
//
// WHY: 3.5 gave Log.Error / Log.Exception / EntityBuffs.AddBuff extra OPTIONAL parameters. Optional
// parameters exist only at compile time: a DLL built against 3.4 references `Log.Error(string)`, and
// 3.5 has no method with that exact signature, so Mono throws MissingMethodException when it JITs ANY
// method containing the call (every InitMod with a catch block). A DLL built against 3.5 fails on 3.4
// the other way round. Binding once by reflection to whichever shape this game has fixes both.
using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace TehAon.Compat
{
    public static class GameLog
    {
        static readonly Action<string> error = Bind<Action<string>>(typeof(global::Log), "Error", typeof(string));
        static readonly Action<Exception> exception = Bind<Action<Exception>>(typeof(global::Log), "Exception", typeof(Exception));

        public static void Error(string msg)
        {
            if (error != null) error(msg); else global::Log.Warning("ERR " + msg);
        }

        // 3.4 and older also had Log.Error(format, params object[]); 3.5 removed it. Same text, formatted here.
        public static void Error(string format, params object[] args)
        {
            string msg;
            try { msg = args == null || args.Length == 0 ? format : string.Format(format, args); }
            catch (FormatException) { msg = format; }
            Error(msg);
        }

        public static void Exception(Exception e)
        {
            if (exception != null) exception(e); else global::Log.Warning("EXC " + e);
        }

        public static void Out(string msg) => global::Log.Out(msg);
        public static void Warning(string msg) => global::Log.Warning(msg);

        // Static method `name` whose leading parameters are `lead` and whose remaining parameters are all
        // optional (filled with their declared defaults). Exact match preferred, then the shortest tail.
        internal static TDelegate Bind<TDelegate>(Type type, string name, params Type[] lead) where TDelegate : Delegate
        {
            try
            {
                var m = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(x => x.Name == name)
                    .Select(x => (x, ps: x.GetParameters()))
                    .Where(t => t.ps.Length >= lead.Length
                        && t.ps.Take(lead.Length).Select(p => p.ParameterType).SequenceEqual(lead)
                        && t.ps.Skip(lead.Length).All(p => p.IsOptional && !p.ParameterType.IsByRef))
                    .OrderBy(t => t.ps.Length).FirstOrDefault();
                if (m.x == null) return null;
                var args = lead.Select((t, i) => Expression.Parameter(t, "a" + i)).ToArray();
                var call = Expression.Call(m.x, args.Cast<Expression>().Concat(
                    m.ps.Skip(lead.Length).Select(p => (Expression)Expression.Constant(
                        p.DefaultValue == DBNull.Value ? null : p.DefaultValue, p.ParameterType))));
                return Expression.Lambda<TDelegate>(call, args).Compile();
            }
            catch (Exception e)
            {
                global::Log.Warning($"[TehAon.Compat] could not bind {type.Name}.{name}: {e.Message}");
                return null;
            }
        }
    }

    // EntityBuffs.AddBuff: 3.5 appended `string _instigatorItemName = null` to both overloads, so a DLL that
    // calls AddBuff(name) built against one version throws MissingMethodException on the other. Call
    // `buffs.AddBuffCompat(name)` instead (needs `using TehAon.Compat;`). Same name would not work: an
    // instance method always wins over an extension method.
    public static class GameBuffs
    {
        static readonly Func<EntityBuffs, string, EntityBuffs.BuffStatus> addBuff = BindAddBuff();

        public static EntityBuffs.BuffStatus AddBuffCompat(this EntityBuffs buffs, string name)
        {
            if (addBuff == null)
            {
                global::Log.Warning("[TehAon.Compat] no EntityBuffs.AddBuff(string, ...) in this game - buff " + name + " not added.");
                return EntityBuffs.BuffStatus.FailedInvalidName;
            }
            return addBuff(buffs, name);
        }

        static Func<EntityBuffs, string, EntityBuffs.BuffStatus> BindAddBuff()
        {
            try
            {
                var m = typeof(EntityBuffs).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(x => x.Name == "AddBuff" && x.ReturnType == typeof(EntityBuffs.BuffStatus))
                    .Select(x => (x, ps: x.GetParameters()))
                    .Where(t => t.ps.Length >= 1 && t.ps[0].ParameterType == typeof(string)
                        && t.ps.Skip(1).All(p => p.IsOptional && !p.ParameterType.IsByRef))
                    .OrderBy(t => t.ps.Length).FirstOrDefault();
                if (m.x == null) return null;
                var self = Expression.Parameter(typeof(EntityBuffs), "buffs");
                var name = Expression.Parameter(typeof(string), "name");
                var call = Expression.Call(self, m.x, new Expression[] { name }.Concat(
                    m.ps.Skip(1).Select(p => (Expression)Expression.Constant(
                        p.DefaultValue == DBNull.Value ? null : p.DefaultValue, p.ParameterType))));
                return Expression.Lambda<Func<EntityBuffs, string, EntityBuffs.BuffStatus>>(call, self, name).Compile();
            }
            catch (Exception e)
            {
                global::Log.Warning($"[TehAon.Compat] could not bind EntityBuffs.AddBuff: {e.Message}");
                return null;
            }
        }
    }
}
