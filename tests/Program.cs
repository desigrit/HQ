using HQ;
using System.Text.Json;
using System.Net;

if (args.Contains("--speech-lifetime"))
{
    Lifetime.Verify();
    return;
}

if (args.Contains("--github-read"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    var result = await new GitHub().Read("desigrit/HQ", timeout.Token);
    if (result.User.Calendar.Length < 350 || result.Runs.Length == 0 || result.Partial)
        throw new InvalidDataException("Incomplete GitHub data");
    Console.WriteLine($"Verified {result.User.Calendar.Length} calendar days and {result.Runs.Length} build results.");
    return;
}

if (args.Contains("--allowance"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(65));
    var data = await GitHub.ReadAllowance(timeout.Token);
    Console.WriteLine(JsonSerializer.Serialize(data));
    return;
}

int checks = 0;
void Assert(bool valid, string label)
{
    if (!valid) throw new Exception(label);
    checks++;
}
static JsonElement Parse(string data) => JsonSerializer.Deserialize<JsonElement>(data);
var random = new Random(42);
for (int mask = 0; mask < (1 << Layout.Count); mask++)
    for (int shape = 0; shape < 50; shape++)
    {
        var tiles = new Preferences().Tiles;
        for (int i = 0; i < Layout.Count; i++)
        {
            tiles[i].Size = random.Next(3);
            if (shape > 20 && random.Next(2) == 0) Layout.Resize(tiles, i, false, random.Next(345, 1400));
        }
        for (int i = 0; i < Layout.Count; i++) tiles[i].Enabled = (mask & 1 << i) != 0;
        if (shape > 35 && mask != 0)
            Layout.Resize(tiles, Array.FindIndex(tiles, t => t.Enabled), true, random.Next(274, 331));
        foreach (bool live in new[] { false, true })
        {
            var boxes = Layout.Arrange(tiles, live);
            Assert(boxes.Count == tiles.Count(t => t.Enabled), "visibility");
            foreach (var (i, b) in boxes)
            {
                Assert(tiles[i].Enabled && b.X >= 0 && b.Y >= 0 && b.X + b.Width <= 1920 && b.Y + b.Height <= 720 && b.Width >= 345 && b.Height >= 70, "bounds");
                Assert(!boxes.Any(p => p.Key != i && p.Value.Intersects(b)), "overlap");
            }
        }
    }
var prefs = new Preferences();
MeterHistoryTests.Verify(Assert);
var meter = new Metrics(43,29,7.5,4,1,"example");
Assert(meter.MemoryLabel == "7.5 G" && meter.MemoryLoad == 15.625, "48 G memory scale");
Assert((meter with { Vram = 48 }).MemoryLoad == 100 && (meter with { Vram = double.NaN }).MemoryLabel == "N/A", "memory extremes");
Assert((meter with { Vram = 6, Capacity = 12 }).MemoryLoad == 50, "use installed memory capacity");
Assert(Peripherals.Percent((byte)0)==0 && Peripherals.Percent((uint)99)==99 && Peripherals.Percent(255)==null
    && Peripherals.Percent(null)==null, "missing battery levels are distinct from zero");
var charges = Peripherals.Unique([new("mouse","Mouse",82),new("head","Headset",17),new("Mouse","Mouse",82),new("pad","Pad",255)]);
Assert(charges.Length==2 && charges[0].Level==17, "deduplicate and sort charges");
const string renderId = "{0.0.0.00000000}.{e0000000-abcd-4000-8000-123456789abc}";
Assert(Peripherals.EndpointId(@"\\?\SWD#MMDEVAPI#"+renderId+"#other")==renderId, "playback ID extraction");
Assert(GitHub.Valid("desigrit/HQ") && !GitHub.Valid("../example") && !GitHub.Valid("owner/..")
    && !GitHub.Valid("owner/repo?bad=true") && !GitHub.Valid("o/r/p"), "repository input");
var account=GitHub.ParseAccount("""{"data":{"viewer":{"login":"dev","repositories":{"nodes":[{"nameWithOwner":"dev/HQ"}]},"contributionsCollection":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-12-21","contributionCount":11}]}]}}}}}""");
Assert(account.Calendar.Single().Count == 11 && account.Repositories.Single()=="dev/HQ", "GitHub contribution calendar");
var month = new DateOnly(2026, 12, 1);
var usage = GitHubAllowance.Parse("owner", month.AddDays(15), 12m, "owner/dev\r\nowner/test\n", """
    {"usageItems":[
    {"date":"2026-12-02T00:00:00Z","product":"actions","sku":"Actions Windows","unitType":"Minutes","repositoryName":"dev","grossAmount":2.21,"netAmount":0},
    {"date":"2026-12-04","product":"Actions","sku":"Actions Linux","unitType":"minutes","repositoryName":"OWNER/TEST","grossAmount":0.32},
    {"date":"2026-12-08","product":"actions","sku":"Actions Windows","unitType":"Minutes","repositoryName":"public","grossAmount":23.5},
    {"date":"2026-12-08","product":"actions","sku":"Actions Storage","unitType":"GigabyteHours","repositoryName":"test","grossAmount":1},
    {"date":"2026-12-08","product":"actions","sku":"Actions self-hosted","unitType":"Minutes","repositoryName":"dev","grossAmount":40},
    {"date":"2026-12-05","product":"sandbox","sku":"Sandbox compute","unitType":"hours","grossAmount":0.47},
    {"date":"2026-11-30","product":"actions","sku":"Actions Linux","unitType":"Minutes","repositoryName":"dev","grossAmount":1}]}
    """);
Assert(usage.Measured == 3m && usage.Remaining(null) == .75, "only eligible compute for the current account and month");
var checkpoint = new GitHubCheckpoint("owner",month,3,6);
Assert(usage.Remaining(checkpoint)==.5 && Math.Abs((usage with { Measured=5 }).Remaining(checkpoint) - 1d/3) < 1e-12,
    "a billing reading tracks later compute");
Assert(usage.Remaining(checkpoint with {Login="other"}) == .75 && usage.Remaining(checkpoint with {Month=month.AddMonths(-1)})==.75 &&
    (usage with {Measured=13}).Remaining(null)==0 && (usage with {Measured=0,Month=month.AddMonths(1)}).Remaining(checkpoint)==1,
    "cap allowance, ignore another account and start full next month");
for (int offset = 0; offset < 7; offset++)
{
    var latestDay = new DateOnly(2027, 1, 3).AddDays(offset);
    Assert(GitHub.CalendarStart(latestDay) == new DateOnly(2026, 10, 18), "12 calendar weeks across New Year");
}
Assert(GitHub.CalendarStart(new DateOnly(2027, 1, 10)) == new DateOnly(2026, 10, 25), "GitHub window advances on Sunday");
var runs=GitHub.ParseRuns("dev/HQ","""{"workflow_runs":[{"id":34,"name":"Build","created_at":"2026-12-21T10:00:00Z","status":"completed","conclusion":"success","head_branch":"main"},{"id":33,"name":"Build","created_at":"2026-12-21T09:20:00Z","status":"in_progress","conclusion":null,"head_branch":"test"}]}""");
var latest=GitHub.Latest(runs.Concat(runs));
Assert(latest.Length==2 && latest[0].Active && latest[1].Label=="Passed" && latest[1].Link.AbsoluteUri=="https://github.com/dev/HQ/actions/runs/34", "active run priority and links");
var running = latest[0];
var queued = running with { Id = 42, Status = "queued", Created = running.Created.AddMinutes(1) };
var passed = running with { Status = "success" };
var failedBuild = running with { Status = "failure" };
Assert(running.Building && running.Label == "Building" && !queued.Building && !passed.Building, "only executing runs light the card");
Assert(GitHub.Latest([queued, running, passed]).First() == running, "a queued build cannot hide a running build");
Assert(GitHub.Finished([running], [passed]) == passed && GitHub.Finished([running], [failedBuild]) == failedBuild, "matching run result");
Assert(GitHub.Finished([running], [failedBuild with { Repo = "another/HQ" }]) == null &&
    GitHub.Finished([queued], [failedBuild]) == null && GitHub.Finished([running], []) == null, "no false finish on missing builds or repo changes");
Assert(GitHub.Finished([running], [passed, queued with { Status = "in_progress" }]) == null &&
    GitHub.Finished([running], [running with { Status = "cancelled" }]) == null, "overlapping and cancelled runs");
Assert(Layout.Time(new DateTime(2026, 12, 21, 3, 3, 0)) == "3:03 AM" &&
    Layout.Time(new DateTime(2026, 12, 21, 15, 3, 0)) == "3:03 PM" &&
    Layout.Time(new DateTime(2026, 12, 21, 12, 0, 0)) == "12:00 PM" &&
    Layout.Time(new DateTime(2026, 12, 21, 0, 0, 0)) == "12:00 AM", "12-hour time");
Assert(JsonSerializer.Deserialize<Preferences>("{}") is { Brightness: 100, Animations: true }, "existing users start at full brightness");
Assert(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(new Preferences { Brightness = 17, Animations = false })) is
    { Brightness: 17, Animations: false }, "brightness and animation preferences round trip");
for (int w = 345; w <= 1884; w++)
{
    int columns = HomeLayout.Columns(w);
    for (int count = 1; count <= columns; count++)
    {
        double width = HomeLayout.ButtonWidth(w, 8, count);
        Assert(width >= 260 && Math.Abs(width * count + (count - 1) * HomeLayout.Gap + 36 - w) < .001,
            "light buttons span the row without clipping at every dashboard width");
    }
}
Assert(HomeLayout.ButtonWidth(351, 2, 1) == 315 && HomeLayout.ButtonWidth(351, 1, 1) == 315 &&
       HomeLayout.ButtonWidth(618, 1, 1) == 286, "single and multi-column favorites");
foreach (int x in new[] { 4, 50, 89, 161, 236, 281, 311 })
{
    Assert(HomeLayout.Tap(x, 25, 315, 109, true, 65, false) == LampAction.Toggle, "tap name or row to toggle");
    Assert(HomeLayout.Tap(x, 72, 315, 109, false, 0, false) == LampAction.Toggle, "no palette dead area");
    Assert(HomeLayout.Tap(x, 72, 315, 109, true, 65, true) == LampAction.None, "swipe never toggles or opens palette");
}
Assert(HomeLayout.Tap(89, 70, 315, 109, true, 0, false) == LampAction.Palette &&
    HomeLayout.Tap(131, 70, 315, 109, true, 42, false) == LampAction.Palette &&
    HomeLayout.Tap(165, 70, 315, 109, true, 42, false) == LampAction.Toggle &&
    HomeLayout.Tap(250, 70, 315, 109, true, 250, false) == LampAction.Toggle,
    "palette and scene targets leave the rest of each light tappable");
Assert(JsonSerializer.Deserialize<Preferences>("{}")!.Theme == ThemeMode.System, "existing settings follow Windows");
foreach (var mode in Enum.GetValues<ThemeMode>())
    Assert(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(new Preferences { Theme = mode }))!.Theme == mode,
        "theme round trip");
Assert(SpeechModels.All.Select(m => m.Id).SequenceEqual(new[] { "large-v3", "distil-large-v3", "medium", "small", "base", "stream-en" }), "x64 catalog");
Assert(SpeechModels.All.Select(m => m.Id).Distinct().Count() == SpeechModels.All.Length, "unique model identifiers");
Assert(SpeechModels.Find("unknown").Id == "base", "unrecognized model");
Assert(!prefs.CanUseModel("base"), "first use");
prefs.ModelApproved = true;
Assert(prefs.CanUseModel("base") && !prefs.CanUseModel("large-v3"), "v1 approval only covers Base");
prefs.ApprovedModels.Add("small");
Assert(prefs.CanUseModel("small") && !prefs.CanUseModel("medium"), "separate model permission");
var full = Layout.Arrange(prefs.Tiles);
Assert(full.Count == 8 && full.Values.All(b => b.Width == 459 && b.Height == 302), "eight equal cards");
var migrated = Preferences.Normalize(new() { LegacyRows = new() { [8] = 3 } });
Assert(Layout.Arrange(migrated.Tiles).Values.Count(b => b.Y == 84) == 3 && migrated.LegacyRows == null, "retain the current layout on upgrade");
var flow = new Preferences().Tiles;
var slot = Layout.FindSlot(full, 3, 24, 550);
Assert(slot == new Layout.Slot(true, 0) && Layout.Insert(flow, full, 3, slot.Value), "drag from top to beginning of bottom");
var movedGrid = Layout.Arrange(flow);
Assert(movedGrid[3].X == 18 && movedGrid[3].Y > 84 && movedGrid.Values.Count(b => b.Width == 364) == 5, "drag gives three plus five");
Assert(Layout.FindSlot(movedGrid, 2, 382, 560) == new Layout.Slot(true, 1), "gutter inserts between adjacent cards");
Assert(Layout.FindSlot(movedGrid, 2, 48, 22) == null, "release on header cancels drag");
flow[5].Enabled = false;
var seven = Layout.Arrange(flow);
Assert(seven.Values.Count(b => b.Y == 84) == 3 && seven.Values.Count(b => b.Y > 84) == 4, "removed bottom card resizes neighbors");
flow[5].Enabled = true;
Assert(Layout.Arrange(flow).SequenceEqual(movedGrid), "show card in saved place");
Assert(Layout.Insert(flow, movedGrid, 1, new(true, 2)), "insert into a full row");
var overflow = Layout.Arrange(flow);
Assert(overflow[1].Y > 84 && overflow.Values.Count(b => b.Y > 84) == 5 && overflow[7].Y == 84, "full row automatically makes space");
var homeFlow = new Preferences().Tiles;
var fourPins = Layout.Arrange(homeFlow, pins: 4);
Assert(HomeLayout.Columns(fourPins[1].Width) == 2 && fourPins[1].Width > full[1].Width &&
    Layout.Arrange(homeFlow, pins: 2).SequenceEqual(full), "Home makes space and gives it back when favorite count changes");
Layout.Resize(homeFlow, 1, false, 402);
Assert(Layout.Arrange(homeFlow, pins: 6)[1].Width == 402, "pins respect a manually sized Home");
Assert(HomeLayout.Rows(302, 2, 5) == 3 && HomeLayout.Rows(302, 2, 4) == 2 && HomeLayout.Rows(244, 2, 5) == 2,
    "Home fits extra rows when tall enough");
for (int mask = 0; mask < 1 << Layout.Count; mask++)
{
    var splitTiles = new Preferences().Tiles;
    for (int i = 0; i < splitTiles.Length; i++) splitTiles[i].Enabled = (mask & 1 << i) != 0;
    var ids = Layout.Order(splitTiles).Where(id => splitTiles[id].Enabled).ToArray();
    var originalBoxes = Layout.Arrange(splitTiles);
    foreach (var source in ids)
    foreach (var target in new[] { (X: 25, Y: 180), (X: 1890, Y: 180), (X: 809, Y: 545), (X: 1890, Y: 545) })
    {
        var moved = splitTiles.Select(t => t with { }).ToArray();
        var where = Layout.FindSlot(originalBoxes, source, target.X, target.Y)!.Value;
        Layout.Insert(moved, originalBoxes, source, where);
        var next = Layout.Arrange(moved, pins: 7);
        Assert((next[source].Y > 84) == where.Bottom && next.Count == ids.Length, "insert into the indicated row");
        foreach (var (id, rect) in next)
            Assert(rect.Width >= 345 && rect.X >= 18 && rect.X + rect.Width <= 1902 &&
                !next.Any(p => p.Key != id && p.Value.Intersects(rect)), "insertion fits at every visible card count");
    }
    if (ids.Length < 4) continue;
    for (int n = Math.Max(1, ids.Length - Layout.MaxColumns); n <= Math.Min(Layout.MaxColumns, ids.Length - 1); n++)
    {
        var edited = splitTiles.Select(t => t with { }).ToArray();
        for (int k = 0; k < ids.Length; k++) edited[ids[k]].Bottom = k >= n;
        var split = Layout.Arrange(edited);
        Assert(split.Values.Count(b => b.Y == 84) == n && ReadingOrder(split).SequenceEqual(ids), "row break preserves card order");
        Assert(split.Values.GroupBy(b => b.Y).All(g => g.Sum(b => b.Width) + (g.Count()-1)*16 == 1884), "rows span dashboard");
        Assert(Layout.Swap(edited, ids.First(), ids.Last()), "swap across custom rows");
        Layout.Resize(edited, ids.First(), false, 774);
        Layout.Resize(edited, ids.Last(), true, 351);
        var changed = Layout.Arrange(edited);
        Assert(changed[ids.First()].Y > 84 && changed[ids.Last()].Y == 84 && changed.Count(p => p.Value.Y == 84) == n,
            "swapped cards keep their row break");
        foreach (var (id, b) in changed)
            Assert(b.Width >= 345 && b.Height >= 244 && !changed.Any(p => p.Key != id && p.Value.Intersects(b)),
                "custom row resize fits");
        if (edited[0].Enabled)
            Assert(Layout.Arrange(edited, true, n).SequenceEqual(Layout.Arrange(edited, true)), "captions independent of grid split");
    }
}
prefs.Tiles[Layout.Azure].Enabled = false;
full = Layout.Arrange(prefs.Tiles);
Assert(full.Count == 7 && full[6].Width >= 345 && full[5].Height >= 244, "seven-card layout");
var legacy = new Preferences { Tiles = prefs.Tiles[..6].Select((t,i) => t with {Position=5-i}).ToArray(), Source = 2, Theme = ThemeMode.Dark };
legacy.Tiles[5].W = 740; legacy.Tiles[5].SetW = 63;
Preferences.Normalize(legacy);
Assert(legacy.Tiles.Length == 8 && Layout.Order(legacy.Tiles).SequenceEqual(new[] {5,4,3,2,1,0,6,7}) &&
    legacy.Tiles[5].W == 740 && legacy.Tiles[6].Enabled && legacy.Theme == ThemeMode.Dark && legacy.Source == 2, "v1.4 settings upgrade");
prefs.Tiles[6].Enabled = false;
var grid = Layout.Arrange(prefs.Tiles);
Assert(grid.Count == 6 && grid.Values.All(b => b.Width is 617 or 618 && b.Height == 302), "default");
Layout.Resize(prefs.Tiles, 5, false, 744);
var original = Layout.Arrange(prefs.Tiles);
prefs.Tiles[4].Enabled = false;
var ratios = Layout.Arrange(prefs.Tiles).Select(p => p.Value.Area / (double)original[p.Key].Area).ToArray();
Assert(ratios.Min() > 1 && ratios.Max() - ratios.Min() < .01, "share extra space");
prefs.Tiles[4].Enabled = true;
Assert(Layout.Arrange(prefs.Tiles).SequenceEqual(original) && prefs.Tiles[5].Manual, "exact restore");
prefs.Tiles[5].Preset(1);
Assert(!prefs.Tiles[5].Manual && Layout.Arrange(prefs.Tiles).SequenceEqual(grid), "manual reset");

// Changing the height of a tile should never change the height of a sibling in its row.
var independent = new Preferences().Tiles;
independent[Layout.Azure].Enabled = false;
independent[6].Enabled = false;
Layout.Resize(independent, 1, true, 350);
var taller = Layout.Arrange(independent);
Assert(taller[1].Height == 350 && taller[4].Height == 254 && taller[4].Y == 450, "one divider moves");
Assert(new[] { 0, 2, 3, 5 }.All(i => taller[i] == grid[i]), "adjacent columns unchanged");
Layout.Resize(independent, 3, true, 320);
Layout.Resize(independent, 2, true, 300);
var varied = Layout.Arrange(independent);
Assert(varied.Values.Select(b => b.Height).Distinct().Count() == 6, "six distinct heights");
Assert(Layout.Edge(varied, 1, false).Anchor == varied[0].Width && Layout.Edge(varied, 5, false).Reverse, "width grips on staggered rows");
Assert(Layout.Edge(varied, 3, true).Reverse && !Layout.Edge(varied, 0, true).Reverse, "height grip directions");
var restored = JsonSerializer.Deserialize<Tile[]>(JsonSerializer.Serialize(independent))!;
restored[4].Enabled = false;
_ = Layout.Arrange(restored);
restored[4].Enabled = true;
_ = Layout.Arrange(restored, true);
Assert(Layout.Arrange(restored).SequenceEqual(varied), "restore individual heights after hiding, listening and restarting");
restored[1].Preset(1);
Assert(Layout.Arrange(restored)[1] == grid[1] && Layout.Arrange(restored)[3] == varied[3], "reset one height");
Layout.Resize(independent, 4, true, 310);
Assert(Layout.Arrange(independent)[1].Height == 294 && Layout.Arrange(independent)[4].Height == 310, "reverse drag takes precedence");

for (int mask = 1; mask < (1 << Layout.Count); mask++)
{
    var tiles = new Preferences().Tiles;
    for (int i = 0; i < Layout.Count; i++)
    {
        tiles[i].Enabled = (mask & 1 << i) != 0;
        tiles[i].Size = random.Next(3);
    }
    for (int round = 0; round < 5; round++)
    foreach (int id in Layout.Arrange(tiles).Keys)
    {
        var boxes = Layout.Arrange(tiles);
        var horizontal = Layout.Edge(boxes, id, false);
        if (horizontal.Max > 0)
            Layout.Resize(tiles, id, false, random.Next(345, horizontal.Max + 1), horizontal.Anchor);
        var before = Layout.Arrange(tiles);
        var vertical = Layout.Edge(before, id, true);
        int desired = round switch { 0 => Layout.MinHeight, 1 => vertical.Max, _ => random.Next(Layout.MinHeight, vertical.Max + 1) };
        Layout.Resize(tiles, id, true, desired);
        var after = Layout.Arrange(tiles);
        Assert(after[id].Height == desired, "requested height");
        foreach (var (other, box) in after)
        {
            Assert(box.Y >= 84 && box.Y + box.Height <= 704 && box.Height >= Layout.MinHeight, "resized bounds");
            Assert(box.X == before[other].X && box.Width == before[other].Width, "height preserves horizontal geometry");
            if (other != id && (before[other].Y == 84) == (before[id].Y == 84))
                Assert(before[other] == box, "independent row heights");
            Assert(after.All(p => p.Key == other || p.Value.X >= box.X + box.Width + 16 || box.X >= p.Value.X + p.Value.Width + 16 ||
                p.Value.Y >= box.Y + box.Height + 16 || box.Y >= p.Value.Y + p.Value.Height + 16), "gutters after repeated edits");
        }
    }
}

int[] ReadingOrder(Dictionary<int, Box> layout) => layout.OrderBy(pair => pair.Value.Y != 84)
    .ThenBy(pair => pair.Value.X).Select(pair => pair.Key).ToArray();
for (int mask = 1; mask < (1 << Layout.Count); mask++)
{
    var initial = new Preferences().Tiles;
    for (int i = 0; i < initial.Length; i++)
    {
        initial[i].Enabled = (mask & 1 << i) != 0;
        initial[i].Size = random.Next(3);
        if (initial[i].Enabled && i % 2 == 0) Layout.Resize(initial, i, true, 245 + 21 * i);
        if (initial[i].Enabled && i % 2 == 1) Layout.Resize(initial, i, false, 357 + 72 * i);
    }
    var before = Layout.Arrange(initial);
    var order = ReadingOrder(before);
    Assert(Layout.DropTarget(before, -1, 2, 76) == -1 && !Layout.Swap(initial, order[0], -1), "drop outside dashboard");
    Assert(!Layout.Swap(initial, order[0], order[0]) && initial.All(t => t.Position == -1), "same card preserves automatic layout");
    int hidden = Array.FindIndex(initial, t => !t.Enabled);
    if (hidden >= 0) Assert(!Layout.Swap(initial, order[0], hidden), "cannot swap into a hidden position");
    foreach (int from in order)
    foreach (int to in order.Where(i => i != from))
    {
        var tiles = initial.Select(t => t with { }).ToArray();
        var dest = before[to];
        Assert(Layout.DropTarget(before, from, dest.X + 15, dest.Y + 15) == to, "drop on target");
        Assert(Layout.DropTarget(before, from, dest.X - 4, dest.Y + 24) == -1, "drop in gutter");
        Assert(Layout.Swap(tiles, from, to), "valid swap");
        var expected = order.Select(id => id == from ? to : id == to ? from : id).ToArray();
        var swapped = Layout.Arrange(tiles);
        Assert(ReadingOrder(swapped).SequenceEqual(expected), "only the requested cards change reading order");
        Assert(tiles.Select(t => t with { Position = -1 }).SequenceEqual(initial), "swap preserves each card's settings");
        Assert(tiles.Select(t => t.Position).Order().SequenceEqual(Enumerable.Range(0, Layout.Count)), "unique order including hidden cards");
        var live = Layout.Arrange(tiles, true);
        if (tiles[0].Enabled)
        {
            Assert(live[0].X == 18 && (!tiles[5].Enabled || live[5].Y == 4), "live reading area and performance strip stay anchored");
            Assert(live.Where(p => p.Key != 0 && p.Key != 5).OrderBy(p => p.Value.Y).ThenBy(p => p.Value.X)
                .Select(p => p.Key).SequenceEqual(expected.Where(i => i != 0 && i != 5)), "live controls follow chosen order");
        }
        foreach (var view in new[] { swapped, live })
        foreach (var (id, box) in view)
        {
            Assert(box.X >= 0 && box.X + box.Width <= 1920 && box.Y >= 0 && box.Y + box.Height <= 720 &&
                   box.Width >= 345 && box.Height >= 70, "reordered bounds");
            Assert(view.All(p => p.Key == id || !p.Value.Intersects(box)), "reordered cards do not overlap");
        }
        var reloaded = JsonSerializer.Deserialize<Tile[]>(JsonSerializer.Serialize(tiles))!;
        reloaded[to].Enabled = false;
        Assert(ReadingOrder(Layout.Arrange(reloaded)).SequenceEqual(expected.Where(id => id != to)), "hide preserves chosen order");
        reloaded[to].Enabled = true;
        Assert(Layout.Arrange(reloaded).SequenceEqual(swapped), "restore order and dimensions after restart");
        reloaded[to].Preset(2);
        Assert(!reloaded[to].Manual && ReadingOrder(Layout.Arrange(reloaded)).SequenceEqual(expected), "preset preserves order");
        Assert(Layout.Swap(reloaded, from, to) && ReadingOrder(Layout.Arrange(reloaded)).SequenceEqual(order), "second swap reverses the first");
    }
}
var duplicate = new Preferences().Tiles;
duplicate[Layout.Azure].Enabled = false;
duplicate[6].Enabled = false;
foreach (var tile in duplicate) tile.Position = 2;
Assert(Layout.Arrange(duplicate).SequenceEqual(grid) && Layout.Swap(duplicate, 0, 5) && Layout.Order(duplicate)[0] == 5, "heal invalid saved positions");
var c = new CaptionBuffer();
var deferred = new Queue<Action>();
using (var client = new Speech(deferred.Enqueue))
{
    bool failed = false;
    client.Failed += _ => failed = true;
    client.Start(0);
    client.Stop();
    deferred.Dequeue()();
    Assert(!failed && !client.Buffer.Live, "a rapid stop cancels queued capture");
}
var now = DateTimeOffset.UtcNow;
int session = c.Start();
Assert(c.Apply(session, "device", 0, "cuda") && c.Device == "cuda" && c.Lines.Length == 0, "GPU status stays out of captions");
Assert(c.Apply(session, "device", 0, "cpu") && c.Device == "cpu", "CPU fallback status");
c.Apply(session, "partial", 0, "Start");
c.Apply(session, "final", 0, "Started");
Assert(!c.Apply(session, "partial", 0, "late") && c.Lines.Single() == "Started", "replace interim words");
c.Apply(session, "partial", 1, "  ");
Assert(c.Lines.Single() == "Started", "empty interim text cannot displace the current caption");
int nextSession = c.Start();
Assert(!c.Apply(session, "partial", 0, "late") && c.Apply(nextSession, "final", 0, "Next") &&
    c.Lines.SequenceEqual(new[] { "Started", "Next" }), "switching sources preserves visible lines and ignores stale audio");
c.Stop(now);
Assert(c.Device == null && !c.Apply(session, "device", 0, "cuda"), "discard late device status");
Assert(!c.Live && c.Lines.Length == 0 && c.Expiry == now.AddMinutes(5), "clear on stop");
c.Start();
Assert(c.Expiry == null && !c.Apply(session, "final", 1, "late"), "ignore stale session and timer");
c.Stop(now.AddMinutes(6));
Assert(c.Expiry == now.AddMinutes(11), "restart timeout");
var h = new History();
h.Add(now, 18);
h.Add(now.AddMinutes(59), 31);
Assert(h.Inspect(now.AddMinutes(20)) == null, "gap");
h.Add(now.AddMinutes(61), 0);
Assert(h.Samples.Count == 2 && h.Samples.Last().Watts == 0, "one hour");
var trend = new History();
var start = DateTimeOffset.UnixEpoch;
trend.Add(start, 10); trend.Add(start.AddSeconds(2), 20);
trend.Add(start.AddSeconds(6), double.NaN);
trend.Add(start.AddSeconds(8), 30); trend.Add(start.AddSeconds(50), 0);
var display = trend.Plot(start.AddSeconds(50), 300).ToArray();
Assert(display.Select(r => r.Watts).SequenceEqual(new[] { 15, double.NaN, 30, double.NaN, 0 }), "preserve gaps and zero in display averages");
Assert(trend.Inspect(start)?.Watts == 10 && trend.Inspect(start.AddSeconds(2))?.Watts == 20, "scrubbing uses raw samples");
foreach (double idle in new[] { double.NaN, double.PositiveInfinity, -10, 0, 399.9, 400 })
    Assert(PowerTone.At(idle).Strength == 0, "no edge on missing or low readings");
foreach (var (watts, rgb) in new[] { (500, 0xFFC93C), (600, 0xFFA62D), (700, 0xFF831D), (800, 0xFF622B), (900, 0xFF4038) })
{
    var edge = PowerTone.At(watts).Edge;
    Assert((edge.R << 16 | edge.G << 8 | edge.B) == rgb, $"Shelly edge at {watts} W");
}
Assert(PowerTone.At(900) == PowerTone.At(1800), "cap the effect above 900 W");
for (int watts = 401; watts <= 900; watts++)
{
    var current = PowerTone.At(watts);
    var before = PowerTone.At(watts - 1);
    Assert(current.Strength > before.Strength && current.Strength - before.Strength < .005 &&
        before.Edge.G - current.Edge.G is 0 or 1 && Math.Abs(before.Edge.B - current.Edge.B) <= 1,
        "smoothly increasing Shelly glow");
}
Assert(Shelly.Parse(Parse("""{"meters":[{"power":12.4}]}""")) == 12.4 && Shelly.Parse(Parse("""{"apower":9}""")) == 9, "plug generations");
var hue = Hue.Parse(Parse("""{"groups":{"2":{"type":"Room","name":"Desk","state":{"any_on":true},"action":{"bri":127,"xy":[1,0]}}},"lights":{"3":{"name":"Desk light","state":{"on":false}}},"scenes":{"42":{"group":"2","name":"Work"}}}"""));
Assert(hue.Lights[0] == new Light("groups/2", "Desk", true, 50, true) && hue.Lights[1].Level == null && hue.Scenes[0].Group == "groups/2", "device abilities");
Assert(Lan.Host("192.168.1.12") == "192.168.1.12", "private IP");
foreach (var s in new[] { "https://invalid/", "127.0.0.1", "8.8.8.8" }) { try { Lan.Host(s); throw new Exception("external IP"); } catch (ArgumentException) { } }
var weather = Forecast.Parse("""{"current":{"temperature_2m":12.1,"time":"2026-12-24T23:15","weather_code":0},"hourly":{"time":["2026-12-24T23:00","2026-12-25T00:00","2026-12-25T01:00","2026-12-25T02:00","2026-12-25T03:00"],"temperature_2m":[10,9,8,7,6],"weather_code":[3,3,3,3,3],"precipitation_probability":[1,2,3,4,5]},"daily":{"time":["2026-12-24","2026-12-25","2026-12-26","2026-12-27","2026-12-28"],"temperature_2m_max":[15,14,13,12,11],"temperature_2m_min":[5,4,3,2,1],"weather_code":[1,2,3,4,5],"precipitation_probability_max":[0,1,2,3,4]}}""");
Assert(weather.Hours[0].High == 9 && weather.Days[0].High == 14 && weather.Hours.Length == 4 && weather.Days.Length == 4, "forecast past midnight");
string[] players = ["A", "B"];
Assert(Media.Choose(players, "A", null, x => x == "B") == "B" && Media.Choose(players, "B", "A", _ => true) == "B" && Media.Choose(players, null, "B", _ => false) == "B", "player precedence");
await AzureBillingTests.Verify(Assert);
Console.WriteLine($"Passed {checks} checks, including {(1 << Layout.Count) * 100:N0} layout combinations.");
if (args.Contains("--ci-sensors") && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
{
    string secret = Guid.NewGuid().ToString("N");
    string saved = Preferences.Protect(secret);
    Assert(saved != secret && Preferences.Reveal(saved) == secret, "Windows credential protection");
    var roundTrip = new Preferences { Source = 2, Pins = ["lights/1"], HueKey = saved, Model = "small", ApprovedModels = ["small"],
        MeterSeconds=60, GitHubRepo="dev/HQ", AzureAccount = saved,
        AzureTenant = Guid.NewGuid(), AzureSubscription = Guid.NewGuid() };
    for (int k = 0; k < Layout.Count; k++) roundTrip.Tiles[k].Bottom = k >= 4;
    Layout.Resize(roundTrip.Tiles, 4, false, 708);
    Layout.Resize(roundTrip.Tiles, 0, true, 352);
    Layout.Resize(roundTrip.Tiles, 2, true, 270);
    roundTrip.Save();
    var loaded = Preferences.Read();
    Assert(loaded.AzureTenant == roundTrip.AzureTenant && loaded.AzureSubscription == roundTrip.AzureSubscription &&
        loaded.Tiles[4].Bottom == true, "chosen directory and placement survive restart");
    Assert(loaded.MeterSeconds==60 && loaded.GitHubRepo=="dev/HQ", "meter window and pinned repository persist");
    Assert(Layout.Arrange(loaded.Tiles).SequenceEqual(Layout.Arrange(roundTrip.Tiles)), "individual dimensions on disk");
    Assert(loaded.Model == "small" && loaded.CanUseModel("small") && !loaded.CanUseModel("medium"), "model selection and approval survive restart");
    Assert(loaded.Tiles[4].Manual && Layout.Arrange(loaded.Tiles)[4].Width == 708
        && loaded.Pins.Single() == "lights/1" && loaded.Source == 2, "preferences survive restart");
    roundTrip.Theme = (ThemeMode)99;
    roundTrip.Save();
    var repaired = Preferences.Read();
    Assert(repaired.Theme == ThemeMode.System && repaired.Source == 2, "unknown theme keeps other settings");
    using var monitor = new Sampler();
    monitor.Read(); Thread.Sleep(1100);
    var reading = monitor.Read();
    Assert(reading.Cpu is >= 0 and <= 100, "system measurement");
    Console.WriteLine(reading);
    var peripherals = await Peripherals.Batteries().WaitAsync(TimeSpan.FromSeconds(15));
    Assert(peripherals.All(d => d.Level is >= 0 and <= 100), "Windows battery queries");
    var speakers = await Peripherals.Outputs().WaitAsync(TimeSpan.FromSeconds(15));
    foreach (var endpoint in speakers)
        Assert(Peripherals.EndpointId(endpoint.Id).StartsWith("{0.0.0."), "Windows playback endpoint");
    Console.WriteLine($"Windows reported {peripherals.Length} batteries and {speakers.Length} playback endpoints.");
}
