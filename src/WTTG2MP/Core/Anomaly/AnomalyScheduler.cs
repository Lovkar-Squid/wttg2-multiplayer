using System;
using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>What the host's world looks like this frame, as far as the anomalies care (all inputs, no game types).</summary>
    public sealed class AnomalyWorld
    {
        /// <summary>Host seconds (monotonic).</summary>
        public double Now;
        public bool Live = true;
        /// <summary>The guest's operator console is on (it acknowledged with ConsoleOn).</summary>
        public bool ConsoleOn = true;
        public int Hour = 10, Minute;
        /// <summary>The enemy mutex is not IDLE (a real threat runs): no spawns, the danger clock stops (R53).</summary>
        public bool ThreatRunning;
        /// <summary>The enemy mutex is LOCKED: the night is over.</summary>
        public bool Locked;
        /// <summary>The apartment's breaker has power (breaker cameras show a picture).</summary>
        public bool PowerOn = true;
        /// <summary>An area is lit in the host's world (colour anomalies); null = every non-night area is lit.</summary>
        public Func<string, bool> AreaLit;
        /// <summary>An area where a Figure must not be (the hacker is there, or a threat actor); null = none.</summary>
        public Func<string, bool> FigureBlocked;
        /// <summary>A door target is closed in the host's world; null = all closed.</summary>
        public Func<string, bool> DoorClosed;

        /// <summary>0 at 10 PM, 1 at 4 AM (the game's hour index counts 10 for 10 PM and 16 for 4 AM).</summary>
        public double NightFraction
        {
            get { return Math.Max(0, Math.Min(1, ((Hour * 60 + Minute) - 600) / 360.0)); }
        }

        /// <summary>4 AM: the night is over, no more spawns.</summary>
        public bool NightOver { get { return Hour >= 16; } }

        public bool Lit(string area)
        {
            if (AnomalyCatalog.IsNightArea(area)) return false;
            return AreaLit == null || AreaLit(area);
        }
    }

    /// <summary>
    /// When the next anomaly comes and which one (plan "Pacing", decisions R53; host only, deterministic with a seed): a grace
    /// period after the console comes on, then an interval that shrinks over the night with +-25 % jitter and a minimum
    /// spacing; no spawn while a real threat runs and for 60 s after; at most one anomaly per object, two per area, one camera
    /// fault; the same object not again within 10 minutes; no type more than 25 % of the night; nothing on an area whose
    /// cameras all lost their signal; colour only where it is lit; a Figure never where the hacker or a threat is; stops at
    /// 4 AM and when the night is over.
    /// </summary>
    public sealed class AnomalyScheduler
    {
        public const double QuietAfterThreat = 60;
        public const double RepeatBlock = 600;
        public const int MaxPerArea = 2;
        public const double MaxTypeShare = 0.25;

        readonly PresetRules rules;
        readonly AnomalyCatalog catalog;
        readonly Random rng;
        readonly Dictionary<string, double> lastUsed = new Dictionary<string, double>();
        readonly Dictionary<AnomalyType, int> typeCounts = new Dictionary<AnomalyType, int>();
        double engagedAt = -1;
        double nextAt = -1;
        double lastSpawnAt = double.MinValue;
        double quietFrom = double.MinValue;
        bool wasThreat;

        public AnomalyScheduler(PresetRules rules, AnomalyCatalog catalog, int seed)
        {
            this.rules = rules;
            this.catalog = catalog;
            rng = new Random(seed);
        }

        public PresetRules Rules { get { return rules; } }
        public int Total { get; private set; }
        /// <summary>When the next spawn is due (host seconds; -1 before the console is on).</summary>
        public double NextAt { get { return nextAt; } }
        public bool Engaged { get { return engagedAt >= 0; } }
        /// <summary>No spawn before this (a threat ended, or an escalation paused the spawns).</summary>
        public double QuietUntil { get { return quietFrom; } }

        public int TypeCount(AnomalyType t)
        {
            int n;
            return typeCounts.TryGetValue(t, out n) ? n : 0;
        }

        /// <summary>Pauses spawns until <paramref name="until"/> (an escalation: until the threat ends + 60 s).</summary>
        public void PauseUntil(double until)
        {
            if (until > quietFrom) quietFrom = until;
        }

        /// <summary>Remembers that <paramref name="key"/> was used now (an anomaly on it ended), for the 10-minute block.</summary>
        public void Used(string key, double now)
        {
            if (!string.IsNullOrEmpty(key)) lastUsed[key] = now;
        }

        /// <summary>Follows the world: the console coming on starts the grace period; a threat's end starts the 60 s quiet.</summary>
        public void Observe(AnomalyWorld w)
        {
            if (w.ConsoleOn && engagedAt < 0)
            {
                engagedAt = w.Now;
                nextAt = w.Now + rules.GraceSeconds;
            }
            if (w.ThreatRunning) wasThreat = true;
            else if (wasThreat)
            {
                wasThreat = false;
                PauseUntil(w.Now + QuietAfterThreat);
            }
        }

        /// <summary>Why no anomaly may spawn now (null = one may).</summary>
        public string Blocked(AnomalyWorld w)
        {
            if (!w.Live) return "not live";
            if (engagedAt < 0) return "the console is not on";
            if (w.Locked) return "the night is over";
            if (w.NightOver) return "4 AM";
            if (w.ThreatRunning) return "a threat runs";
            if (w.Now < quietFrom) return "quiet after a threat";
            if (w.Now < nextAt) return "not due";
            if (w.Now - lastSpawnAt < rules.MinSpacing) return "spacing";
            return null;
        }

        /// <summary>The next anomaly, or null when none is due or none fits. <paramref name="active"/> = the live anomalies.</summary>
        public AnomalyInfo Next(AnomalyWorld w, IList<ActiveAnomaly> active, uint id)
        {
            Observe(w);
            if (Blocked(w) != null) return null;
            AnomalyInfo a = Pick(w, active, id, false) ?? Pick(w, active, id, true);
            if (a == null)
            {
                nextAt = w.Now + 5; // nothing fits right now: look again shortly
                return null;
            }
            Spawned(a, w.Now);
            return a;
        }

        /// <summary>Books a spawn (also a forced one): counts its type and schedules the next.</summary>
        public void Spawned(AnomalyInfo a, double now)
        {
            Total++;
            typeCounts[a.Type] = TypeCount(a.Type) + 1;
            lastSpawnAt = now;
            double jitter = 0.75 + 0.5 * rng.NextDouble();
            nextAt = now + Math.Max(rules.MinSpacing, rules.Interval(NightFractionAt) * jitter);
        }

        double NightFractionAt { get; set; }

        /// <summary>Picks a type (equal chance among the types that have a candidate), then a target and a variant.</summary>
        public AnomalyInfo Pick(AnomalyWorld w, IList<ActiveAnomaly> active, uint id, bool ignoreShare)
        {
            NightFractionAt = w.NightFraction;
            var byType = new Dictionary<AnomalyType, List<Candidate>>();
            var busy = new HashSet<string>();
            var perArea = new Dictionary<string, int>();
            bool faultActive = false;
            foreach (ActiveAnomaly a in active)
            {
                busy.Add(a.Info.Target);
                if (!string.IsNullOrEmpty(a.Info.Extra)) busy.Add(a.Info.Extra);
                int n;
                perArea.TryGetValue(a.Info.Area, out n);
                perArea[a.Info.Area] = n + 1;
                if (a.Info.Type == AnomalyType.CameraFault) faultActive = true;
            }
            for (int ti = 1; ti <= (int)AnomalyType.Strange; ti++)
            {
                var type = (AnomalyType)ti;
                if (type == AnomalyType.CameraFault && faultActive) continue;
                if (!ignoreShare && Total > 0 && TypeCount(type) + 1 > Math.Max(1.0, MaxTypeShare * (Total + 1))) continue;
                foreach (AnomalyTarget t in catalog.Targets)
                {
                    if (!catalog.Allows(type, t, rules)) continue;
                    if (busy.Contains(t.Key) || RecentlyUsed(t.Key, w.Now)) continue;
                    int inArea;
                    perArea.TryGetValue(t.Area, out inArea);
                    if (inArea >= MaxPerArea) continue;
                    if (!AnySignal(t, w.PowerOn)) continue;
                    if (type == AnomalyType.Figure && w.FigureBlocked != null && w.FigureBlocked(t.Area)) continue;
                    if (type == AnomalyType.Door && w.DoorClosed != null && !w.DoorClosed(t.Key)) continue;
                    if (type == AnomalyType.Changed && !w.Lit(t.Area)) continue;
                    string extra = "";
                    if (type == AnomalyType.Extra)
                    {
                        List<AnomalyTarget> spots = catalog.SpotsFor(t);
                        spots.RemoveAll(s => busy.Contains(s.Key));
                        if (spots.Count == 0) continue;
                        extra = spots[rng.Next(spots.Count)].Key;
                    }
                    List<Candidate> l;
                    if (!byType.TryGetValue(type, out l)) byType[type] = l = new List<Candidate>();
                    l.Add(new Candidate { Target = t, Extra = extra });
                }
            }
            if (byType.Count == 0) return null;
            var types = new List<AnomalyType>(byType.Keys);
            types.Sort();
            AnomalyType pick = types[rng.Next(types.Count)];
            List<Candidate> cands = byType[pick];
            Candidate c = cands[rng.Next(cands.Count)];
            byte variant;
            string extraOut = c.Extra;
            if (!PickVariant(pick, c.Target, w, ref extraOut, out variant)) return null;
            return new AnomalyInfo
            {
                Id = id,
                Type = pick,
                Variant = variant,
                Area = c.Target.Area,
                Target = c.Target.Key,
                Extra = extraOut ?? "",
                Seed = rng.Next(),
                SpawnedAt = (float)w.Now,
            };
        }

        struct Candidate
        {
            public AnomalyTarget Target;
            public string Extra;
        }

        bool PickVariant(AnomalyType type, AnomalyTarget t, AnomalyWorld w, ref string extra, out byte variant)
        {
            var ok = new List<byte>();
            for (byte v = 0; v < AnomalyVariant.Count(type); v++)
            {
                if (!AnomalyCatalog.VariantAllowed(type, v, rules)) continue;
                if (AnomalyVariant.NeedsLight(type, v) && !w.Lit(t.Area)) continue;
                ok.Add(v);
            }
            variant = 0;
            if (ok.Count == 0) return false;
            variant = ok[rng.Next(ok.Count)];
            if (type == AnomalyType.CameraFault && variant == AnomalyVariant.FaultWrongRoom)
            {
                // camera A shows camera B: B must have a picture and be another camera
                string a = t.Cameras.Length > 0 ? t.Cameras[0] : "";
                var others = new List<string>();
                foreach (string c in catalog.CameraNames)
                    if (c != a && catalog.HasSignal(c, w.PowerOn)) others.Add(c);
                if (others.Count == 0) variant = AnomalyVariant.FaultStatic;
                else extra = others[rng.Next(others.Count)];
            }
            return true;
        }

        bool RecentlyUsed(string key, double now)
        {
            double t;
            return lastUsed.TryGetValue(key, out t) && now - t < RepeatBlock;
        }

        bool AnySignal(AnomalyTarget t, bool powerOn)
        {
            foreach (string c in t.Cameras)
                if (catalog.HasSignal(c, powerOn)) return true;
            return false;
        }
    }
}
