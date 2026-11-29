using System;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Core.Avatar
{
    /// <summary>Which player a model shows.</summary>
    public enum LookId : byte { Hacker, Guard }

    /// <summary>
    /// The colours of one player's model (decisions R84): the jacket, the shirt and the hair. A null hair keeps the model's
    /// own (near-black) hair. Lucas Holmes (the hitman) wears a black suit, a white shirt and no hair, so every look keeps
    /// clear of black suits and white shirts.
    /// </summary>
    public sealed class PlayerLook
    {
        public LookId Id;
        public UiColor Suit;
        public UiColor Shirt;
        public UiColor? Hair;

        public PlayerLook Clone() { return (PlayerLook)MemberwiseClone(); }

        /// <summary>A stable key of the colours (the recoloured textures are cached per key).</summary>
        public string Key()
        {
            return Id + ":" + Suit + Shirt + (Hair.HasValue ? Hair.Value.ToString() : "-");
        }
    }

    /// <summary>The two looks and how a session picks one. Change the colours here or in the config ([PlayerModel]).</summary>
    public static class PlayerLooks
    {
        /// <summary>The hacker (the host in modes E and A): a burgundy jacket, a charcoal shirt, the model's own black hair.</summary>
        public static PlayerLook Hacker()
        {
            return new PlayerLook { Id = LookId.Hacker, Suit = UiColor.Hex("#6A1E28"), Shirt = UiColor.Hex("#3C4048"), Hair = null };
        }

        /// <summary>The guard (the friend in mode A): a navy jacket, a light blue shirt, short dark brown hair (owner, 11 Oct 2026).</summary>
        public static PlayerLook Guard()
        {
            return new PlayerLook { Id = LookId.Guard, Suit = UiColor.Hex("#1E2E52"), Shirt = UiColor.Hex("#B4C8DE"), Hair = UiColor.Hex("#2E1C10") };
        }

        /// <summary>The host plays the hacker in every mode with a hacker; the guest is the guard (or the operator, who is never seen).</summary>
        public static LookId ForPlayer(bool host) { return host ? LookId.Hacker : LookId.Guard; }

        /// <summary>
        /// A look with optional colour overrides ("#RRGGBB"; empty or invalid keeps the default, "keep" for the hair keeps the
        /// model's own). <paramref name="error"/> names the first bad entry.
        /// </summary>
        public static PlayerLook With(PlayerLook look, string suit, string shirt, string hair, out string error)
        {
            error = null;
            PlayerLook l = look.Clone();
            UiColor c;
            if (TryColor(suit, out c, ref error, "suit")) l.Suit = c;
            if (TryColor(shirt, out c, ref error, "shirt")) l.Shirt = c;
            if (hair != null && hair.Trim().Equals("keep", StringComparison.OrdinalIgnoreCase)) l.Hair = null;
            else if (TryColor(hair, out c, ref error, "hair")) l.Hair = c;
            return l;
        }

        static bool TryColor(string s, out UiColor c, ref string error, string what)
        {
            c = default(UiColor);
            if (string.IsNullOrEmpty(s) || s.Trim().Length == 0) return false;
            string h = s.Trim();
            if (!h.StartsWith("#", StringComparison.Ordinal) || h.Length != 7)
            {
                if (error == null) error = what + " '" + s + "' is not #RRGGBB";
                return false;
            }
            try
            {
                c = UiColor.Hex(h);
                return true;
            }
            catch (FormatException)
            {
                if (error == null) error = what + " '" + s + "' is not #RRGGBB";
                return false;
            }
        }
    }

    /// <summary>
    /// Recolours the model's textures per look, pixel by pixel, keeping the fabric's shading (decisions R84). Body texture:
    /// near-black, unsaturated pixels are the suit (jacket, trousers, tie), bright unsaturated ones the shirt; skin and
    /// everything else stay. The shoes share the suit's black, so their part of the texture (<see cref="ShoeBox"/>) is left
    /// alone. Head texture: dark, not reddish pixels are the hair (and the brows), recoloured only when the look has a hair
    /// colour.
    /// </summary>
    public static class Recolor
    {
        public enum Region : byte { Keep, Suit, Shirt, Hair }

        /// <summary>The shoes in the body texture (u0, v0, u1, v1; v from the bottom), measured on the model's atlas.</summary>
        public static readonly float[] ShoeBox = { 0.64f, 0.39f, 1.0f, 0.74f };

        /// <summary>The suit's typical brightness: a suit pixel this bright becomes the look's colour exactly.</summary>
        public const float SuitRef = 0.07f;
        /// <summary>The hair's typical brightness.</summary>
        public const float HairRef = 0.09f;
        /// <summary>The brightest a hair pixel gets, as a multiple of the look's hair colour.</summary>
        public const float HairMaxShade = 1.4f;

        public static float Luma(float r, float g, float b) { return 0.299f * r + 0.587f * g + 0.114f * b; }

        public static float Saturation(float r, float g, float b)
        {
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            return max < 1e-4f ? 0f : (max - min) / max;
        }

        public static Region ClassifyBody(float r, float g, float b, float u, float v)
        {
            float l = Luma(r, g, b), s = Saturation(r, g, b);
            if (u >= ShoeBox[0] && u <= ShoeBox[2] && v >= ShoeBox[1] && v <= ShoeBox[3]) return Region.Keep;
            if (l < 0.3f && s < 0.35f) return Region.Suit;
            if (l > 0.55f && s < 0.16f) return Region.Shirt;
            return Region.Keep;
        }

        public static Region ClassifyHead(float r, float g, float b)
        {
            float l = Luma(r, g, b);
            if (l < 0.2f && r - b < 0.12f) return Region.Hair;
            return Region.Keep;
        }

        /// <summary>The new colour of a pixel of <paramref name="region"/>; shading is kept as the brightness ratio.</summary>
        public static void Apply(Region region, PlayerLook look, ref float r, ref float g, ref float b)
        {
            float l = Luma(r, g, b);
            switch (region)
            {
                case Region.Suit:
                    Scale(look.Suit, Math.Min(2.6f, l / SuitRef), ref r, ref g, ref b);
                    break;
                case Region.Shirt:
                    Scale(look.Shirt, Math.Min(1.15f, l / 0.85f), ref r, ref g, ref b);
                    break;
                case Region.Hair:
                    // highlights capped low: at 2.2x the guard's dark brown read chestnut on the contact sheet (review L5)
                    if (look.Hair.HasValue) Scale(look.Hair.Value, Math.Min(HairMaxShade, l / HairRef), ref r, ref g, ref b);
                    break;
            }
        }

        static void Scale(UiColor c, float k, ref float r, ref float g, ref float b)
        {
            r = Math.Min(1f, c.R * k);
            g = Math.Min(1f, c.G * k);
            b = Math.Min(1f, c.B * k);
        }
    }
}
