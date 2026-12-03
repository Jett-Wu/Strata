using System;
using static LabMon.Locale;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static LabMon.Ui;

namespace LabMon
{
    sealed class UsageListState
    {
        public string Query = "", Expanded;
        public bool Descending = true;
        public int Sort = 2, Page;
    }

    sealed class ProcessTable : StackPanel
    {
        static readonly double[] Widths = { 1.8, .95, 1.05, .8, 1.05, .65, 1 };
        readonly Button users, processes, previous, next, back;
        readonly Button[] columns = new Button[Widths.Length];
        readonly TextBox filter = new TextBox { MinHeight = 30, Padding = new Thickness(6, 3, 6, 3), MaxLength = 200 };
        readonly TextBlock placeholder = Text("", 12, "Muted"), count = Text("", 12, "Muted");
        readonly TextBlock empty = Text("", 13, "Muted"), position = Text("", 12, "Muted");
        readonly Grid header = Line();
        readonly StackPanel body = new StackPanel(), pager;
        readonly Dictionary<string, Grid> rows = new Dictionary<string, Grid>();
        List<Usage> items = new List<Usage>();
        Snapshot snapshot;
        readonly DashboardState view;
        UsageListState ListState => view.CurrentList;
        bool compact, narrow;

        public ProcessTable(DashboardState view)
        {
            this.view = view;
            users = Button("users", () => Mode(true, null));
            processes = Button("processes", () => Mode(false, null));
            var tabs = Row(users, processes.Gap(3), count.Gap(8));
            var search = new Grid { Width = 142, HorizontalAlignment = HorizontalAlignment.Left };
            search.Children.Add(filter);
            search.Children.Add(placeholder.Gap(9));
            placeholder.IsHitTestVisible = false;
            filter.TextChanged += (_, __) => {
                var list = ListState;
                if (list.Query == filter.Text) return;
                list.Query = filter.Text; list.Page = 0; list.Expanded = null; Refresh();
            };
            var toolbar = Pair(tabs, search);
            toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Children.Add(toolbar.Gap(0, 0, 0, 7));
            back = Button("", () => Mode(true, null), null, "Soft", "Sub");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(back.Gap(0, 0, 0, 5));
            for (int i = 0; i < columns.Length; i++)
            {
                int index = i;
                var button = Button("", () => {
                    var list = ListState;
                    list.Descending = index == list.Sort ? !list.Descending : index != 0 && index != 5;
                    list.Sort = index; list.Page = 0; UpdateHeadings(); Refresh();
                });
                button.Padding = new Thickness(5, 3, 0, 3);
                button.MinHeight = 26; button.FontSize = 12;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                Color(button, Control.ForegroundProperty, "Sub"); columns[i] = button;
                Add(header, button, i);
            }
            var panel = new StackPanel();
            panel.Children.Add(Box(header, "Soft", 6));
            panel.Children.Add(body);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(empty.Gap(0, 8, 0, 8));
            previous = Button("previous", () => { ListState.Page--; Refresh(); });
            next = Button("next", () => { ListState.Page++; Refresh(); });
            pager = Row(previous, position.Gap(6, 0, 6), next);
            pager.HorizontalAlignment = HorizontalAlignment.Right;
            panel.Children.Add(pager);
            Children.Add(Box(panel, "Surface", 10, 7, "Line"));
            SizeChanged += (_, e) => {
                bool stackSearch = ActualWidth < 500;
                Grid.SetRow(search, stackSearch ? 1 : 0);
                Grid.SetColumn(search, stackSearch ? 0 : 1);
                search.Margin = new Thickness(0, stackSearch ? 5 : 0, 0, 0);
                bool twoLines = ActualWidth < 440, shortTable = ActualWidth < 660;
                if (twoLines == compact && shortTable == narrow && e.PreviousSize.Width > 0) return;
                compact = twoLines; narrow = shortTable;
                LayoutLine(header, true);
                foreach (var row in rows.Values) LayoutLine(row, false);
                Refresh();
            };
            ShowMode();
        }

        static Grid Line()
        {
            var grid = new Grid();
            foreach (var w in Widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            return grid;
        }

        void LayoutLine(Grid grid, bool labels)
        {
            for (int i = 0; i < Widths.Length; i++)
            {
                bool hidden = (i == 0 && compact) || (i >= 5 && narrow);
                grid.ColumnDefinitions[i].Width = hidden ? new GridLength(0) : new GridLength(Widths[i], GridUnitType.Star);
                var child = (FrameworkElement)grid.Children[i];
                child.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
                Grid.SetRow(child, !labels && compact && i > 0 ? 1 : 0);
            }
            if (!labels)
            {
                var name = (FrameworkElement)grid.Children[0];
                name.Visibility = Visibility.Visible;
                Grid.SetColumn(name, compact ? 1 : 0);
                Grid.SetColumnSpan(name, compact ? 4 : 1);
            }
        }

        void Mode(bool usersMode, string owner)
        {
            if (view.ByUser == usersMode && view.Owner == owner) return;
            view.ByUser = usersMode;
            view.Owner = owner;
            view.UserJobs = owner == null ? null : new UsageListState();
            ShowMode();
        }

        void ShowMode()
        {
            Color(users, Control.BackgroundProperty, view.ByUser ? "Selected" : "Surface");
            Color(processes, Control.BackgroundProperty, view.ByUser ? "Surface" : "Selected");
            UpdateLabels();
            filter.Text = ListState.Query;
            Refresh();
        }

        public void UpdateLabels()
        {
            placeholder.Text = view.ByUser ? T("findUser") : T("findJob");
            Tip(filter, view.ByUser ? T("findUserHint") : T("findJobHint"));
            back.Visibility = view.Owner == null ? Visibility.Collapsed : Visibility.Visible;
            if (view.Owner != null)
            {
                back.Content = "‹  " + T("allUsers") + "   /   " + (view.Owner.Length == 0 ? T("unknownUser") : view.Owner);
                Tip(back, T("backUsers"));
            }
            UpdateHeadings();
        }

        public void Update(Snapshot value)
        {
            snapshot = value; items = Usage.Processes(value); Refresh();
        }

        IComparable SortValue(Usage row)
        {
            switch (ListState.Sort)
            {
                case 0: return row.Name;
                case 1: return row.Sm;
                case 2: return row.Vram;
                case 3: return row.Cpu;
                case 4: return row.Ram;
                case 5: return row.Cards;
                default: return view.ByUser ? (double?)row.Count : row.Uptime;
            }
        }

        void UpdateHeadings()
        {
            bool byUser = view.ByUser;
            var labels = new[] { byUser ? T("user") : T("jobPid"), byUser ? T("gpuTotal") : T("gpuCompute"), T("vram"), "CPU", T("ram"), T("gpuCard"), byUser ? T("procCount") : T("elapsed") };
            var hints = new[] { byUser ? T("userHint") : T("jobHint"),
                byUser ? T("sumHint") : T("smHint"),
                T("vramHint"), T("cpuHint"), T("rssHint"), T("cardHint"), byUser ? T("pidHint") : T("elapsedHint") };
            for (int i = 0; i < labels.Length; i++)
            {
                columns[i].Content = labels[i] + (i == ListState.Sort ? ListState.Descending ? " ↓" : " ↑" : "");
                columns[i].ToolTip = hints[i]; AutomationProperties.SetName(columns[i], labels[i]);
            }
        }

        void Refresh()
        {
            if (snapshot == null || ActualWidth <= 0) return;
            var state = ListState;
            string q = state.Query.Trim(), userFilter = view.Owner;
            bool byUser = view.ByUser;
            placeholder.Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            IEnumerable<Usage> list = byUser ? Usage.Users(items) : items.Where(x => userFilter == null || x.User == userFilter);
            var keyed = list.Where(x => q.Length == 0 || (byUser ? x.Name : x.Pid + " " + x.Name + " " + x.User + " " + x.Command)
                .IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).Select(x => new { Item = x, Value = SortValue(x) });
            var ranked = keyed.OrderBy(x => x.Value == null);
            var ordered = (state.Descending ? ranked.ThenByDescending(x => x.Value) : ranked.ThenBy(x => x.Value))
                .ThenByDescending(x => x.Item.Cpu).ThenBy(x => x.Item.Name, StringComparer.Ordinal)
                .ThenBy(x => x.Item.Pid).ThenBy(x => x.Item.Device).Select(x => x.Item).ToList();
            count.Text = byUser ? T("usersCount", ordered.Count) : T("jobsCount", ordered.Select(x => x.Pid).Distinct().Count());
            empty.Text = q.Length > 0 ? T("noMatch") : userFilter != null ? T("noUserJobs") : T("noJobs");
            empty.Visibility = ordered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int pageSize = byUser || compact ? 3 : 6;
            int pages = Math.Max(1, (ordered.Count + pageSize - 1) / pageSize);
            int page = state.Page = Math.Max(0, Math.Min(state.Page, pages - 1));
            position.Text = (page + 1) + " / " + pages;
            pager.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            previous.IsEnabled = page > 0; next.IsEnabled = page + 1 < pages;
            var visible = ordered.Skip(page * pageSize).Take(pageSize).ToArray();
            var keys = new HashSet<string>(visible.Select(x => x.Key));
            foreach (var old in rows.Keys.Where(k => !keys.Contains(k)).ToArray()) { body.Children.Remove(rows[old]); rows.Remove(old); }
            if (state.Expanded != null && !keys.Contains(state.Expanded)) state.Expanded = null;
            for (int i = 0; i < visible.Length; i++)
            {
                var item = visible[i];
                if (!rows.TryGetValue(item.Key, out var row)) rows[item.Key] = row = NewRow();
                if (i >= body.Children.Count || body.Children[i] != row) { body.Children.Remove(row); body.Children.Insert(i, row); }
                Fill(row, item);
            }
        }

        Grid NewRow()
        {
            var row = Line();
            var entity = Button("", null);
            entity.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            entity.Padding = new Thickness(5, 4, 3, 4);
            var name = new DockPanel();
            var suffix = Text("", 12, "Muted").Gap(4);
            DockPanel.SetDock(suffix, Dock.Right);
            name.Children.Add(suffix);
            name.Children.Add(Text("", 13, "Ink", true));
            entity.Content = name;
            entity.Click += (_, __) => {
                var item = (Usage)entity.Tag;
                if (view.ByUser) Mode(false, item.User);
                else { ListState.Expanded = ListState.Expanded == item.Key ? null : item.Key; Refresh(); }
            };
            Add(row, entity);
            for (int i = 1; i < Widths.Length; i++) Add(row, Text("", 13, i == 2 ? "Ink" : "Sub").Gap(5, 4, 2, 4), i);
            var detail = Text("", 12, "Sub");
            detail.TextWrapping = TextWrapping.Wrap; detail.TextTrimming = TextTrimming.None;
            Add(row, detail.Gap(5, 3, 5, 9), 0, 2); Grid.SetColumnSpan(detail, Widths.Length);
            var rule = Box(null, "Line", 0);
            rule.Height = 1; rule.VerticalAlignment = VerticalAlignment.Bottom; rule.IsHitTestVisible = false;
            Add(row, rule); Grid.SetColumnSpan(rule, Widths.Length); Grid.SetRowSpan(rule, 3);
            LayoutLine(row, false);
            return row;
        }

        void Fill(Grid row, Usage item)
        {
            bool byUser = view.ByUser;
            var name = (Button)row.Children[0];
            name.Tag = item;
            var label = (DockPanel)name.Content;
            label.HorizontalAlignment = byUser ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            ((TextBlock)label.Children[0]).Text = byUser ? "›" :
                (narrow && item.Device.HasValue ? "GPU " + item.Device + " · " : "") + item.Pid;
            ((TextBlock)label.Children[1]).Text = item.Name;
            Tip(name, byUser ? item.Name + " · " + T("jobsCount", item.Count) + " · GPU " + item.Cards : (item.Command ?? item.Name));
            var values = new[] { Usage.Percent(item.Sm), Usage.Size(item.Vram * 1048576), Usage.Percent(item.Cpu),
                Usage.Size(item.Ram), item.Cards, byUser ? T("quantity", item.Count) : item.Uptime.HasValue ? Fmt.Up(item.Uptime.Value) : "—" };
            for (int i = 1; i < Widths.Length; i++) ((TextBlock)row.Children[i]).Text = values[i - 1];
            ((FrameworkElement)row.Children[1]).ToolTip = item.Sm.HasValue ? columns[1].ToolTip :
                item.Cards == "—" ? T("noContext") : T(snapshot?.ProbeStatus ?? "noSm");
            if (snapshot != null)
                ((FrameworkElement)row.Children[4]).ToolTip = Usage.Size(item.Ram) + " · " + T("ramShare", Usage.Percent(item.Ram * 100 / snapshot.mem.total));
            var d = (TextBlock)row.Children[Widths.Length];
            d.Visibility = ListState.Expanded == item.Key && !byUser ? Visibility.Visible : Visibility.Collapsed;
            if (d.Visibility == Visibility.Visible)
                d.Text = (item.User.Length == 0 ? T("unknownUser") : item.User) + "  ·  PID " + item.Pid + "  ·  GPU " + item.Cards +
                    "  ·  " + T("bandwidth", Usage.Percent(item.Bandwidth)) + (item.Uptime.HasValue ? "  ·  " + T("uptime", Fmt.Up(item.Uptime.Value)) : "") +
                    "\n" + (item.Command ?? item.Name);
        }
    }
}
