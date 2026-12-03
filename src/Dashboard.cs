using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static LabMon.Ui;

namespace LabMon
{
    sealed class Metric : Border
    {
        readonly TextBlock number = Text("", 29, "Ink", true), unit = Text("", 13, "Sub", true), detail = Text("", 12, "Sub");
        readonly Trend plot;
        public Metric(string title, string icon, string tint)
        {
            CornerRadius = new CornerRadius(12);
            Padding = new Thickness(16, 13, 16, 10);
            Color(this, BackgroundProperty, "Surface");
            Color(this, BorderBrushProperty, "Line");
            BorderThickness = new Thickness(1);
            var content = new StackPanel();
            Child = content;
            content.Children.Add(Row(Icon(icon, 16, tint), Caption(title, 13, "Sub", true).Gap(7)));
            content.Children.Add(Row(number, unit.Gap(4, 9)).Gap(0, 4));
            content.Children.Add(detail);
            plot = new Trend { Tint = tint, Other = "Muted", Height = 29, Margin = new Thickness(0, 3, 0, 0) };
            content.Children.Add(plot);
        }
        public void Update(string value, string suffix, string sub, List<Reading> data, double end, double limit = 100, List<Reading> other = null, double interval = 1)
        {
            number.Text = value;
            unit.Text = suffix;
            detail.Text = sub;
            detail.ToolTip = sub;
            plot.Primary = data;
            plot.Secondary = other;
            plot.End = end;
            plot.Limit = limit;
            plot.SampleInterval = interval;
            plot.InvalidateVisual();
        }
    }

    sealed class DashboardState
    {
        public double Offset;
        public bool CoresOpen, ByUser = true;
        public string Owner;
        public readonly UsageListState Users = new UsageListState(), Jobs = new UsageListState();
        public UsageListState UserJobs;
        public UsageListState CurrentList => ByUser ? Users : Owner == null ? Jobs : UserJobs;
    }

    sealed class Dashboard : StackPanel
    {
        readonly WrapPanel tabs = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        readonly Grid heroGrid = new Grid(), resources = new Grid();
        readonly StackPanel hero = new StackPanel(), left = new StackPanel(), right = new StackPanel();
        readonly UniformGrid gpuDetails = new UniformGrid { Rows = 1, Columns = 4 };
        readonly Border gpuBox;
        readonly TextBlock gpuEmpty = Text("", 14, "Sub"), tag = Text("", 12, "HeroCompute", true), model = Text("", 21, "HeroInk", true), util = Text("", 44, "HeroInk", true);
        readonly TextBlock state = Text("", 12, "HeroSub"), vram = Text("", 16, "HeroInk", true), heat = Text("", 16, "HeroInk", true), power = Text("", 16, "HeroInk", true), tasks = Text("", 16, "HeroInk", true);
        readonly Trend gpuPlot = new Trend { Hero = true, Tint = "HeroCompute", Other = "HeroMemory", Height = 79 };
        readonly Metric cpu = new Metric("cpuUsage", "chip", "Accent"), mem = new Metric("systemMemory", "memory", "Memory"), net = new Metric("netRate", "network", "Network");
        readonly WrapPanel cores = new WrapPanel();
        readonly Border coreBox;
        readonly ProcessTable processes;
        readonly List<Button> gpuButtons = new List<Button>();
        int[] gpuIds = new int[0];
        Snapshot snapshot;
        History history;
        bool compactHero, compactResources;
        public Dashboard(DashboardState view)
        {
            processes = new ProcessTable(view);
            var heading = Pair(Caption("gpuMonitor", 18, "Ink", true), tabs);
            heading.ColumnDefinitions[0].Width = GridLength.Auto;
            heading.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            tabs.Margin = new Thickness(12, 0, 0, 0);
            Children.Add(heading.Gap(0, 0, 0, 9));
            var topLine = Row(Icon("chip", 15, "HeroCompute"), tag.Gap(7), Text(" / ", 12, "HeroSub").Gap(5), state);
            left.Children.Add(topLine);
            left.Children.Add(model.Gap(0, 6));
            left.Children.Add(Row(util, Text("%", 19, "HeroSub", true).Gap(4, 12), Caption("utilization", 12, "HeroSub").Gap(12, 14)));
            var legends = Row(Legend("compute", "HeroCompute"), Legend("vramRatio", "HeroMemory", true).Gap(13));
            right.Children.Add(Pair(Caption("last60", 12, "HeroSub", true), legends));
            var axis = new Grid();
            axis.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            axis.ColumnDefinitions.Add(new ColumnDefinition());
            var ticks = new Grid { Width = 31, Margin = new Thickness(0, 0, 4, 0) };
            foreach (var label in new[] { "100", "50", "0" })
            {
                var t = Text(label, 10, "HeroSub");
                t.HorizontalAlignment = HorizontalAlignment.Right;
                t.VerticalAlignment = label == "100" ? VerticalAlignment.Top : label == "50" ? VerticalAlignment.Center : VerticalAlignment.Bottom;
                ticks.Children.Add(t);
            }
            Add(axis, ticks);
            Add(axis, gpuPlot, 1);
            right.Children.Add(axis.Gap(0, 8));
            right.Children.Add(Pair(Text("−60 s", 10, "HeroSub"), Caption("latest", 10, "HeroSub")).Gap(36));
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
            heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.48, GridUnitType.Star) });
            heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            heroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(heroGrid, left);
            Add(heroGrid, right, 1);
            right.Margin = new Thickness(18, 0, 0, 0);
            hero.Children.Add(heroGrid);
            var labels = new[] { "vramUsed", "temperature", "power", "computeProcs" };
            var values = new[] { vram, heat, power, tasks };
            for (int i = 0; i < 4; i++)
            {
                var p = new StackPanel();
                p.Children.Add(Caption(labels[i], 12, "HeroSub"));
                p.Children.Add(values[i].Gap(0, 2));
                var cell = new Border
                {
                    Child = p,
                    BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                    Padding = new Thickness(i == 0 ? 0 : 14, 0, 3, 0)
                };
                Color(cell, Border.BorderBrushProperty, "HeroLine");
                gpuDetails.Children.Add(cell);
            }
            var divider = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = gpuDetails,
                Padding = new Thickness(0, 11, 0, 0),
                Margin = new Thickness(0, 12, 0, 0)
            };
            Color(divider, Border.BorderBrushProperty, "HeroLine");
            hero.Children.Add(divider);
            gpuBox = Box(hero, "HeroSurface", 14, 0, "HeroLine");
            gpuBox.Padding = new Thickness(21, 16, 21, 15);
            Children.Add(gpuBox);
            Children.Add(gpuEmpty.Gap(0, 10, 0, 10));
            var toggle = Button("cores", () => {
                view.CoresOpen = !view.CoresOpen;
                coreBox.Visibility = view.CoresOpen ? Visibility.Visible : Visibility.Collapsed;
                if (view.CoresOpen && snapshot != null) UpdateCores();
            }, "grid");
            Children.Add(Pair(Caption("systemResources", 18, "Ink", true), toggle).Gap(0, 15, 0, 7));
            for (int i = 0; i < 3; i++)
                resources.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 3; i++)
                resources.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Add(resources, cpu);
            Add(resources, mem, 1);
            Add(resources, net, 2);
            mem.Margin = new Thickness(5, 0, 5, 0);
            cpu.Margin = new Thickness(0, 0, 5, 0);
            net.Margin = new Thickness(5, 0, 0, 0);
            Children.Add(resources);
            coreBox = Box(cores, "Surface", 9, 10, "Line");
            coreBox.Margin = new Thickness(0, 7, 0, 0);
            coreBox.Visibility = view.CoresOpen ? Visibility.Visible : Visibility.Collapsed;
            Children.Add(coreBox);
            Children.Add(processes.Gap(0, 16));
            SizeChanged += (_, __) => Reflow();
        }

        static FrameworkElement Legend(string name, string color, bool dashed = false)
        {
            var line = new System.Windows.Shapes.Line { X2 = 15, Y1 = 2, Y2 = 2, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center };
            Color(line, System.Windows.Shapes.Shape.StrokeProperty, color);
            if (dashed) line.StrokeDashArray = DashStyles.Dash.Dashes;
            return Row(line, Caption(name, 11, "HeroSub").Gap(5));
        }
        void Reflow()
        {
            bool small = ActualWidth < 530, stack = ActualWidth < 480;
            if (small != compactHero)
            {
                compactHero = small;
                Grid.SetColumnSpan(left, small ? 2 : 1);
                Grid.SetRow(right, small ? 1 : 0);
                Grid.SetColumn(right, small ? 0 : 1);
                Grid.SetColumnSpan(right, small ? 2 : 1);
                right.Margin = small ? new Thickness(0, 12, 0, 0) : new Thickness(18, 0, 0, 0);
                gpuDetails.Columns = small ? 2 : 4;
                gpuDetails.Rows = small ? 2 : 1;
                for (int i = 0; i < 4; i++)
                {
                    var cell = (Border)gpuDetails.Children[i];
                    bool first = i % gpuDetails.Columns == 0;
                    cell.BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0);
                    cell.Padding = new Thickness(first ? 0 : 14, 0, 3, 0);
                    cell.Margin = new Thickness(0, small && i >= 2 ? 8 : 0, 0, 0);
                }
            }
            if (stack != compactResources)
            {
                compactResources = stack;
                var cards = new[] { cpu, mem, net };
                for (int i = 0; i < 3; i++)
                {
                    Grid.SetRow(cards[i], stack ? i : 0);
                    Grid.SetColumn(cards[i], stack ? 0 : i);
                    Grid.SetColumnSpan(cards[i], stack ? 3 : 1);
                    cards[i].Margin = stack ? new Thickness(0, i == 0 ? 0 : 6, 0, 0) : new Thickness(i == 0 ? 0 : 5, 0, i == 2 ? 0 : 5, 0);
                }
            }
        }
        public void Update(Snapshot s, History h)
        {
            snapshot = s;
            history = h;
            var ids = s.gpu.Select(g => g.i).ToArray();
            if (ids.Length > 0 && !ids.Contains(h.SelectedGpu)) h.SelectedGpu = ids[0];
            if (!ids.SequenceEqual(gpuIds))
            {
                tabs.Children.Clear();
                gpuButtons.Clear();
                gpuIds = ids;
                foreach (int id in ids)
                {
                    var btn = Button("", () => { history.SelectedGpu = id; RefreshGpu(); });
                    btn.Padding = new Thickness(9, 4, 9, 4);
                    btn.Margin = new Thickness(4, 2, 0, 2);
                    tabs.Children.Add(btn);
                    gpuButtons.Add(btn);
                }
            }
            RefreshGpu();
            cpu.Update(Fmt.N(s.cpu.busy, "0.#"), "%", T("logicalCores", s.n) + (s.cpu.load?.Length > 0 ? "  ·  " + T("load", Fmt.N(s.cpu.load[0], "0.00")) : ""), h.Cpu, h.End, interval: s.interval);
            double mp = 100.0 * s.mem.used / s.mem.total;
            mem.Update(Fmt.N(mp, "0.#"), "%", Fmt.Bytes(s.mem.used) + " / " + Fmt.Bytes(s.mem.total), h.Mem, h.End, interval: s.interval);
            var throughput = Fmt.Bytes(s.net.Sum(), true).Split(' ');
            double limit = Math.Max(1024, 1.08 * Math.Max(h.Rx.Max(x => x.Value), h.Tx.Max(x => x.Value)));
            net.Update(throughput[0], throughput[1], "↓ " + Fmt.Bytes(s.net[0], true) + "   ↑ " + Fmt.Bytes(s.net[1], true), h.Rx, h.End, limit, h.Tx, s.interval);
            if (coreBox.Visibility == Visibility.Visible)
                UpdateCores();
            processes.Update(s);
        }
        void RefreshGpu()
        {
            int selected = history.SelectedGpu;
            var g = snapshot.gpu.FirstOrDefault(x => x.i == selected);
            gpuBox.Visibility = g == null ? Visibility.Collapsed : Visibility.Visible;
            gpuEmpty.Visibility = g == null ? Visibility.Visible : Visibility.Collapsed;
            gpuEmpty.Text = T(snapshot.gpu_status == "disabled" ? "gpuDisabled" : snapshot.gpu_status == "pending" ? "gpuPending" : snapshot.gpu_status == "unavailable" ? "gpuUnavailable" : "noGpu");
            tabs.Visibility = gpuIds.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < gpuButtons.Count; i++)
            {
                var item = snapshot.gpu[i];
                var b = gpuButtons[i];
                string title = "GPU " + item.i + " · " + Fmt.N(item.util) + "%";
                if (!Equals(b.Content, title))
                {
                    b.Content = title;
                    Tip(b, title);
                }
                bool active = item.i == selected;
                if (!Equals(b.Tag, active))
                {
                    b.Tag = active;
                    Color(b, Control.BackgroundProperty, active ? "Selected" : "Surface");
                    Color(b, Control.ForegroundProperty, active ? "Accent" : "Sub");
                }
            }
            if (g == null)
                return;
            tag.Text = "GPU " + g.i.ToString("00");
            model.Text = Fmt.Model(g.name);
            model.ToolTip = g.name;
            bool known = g.procs != null && g.processes_known != false;
            state.Text = g.util == null ? T("unknownUtil") : g.util > 0 ? T("computing") : g.procs?.Length > 0 || g.mem > Math.Max(512, (g.memtot ?? 0) * .05) ? T("memoryInUse") : known ? T("idle") : T("noCompute");
            util.Text = Fmt.N(g.util);
            vram.Text = Fmt.N(g.mem / 1024, "0.#") + " / " + Fmt.N(g.memtot / 1024, "0.#") + " GiB";
            heat.Text = Fmt.N(g.temp) + " °C";
            power.Text = Fmt.N(g.power) + " W";
            tasks.Text = known ? T("quantity", g.procs.Length) : "—";
            tasks.ToolTip = g.procs == null || g.procs.Length == 0 ? null : string.Join("\n", g.procs.Select(p => p.pid + "   " + p.name + "   " + Fmt.N(p.mem / 1024, "0.#") + " GiB"));
            if (history.Cards.TryGetValue(g.i, out var pair))
            { gpuPlot.Primary = pair[0]; gpuPlot.Secondary = pair[1]; }
            gpuPlot.End = history.End;
            gpuPlot.SampleInterval = snapshot.interval;
            gpuPlot.InvalidateVisual();
        }
        public void RefreshLanguage() => processes.UpdateLabels();

        void UpdateCores()
        {
            var values = snapshot.cpu.cores;
            while (cores.Children.Count > values.Length)
                cores.Children.RemoveAt(cores.Children.Count - 1);
            for (int i = 0; i < values.Length; i++)
            {
                if (i == cores.Children.Count)
                    cores.Children.Add(new Border { Width = 17, Height = 13, CornerRadius = new CornerRadius(3), Margin = new Thickness(2), Background = Brush("Accent") });
                var b = (Border)cores.Children[i];
                b.Background = Brush("Accent");
                b.Opacity = .18 + .82 * Math.Max(0, Math.Min(1, values[i] / 100));
                b.ToolTip = "CPU " + i + "  ·  " + Fmt.N(values[i], "0.#") + "%";
            }
        }
    }

    static class ElementSize
    {
        public static T WithSize<T>(this T e, double w, double h) where T : FrameworkElement { e.Width = w; e.Height = h; return e; }
    }
}
