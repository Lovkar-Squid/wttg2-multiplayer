using System.Collections.Generic;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>How a line of the Assistant's text lists is drawn (the panel picks font, size and colour from it).</summary>
    public enum LineKind
    {
        /// <summary>A section header (accent colour, capitals).</summary>
        Heading,
        /// <summary>The name of an entry (a network, a tenant, a threat), bold.</summary>
        Title,
        /// <summary>Ordinary wrapped text.</summary>
        Body,
        /// <summary>Quieter wrapped text (hints, small print).</summary>
        Dim,
        /// <summary>Fixed-width text (commands, hashes).</summary>
        Mono,
        /// <summary>Good news (a thing that helps, a safe choice).</summary>
        Good,
        /// <summary>A warning (a thing that kills or costs).</summary>
        Warn,
        /// <summary>A password the hacker cracked (fixed-width; the smoke reads these).</summary>
        Cracked,
        /// <summary>An empty gap between two entries.</summary>
        Gap
    }

    /// <summary>One line of a text list in the Assistant panel.</summary>
    public struct PanelLine
    {
        public LineKind Kind;
        public string Text;

        public PanelLine(LineKind kind, string text)
        {
            Kind = kind;
            Text = text ?? "";
        }

        public override string ToString() { return Kind + ": " + Text; }
    }

    /// <summary>Collects the lines of one list.</summary>
    public sealed class PanelLines
    {
        readonly List<PanelLine> lines = new List<PanelLine>();

        public List<PanelLine> Lines { get { return lines; } }
        public int Count { get { return lines.Count; } }

        public PanelLines Add(LineKind kind, string text)
        {
            lines.Add(new PanelLine(kind, text));
            return this;
        }

        public PanelLines Gap()
        {
            if (lines.Count > 0 && lines[lines.Count - 1].Kind != LineKind.Gap) lines.Add(new PanelLine(LineKind.Gap, ""));
            return this;
        }

        /// <summary>A cheap signature of the whole list, so the panel can tell that nothing changed since the last refresh.</summary>
        public static int Signature(IList<PanelLine> list)
        {
            unchecked
            {
                int h = 17 + (list != null ? list.Count : 0);
                if (list == null) return h;
                for (int i = 0; i < list.Count; i++)
                {
                    h = h * 31 + (int)list[i].Kind;
                    string t = list[i].Text;
                    for (int k = 0; k < t.Length; k++) h = h * 31 + t[k];
                }
                return h;
            }
        }
    }
}
