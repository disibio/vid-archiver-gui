using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VidArchiverGui.App.Services;
using VidArchiverGui.Core.Models;
using VidArchiverGui.Core.Services;

namespace VidArchiverGui.App.ViewModels;

public partial class DownloadsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly SemaphoreSlim _lookUpGate = new(3);

    // Downloads that ended since the queue was last empty, for the "all done" notification.
    private readonly List<DownloadItemViewModel> _batch = [];

    // From RestoreUnfinished until StartupChecksFinished nothing is looked up or started, as the downloader may still be
    // being installed or updated.
    private bool _waitingForStartupChecks;

    public DownloadsViewModel(AppHost host)
    {
        _host = host;
        _selectedPreset = host.Settings.DefaultPreset;
        RefreshCookieChoices();
        Items.CollectionChanged += (_, _) => UpdateSummary();
        SelectedItems.CollectionChanged += OnSelectionChanged;
        host.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.MaxConcurrentDownloads))
            {
                AdvanceQueue(); // start queued items right away if the limit was raised
            }
        };
    }

    internal void OnItemStateChanged() => UpdateSummary();

    /// <summary>Called when something that decides which toolbar buttons are enabled changes on an item.</summary>
    internal void RefreshCommands()
    {
        StartAllCommand.NotifyCanExecuteChanged();
        PauseAllCommand.NotifyCanExecuteChanged();
        CancelAllCommand.NotifyCanExecuteChanged();
        ClearFinishedCommand.NotifyCanExecuteChanged();
        ReapplyRulesCommand.NotifyCanExecuteChanged();
    }

    public ObservableCollection<Preset> Presets => _host.Settings.Presets;
    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];
    public AppSettings Settings => _host.Settings;

    /// <summary>
    /// Shared by the Add bar and every item. Updated in place (so the drop-downs keep their items); selections are
    /// stored as ids, which is why the selected-item properties ignore the null a drop-down reports while it's cleared.
    /// </summary>
    public ObservableCollection<Choice> CookieChoices { get; } = [];

    public Choice? SelectedCookie
    {
        get => FindCookieChoice(_host.Settings.LastCookieId);
        set
        {
            if (value is null || value.Id == (_host.Settings.LastCookieId ?? Cookies.NoneId))
            {
                return;
            }

            _host.Settings.LastCookieId = Cookies.IsNone(value.Id) ? null : value.Id;
            OnPropertyChanged();
        }
    }

    internal Choice? FindCookieChoice(string? id) =>
        CookieChoices.FirstOrDefault(c => c.Id == (id ?? Cookies.NoneId)) ?? CookieChoices.FirstOrDefault();

    /// <summary>Called when the tab is shown, since browsers may have been installed or cookie sources edited.</summary>
    public void RefreshCookieChoices() => UpdateCookieChoices(null);

    /// <summary>
    /// Called when the tab is shown: a preset deleted meanwhile (or dropped by an import) is replaced by the default one,
    /// for new links and for downloads that haven't started, as it would be after a restart.
    /// </summary>
    public void RefreshPresetChoices()
    {
        if (SelectedPreset is { } selected && !Presets.Contains(selected))
        {
            SelectedPreset = _host.Settings.DefaultPreset;
        }

        foreach (var item in Items.Where(i => i.CanEdit && !Presets.Contains(i.Preset)))
        {
            item.Preset = _host.Settings.DefaultPreset;
        }
    }

    /// <summary>
    /// Adds <paramref name="id"/> to <see cref="CookieChoices"/> if it's missing: a browser that isn't installed here,
    /// picked by a rule, is shown as such rather than as "No cookies".
    /// </summary>
    private void KeepCookieChoice(string? id)
    {
        if (id is not null && CookieChoices.All(c => c.Id != id))
        {
            UpdateCookieChoices(id);
        }
    }

    private void UpdateCookieChoices(string? alsoKeep)
    {
        var inUse = Items.Select(i => i.CookieId).Append(_host.Settings.LastCookieId).Append(alsoKeep);
        var choices = Cookies.Choices(_host.Settings, Cookies.DetectBrowsers(), inUse);
        if (choices.SequenceEqual(CookieChoices))
        {
            return;
        }

        CookieChoices.Clear();
        foreach (var c in choices)
        {
            CookieChoices.Add(c);
        }

        OnPropertyChanged(nameof(SelectedCookie));
        foreach (var item in Items)
        {
            item.OnCookieChoicesChanged();
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _urlInput = "";
    [ObservableProperty] private Preset? _selectedPreset;
    [ObservableProperty] private DownloadItemViewModel? _selectedItem;
    [ObservableProperty] private string _summary = "";

    // ---------- selecting several ----------

    /// <summary>
    /// The rows selected in the list. Ctrl- and Shift-click select more than one; Enter, Delete and the right-click menu
    /// then act on all of them (see <see cref="SelectionWith"/>).
    /// </summary>
    public ObservableCollection<DownloadItemViewModel> SelectedItems { get; } = [];

    private bool _multiSelection;

    /// <summary>Tells each row whether it's one of several selected, which adds actions for all of them to its menu.</summary>
    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var multi = SelectedItems.Count > 1;
        if (multi != _multiSelection || e.Action == NotifyCollectionChangedAction.Reset)
        {
            _multiSelection = multi;
            foreach (var item in Items)
            {
                item.InMultiSelection = multi && SelectedItems.Contains(item);
            }

            return;
        }

        // Still several, or still one: only the rows that joined or left the selection change.
        foreach (DownloadItemViewModel item in e.OldItems ?? Array.Empty<object>())
        {
            item.InMultiSelection = false;
        }

        foreach (DownloadItemViewModel item in e.NewItems ?? Array.Empty<object>())
        {
            item.InMultiSelection = multi;
        }
    }

    /// <summary>What an action on <paramref name="item"/> applies to: every selected download (in list order) if it's one of them, else just it.</summary>
    internal IReadOnlyList<DownloadItemViewModel> SelectionWith(DownloadItemViewModel item)
    {
        if (!SelectedItems.Contains(item))
        {
            return [item];
        }

        var selected = SelectedItems.ToHashSet();
        return Items.Where(selected.Contains).ToList();
    }

    /// <summary>Starts or resumes those of <paramref name="items"/> that can be, like their Start buttons.</summary>
    internal void Start(IEnumerable<DownloadItemViewModel> items)
    {
        foreach (var item in items.Where(i => i.CanStart).ToList())
        {
            Enqueue(item);
        }
    }

    internal static void Pause(IEnumerable<DownloadItemViewModel> items)
    {
        foreach (var item in items.Where(i => i.CanPause).ToList())
        {
            item.PauseInternal();
        }
    }

    internal static void Cancel(IEnumerable<DownloadItemViewModel> items)
    {
        foreach (var item in items.Where(i => i.CanCancel).ToList())
        {
            item.CancelInternal();
        }
    }

    /// <summary>Gives <paramref name="preset"/> to those of <paramref name="items"/> whose own preset drop-down can still change.</summary>
    internal static void SetPreset(IEnumerable<DownloadItemViewModel> items, Preset preset)
    {
        foreach (var item in items.Where(i => i.CanEdit))
        {
            item.Preset = preset;
        }
    }

    // ---------- adding ----------

    private bool CanAdd => !string.IsNullOrWhiteSpace(UrlInput);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        AddUrls(UrlInput);
        UrlInput = "";
    }

    /// <summary>
    /// Adds every link in <paramref name="text"/> (typed, pasted or dropped). A link already in the list that failed is
    /// tried again with the preset and cookies picked now, which rules don't change. Returns how many were added or
    /// tried again.
    /// </summary>
    public int AddUrls(string text)
    {
        var preset = SelectedPreset ?? _host.Settings.DefaultPreset;
        var added = 0;
        foreach (var url in DownloadQueue.ExtractUrls(text))
        {
            if (Items.FirstOrDefault(i => i.Url == url && !i.IsFinished && i.State != DownloadState.Cancelled) is { } existing)
            {
                if (existing.State == DownloadState.Failed)
                {
                    existing.Preset = preset;
                    existing.CookieId = _host.Settings.LastCookieId;
                    existing.Restored = true; // keeps these when its info is read again
                    _batch.Remove(existing);
                    QueueIfStartOnAdd(existing);
                    added++;
                }

                continue;
            }

            var item = new DownloadItemViewModel(this, url, preset) { CookieId = _host.Settings.LastCookieId };
            Items.Add(item);
            QueueIfStartOnAdd(item);
            added++;
        }
        if (added == 0)
        {
            _host.SetStatus("No new URLs to add.");
        }

        return added;
    }

    /// <summary>
    /// A new item has only its link: its info (title, channel) is read once it's near the front of the line (see
    /// <see cref="AdvanceQueue"/>). It joins the line now if downloads start on add, or waits for Start.
    /// </summary>
    private void QueueIfStartOnAdd(DownloadItemViewModel item)
    {
        item.State = DownloadState.Ready;
        item.Error = null; // a failed one added again
        if (_host.Settings.AutoStartDownloads)
        {
            Enqueue(item);
        }
    }

    /// <summary>Reads the info of a queued item near the front of the line, routes it, and puts it back in line.</summary>
    private async Task LookUpAsync(DownloadItemViewModel item)
    {
        var token = item.BeginOperation();
        item.State = DownloadState.Resolving;
        item.Error = null;
        item.IsIndeterminate = true;
        item.ProgressText = "Reading info…";
        try
        {
            await _lookUpGate.WaitAsync(token);
            bool gotInfo;
            try
            {
                gotInfo = await item.ReadInfoAsync(token);
            }
            finally
            {
                _lookUpGate.Release();
            }

            if (!gotInfo)
            {
                return;
            }

            // Before the check below: with its info read it won't be looked up again, so Start needs the folder set now.
            ApplyRoute(item, keepChoices: item.Restored);
            item.Restored = false;

            // Stopped just as the info arrived: the lookup finished without noticing, so the item mustn't go on.
            token.ThrowIfCancellationRequested();

            if (item.PauseRequested)
            {
                StayPaused(item);
                return;
            }

            item.State = DownloadState.Ready;
            item.ProgressText = "";
            Enqueue(item);
        }
        catch (OperationCanceledException)
        {
            item.State = item.PauseRequested ? DownloadState.Paused : DownloadState.Cancelled;
            item.ProgressText = item.PauseRequested ? "Paused" : "Cancelled";
            item.PauseRequested = false;
        }
        catch (Exception e)
        {
            item.State = DownloadState.Failed;
            item.Error = "Could not read info: " + e.Message;
            item.AppendLog("ERROR: " + e.Message);
        }
        finally
        {
            item.IsIndeterminate = false;
            if (item.State == DownloadState.Failed)
            {
                AddToBatch(item); // counts in the "all done" notification, like a download that failed
                PauseWaitingIfRateLimited(item);
            }

            AdvanceQueue(); // look up the next one, whether this one is in line, failed or was stopped
            NotifyIfQueueDone();
        }
    }

    /// <param name="keepChoices">Only set the folder, keeping the preset and cookies (picked last session).</param>
    private void ApplyRoute(DownloadItemViewModel item, bool keepChoices = false)
    {
        if (item.Info is null)
        {
            return;
        }

        var route = Router.Resolve(item.Info, _host.Settings.Rules, _host.Settings.FallbackDestination, _host.Settings.AsciiNames);
        if (!item.DestinationEdited)
        {
            item.SetRoutedDestination(route.Destination);
            item.RouteDescription = route.Describe();
        }

        if (keepChoices)
        {
            return; // "Re-apply rules" still applies them in full
        }

        if (_host.Settings.FindPreset(route.PresetId) is { } preset)
        {
            item.Preset = preset;
        }

        if (route.CookieId is not null)
        {
            KeepCookieChoice(route.CookieId);
            item.CookieId = route.CookieId;
        }
    }

    private IEnumerable<DownloadItemViewModel> Reroutable => Items.Where(i => i.CanEdit && !i.DestinationEdited && i.Info is not null);

    private bool CanReapplyRules => Reroutable.Any();

    [RelayCommand(CanExecute = nameof(CanReapplyRules))]
    private void ReapplyRules()
    {
        var count = 0;
        foreach (var item in Reroutable.ToList())
        {
            ApplyRoute(item);
            count++;
        }
        _host.SetStatus($"Re-applied rules to {count} item(s).");
    }

    // ---------- queue ----------

    /// <summary>Puts the item in line to download. One whose info isn't read yet is looked up when it's near the front.</summary>
    internal void Enqueue(DownloadItemViewModel item)
    {
        item.PauseRequested = false;
        if (item.Info is not null && FolderProblem(item.Destination) is { } problem)
        {
            item.Error = problem;
            return;
        }

        item.Error = null;
        item.State = DownloadState.Queued;
        AdvanceQueue();
    }

    private static string? FolderProblem(string folder) =>
        string.IsNullOrWhiteSpace(folder) ? "Choose a destination folder first."
        : !Path.IsPathFullyQualified(folder) ? $"\"{folder}\" is not a full path. Use a complete folder such as E:\\Videos (check your folder rule)."
        : null;

    /// <summary>
    /// Moves the line along: starts queued downloads that fit under the limit, and looks up the next few in line
    /// (<see cref="DownloadQueue.ToLookUp"/>). Called whenever something joins or leaves the line.
    /// </summary>
    private void AdvanceQueue()
    {
        if (_waitingForStartupChecks)
        {
            return;
        }

        var max = _host.Settings.MaxConcurrentDownloads;
        foreach (var item in DownloadQueue.ToStart(Items, i => i.State, i => i.Info is not null, max))
        {
            _ = DownloadAsync(item);
        }

        foreach (var item in DownloadQueue.ToLookUp(Items, i => i.State, i => i.Info is not null, max))
        {
            _ = LookUpAsync(item);
        }
    }

    private async Task DownloadAsync(DownloadItemViewModel item)
    {
        await item.DownloadAsync();
        if (item.State == DownloadState.Completed)
        {
            _host.SetStatus($"Finished: {item.Title}");
        }

        if (item.State is DownloadState.Completed or DownloadState.Skipped or DownloadState.Failed)
        {
            AddToBatch(item);
        }

        PauseWaitingIfRateLimited(item);
        AdvanceQueue();
        NotifyIfQueueDone();
    }

    /// <summary>
    /// When a site refuses <paramref name="item"/> for making too many requests, pauses the downloads from that site that
    /// haven't started, as each would only be refused too. Those already downloading, and other sites', carry on.
    /// </summary>
    private void PauseWaitingIfRateLimited(DownloadItemViewModel item)
    {
        if (!item.RateLimited || item.State != DownloadState.Failed)
        {
            return;
        }

        var waiting = Items.Where(i => i.State is DownloadState.Queued or DownloadState.Resolving && i.CanPause
                                       && DownloadQueue.SameSite(i.Url, item.Url)).ToList();
        if (waiting.Count == 0)
        {
            return;
        }

        Pause(waiting);
        var note = (waiting.Count == 1 ? "1 download from this site that hadn't started is" : $"{waiting.Count} downloads from this site that hadn't started are")
                   + " paused too. Press Start all to carry on.";
        item.Error += Environment.NewLine + note;
        _host.SetStatus("The site is limiting requests. " + note);
    }

    /// <summary>Counts a download that ended in the next "all done" notification, once even if it's tried again meanwhile.</summary>
    private void AddToBatch(DownloadItemViewModel item)
    {
        if (!_batch.Contains(item))
        {
            _batch.Add(item);
        }
    }

    private void NotifyIfQueueDone()
    {
        if (Items.Any(i => i.State is DownloadState.Queued or DownloadState.Downloading or DownloadState.Resolving))
        {
            return;
        }

        var batch = _batch.ToList();
        _batch.Clear();
        if (batch.Count == 0 || !_host.Settings.NotifyWhenDone || _host.Dialogs.IsWindowActive)
        {
            return;
        }

        var done = batch.Count(i => i.State == DownloadState.Completed);
        var skipped = batch.Count(i => i.State == DownloadState.Skipped);
        var failed = batch.Count(i => i.State == DownloadState.Failed);
        _host.Dialogs.Notify(failed > 0 ? "Downloads finished, with errors" : "Downloads finished",
            DownloadQueue.BatchSummary(batch[0].Title, done, skipped, failed));
    }

    /// <summary>Downloads that are running or waiting for a free slot.</summary>
    public int ActiveCount => Items.Count(i => i.State is DownloadState.Queued or DownloadState.Downloading);

    private IEnumerable<DownloadItemViewModel> Startable => Items.Where(i => i.State is DownloadState.Ready or DownloadState.Failed or DownloadState.Paused);

    private bool CanStartAll => Startable.Any();

    [RelayCommand(CanExecute = nameof(CanStartAll))]
    private void StartAll()
    {
        foreach (var item in Startable.ToList())
        {
            Enqueue(item);
        }
    }

    private bool CanPauseAll => Items.Any(i => i.CanPause);

    [RelayCommand(CanExecute = nameof(CanPauseAll))]
    private void PauseAll() => Pause(Items);

    private bool CanCancelAll => Items.Any(i => i.CanCancel);

    [RelayCommand(CanExecute = nameof(CanCancelAll))]
    private async Task CancelAll()
    {
        var running = Items.Count(i => i.State == DownloadState.Downloading);
        if (running > 0 && _host.Settings.ConfirmCancelAll && !await _host.Dialogs.ConfirmAsync("Cancel all downloads?",
                (running == 1 ? "1 download is" : $"{running} downloads are") +
                " still running. Cancel everything in the list? What's downloaded so far stays in its folder.",
                "Cancel all", "Keep downloading"))
        {
            return;
        }

        Cancel(Items);
    }

    private IEnumerable<DownloadItemViewModel> Clearable => Items.Where(i => i.IsFinished || i.State == DownloadState.Cancelled);

    private bool CanClearFinished => Clearable.Any();

    [RelayCommand(CanExecute = nameof(CanClearFinished))]
    private void ClearFinished()
    {
        foreach (var item in Clearable.ToList())
        {
            Items.Remove(item);
        }
    }

    /// <summary>Removes the items, after asking if that would stop downloads that are running. Returns whether they were removed.</summary>
    internal async Task<bool> RemoveAsync(IReadOnlyList<DownloadItemViewModel> items)
    {
        var running = items.Where(i => i.State == DownloadState.Downloading).ToList();
        if (running.Count > 0)
        {
            var question = items.Count == 1 ? $"\"{running[0].Title}\" is still downloading. Remove it and stop the download?"
                : (running.Count == 1 ? $"\"{running[0].Title}\" is still downloading." : $"{running.Count} of them are still downloading.")
                  + $" Remove {(items.Count == 2 ? "both" : $"all {items.Count}")} and stop {(running.Count == 1 ? "it" : "them")}?";
            if (!await _host.Dialogs.ConfirmAsync(items.Count == 1 ? "Remove download?" : $"Remove {items.Count} downloads?",
                    question + $" What's downloaded so far stays in {(running.Count == 1 ? "its folder" : "their folders")}.", "Remove", "Keep downloading"))
            {
                return false;
            }
        }

        foreach (var item in items)
        {
            item.CancelInternal();
            Items.Remove(item);
        }

        return true;
    }

    // ---------- keeping unfinished downloads between sessions ----------

    /// <summary>Remembers what's still in the list and not done.</summary>
    public void SaveUnfinished()
    {
        _host.Settings.UnfinishedDownloads = Items
            .Where(i => DownloadQueue.KeepForNextSession(i.State))
            .Select(i =>
            {
                var paused = i.State == DownloadState.Paused || i.PauseRequested;
                return new SavedDownload
                {
                    Url = i.Url,
                    PresetId = i.Preset.Id,
                    CookieId = i.CookieId,
                    DownloaderId = i.DownloaderOverride?.Id,
                    // A paused one keeps its folder too, so it carries on from the part already there even if the rules
                    // (or the month, with {mm}) would now pick another.
                    Destination = (i.DestinationEdited || paused) && !string.IsNullOrWhiteSpace(i.Destination) ? i.Destination : null,
                    Paused = paused,
                    Error = i.State == DownloadState.Failed ? i.Error ?? "" : null,
                };
            })
            .ToList();
    }

    /// <summary>
    /// Puts last session's unfinished downloads back in the list, as if just added (paused and failed ones stay that
    /// way). Nothing is looked up or started until <see cref="StartupChecksFinished"/>.
    /// </summary>
    public void RestoreUnfinished()
    {
        _waitingForStartupChecks = true;
        foreach (var saved in _host.Settings.UnfinishedDownloads)
        {
            var item = new DownloadItemViewModel(this, saved.Url, _host.Settings.FindPreset(saved.PresetId) ?? _host.Settings.DefaultPreset)
            {
                CookieId = saved.CookieId,
                DownloaderOverride = _host.Settings.FindDownloader(saved.DownloaderId),
                Restored = true,
            };
            if (saved.Destination is { } folder)
            {
                item.Destination = folder; // marks it as picked by hand
            }

            Items.Add(item);
            if (saved.Error is { } error)
            {
                item.State = DownloadState.Failed; // Start looks it up again
                item.Error = error;
            }
            else if (saved.Paused)
            {
                StayPaused(item); // Resume looks it up
            }
            else
            {
                QueueIfStartOnAdd(item);
            }
        }

        RefreshCookieChoices(); // a restored download may use a browser that's no longer installed

        // The saved list stays until the next autosave replaces it with the current list, which includes these.
        var count = _host.Settings.UnfinishedDownloads.Count(s => s.Error is null);
        if (count > 0)
        {
            _host.SetStatus($"Put back {count} unfinished download(s) from last time.");
        }
    }

    /// <summary>Called once the downloader is installed or updated at startup: the queue can start (see <see cref="RestoreUnfinished"/>).</summary>
    public void StartupChecksFinished()
    {
        _waitingForStartupChecks = false;
        AdvanceQueue();
    }

    private static void StayPaused(DownloadItemViewModel item)
    {
        item.PauseRequested = false;
        item.IsIndeterminate = false;
        item.State = DownloadState.Paused;
        item.ProgressText = "Paused";
    }

    public void CancelEverything()
    {
        foreach (var item in Items)
        {
            item.CancelInternal();
        }
    }

    // ---------- per-item actions ----------

    internal async Task BrowseDestinationAsync(DownloadItemViewModel item)
    {
        if (await _host.Dialogs.PickFolderAsync("Choose destination folder", item.Destination) is { } path)
        {
            item.Destination = path;
        }
    }

    /// <summary>Opens the item's folder, with the file it downloaded selected if that's still there.</summary>
    internal Task OpenFolderAsync(DownloadItemViewModel item) => item.LastFile is { } file && File.Exists(file)
        ? _host.Dialogs.ShowFileAsync(file)
        : _host.Dialogs.OpenFolderAsync(item.Destination);

    internal async Task CopyAsync(string text, string what)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        await _host.Dialogs.CopyTextAsync(text);
        _host.SetStatus($"Copied {what}: {text}");
    }

    /// <summary>Adds the same URL as a fresh item (e.g. to download it again with another preset or folder).</summary>
    internal void AddAgain(DownloadItemViewModel item)
    {
        var copy = new DownloadItemViewModel(this, item.Url, item.Preset) { CookieId = item.CookieId, DownloaderOverride = item.DownloaderOverride };
        Items.Insert(Items.IndexOf(item) + 1, copy);
        QueueIfStartOnAdd(copy);
    }

    /// <summary>Turns the item's current folder into a rule, so this channel (or playlist/site) is routed there from now on.</summary>
    internal void CreateRuleFrom(DownloadItemViewModel item)
    {
        if (item.Info is not { } info || string.IsNullOrWhiteSpace(item.Destination))
        {
            return;
        }

        var (field, value) = info.Channel is { } ch ? (MatchField.Channel, ch)
            : info.Playlist is { } pl ? (MatchField.Playlist, pl)
            : (MatchField.Domain, info.Domain ?? "");
        if (value.Length == 0)
        {
            return;
        }

        var rule = new RoutingRule
        {
            Name = $"{field}: {value}",
            Destination = item.Destination,
            PresetId = item.Preset.Id != _host.Settings.DefaultPresetId ? item.Preset.Id : null,
            CookieId = Cookies.IsNone(item.CookieId) ? null : item.CookieId,
            Conditions = [new RuleCondition { Field = field, Operator = MatchOperator.Equals, Value = value }],
        };
        _host.Settings.Rules.Insert(0, rule);

        item.RouteDescription = "Rule: " + rule.Name;
        item.DestinationEdited = false;
        _host.SetStatus($"Added rule \"{rule.Name}\" → {rule.Destination}");
    }

    private void UpdateSummary()
    {
        Summary = DownloadQueue.ListSummary(Items.Select(i => i.State).ToList());
        RefreshCommands();
    }
}
