using System;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Versus
{
    /// <summary>
    /// The subtle cue before a lethal attack (owner answer Q5, 10 Nov 2026): never a text that names it; a faint in-world sign (a
    /// quiet sound or a short flicker) with a random lead of <see cref="VersusSettings.CueLeadMin"/>..<see cref="VersusSettings.CueLeadMax"/>
    /// seconds, and <see cref="VersusSettings.NoCuePercent"/> of the attacks without any sign. Drawn from a seed, the victim's side
    /// and the attack's number. The game passes a cue seed the victim's side makes and never sends (review M8 L-1: the shared race
    /// seed would let the attacker compute which attack comes without a sign); the tests (and a smoke) pass a fixed one.
    /// </summary>
    public static class VersusCue
    {
        const int Purpose = 2;

        public static CuePlan Plan(uint seed, VersusSide victim, int index, VersusSettings settings)
        {
            VersusSettings s = (settings ?? new VersusSettings()).Clamped();
            if (!s.Cue) return new CuePlan();
            VersusRandom r = VersusRandom.For(seed, victim, Purpose, index);
            if (r.Next(100) < s.NoCuePercent) return new CuePlan();
            double lead = s.CueLeadMin + r.NextDouble() * (s.CueLeadMax - s.CueLeadMin);
            lead = Math.Round(lead, 1);
            var sign = r.Next(2) == 0 ? CueSign.Sound : CueSign.Flicker;
            return new CuePlan { Show = true, Lead = lead, Sign = (byte)sign };
        }

        /// <summary>The planner for the engine that runs in the victim's world.</summary>
        public static CuePlanner Planner(uint seed, VersusSide victim, VersusSettings settings)
        {
            VersusSettings s = (settings ?? new VersusSettings()).Clamped();
            return (card, index) => Plan(seed, victim, index, s);
        }
    }
}
