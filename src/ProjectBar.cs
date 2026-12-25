using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LightNote
{
    // Keep the full switcher available even when only a few shortcuts fit.
    internal sealed class ProjectBar : Grid
    {
        readonly NoteWindow owner;
        readonly NoteStore store;
        readonly Button all, more;
        readonly StackPanel strip;
        readonly Dictionary<Button, double> widths = new Dictionary<Button, double>();
        string signature;
        Button active;
        Palette colors;

        public ProjectBar(NoteWindow owner, NoteStore store)
        {
            this.owner = owner; this.store = store;
            Margin = new Thickness(10, 4, 10, 4);
            Height = 26;
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            all = Shortcut(null, "全部");
            Children.Add(all);
            strip = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
            Grid.SetColumn(strip, 1); Children.Add(strip);
            more = Ui.Button("", "筛选与管理项目  Ctrl+P", Open);
            more.ToolTip = "筛选、新建或管理项目 · Ctrl+P";
            more.MinHeight = 24; more.Width = 34; more.Padding = new Thickness(1);
            more.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(more, 2); Children.Add(more);
            SizeChanged += delegate { Fit(); };
        }

        public void Open() { owner.PickProject(owner.Note.ProjectFilter, true, owner.FilterProjects, more); }

        Button Shortcut(string id, string name)
        {
            var button = Ui.Button("", "筛选：" + name, delegate { owner.FilterProjects(id); });
            button.ToolTip = (id == null ? "查看全部项目" : "只看「" + name + "」的任务") + " · 右键管理项目";
            button.Tag = id; button.Padding = new Thickness(6, 1, 6, 1);
            button.Margin = new Thickness(0, 0, 1, 0); button.MinHeight = 23;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.MouseRightButtonUp += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e) { Open(); e.Handled = true; };
            return button;
        }

        public void Refresh()
        {
            string selected = owner.Note.ProjectFilter;
            string next = owner.Note.Theme + "|" + selected + "|" +
                String.Join("|", store.Projects.Select(p => p.Id + ":" + p.Color + ":" + p.Name));
            if (signature == next) return;
            signature = next; colors = Palette.Get(owner.Note.Theme);
            widths.Clear(); strip.Children.Clear(); active = null;
            Decorate(all, null, "全部");
            foreach (var p in store.Projects)
            {
                Button b = Shortcut(p.Id, p.Name); Decorate(b, p, null);
                strip.Children.Add(b);
            }
            if (selected == Project.Unclassified)
            {
                Button b = Shortcut(Project.Unclassified, Ui.UnclassifiedName);
                Decorate(b, null, Ui.UnclassifiedName);
                strip.Children.Add(b);
            }
            Fit();
        }

        void Decorate(Button b, Project p, string name)
        {
            bool picked = (string)b.Tag == owner.Note.ProjectFilter;
            b.Content = Ui.ProjectLabel(p, colors, 88, name, picked);
            b.Background = picked ? Ui.Brush(colors.Key == "dark" ? "#373739" :
                colors.Key == "slate" ? "#EDEDEB" : colors.Line) : Brushes.Transparent;
            b.Measure(new Size(Double.PositiveInfinity, 26));
            widths[b] = b.DesiredSize.Width;
            if (picked && b != all) active = b;
        }

        void Fit()
        {
            if (colors == null || !widths.ContainsKey(all)) return;
            double available = (ActualWidth > 0 ? ActualWidth : owner.Width - 20) - more.Width - widths[all] - 2;
            if (active != null) available -= widths[active];
            int hidden = 0;
            foreach (Button b in strip.Children)
            {
                bool fits = b == active || widths[b] <= available;
                b.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
                if (fits && b != active) available -= widths[b];
                if (!fits) ++hidden;
            }
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            if (hidden > 0) content.Children.Add(Ui.Text("+" + hidden, 11, colors.Muted));
            else content.Children.Add(Ui.Glyph("filter", colors.Muted, 15));
            content.Children.Add(Ui.Glyph("down", colors.Muted, 12));
            more.Content = content;
        }
    }
}
