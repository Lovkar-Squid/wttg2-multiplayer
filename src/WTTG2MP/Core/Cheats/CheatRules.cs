using System;
using System.Collections.Generic;
using System.Globalization;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Core.Cheats
{
    /// <summary>Why the host refused a cheat (wire values; Ok = applied).</summary>
    public enum CheatReason : byte
    {
        Ok = 0,
        UnknownCheat = 1,
        CheatsOff = 2,
        NotLive = 3,
        Paused = 4,
        NightOver = 5,
        BadAmount = 6,
        Cooldown = 7,
        EnemyActive = 8,
        PowerOff = 9,
        PowerOn = 10,
        BeingHacked = 11,
        AnomaliesOff = 12,
        ThreatsNotActive = 13,
        AlreadyDone = 14,
        Failed = 15,
        NoAnswer = 16,
    }

    /// <summary>What the host knows about its world when a cheat is asked for.</summary>
    public struct CheatContext
    {
        /// <summary>The host allows cheats in this session (the lobby switch; in single player the config entry).</summary>
        public bool Enabled;
        /// <summary>The host's world is live.</summary>
        public bool Live;
        /// <summary>The host's game sits in the pause menu.</summary>
        public bool Paused;
        /// <summary>The enemy mutex is LOCKED (the night is over).</summary>
        public bool NightOver;
        public bool MutexIdle;
        public bool PowerOn;
        /// <summary>An enemy holds the power lock-out.</summary>
        public bool LockedOut;
        public bool BeingHacked;
        public bool AnomaliesOn;
        /// <summary>The night's threats have begun (StageManager's own flag).</summary>
        public bool ThreatsActive;
        /// <summary>"No threats" is on now.</summary>
        public bool NoThreatsOn;
    }

    public struct CheatVerdict
    {
        public CheatReason Reason;
        public string Detail;

        public bool Accepted { get { return Reason == CheatReason.Ok; } }

        public static CheatVerdict Ok() { return new CheatVerdict(); }

        public static CheatVerdict No(CheatReason r, string detail)
        {
            return new CheatVerdict { Reason = r, Detail = detail };
        }
    }

    /// <summary>
    /// Host side: decides whether a cheat may run now, for the hacker's own panel and for the Operator's requests alike
    /// (host authority). Checked in this order: a known cheat, cheats on, live, not paused, the night not over, the amount,
    /// the cooldown, then the cheat's gates against the host's world. The game side then runs it through the game's own
    /// managers and may still fail (a gate the game checks itself, e.g. no cult spawn for the hacker's room).
    /// </summary>
    public sealed class CheatValidator
    {
        readonly Dictionary<CheatId, double> lastUsed = new Dictionary<CheatId, double>();

        public double CooldownLeft(CheatId id, double now)
        {
            CheatDef d = CheatTable.Get(id);
            double t;
            if (d == null || !lastUsed.TryGetValue(id, out t)) return 0;
            return Math.Max(0, d.Cooldown - (now - t));
        }

        /// <summary>Starts the cheat's cooldown; call after it ran.</summary>
        public void Commit(CheatId id, double now) { lastUsed[id] = now; }

        public void Reset() { lastUsed.Clear(); }

        public CheatVerdict Validate(CheatId id, int amount, CheatContext c, double now)
        {
            CheatDef d = CheatTable.Get(id);
            if (d == null) return CheatVerdict.No(CheatReason.UnknownCheat, null);
            if (!c.Enabled) return CheatVerdict.No(CheatReason.CheatsOff, null);
            if (!c.Live) return CheatVerdict.No(CheatReason.NotLive, null);
            if (c.Paused) return CheatVerdict.No(CheatReason.Paused, null);
            if (c.NightOver) return CheatVerdict.No(CheatReason.NightOver, null);
            if (!AmountOk(d, amount)) return CheatVerdict.No(CheatReason.BadAmount, AmountText(d));
            double left = CooldownLeft(id, now);
            if (left > 0) return CheatVerdict.No(CheatReason.Cooldown, ((int)Math.Ceiling(left)).ToString(CultureInfo.InvariantCulture) + " s");

            CheatGate g = d.Gates;
            if ((g & CheatGate.Anomalies) != 0 && !c.AnomaliesOn) return CheatVerdict.No(CheatReason.AnomaliesOff, null);
            if ((g & CheatGate.MutexIdle) != 0 && !c.MutexIdle) return CheatVerdict.No(CheatReason.EnemyActive, null);
            if ((g & CheatGate.NotLockedOut) != 0 && c.LockedOut) return CheatVerdict.No(CheatReason.EnemyActive, "the power is locked out");
            if ((g & CheatGate.PowerOn) != 0 && !c.PowerOn) return CheatVerdict.No(CheatReason.PowerOff, null);
            if ((g & CheatGate.PowerOff) != 0 && c.PowerOn) return CheatVerdict.No(CheatReason.PowerOn, null);
            if ((g & CheatGate.NotHacked) != 0 && c.BeingHacked) return CheatVerdict.No(CheatReason.BeingHacked, null);
            if ((g & CheatGate.ThreatsActive) != 0 && !c.ThreatsActive) return CheatVerdict.No(CheatReason.ThreatsNotActive, null);
            if (id == CheatId.NoThreats && (amount != 0) == c.NoThreatsOn)
                return CheatVerdict.No(CheatReason.AlreadyDone, c.NoThreatsOn ? "already on" : "already off");
            return CheatVerdict.Ok();
        }

        public static bool AmountOk(CheatDef d, int amount)
        {
            if (d.MinAmount == 0 && d.MaxAmount == 0) return amount == 0;
            if (amount < d.MinAmount || amount > d.MaxAmount) return false;
            if (d.Id == CheatId.FreeItem) return CheatTable.IsItem(amount);
            return true;
        }

        static string AmountText(CheatDef d)
        {
            if (d.MinAmount == 0 && d.MaxAmount == 0) return "takes no amount";
            if (d.Id == CheatId.FreeItem) return "not a listed item";
            return d.MinAmount.ToString(CultureInfo.InvariantCulture) + "-" + d.MaxAmount.ToString(CultureInfo.InvariantCulture);
        }

        public static string Describe(CheatReason r)
        {
            switch (r)
            {
                case CheatReason.Ok: return "done";
                case CheatReason.UnknownCheat: return "unknown cheat";
                case CheatReason.CheatsOff: return "cheats are off in this session";
                case CheatReason.NotLive: return "not in a game";
                case CheatReason.Paused: return "the game is paused";
                case CheatReason.NightOver: return "the night is over";
                case CheatReason.BadAmount: return "amount out of range";
                case CheatReason.Cooldown: return "cooling down";
                case CheatReason.EnemyActive: return "not while a threat is running";
                case CheatReason.PowerOff: return "the power is out";
                case CheatReason.PowerOn: return "the power is on";
                case CheatReason.BeingHacked: return "the hacker is being hacked";
                case CheatReason.AnomaliesOff: return "anomalies are off";
                case CheatReason.ThreatsNotActive: return "the night's threats have not begun yet";
                case CheatReason.AlreadyDone: return "nothing to do";
                case CheatReason.Failed: return "the game refused it";
                case CheatReason.NoAnswer: return "no answer from the host";
                default: return "refused";
            }
        }

        /// <summary>The refusal as one line ("Hitman (Lucas): not while a threat is running").</summary>
        public static string Refusal(CheatId id, CheatReason r, string detail)
        {
            CheatDef d = CheatTable.Get(id);
            return (d != null ? d.Label : "Cheat") + ": " + Describe(r) + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")");
        }
    }

    /// <summary>
    /// Guest side: numbers the cheat requests, keeps the open ones and matches the host's answers; a request without an
    /// answer after <see cref="Timeout"/> seconds (session lost) is answered NoAnswer by <see cref="Expire"/>.
    /// </summary>
    public sealed class CheatTracker
    {
        public double Timeout = 10.0;

        readonly Dictionary<ushort, KeyValuePair<CheatRequestMsg, double>> open = new Dictionary<ushort, KeyValuePair<CheatRequestMsg, double>>();
        readonly List<ushort> scratch = new List<ushort>();
        ushort nextId = 1;

        public int OpenCount { get { return open.Count; } }

        public bool IsOpen(CheatId id)
        {
            foreach (KeyValuePair<CheatRequestMsg, double> kv in open.Values) if (kv.Key.Cheat == id) return true;
            return false;
        }

        public CheatRequestMsg Create(CheatId id, int amount, double now)
        {
            ushort n = nextId++;
            if (nextId == 0) nextId = 1;
            var r = new CheatRequestMsg { Id = n, Cheat = id, Amount = amount };
            open[n] = new KeyValuePair<CheatRequestMsg, double>(r, now);
            return r;
        }

        /// <summary>The request a result answers (null for an unknown or late result).</summary>
        public CheatRequestMsg Match(CheatResultMsg res)
        {
            KeyValuePair<CheatRequestMsg, double> kv;
            if (res == null || !open.TryGetValue(res.Id, out kv)) return null;
            open.Remove(res.Id);
            return kv.Key;
        }

        public List<CheatRequestMsg> Expire(double now)
        {
            var gone = new List<CheatRequestMsg>();
            if (open.Count == 0) return gone;
            scratch.Clear();
            foreach (KeyValuePair<ushort, KeyValuePair<CheatRequestMsg, double>> kv in open)
                if (now - kv.Value.Value > Timeout) scratch.Add(kv.Key);
            foreach (ushort id in scratch)
            {
                gone.Add(open[id].Key);
                open.Remove(id);
            }
            return gone;
        }

        public void Clear() { open.Clear(); }
    }

    /// <summary>The last cheat lines, newest last (both players' panels and the console's cheat tab show them).</summary>
    public sealed class CheatHistory
    {
        public const int Max = 30;
        readonly List<string> lines = new List<string>();

        public IList<string> Lines { get { return lines; } }
        public int Added { get; private set; }

        public void Add(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            lines.Add(line.Length > 200 ? line.Substring(0, 200) : line);
            while (lines.Count > Max) lines.RemoveAt(0);
            Added++;
        }

        public void Clear() { lines.Clear(); }
    }
}
