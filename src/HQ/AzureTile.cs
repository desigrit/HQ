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
        double high = Math.Max(0, (double)(days.Max() ?? 0)), low = Math.Min(0, (double)(days.Min() ?? 0));
        double scale = (bottom - top - 4) / (high == low ? 1 : high - low);
        double zero = bottom - 2 + low * scale;
        for (int i = 0; i < days.Length; i++)
        {
            double x = 24 + i * step + gap / 2, barWidth = step - gap;
            if (days[i] is not decimal cost)
            {
                c.At(Round(EdgeColor, 2), x, zero - 1.5, barWidth, 3);
                continue;
            }
            double value = (double)cost * scale;
            double y = zero - Math.Max(0, value);
            var bar = c.At(Round(Blue, Math.Min(5, barWidth / 2)), x, y - 1, barWidth, Math.Abs(value) + 2);
            var label = $"{period} {i + 1} · {new AzureMoney(cost, data.Current!.Value.Currency)}";
            bar.Named(label);
            ToolTipService.SetToolTip(bar, label);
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
