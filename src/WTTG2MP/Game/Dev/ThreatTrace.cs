using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WTTG2MP.Game.Dev
{
    /// <summary>
    /// The M4 logging run (-mp-trace-threats): every method of the enemy classes logs its calls as "TRACE" lines with the
    /// game time, so the call orders that are wired in the scenes and animations (BeginPatrolEvents, patrol point events,
    /// animation events) can be read from the log of a real run. Per-frame methods are left out. Dev only.
    /// </summary>
    internal static class ThreatTrace
    {
        static readonly Type[] Types =
        {
            typeof(HitManManager), typeof(HitmanBehaviour), typeof(HitmanPatrolBehaviour), typeof(HitmanProxyBehaviour),
            typeof(HitmanSpawnTrigger), typeof(EnemyHotZoneTrigger), typeof(PatrolPointDefinition),
            typeof(CultManager), typeof(CultSpawner), typeof(CultSeeAndHideSpawn), typeof(CultShowAndHideSpawn),
            typeof(CultMaleBehaviour), typeof(CultFemaleBehaviour),
            typeof(DollMakerManager), typeof(DollMakerBehaviour), typeof(DollMakerMarkerBehaviour),
            typeof(PoliceManager), typeof(SwatManBehaviour),
            typeof(BreatherManager), typeof(BreatherBehaviour), typeof(BreatherPatrolBehaviour),
            typeof(BreatherDoorMechBehaviour), typeof(BreatherLeftDoorMechBehaviour),
        };

        static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.Ordinal)
        {
            "Update", "LateUpdate", "FixedUpdate", "OnTriggerStay", "OnDrawGizmos", "OnGUI", "Awake", "OnDestroy",
        };

        public static int Lines { get; private set; }

        public static void Install(Harmony harmony)
        {
            MethodInfo post = AccessTools.Method(typeof(ThreatTrace), "Postfix");
            int n = 0;
            foreach (Type t in Types)
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (m.IsAbstract || m.IsGenericMethodDefinition || m.ContainsGenericParameters || m.GetMethodBody() == null) continue;
                    if (Skipped.Contains(m.Name) || m.Name.StartsWith("get_", StringComparison.Ordinal) || m.Name.StartsWith("set_", StringComparison.Ordinal) || m.Name.IndexOf('<') >= 0) continue;
                    try
                    {
                        harmony.Patch(m, null, new HarmonyMethod(post));
                        n++;
                    }
                    catch (Exception e)
                    {
                        MpLog.Warn("trace: could not patch " + t.Name + "." + m.Name + ": " + e.Message);
                    }
                }
            }
            MpLog.Info("threat trace on: " + n + " methods of " + Types.Length + " enemy classes log their calls");
        }

        static void Postfix(MethodBase __originalMethod, object __instance, object[] __args)
        {
            if (Lines >= 20000) return;
            Lines++;
            string args = "";
            if (__args != null)
            {
                foreach (object a in __args)
                {
                    if (a is string || a is int || a is float || a is bool || a is Enum) args += (args.Length > 0 ? ", " : "") + a;
                    else if (a is UnityEngine.Object) args += (args.Length > 0 ? ", " : "") + ((UnityEngine.Object)a).name;
                }
            }
            var c = __instance as Component;
            MpLog.Info("TRACE t=" + Time.time.ToString("0.00") + " " + __originalMethod.DeclaringType.Name + "." + __originalMethod.Name
                + "(" + args + ")" + (c != null ? " on " + c.name : "") + " enemy=" + EnemyManager.State);
        }
    }
}
