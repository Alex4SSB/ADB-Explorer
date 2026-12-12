using ADB_Explorer.Models.Icons;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;
using Shape = Avalonia.Controls.Shapes.Shape;

namespace ADB_Explorer.AvaloniaUI.Controls;

/// <summary>Draws Core's <see cref="BrandIcon"/> logos; shapes without a color take the text color.</summary>
public static class BrandIconFactory
{
    /// <summary>The settings cards' icon size, the Windows app's default icon size.</summary>
    public const double SettingsIconSize = 22;

    /// <param name="height">The logo's height; its width follows from its shape.</param>
    public static Control Create(BrandIcon icon, double height = SettingsIconSize)
    {
        var geometries = icon.Shapes.Select(s => Geometry.Parse(s.Data)).ToList();
        var bounds = geometries.Select(g => g.Bounds).Aggregate((a, b) => a.Union(b));
        var canvas = new Canvas { Width = bounds.Width, Height = bounds.Height };

        for (var i = 0; i < geometries.Count; i++)
        {
            var path = new Path
            {
                Data = geometries[i],
                [Canvas.LeftProperty] = -bounds.X,
                [Canvas.TopProperty] = -bounds.Y,
            };

            if (Brush(icon.Shapes[i].Fill) is { } brush)
                path.Fill = brush;
            else
                path.Bind(Shape.FillProperty, path.GetObservable(TextElement.ForegroundProperty));

            canvas.Children.Add(path);
        }

        return new Viewbox { Height = height, Child = canvas };
    }

    private static IBrush? Brush(BrandFill fill)
    {
        if (fill.Stops is { } stops && fill.Start is { } start && fill.End is { } end)
        {
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(start.X, start.Y, RelativeUnit.Relative),
                EndPoint = new RelativePoint(end.X, end.Y, RelativeUnit.Relative),
                Opacity = fill.Opacity,
            };

            foreach (var stop in stops)
            {
                gradient.GradientStops.Add(new GradientStop(Color.FromUInt32(stop.Color), stop.Offset));
            }

            return gradient;
        }

        return fill.Color is { } color ? new SolidColorBrush(Color.FromUInt32(color)) : null;
    }
}
