using System.Windows;
using System.Windows.Media;

namespace LightNote
{
    internal static class Brand
    {
        // One open contour, from the tip of the horn to the horse's neck.
        internal const string Stroke = "M 15 33 C 15 56 51 56 54 31 C 54 50 31 58 31 78 C 31 97 51 96 57 79 L 69 48 C 72 40 78 33 83 29 L 83 46 L 112 73 C 119 81 110 92 101 86 L 85 78 C 82 86 76 93 67 98";

        internal static FrameworkElement Mark(string ink, double size, double weight)
        {
            var canvas = new System.Windows.Controls.Canvas { Width = 128, Height = 128 };
            canvas.Children.Add(new System.Windows.Shapes.Path {
                Data = Geometry.Parse(Stroke), Stroke = Ui.Brush(ink), StrokeThickness = weight,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            });
            return new System.Windows.Controls.Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
        }
    }
}
