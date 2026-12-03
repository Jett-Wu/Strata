using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Xml.Linq;
using Microsoft.Win32;

namespace LabMon
{
    static class Ui
    {
        static readonly Dictionary<string, SolidColorBrush> paints = new Dictionary<string, SolidColorBrush>();
        static readonly Dictionary<string, Geometry> symbols = new Dictionary<string, Geometry>();
        public static bool Dark { get; private set; }
        public static readonly Geometry Logo;
        static Ui()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Strata.Logo"))
                Logo = Geometry.Parse(XDocument.Load(stream).Root.Elements().Single().Attribute("d").Value);
            Logo.Freeze();
            string[] shapes = {
                "globe|M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M2,12 H22 M12,2 C6,7 6,17 12,22 C18,17 18,7 12,2",
                "server|M4,3.5 H20 Q21,3.5 21,5 V9 Q21,10.5 20,10.5 H4 Q3,10.5 3,9 V5 Q3,3.5 4,3.5 Z M4,13.5 H20 Q21,13.5 21,15 V19 Q21,20.5 20,20.5 H4 Q3,20.5 3,19 V15 Q3,13.5 4,13.5 Z M7,7 H9 M7,17 H9",
                "grid|M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
                "plus|M12,4 V20 M4,12 H20","import|M12,3 V15 M7,10 L12,15 17,10 M4,15 V20 H20 V15",
                "export|M12,16 V4 M7,9 L12,4 17,9 M4,15 V20 H20 V15","arrow|M4,12 H20 M14,6 L20,12 14,18",
                "chev|M9,5 L16,12 9,19","play|M7,4 L20,12 7,20 Z","pause|M8,5 V19 M16,5 V19",
                "sun|M12,1.5 V4 M12,20 V22.5 M1.5,12 H4 M20,12 H22.5 M4.5,4.5 L6.3,6.3 M17.7,17.7 L19.5,19.5 M4.5,19.5 L6.3,17.7 M17.7,6.3 L19.5,4.5 M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12",
                "moon|M20.7,14.2 A8.8,8.8 0 0 1 9.8,3.3 A9.1,9.1 0 1 0 20.7,14.2 Z","system|M3,4 H21 V17 H3 Z M12,17 V21 M7,21 H17",
                "edit|M4,20 L9,19 20,8 16,4 5,15 Z M13,7 L17,11","chip|M6,6 H18 V18 H6 Z M9,2.5 V6 M15,2.5 V6 M9,18 V21.5 M15,18 V21.5 M2.5,9 H6 M2.5,15 H6 M18,9 H21.5 M18,15 H21.5 M10,10 H14 V14 H10 Z",
                "memory|M2.5,6 H21.5 V17 H2.5 Z M6,9 V13 M10,9 V13 M14,9 V13 M18,9 V13 M6,17 V20 M10,17 V20 M14,17 V20 M18,17 V20",
                "network|M7,20 V4 M3,8 L7,4 11,8 M17,4 V20 M13,16 L17,20 21,16",
                "pulse|M2,13 H7 L10,5 14,19 17,11 H22",
                "refresh|M20,10 A8,8 0 1 0 20,15 M20,3 V10 H13"
            };
            foreach (string pair in shapes)
            { var p = pair.Split('|'); var g = Geometry.Parse(p[1]); g.Freeze(); symbols[p[0]] = g; }
        }
        public static SolidColorBrush Paint(string color)
        {
            if (!paints.TryGetValue(color, out var b))
            { b = (SolidColorBrush)new BrushConverter().ConvertFromString(color); b.Freeze(); paints[color] = b; }
            return b;
        }
        public static SolidColorBrush Brush(string key) => key.StartsWith("#") ? Paint(key) : (SolidColorBrush)Application.Current.Resources[key];
        public static void Color(FrameworkElement e, DependencyProperty p, string key)
        {
            if (key.StartsWith("#"))
                e.SetValue(p, Paint(key));
            else
                e.SetResourceReference(p, key);
        }
        public static void Theme(string value)
        {
            Dark = value == "dark" || (value != "light" && Convert.ToInt32(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) == 0);
            void Set(string key, string light, string dark) => Application.Current.Resources[key] = Paint(Dark ? dark : light);
            Set("Canvas",     "#F5F7FA", "#17171A");
            Set("Sidebar",    "#FBFCFD", "#1C1C20");
            Set("Surface",    "#FFFFFF", "#232328");
            Set("Ink",        "#263246", "#F3F2F4");
            Set("Sub",        "#49596C", "#C4C2CA");
            Set("Muted",      "#5B6B7D", "#AAA8B2");
            Set("Line",       "#D8DFE8", "#3B3B41");
            Set("Soft",       "#EDF1F5", "#303035");
            Set("Selected",   "#E4ECF8", "#34313F");
            Set("Accent",     "#405F94", "#BDB3EE");
            Set("OnAccent",   "#FFFFFF", "#262232");
            Set("Hover",      "#64768D", "#BBB9C7");
            Set("Network",    "#417579", "#93B9D1");
            Set("Memory",     "#806178", "#D7B48D");
            Set("Danger",     "#A2474C", "#EDACA5");
            Set("AlertFill",  "#F9EDEE", "#453333");
            Set("Online",     "#347555", "#85C7A3");
            Set("HeroSurface","#EAF0F8", "#27282E");
            Set("HeroInk",    "#263246", "#F7F6F9");
            Set("HeroSub",    "#4C5A6E", "#C1C0CA");
            Set("HeroLine",   "#CCD7E5", "#49494F");
            Set("HeroGrid",   "#BECCDC", "#53535C");
            Set("HeroCompute","#405F94", "#B7ACF1");
            Set("HeroMemory", "#806178", "#BCA483");
        }
        public static TextBlock Text(string value, double size = 14, string color = "Ink", bool bold = false)
        {
            var t = new TextBlock
            {
                Text = value,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Color(t, TextBlock.ForegroundProperty, color);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }
        public static TextBlock Caption(string key, double size = 14, string color = "Ink", bool bold = false)
        {
            var text = Text("", size, color, bold);
            Locale.Bind(text, TextBlock.TextProperty, key);
            return text;
        }
        public static StackPanel Row(params UIElement[] items)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in items)
                p.Children.Add(c);
            return p;
        }
        public static T Gap<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
        { e.Margin = new Thickness(l, t, r, b); return e; }
        public static Border Box(UIElement child, string bg, double radius = 10, double pad = 0, string border = null)
        {
            var b = new Border { Child = child, CornerRadius = new CornerRadius(radius), Padding = new Thickness(pad) };
            Color(b, Border.BackgroundProperty, bg);
            if (border != null)
            { Color(b, Border.BorderBrushProperty, border); b.BorderThickness = new Thickness(1); }
            return b;
        }
        public static FrameworkElement Icon(string name, double size = 18, string color = "Sub")
        {
            bool logo = name == "logo";
            var path = new Path
            {
                Data = logo ? Logo : symbols[name],
                StrokeThickness = 1.65,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            Color(path, logo ? Shape.FillProperty : Shape.StrokeProperty, color);
            var canvas = new Canvas { Width = logo ? 48 : 24, Height = logo ? 48 : 24 };
            canvas.Children.Add(path);
            return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        }
        public static void SetButtonContent(Button button, string key, string glyph, string fg = "Ink", bool iconOnly = false)
        {
            var row = Row();
            if (glyph != null)
                row.Children.Add(Icon(glyph, 16, fg));
            if (key != "" && !iconOnly)
                row.Children.Add(Caption(key, 13, fg, true).Gap(glyph == null ? 0 : 7));
            button.Content = row;
            if (key != "") Locale.Bind(button, AutomationProperties.NameProperty, key);
            if (iconOnly) Locale.Bind(button, FrameworkElement.ToolTipProperty, key);
            else button.ClearValue(FrameworkElement.ToolTipProperty);
        }
        public static Button Button(string label, Action action, string glyph = null, string bg = null, string fg = "Ink", bool border = false)
        {
            var b = new Button { MinHeight = 31 };
            SetButtonContent(b, label, glyph, fg);
            if (bg != null)
                Color(b, Control.BackgroundProperty, bg);
            if (border)
            { Color(b, Control.BorderBrushProperty, "Line"); b.BorderThickness = new Thickness(1); }
            if (action != null)
                b.Click += (_, __) => action();
            return b;
        }
        public static void Tip(FrameworkElement e, string tip)
        { e.ToolTip = tip; AutomationProperties.SetName(e, tip); }
        public static Grid Pair(UIElement left, UIElement right)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Add(g, left);
            Add(g, right, 1);
            return g;
        }
        public static void Add(Grid g, UIElement e, int col = 0, int row = 0)
        { Grid.SetColumn(e, col); Grid.SetRow(e, row); g.Children.Add(e); }
        public static void Appear(FrameworkElement element)
        {
            if (SystemParameters.ClientAreaAnimation)
                element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.32, 1, TimeSpan.FromMilliseconds(190)) { FillBehavior = FillBehavior.Stop });
        }
    }

    // Vector signal contours for the first-run cover, drawn at the window's actual DPI.
    sealed class Contours : FrameworkElement
    {
        static readonly DependencyProperty StrokeProperty = Shape.StrokeProperty.AddOwner(typeof(Contours),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public Contours() { SetResourceReference(StrokeProperty, "HeroCompute"); }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 20 || h < 20)
                return;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            for (int k = 0; k < 31; k++)
            {
                double a = k / 30.0;
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    for (int i = 0; i <= 90; i++)
                    {
                        double x = i / 90.0, peak = .37 + .23 * a;
                        double y = .74 + .53 * a - (.47 + .2 * a) * Math.Exp(-Math.Pow((x - peak) / (.19 + .16 * a), 2))
                          - .36 * Math.Exp(-Math.Pow((x - 1.09) / .32, 2)) + .085 * Math.Sin(6 * x + 2.2 * a);
                        Point p = new Point(w * x, h * y);
                        if (i == 0)
                            g.BeginFigure(p, false, false);
                        else
                            g.LineTo(p, true, false);
                    }
                }
                dc.PushOpacity((Ui.Dark ? .26 : .11) + .22 * (1 - a));
                dc.DrawGeometry(null, new Pen((Brush)GetValue(StrokeProperty), k % 5 == 0 ? 1.45 : .85), line);
                dc.Pop();
            }
            dc.Pop();
        }
    }

    struct Reading
    {
        public double Time, Value;
        public Reading(double time, double value) { Time = time; Value = value; }
    }

    sealed class Trend : FrameworkElement
    {
        public IReadOnlyList<Reading> Primary, Secondary;
        public string Tint = "Accent", Other = "Muted";
        public bool Hero;
        public double Limit = 100;
        readonly TranslateTransform slide = new TranslateTransform();
        double end;
        public double End
        {
            get => end;
            set
            {
                double step = value - end;
                if (end > 0 && step > 0 && step <= 3.5 && IsVisible && ActualWidth > 7 && SystemParameters.ClientAreaAnimation)
                {
                    double offset = (ActualWidth - 7) * step / 60;
                    slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(offset, 0, TimeSpan.FromMilliseconds(180))
                    { FillBehavior = FillBehavior.Stop, DecelerationRatio = .6 });
                }
                end = value;
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 4 || h < 4)
                return;
            var rect = new Rect(0, 0, w, h);
            dc.PushClip(new RectangleGeometry(rect));
            double left = 3, right = w - 4, top = 5, bottom = h - 5;
            if (Hero)
            {
                var grid = new Pen(Ui.Brush("HeroGrid"), .7) { DashStyle = new DashStyle(new[] { 2.0, 5.0 }, 0) };
                for (int i = 0; i < 3; i++)
                { double y = top + (bottom - top) * i / 2; dc.DrawLine(grid, new Point(left, y), new Point(right, y)); }
            }
            Action<IReadOnlyList<Reading>, string, bool> draw = (data, key, fill) =>
            {
                if (data == null || data.Count == 0)
                    return;
                var brush = Ui.Brush(key);
                var points = new List<Point>();
                Action flush = () =>
                {
                    if (points.Count == 0)
                        return;
                    var line = new StreamGeometry();
                    using (var path = line.Open())
                    { path.BeginFigure(points[0], false, false); path.PolyLineTo(points.Skip(1).ToArray(), true, false); }
                    if (fill && points.Count > 1)
                    {
                        var area = new StreamGeometry();
                        using (var path = area.Open())
                        { path.BeginFigure(new Point(points[0].X, bottom), true, true); path.PolyLineTo(points, true, false); path.LineTo(new Point(points[points.Count - 1].X, bottom), false, false); }
                        var c = brush.Color;
                        var gradient = new LinearGradientBrush(System.Windows.Media.Color.FromArgb((byte)(Hero ? 60 : 38), c.R, c.G, c.B), System.Windows.Media.Color.FromArgb(0, c.R, c.G, c.B), 90);
                        dc.DrawGeometry(gradient, null, area);
                    }
                    var pen = new Pen(brush, fill ? 1.85 : 1.3) { LineJoin = PenLineJoin.Round };
                    if (Hero && !fill) pen.DashStyle = DashStyles.Dash;
                    dc.DrawGeometry(null, pen, line);
                    points.Clear();
                };
                double previous = 0;
                Point? last = null;
                foreach (var r in data)
                {
                    if (r.Time < End - 60 || r.Time > End + .05)
                        continue;
                    if (double.IsNaN(r.Value))
                    { flush(); previous = 0; last = null; continue; }
                    if (previous > 0 && r.Time - previous > Math.Max(3.5, SampleInterval * 2.5))
                        flush();
                    var p = new Point(left + (right - left) * (1 - (End - r.Time) / 60), bottom - (bottom - top) * Math.Max(0, Math.Min(1, r.Value / Math.Max(1, Limit))));
                    points.Add(p);
                    previous = r.Time;
                    last = p;
                }
                flush();
                if (last.HasValue)
                    dc.DrawEllipse(brush, null, last.Value, fill ? 2.7 : 1.85, fill ? 2.7 : 1.85);
            };
            dc.PushTransform(slide);
            draw(Primary, Tint, true);
            draw(Secondary, Other, false);
            dc.Pop();
            dc.Pop();
        }
        public double SampleInterval = 1;
    }
}
