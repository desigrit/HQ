namespace HQ;

internal sealed partial class MainWindow
{
    void AzureTile()
    {
        var c = _panels[Layout.Azure];
        c.Children.Clear();
        if (!_boxes.TryGetValue(Layout.Azure, out var b)) return;
        double w = b.Width, h = b.Height, width = w - 48;
        bool small = w < 430 || h < 275;
        c.Heading(Mark.Cloud, "Azure", w);
        if (_statement is not { } data)
        {
            bool signedIn = _prefs.AzureAccount.Length > 0;
            bool loading = !_connectingAzure && signedIn && _prefs.AzureSubscription != Guid.Empty && _azureError == null;
            string message = _connectingAzure ? "Signing in with Microsoft…" : _azureError ??
                (!signedIn ? "See this month’s spend and last month’s bill." :
                 loading ? "Loading costs…" : _searchedAzure && _subscriptions.Length == 0
                    ? "Check your Azure directory in Settings." : "Choose an Azure subscription.");
            double mid = (h + 52) / 2;
            var hint = c.Label(message, 24, mid - (loading ? 42 : 78), width, 84, small ? 18 : 21, Muted, false, TextAlignment.Center);
            hint.TextWrapping = TextWrapping.Wrap;
            if (!loading)
                c.At(Btn(signedIn || _connectingAzure ? "Azure settings" : "Connect Azure", () => Settings(AzurePage),
                    size: 20, bg: Pad, color: Blue), (w - 194)/2, mid + 16, 194, 54);
            return;
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        string period = data.Month.ToString(small ? "MMM" : "MMMM", culture);
        string status = _azureError == null ? $"{period} so far" : $"{period} · Offline";
        c.Label(status, 130, 13, w - 154, 40, small ? 17 : 19, Muted, false, TextAlignment.Right);

        void Amount(string text, double x, double y, double space, double height, double font, bool right)
        {
            var value = c.Label(text, x, y, space, height, font, Ink, true, right ? TextAlignment.Right : TextAlignment.Left)
                .Type(600, -18).Tabular();
            value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (value.DesiredSize.Width > space) value.FontSize *= (space - 2) / value.DesiredSize.Width;
        }

        double size = small ? 51 : Math.Clamp(h * .215, 54, 100);
        Amount(data.Current?.ToString() ?? "Pending", 22, 51, width + 2, size * 1.24, data.Current.HasValue ? size : size * .68, false);
        double divider = h - (small ? 56 : 65);
        double top = 64 + size * 1.24, bottom = divider - (small ? 12 : 18);
        var days = data.Daily;
        double step = width / days.Length, gap = Math.Clamp(step * .25, 2, 6);
        // Keep the project order fixed across days. Refunds extend below a
        // shared zero line, even on a day with positive charges as well.
        string[] colors = [Blue, Purple, Teal, Orange, MemoryColor, Dark ? "F393B6" : "AD3C72"];
        var projects = data.Projects;
        var bars = Enumerable.Range(0, days.Length).Select(i => projects
            .Select((p, j) => (p.Name, Cost: p.Daily[i], Color: colors[j % colors.Length]))
            .Where(s => s.Cost != 0).ToArray()).ToArray();
        var positive = bars.Select(s => s.Where(p => p.Cost > 0).Sum(p => p.Cost)).ToArray();
        var negative = bars.Select(s => s.Where(p => p.Cost < 0).Sum(p => p.Cost)).ToArray();
        double high = (double)positive.Max(), low = (double)negative.Min();
        double scale = (bottom - top - 4) / (high == low ? 1 : high - low);
        double zero = bottom - 2 + low * scale;
        string AmountText(decimal cost) => new AzureMoney(cost, data.Current!.Value.Currency).ToString();
        int selected = Array.FindLastIndex(days, day => day.HasValue);
        if (selected >= 0)
        {
            var details = new Flyout();
            var chart = c.At(Btn("Daily project costs", () => { }, bg: Clear, iconOnly: true),
                24, top, width, bottom - top);
            chart.CornerRadius = new(6);
            int Index(PointerRoutedEventArgs e) => Math.Clamp((int)(e.GetCurrentPoint(chart).Position.X / step), 0, days.Length - 1);
            var tooltip = new ToolTip();
            ToolTipService.SetToolTip(chart, tooltip);
            chart.PointerMoved += (_, e) =>
            {
                int i = Index(e);
                tooltip.Content = $"{period} {i + 1} · " + (days[i] is decimal cost ? AmountText(cost) : "Pending");
            };
            chart.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
            {
                selected = Index(e);
            }), true);
            var list = new StackPanel { Spacing = 12, Width = 270 };
            var scroll = Scroll(list);
            var back = ActionIcon("Previous day", "\uE76B", () => { }, 16);
            var next = ActionIcon("Next day", "\uE76C", () => { }, 16);
            back.Click += (_, _) => { selected = Math.Max(0, selected - 1); ShowDay(); };
            next.Click += (_, _) => { selected = Math.Min(days.Length - 1, selected + 1); ShowDay(); };
            void ShowDay()
            {
                back.IsEnabled = selected > 0;
                next.IsEnabled = selected < days.Length - 1;
                scroll.ChangeView(null, 0, null, true);
                list.Children.Clear();
                var heading = new Grid();
                var day = Text($"{period} {selected + 1}", 18, Muted, true);
                var sum = Text(days[selected] is decimal cost ? AmountText(cost) : "Pending", 18, Ink, true, TextAlignment.Right);
                heading.Children.Add(day); heading.Children.Add(sum);
                list.Children.Add(heading);
                foreach (var item in bars[selected])
                {
                    var row = new Grid();
                    row.ColumnDefinitions.Add(new() { Width = new GridLength(20) });
                    row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                    var key = Round(item.Color, 4);
                    key.Width = key.Height = 11; key.HorizontalAlignment = HorizontalAlignment.Left;
                    var title = Text(item.Name, 16);
                    title.TextWrapping = TextWrapping.Wrap;
                    title.Margin = new Thickness(0, 0, 10, 0);
                    var amount = Text(AmountText(item.Cost), 16).Tabular();
                    Grid.SetColumn(title, 1); Grid.SetColumn(amount, 2);
                    row.Children.Add(key); row.Children.Add(title); row.Children.Add(amount);
                    list.Children.Add(row);
                }
            }
            var popup = new StackPanel { Spacing = 12, RequestedTheme = _root.RequestedTheme };
            var nav = new Grid();
            back.HorizontalAlignment = HorizontalAlignment.Left; next.HorizontalAlignment = HorizontalAlignment.Right;
            back.Width = next.Width = 48; back.Height = next.Height = 44;
            nav.Children.Add(back); nav.Children.Add(Text("Projects", 18, Ink, true, TextAlignment.Center)); nav.Children.Add(next);
            popup.Children.Add(nav);
            scroll.MaxHeight = 265;
            popup.Children.Add(scroll);
            details.Content = popup;
            details.Opening += (_, _) => ShowDay();
            chart.Flyout = details;
        }
        for (int i = 0; i < days.Length; i++)
        {
            double x = 24 + i * step + gap / 2, barWidth = step - gap;
            if (days[i] is not decimal cost)
            {
                c.At(Round(EdgeColor, 2), x, zero - 1.5, barWidth, 3).IsHitTestVisible = false;
                continue;
            }
            decimal height = positive[i] - negative[i];
            double y = zero - (double)positive[i] * scale;
            var bar = c.At(Round(Blue, Math.Min(4, barWidth / 2)), x, y - 1, barWidth, (double)height * scale + 2);
            bar.IsHitTestVisible = false;
            bar.Named($"{period} {i + 1} · {AmountText(cost)}");
            if (height == 0) continue;
            var stack = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            decimal cursor = 0;
            foreach (var part in bars[i].Where(p => p.Cost > 0).Reverse().Concat(bars[i].Where(p => p.Cost < 0)))
            {
                var color = Brush(part.Color).Color;
                stack.GradientStops.Add(new() { Color = color, Offset = (double)(cursor / height) });
                cursor += Math.Abs(part.Cost);
                stack.GradientStops.Add(new() { Color = color, Offset = (double)(cursor / height) });
            }
            bar.Background = stack;
        }
        c.At(Round(EdgeColor, 0), 24, divider, width, 1);
        var previous = data.Month.AddMonths(-1).ToString(small ? "MMM" : "MMMM", culture);
        string title = previous + (data.Invoiced ? " bill" : " cost");
        string amount = data.Previous?.ToString() ?? "Unavailable";
        var button = c.At(Btn($"{title}, {amount}. Azure settings", () => Settings(AzurePage), bg: Clear, iconOnly: true),
            12, divider + 1, w - 24, h - divider - 4);
        ToolTipService.SetToolTip(button, "Azure settings");
        double left = small ? 112 : 174;
        c.Label(title, 24, divider, left, h - divider - 3, small ? 18 : 21, Muted);
        Amount(amount, 24 + left, divider, width - left, h - divider - 3, small ? 22 : 26, true);
    }
}
