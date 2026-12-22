using Azure.Core;
using Azure.Identity;
using System.Net;
using System.Text;

namespace HQ;

internal sealed partial class MainWindow
{
    static readonly HttpClient AzureHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(25) };
    static readonly TokenRequestContext AzureScope = new(["https://management.azure.com/.default"]);
    readonly SemaphoreSlim _azureSignal = new(0, 1);
    AzureSubscription[] _subscriptions = [];
    AzureDirectory[] _lockedDirectories = [];
    bool _directoryListPartial, _searchedAzure;
    string? _azureUser;
    AzureStatement? _statement;
    CancellationTokenSource? _azureRequest;
    string? _azureError;
    bool _connectingAzure;
    DateTimeOffset? _updatedAzure;

    static InteractiveBrowserCredential AzureCredential(AuthenticationRecord? record, Guid tenant = default)
    {
        var options = new InteractiveBrowserCredentialOptions
        {
            DisableAutomaticAuthentication = true,
            TokenCachePersistenceOptions = new() { Name = "HQ.Azure" },
            AuthenticationRecord = record
        };
        if (tenant != Guid.Empty) options.TenantId = tenant.ToString("D");
        else if (record != null) options.TenantId = record.TenantId;
        return new(options);
    }

    static async Task<AzureBilling> Billing(InteractiveBrowserCredential credential, CancellationToken ct)
    {
        var access = await credential.GetTokenAsync(AzureScope, ct);
        return new(AzureHttp, access.Token);
    }

    static Task<AzureDiscovery> DiscoverAzure(AzureBilling home, AuthenticationRecord record, CancellationToken ct)
    {
        Guid.TryParse(record.TenantId, out var id);
        return home.Discover(id, async (directory, token) =>
        {
            try { return await Billing(AzureCredential(record, directory), token); }
            catch (AuthenticationFailedException) { return null; }
        }, ct);
    }

    void SetDirectories(AzureDiscovery? result)
    {
        _searchedAzure = result != null;
        _subscriptions = result?.Subscriptions ?? [];
        _lockedDirectories = result?.NeedsSignIn ?? [];
        _directoryListPartial = result?.Partial ?? false;
    }

    void ShowAzure()
    {
        AzureTile();
        if (_settings != null && _page == AzurePage) Settings(AzurePage);
    }

    // Only this explicit Settings action may open the Microsoft sign-in page.
    async Task ConnectAzure(Guid tenant = default)
    {
        if (_connectingAzure || App.Testing) return;
        _azureRequest?.Cancel();
        using var action = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        _azureRequest = action;
        action.CancelAfter(TimeSpan.FromMinutes(5));
        _azureError = null;
        _connectingAzure = true;
        ShowAzure();
        try
        {
            var credential = AzureCredential(null, tenant);
            var record = await credential.AuthenticateAsync(AzureScope, action.Token);
            var api = await Billing(credential, action.Token);
            var result = await DiscoverAzure(api, record, action.Token);
            action.Token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream();
            record.Serialize(stream, action.Token);
            _prefs.AzureAccount = Preferences.Protect(Encoding.UTF8.GetString(stream.ToArray()));
            _azureUser = record.Username;
            SetDirectories(result);
            ChooseAzure(_subscriptions.Length == 1 ? _subscriptions[0] : null);
        }
        catch (OperationCanceledException) { _azureError = "Sign-in canceled. Try again when you’re ready."; }
        catch (Exception) { _azureError = "Couldn’t connect to Azure. Check your account and try again."; }
        finally
        {
            _connectingAzure = false;
            _azureRequest = null;
            if (!_closed) ShowAzure();
        }
    }

    void ChooseAzure(AzureSubscription? subscription)
    {
        if (!_connectingAzure) _azureRequest?.Cancel();
        _prefs.AzureSubscription = subscription?.Id ?? Guid.Empty;
        _prefs.AzureTenant = subscription?.Directory?.Id ?? Guid.Empty;
        _statement = null; _updatedAzure = null; _azureError = null;
        bool enable = subscription != null;
        bool changed = enable && !_prefs.Tiles[Layout.Azure].Enabled;
        if (enable) _prefs.Tiles[Layout.Azure].Enabled = true;
        Save();
        if (changed) Relayout();
        if (!_connectingAzure) ShowAzure();
        if (enable) Wake(_azureSignal);
    }

    void AzureVisibility(bool enabled)
    {
        if (enabled) Wake(_azureSignal);
        else
        {
            _azureRequest?.Cancel();
            _statement = null; _updatedAzure = null; _azureError = null;
        }
    }

    static int AzureInterval()
    {
        var now = DateTime.UtcNow;
        var next = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
        return (int)Math.Clamp((next - now).TotalMilliseconds, 1000, 1800000);
    }

    async Task AzureRead()
    {
        if (!_prefs.Tiles[Layout.Azure].Enabled || _prefs.AzureAccount.Length == 0 || _connectingAzure || App.Testing) return;
        var subscription = _prefs.AzureSubscription;
        using var read = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        _azureRequest = read;
        try
        {
            string saved = Preferences.Reveal(_prefs.AzureAccount);
            if (saved.Length == 0) { _azureError = "Sign in to Azure again."; return; }
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(saved));
            var record = AuthenticationRecord.Deserialize(stream, read.Token);
            _azureUser = record.Username;
            if (!_searchedAzure)
            {
                var home = await Billing(AzureCredential(record), read.Token);
                var result = await DiscoverAzure(home, record, read.Token);
                read.Token.ThrowIfCancellationRequested();
                SetDirectories(result);
                _azureError = null;
                if (subscription == Guid.Empty && _subscriptions.Length == 1)
                {
                    ChooseAzure(_subscriptions[0]);
                    return;
                }
            }
            if (subscription == Guid.Empty) return;
            var directory = _subscriptions.FirstOrDefault(s => s.Id == subscription)?.Directory?.Id ?? _prefs.AzureTenant;
            var api = await Billing(AzureCredential(record, directory), read.Token);
            var data = await api.Read(subscription, DateOnly.FromDateTime(DateTime.UtcNow), read.Token);
            read.Token.ThrowIfCancellationRequested();
            _statement = data;
            _updatedAzure = DateTimeOffset.Now;
            _azureError = null;
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        catch (Exception ex) when (!read.IsCancellationRequested)
        {
            _azureError = ex switch
            {
                AuthenticationFailedException or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
                    => "Sign in to Azure again.",
                HttpRequestException { StatusCode: HttpStatusCode.Forbidden }
                    => "Check Cost Management Reader access for this subscription.",
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }
                    => "Azure is limiting requests. HQ will retry automatically.",
                InvalidDataException => "Azure returned incompatible billing data.",
                _ => "Couldn’t refresh Azure. Check your connection."
            };
        }
        finally
        {
            if (_azureRequest == read) _azureRequest = null;
            if (!_closed && !read.IsCancellationRequested) ShowAzure();
        }
    }

    void AzureSettings()
    {
        Hint("Azure spending", true);
        if (_connectingAzure)
        {
            Hint("Finish signing in with Microsoft in your browser.");
            Row().At(Btn("Cancel sign-in", () => _azureRequest?.Cancel(), size: 21), 0, 0, 208, 56);
            return;
        }
        if (_azureError != null) Hint(_azureError);
        if (_prefs.AzureAccount.Length == 0)
        {
            Hint("Sign in to see this month’s costs and last month’s bill. You can choose which subscription to show.");
            Row().At(Btn("Sign in with Microsoft", () => _ = ConnectAzure(), size: 21, bg: Ink, color: Bg), 0, 0, 282, 56);
            if (_azureError != null) DirectorySignIn();
            return;
        }
        if (!string.IsNullOrWhiteSpace(_azureUser)) Hint(_azureUser);
        if (_updatedAzure is { } updated)
            Hint($"Updated {updated:g}   ·   Refreshes every 30 minutes");
        var line = Row();
        var refresh = line.At(Btn("Refresh", () =>
        {
            SetDirectories(null);
            _azureError = null;
            Wake(_azureSignal);
            ShowAzure();
        }, size: 20), 0, 0, 160, 56);
        refresh.IsEnabled = _prefs.Tiles[Layout.Azure].Enabled && _azureRequest == null;
        line.At(Btn("Switch account", () => _ = ConnectAzure(), size: 20), 172, 0, 220, 56);
        line.At(Btn("Disconnect", () =>
        {
            _prefs.AzureAccount = ""; _azureUser = null; SetDirectories(null);
            ChooseAzure(null);
        }, size: 20), 404, 0, 184, 56);
        Hint("Subscription", true);
        if (!_prefs.Tiles[Layout.Azure].Enabled && _subscriptions.Length == 0)
            Row().At(Btn("Show Azure card", () =>
            {
                _prefs.Tiles[Layout.Azure].Enabled = true;
                Relayout(); Save(); Wake(_azureSignal); ShowAzure();
            }, size: 20), 0, 0, 228, 56);
        else if (_subscriptions.Length == 0 && _azureError == null)
            Hint(!_searchedAzure ? "Checking your Azure directories…" :
                _lockedDirectories.Length > 0 ? "Sign in to the directory that holds your subscription." :
                "No subscriptions found. For Visual Studio credits, use the Microsoft account that activated the benefit.");
        if (_directoryListPartial) Hint("Some directories didn’t respond. Tap Refresh to try again.");
        foreach (var sub in _subscriptions)
        {
            bool selected = _prefs.AzureSubscription == sub.Id;
            var button = Row().At(Btn(sub.Label, () => ChooseAzure(sub), selected ? "\uE73E" : null, 21,
                selected ? Ink : Pad, selected ? Bg : Ink), 0, 0, 702, 58);
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
            ToolTipService.SetToolTip(button, $"{sub.Directory?.Name} · {sub.Id}");
        }
        foreach (var directory in _lockedDirectories)
        {
            var option = Btn($"Sign in to {directory.Name}", () => _ = ConnectAzure(directory.Id), size: 20);
            Row().At(option, 0, 0, 702, 56);
        }
        if (_subscriptions.Length > 0)
            Hint("Daily costs are estimates before credits. If there’s no invoice, HQ shows last month’s cost.");
        if (_searchedAzure || _azureError != null) DirectorySignIn();
    }

    void DirectorySignIn()
    {
        var box = Row();
        var entry = box.At(Field("Directory (tenant) ID", ""), 0, 0, 473, 56);
        var hint = Hint("Missing a subscription? Copy its Directory ID from the Azure portal and sign in directly.");
        box.At(Btn("Use directory", () =>
        {
            if (Guid.TryParse(entry.Text.Trim(), out var id) && id != Guid.Empty) _ = ConnectAzure(id);
            else hint.Text = "Enter the Directory ID shown in Azure under Microsoft Entra ID.";
        }, size: 20), 486, 0, 216, 56);
    }
}
