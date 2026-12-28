using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    public sealed partial class PlannerBoard
    {
        // The source stays in the list for hit testing and stable insertion gaps.
        // Only this overlay moves. It never captures the pointer or accepts drops.
        readonly Canvas dragLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        readonly DispatcherTimer edgeScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        TaskRowView dragSource;
        Border floatingRow, dropLine;
        Vector grab;

        void PositionDrag(TaskRowView row, Point cursor, Point? origin)
        {
            if (dragSource != row)
            {
                CancelDrag();
                dragSource = row;
                var top = row.TranslatePoint(new Point(), this);
                grab = (origin ?? new Point(top.X + 10, top.Y + 12)) - top;
                var p = Palette.Get(owner.Note.Theme);
                floatingRow = new Border {
                    Width = row.ActualWidth, Height = row.ActualHeight, CornerRadius = new CornerRadius(4),
                    Background = Ui.Brush(p.Paper), BorderBrush = Ui.Brush(p.Muted), BorderThickness = new Thickness(1),
                    Opacity = 0.84, Child = new Border { Background = new VisualBrush(row.Child) {
                        ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(row.RenderSize),
                        Stretch = Stretch.Fill, AutoLayoutContent = false } }
                };
                AutomationProperties.SetAutomationId(floatingRow, "TaskDragPreview");
                dragLayer.Children.Add(floatingRow);
                dropLine = new Border { Height = 2, Background = Ui.Brush(p.Accent), Visibility = Visibility.Collapsed };
                AutomationProperties.SetAutomationId(dropLine, "TaskDropLine");
                dragLayer.Children.Add(dropLine);
                row.Opacity = 0.23;
            }
            Canvas.SetLeft(floatingRow, cursor.X - grab.X);
            Canvas.SetTop(floatingRow, cursor.Y - grab.Y);
            edgeScroll.IsEnabled = cursor.X >= 0 && cursor.X <= ActualWidth && cursor.Y >= 0 && cursor.Y <= ActualHeight &&
                ((cursor.Y < 16 && scroll.VerticalOffset > 0) ||
                (cursor.Y > ActualHeight - 16 && scroll.VerticalOffset < scroll.ScrollableHeight));
        }

        void ShowDropLine(TaskRowView item, bool below)
        {
            var edge = item.TranslatePoint(new Point(0, below ? item.ActualHeight : 0), this);
            Canvas.SetLeft(dropLine, edge.X);
            Canvas.SetTop(dropLine, Math.Max(0, Math.Min(ActualHeight - 2, edge.Y - 1)));
            dropLine.Width = item.ActualWidth;
            dropLine.Visibility = Visibility.Visible;
        }

        void ClearTarget()
        {
            target = null;
            if (dropLine != null) dropLine.Visibility = Visibility.Collapsed;
        }

        internal void CancelDrag()
        {
            ClearTarget();
            edgeScroll.Stop();
            if (dragSource == null) return;
            dragSource.Opacity = 1;
            dragSource = null;
            dragLayer.Children.Clear();
            floatingRow = dropLine = null;
        }

        internal bool EndRowDrag()
        {
            var source = dragSource;
            if (source == null) return false;
            CancelDrag();
            source.ReleaseDrag();
            return true;
        }
    }
}
