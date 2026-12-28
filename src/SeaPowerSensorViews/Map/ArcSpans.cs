using System;
using System.Collections.Generic;

namespace SeaPowerSensorViews.Map;

/// <summary>Spans of bearings: how many of a weapon's launchers reach where.</summary>
internal static class ArcSpans
{
    /// <summary>A span of bearings that all launchers reach (Fewest = Most = their number), or only some of them.</summary>
    public struct Reach
    {
        public double Centre, Width;
        public int Fewest, Most;
    }

    /// <summary>Two edges closer than this (degrees) are one.</summary>
    private const double SameEdge = 0.01;

    /// <summary>This wide counts as all round.</summary>
    public const double AllRound = 359.9;

    /// <summary>The circle cut into the spans all launchers reach and those only some reach; bearings no launcher reaches are left out.</summary>
    public static List<Reach> Split(IReadOnlyList<List<(double centre, double width)>> launchers)
    {
        List<double> edges = Edges(launchers);
        var result = new List<Reach>();
        for (int i = 0; i < edges.Count; i++)
        {
            double from = edges[i], to = i + 1 < edges.Count ? edges[i + 1] : edges[0] + 360;
            int count = CountAt(launchers, (from + to) / 2);
            if (count == 0) continue;
            var piece = new Reach { Centre = (from + to) / 2, Width = to - from, Fewest = count, Most = count };
            int last = result.Count - 1;
            if (last >= 0 && Continues(result[last], piece, launchers.Count)) result[last] = Joined(result[last], piece);
            else result.Add(piece);
        }
        // The last one may go on past the first edge.
        int end = result.Count - 1;
        if (end > 0)
        {
            Reach first = result[0];
            first.Centre += 360;
            if (Continues(result[end], first, launchers.Count))
            {
                result[0] = Joined(result[end], first);
                result.RemoveAt(end);
            }
        }
        return result;
    }

    private static List<double> Edges(IReadOnlyList<List<(double centre, double width)>> launchers)
    {
        var all = new List<double>();
        foreach (List<(double centre, double width)> spans in launchers)
            foreach ((double centre, double width) in spans)
            {
                if (width >= AllRound) continue;
                all.Add(Turn(centre - width / 2));
                all.Add(Turn(centre + width / 2));
            }
        all.Sort();
        var edges = new List<double>();
        foreach (double edge in all)
            if (edges.Count == 0 || edge - edges[edges.Count - 1] > SameEdge) edges.Add(edge);
        if (edges.Count > 1 && edges[0] + 360 - edges[edges.Count - 1] <= SameEdge) edges.RemoveAt(edges.Count - 1);
        if (edges.Count == 0) edges.Add(0);
        return edges;
    }

    private static int CountAt(IReadOnlyList<List<(double centre, double width)>> launchers, double bearing)
    {
        int count = 0;
        foreach (List<(double centre, double width)> spans in launchers)
            foreach ((double centre, double width) in spans)
            {
                double off = Turn(bearing - centre);
                if (Math.Min(off, 360 - off) > width / 2) continue;
                count++;
                break;
            }
        return count;
    }

    private static double Turn(double degrees) => (degrees % 360 + 360) % 360;

    private static bool Continues(Reach a, Reach b, int launchers) =>
        Math.Abs(a.Centre + a.Width / 2 - (b.Centre - b.Width / 2)) < SameEdge && a.Fewest == launchers == (b.Fewest == launchers);

    private static Reach Joined(Reach a, Reach b) => new Reach
    {
        Centre = a.Centre + b.Width / 2, Width = a.Width + b.Width, Fewest = Math.Min(a.Fewest, b.Fewest), Most = Math.Max(a.Most, b.Most),
    };
}
