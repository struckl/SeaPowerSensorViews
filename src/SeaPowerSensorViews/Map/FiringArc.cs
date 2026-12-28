using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace SeaPowerSensorViews.Map;

/// <summary>
/// The map layer "Firing arc": where a weapon can fire, from the moment it is picked until its target is chosen or the order is
/// cancelled. The game shows the arcs only while Alt is held over the weapon's button, as thin lines, so they are gone just when a
/// target has to be found inside them. Same spans and range as the game's, split
/// into where all of the weapon's launchers can fire and where only some can: the game turns a ship to put the target where all can.
/// The maps fill them (ArcView).
/// </summary>
internal static class FiringArc
{
    /// <summary>One span of bearings the weapon can fire in, as an outline round the unit.</summary>
    public sealed class Wedge
    {
        public double[] Lat, Lon;
        public double Centre;       // true bearing of its middle: where its label goes
        public bool All;            // every launcher reaches it, not only some
        public string Label;
    }

    // The game's targeting state is internal: known by its name, its two properties read by reflection when a weapon is picked.
    private const string TargetingState = "AttackingState";
    /// <summary>Degrees on the globe per game unit of range, as the game's own arcs use it.</summary>
    private const double DegreesPerUnit = 0.0006047522103382444;
    private const double StepDegrees = 3.0;
    /// <summary>Points along each straight side, so a long one bends with the globe.</summary>
    private const int SidePoints = 6;
    /// <summary>The outline is made again when the unit moved (degrees, about 10 m) or turned (degrees) this far.</summary>
    private const double MovedBy = 0.0001, TurnedBy = 0.1;

    private static readonly List<Wedge> wedges = new List<Wedge>();
    private static List<ArcSpans.Reach> spans = new List<ArcSpans.Reach>();     // from the bow
    private static int launchers;
    private static object state;
    private static ObjectBase unit;
    private static double lat, lon, heading, range;

    public static IReadOnlyList<Wedge> Wedges => wedges;

    /// <summary>Goes up when the wedges change.</summary>
    public static int Version { get; private set; }

    private static string weapon;

    /// <summary>All launchers can fire at every bearing: only the range is left to show.</summary>
    public static bool AllRound { get; private set; }

    /// <summary>Every frame of a mission, before the maps draw.</summary>
    public static void Update()
    {
        object now = MapSet.ArcsOn ? Globals._mainGameViewModel?.StateManager.CurrentState.Value : null;
        if (now != state)
        {
            Clear();
            state = now;
            if (now != null && now.GetType().Name == TargetingState) Arm(now);
        }
        if (spans.Count == 0) return;
        if (unit == null || unit.IsDestroyed) Clear();
        else Follow();
    }

    public static void Clear()
    {
        state = null;
        unit = null;
        spans.Clear();
        if (wedges.Count == 0) return;
        wedges.Clear();
        Version++;
    }

    /// <summary>The place at a distance (degrees on the globe) and true bearing from the armed unit.</summary>
    public static void At(double distance, double bearing, out double atLat, out double atLon)
    {
        const double rad = Math.PI / 180.0;
        double d = distance * rad, b = bearing * rad, from = lat * rad;
        double to = Math.Asin(Math.Sin(from) * Math.Cos(d) + Math.Cos(from) * Math.Sin(d) * Math.Cos(b));
        atLat = to / rad;
        atLon = lon + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(from), Math.Cos(d) - Math.Sin(from) * Math.Sin(to)) / rad;
    }

    /// <summary>The weapon's range on the map, in degrees on the globe.</summary>
    public static double Range => range;

    private static void Arm(object targeting)
    {
        var source = Read<ObjectBase>(targeting, "Source");
        string ammunition = Read<string>(targeting, "Ammunition");
        if (source == null || string.IsNullOrEmpty(ammunition)) return;
        List<WeaponSystem> systems = source.GetWeaponSystemsForAmmunition(ammunition);
        Ammunition ammo = source.getAmmunitionByName(ammunition);
        if (systems == null || ammo == null) return;
        range = ammo._ap._launchRangesInUnity.y * DegreesPerUnit;
        if (range <= 0) return;
        List<List<(double, double)>> each = Launchers(systems, ammunition, onlyReady: true);
        if (each.Count == 0) each = Launchers(systems, ammunition, onlyReady: false);
        if (each.Count == 0) return;
        launchers = each.Count;
        spans = ArcSpans.Split(each);
        AllRound = spans.Count == 1 && spans[0].Width >= ArcSpans.AllRound && spans[0].Fewest == launchers;
        unit = source;
        weapon = ammo._ap._displayedName;
        lat = double.NaN;       // the first Follow builds
    }

    /// <summary>The arcs of each launcher; ready ones as the game counts them when it aims the ship: working and with a round left.</summary>
    private static List<List<(double, double)>> Launchers(List<WeaponSystem> systems, string ammunition, bool onlyReady)
    {
        var each = new List<List<(double, double)>>();
        foreach (WeaponSystem system in systems)
        {
            if (system?._vwp == null) continue;
            if (onlyReady && (system.Inoperable.Value || system._isOffline || WeaponSelector.isWeaponSystemOutOfAmmo(system, ammunition))) continue;
            var arcs = new List<(double, double)>();
            foreach (Vector2 span in WeaponArcHoverManager.GetArcSpans(system._vwp._firingArcs)) arcs.Add((span.x, span.y));
            each.Add(arcs);
        }
        return each;
    }

    private static string LabelOf(ArcSpans.Reach span)
    {
        string name = string.IsNullOrEmpty(weapon) ? "Firing arc" : weapon;
        if (AllRound) return name + ": all round";
        if (span.Fewest == launchers) return launchers == 1 ? name + ": firing arc" : name + ": all launchers";
        string some = span.Fewest == span.Most ? span.Most.ToString() : span.Fewest + "-" + span.Most;
        return name + ": " + some + " of " + launchers + " launchers";
    }

    private static void Follow()
    {
        GeoPosition at = unit.getGeoPosition();
        double turned = unit.Heading.Value;
        if (Math.Abs(at._latitude - lat) < MovedBy && Math.Abs(at._longitude - lon) < MovedBy && Math.Abs(turned - heading) < TurnedBy) return;
        lat = at._latitude;
        lon = at._longitude;
        heading = turned;
        wedges.Clear();
        foreach (ArcSpans.Reach span in spans)
        {
            Wedge w = Outline(Utils.UnityYawToTrueHeading((float)(turned + span.Centre), at), span.Width);
            w.All = span.Fewest == launchers;
            w.Label = LabelOf(span);
            wedges.Add(w);
        }
        Version++;
    }

    private static Wedge Outline(double centre, double width)
    {
        bool round = width >= ArcSpans.AllRound;
        int steps = Math.Max(4, (int)Math.Ceiling(width / StepDegrees)), sides = round ? 0 : SidePoints;
        var w = new Wedge { Centre = centre, Lat = new double[steps + 1 + 2 * sides], Lon = new double[steps + 1 + 2 * sides] };
        double from = centre - width / 2;
        int n = 0;
        void Add(double distance, double bearing)
        {
            At(distance, bearing, out w.Lat[n], out w.Lon[n]);
            n++;
        }
        for (int i = 0; i < sides; i++) Add(range * i / sides, from);                       // the unit, then out
        for (int i = 0; i <= steps; i++) Add(range, from + width * i / steps);
        for (int i = sides; i > 0; i--) Add(range * i / (sides + 1), from + width);         // and back
        return w;
    }

    private static T Read<T>(object from, string property) where T : class => AccessTools.Property(from.GetType(), property)?.GetValue(from) as T;
}
