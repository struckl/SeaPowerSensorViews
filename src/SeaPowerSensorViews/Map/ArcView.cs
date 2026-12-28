using System;
using System.Collections.Generic;
using MapControl;
using Noesis;

namespace SeaPowerSensorViews.Map;

/// <summary>
/// The picked weapon's firing arcs on one map: strong red where all launchers can fire, pale red where only some can, a name plate in
/// each. Follows a moving map with a transform like the sensor lines; projected again when the view turned or came to rest.
/// </summary>
internal sealed class ArcView
{
    private const uint PlateBack = 0xC0601414;
    private const float AllAlpha = 0.28f, SomeAlpha = 0.08f, AllEdge = 2.5f, SomeEdge = 1f;
    /// <summary>Drawn again this long (s) after the map came to rest: edges and plates get their size and place back.</summary>
    private const double SettleDelay = 0.3;
    /// <summary>Above everything else on the map, the units too: while a target is picked nothing matters more.</summary>
    private const int OnTop = 10000;
    /// <summary>More arcs than this (many single mounts) carry no more plates: they would cover each other.</summary>
    private const int MostPlates = 4;
    /// <summary>Where along the arc's middle the plate goes: the first of these parts of the range that is on the screen.</summary>
    private static readonly double[] PlateAt = { 0.6, 0.4, 0.25, 0.12, 0.06, 0.03, 0.015 };

    public readonly MapPanel Panel;
    private readonly MapView view;
    private readonly Canvas plates;
    private readonly List<Border> pool = new List<Border>();
    private readonly Path all, some;
    private readonly Brush allFill;
    private readonly MapView.Fit fit = new MapView.Fit();
    private int drawn = -1;
    private double settleAt;

    public ArcView(MapView view, Theme theme)
    {
        this.view = view;
        Panel = new MapPanel { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        MapPanel.SetParentMap(Panel, view.Map);
        Noesis.Panel.SetZIndex(Panel, OnTop);
        Brush red = theme.Of(GameColours.MapRwr);
        allFill = GameColours.Faded(red, AllAlpha);
        some = new Path { IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round, Stroke = red, Fill = GameColours.Faded(red, SomeAlpha) };
        all = new Path { IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round, Stroke = red };
        plates = new Canvas { IsHitTestVisible = false };
        Panel.Children.Add(some);
        Panel.Children.Add(all);
        Panel.Children.Add(plates);
        Panel.RenderTransform = fit.Group;
    }

    /// <summary>The map moved: the arcs move along in the same step, each time, so they never trail it.</summary>
    public void ViewMoved()
    {
        if (FiringArc.Wedges.Count == 0) return;
        settleAt = UnityEngine.Time.unscaledTimeAsDouble + SettleDelay;
        if (!view.Follow(fit)) Draw();
    }

    /// <summary>Every frame of a mission.</summary>
    public void Update()
    {
        bool settled = settleAt > 0 && UnityEngine.Time.unscaledTimeAsDouble >= settleAt;
        if (settled) settleAt = 0;
        if (settled || drawn != FiringArc.Version) Draw();
    }

    private void Draw()
    {
        drawn = FiringArc.Version;
        IReadOnlyList<FiringArc.Wedge> wedges = FiringArc.Wedges;
        Panel.Visibility = wedges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (wedges.Count == 0) return;
        // All round there is no side to leave out: a fill would only colour the whole map.
        all.Fill = FiringArc.AllRound ? null : allFill;
        Fill(all, wedges, true, AllEdge);
        Fill(some, wedges, false, SomeEdge);
        int used = 0;
        for (int i = 0; i < wedges.Count && used < MostPlates; i++)
            if (PlateSpot(wedges[i], out float x, out float y)) Plate(used++, wedges[i].Label, x, y);
        for (int i = used; i < pool.Count; i++) pool[i].Visibility = Visibility.Collapsed;
        view.Anchor(fit);
    }

    private void Fill(Path path, IReadOnlyList<FiringArc.Wedge> wedges, bool forAll, float edge)
    {
        path.StrokeThickness = Settings.LineWidth.Value * edge;
        // Non-zero: an arc cut into pieces at the far side of the globe fills as one.
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (StreamGeometryContext c = geometry.Open())
            foreach (FiringArc.Wedge w in wedges)
                if (w.All == forAll) view.Polygon(c, w.Lat, w.Lon);
        path.Data = geometry;
    }

    private bool PlateSpot(FiringArc.Wedge w, out float x, out float y)
    {
        foreach (double part in PlateAt)
        {
            FiringArc.At(FiringArc.Range * part, w.Centre, out double lat, out double lon);
            if (view.Project(lat, lon, out x, out y) && x > 0 && y > 0 && x < view.Map.ActualWidth && y < view.Map.ActualHeight) return true;
        }
        x = y = 0f;
        return false;
    }

    private void Plate(int index, string label, float x, float y)
    {
        if (index == pool.Count)
        {
            var made = new Border
            {
                IsHitTestVisible = false, Background = GameColours.Of(PlateBack), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 2, 7, 3),
                Child = new TextBlock { FontSize = 14f, FontWeight = FontWeight.Bold, Foreground = GameColours.Of(0xFFFFFFFF) },
            };
            pool.Add(made);
            plates.Children.Add(made);
        }
        Border b = pool[index];
        ((TextBlock)b.Child).Text = label;
        b.Visibility = Visibility.Visible;
        b.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
        Canvas.SetLeft(b, x - b.DesiredSize.Width / 2f);
        Canvas.SetTop(b, y - b.DesiredSize.Height / 2f);
    }
}
