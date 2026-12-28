using VidArchiverGui.App.ViewModels;
using VidArchiverGui.Core.Models;

namespace VidArchiverGui.App.Tests;

[Collection(nameof(DownloadListTests))]
public sealed class DownloadsViewModelTests : DownloadListTests
{
    [Fact]
    public Task Start_all_starts_ready_and_failed_downloads_but_not_cancelled_ones() => Headless.Run(async () =>
    {
        var ready = await AddAsync("https://fake.test/video/ready");
        var failed = await AddAsync("https://fake.test/video/broken?fail");
        var cancelled = await AddAsync("https://fake.test/video/cancelled");
        failed.StartCommand.Execute(null);
        await WaitUntilStopped(failed);
        Assert.Equal(DownloadState.Failed, failed.State);
        cancelled.State = DownloadState.Cancelled;

        _vm.StartAllCommand.Execute(null);
        await WaitUntilStopped(ready);
        await WaitUntilStopped(failed);

        Assert.Equal(DownloadState.Completed, ready.State);
        Assert.Equal(2, Runs(failed)); // tried again
        Assert.Equal(DownloadState.Cancelled, cancelled.State);
        Assert.True(File.Exists(Path.Combine(_folder, "ready.mkv")));
    });

    [Fact]
    public Task The_log_shows_the_command_without_the_proxy_login() => Headless.Run(async () =>
    {
        _t.Settings.Proxy = "socks5://me:hunter2@127.0.0.1:1080";
        var item = await AddAsync("https://fake.test/video/private-proxy");
        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);

        Assert.Contains("--proxy socks5://***@127.0.0.1:1080", item.LogText);
        Assert.DoesNotContain("hunter2", item.LogText);
    });

    [Fact]
    public Task Adding_a_failed_link_again_tries_it_with_the_cookies_now_picked_over_a_rule() => Headless.Run(async () =>
    {
        var cookieFile = Path.GetTempFileName();
        try
        {
            var url = "https://fake.test/video/members-only?members";
            var item = await AddAsync(url);
            item.StartCommand.Execute(null);
            await WaitUntilStopped(item);
            Assert.Equal(DownloadState.Failed, item.State);

            var mine = new CookieSource { Name = "Mine", Value = cookieFile };
            var ruled = new CookieSource { Name = "Rule's", Value = cookieFile };
            _t.Settings.CookieSources.Add(mine);
            _t.Settings.CookieSources.Add(ruled);
            _t.Settings.Rules.Add(new RoutingRule
            {
                Destination = _folder,
                CookieId = ruled.Id,
                Conditions = [new RuleCondition { Field = MatchField.Domain, Operator = MatchOperator.Equals, Value = "fake.test" }],
            });
            _t.Settings.LastCookieId = mine.Id;
            Assert.Same(item, await AddAsync(url));
            Assert.Equal([item], _vm.Items);
            Assert.Equal(DownloadState.Ready, item.State);
            Assert.Null(item.Error); // not the last try's error under a Ready item

            item.StartCommand.Execute(null);
            await WaitUntilStopped(item);
            Assert.Equal(DownloadState.Completed, item.State);
            Assert.Equal(mine.Id, item.CookieId);
        }
        finally
        {
            File.Delete(cookieFile);
        }
    });

    [Fact]
    public Task Adding_a_link_that_has_not_started_again_leaves_it_as_it_is() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/waiting");
        item.Destination = _folder;

        Assert.Equal(0, _vm.AddUrls(item.Url));
        Assert.Equal([item], _vm.Items);
        Assert.True(item.DestinationEdited);
    });

    [Fact]
    public Task A_deleted_preset_is_replaced_by_the_default_for_new_links_and_downloads_not_started() => Headless.Run(async () =>
    {
        var other = new Preset { Name = "Other" };
        _t.Settings.Presets.Add(other);
        _vm.SelectedPreset = other;
        var waiting = await AddAsync("https://fake.test/video/waiting");
        var done = await AddAsync("https://fake.test/video/done");
        done.State = DownloadState.Completed;

        _t.Settings.Presets.Remove(other);
        _vm.RefreshPresetChoices(); // the Downloads tab is shown again

        Assert.Same(_t.Settings.DefaultPreset, _vm.SelectedPreset);
        Assert.Same(_t.Settings.DefaultPreset, waiting.Preset);
        Assert.Same(other, done.Preset); // what it was downloaded with
        Assert.Same(_t.Settings.DefaultPreset, (await AddAsync("https://fake.test/video/new")).Preset);
    });

    [Fact]
    public Task A_playlist_bar_shows_the_whole_playlist_and_never_goes_back() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/playlist/3");
        var values = new List<double>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(item.Progress) && item.State == DownloadState.Downloading)
            {
                values.Add(item.Progress);
            }
        };

        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it downloads");

        Assert.Equal(values.Order(), values);
        Assert.Contains(values, v => v is > 0 and < 100.0 / 3); // part way through the first item
        Assert.Contains(values, v => v is > 100.0 / 3 and < 200.0 / 3);
        Assert.Contains(values, v => v is > 200.0 / 3 and < 100);
        Assert.Equal(100, values[^1], 6);
    });

    [Fact]
    public Task A_playlist_with_a_private_video_is_done_with_a_note_once_the_rest_is_downloaded() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/playlist/3?private=2");

        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);

        Assert.Equal(DownloadState.Completed, item.State);
        Assert.Equal("One video in the playlist couldn't be downloaded: [fake] v2: Private video. Sign in if you've been granted access to this video",
            item.Error);
        Assert.True(File.Exists(Path.Combine(_folder, "Fake video 3.mkv")));
        Assert.False(File.Exists(Path.Combine(_folder, "Fake video 2.mkv")));
    });

    [Fact]
    public Task A_rate_limit_pauses_only_that_sites_downloads_that_have_not_started() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.MaxConcurrentDownloads = 2;
        var running = await AddAsync("https://fake.test/video/running");
        running.StartCommand.Execute(null);
        await Headless.WaitUntil(() => running.Progress > 0, "it's downloading");

        var limited = await AddAsync("https://fake.test/video/refused?limited");
        var waiting = new[] { await AddAsync("https://fake.test/video/a"), await AddAsync("https://fake.test/video/b") };
        var elsewhere = await AddAsync("https://other.fake.test/video/c");
        _vm.StartAllCommand.Execute(null);
        await WaitUntilStopped(limited);

        Assert.Equal(DownloadState.Failed, limited.State);
        Assert.EndsWith("2 downloads from this site that hadn't started are paused too. Press Start all to carry on.", limited.Error);
        Assert.Equal(DownloadState.Downloading, running.State);
        await WaitUntilStopped(running);
        await WaitUntilStopped(elsewhere);
        Assert.Equal(DownloadState.Completed, running.State);
        Assert.Equal(DownloadState.Completed, elsewhere.State);
        Assert.All(waiting, w => Assert.Equal(DownloadState.Paused, w.State));
        Assert.All(waiting, w => Assert.Equal(0, Runs(w)));

        await limited.RemoveCommand.ExecuteAsync(null); // the site lets downloads through again
        _vm.StartAllCommand.Execute(null);
        await Headless.WaitUntil(() => waiting.All(w => w.State == DownloadState.Completed),
            () => "the rest download: " + string.Join("; ", waiting.Select(w => $"{w.State} {w.Error}")));
    }));

    [Fact]
    public Task A_playlist_stops_at_the_first_video_refused_by_a_rate_limit() => Headless.Run(() => Slowly(async () =>
    {
        var item = await AddAsync("https://fake.test/playlist/9?limited=2");
        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);

        Assert.Equal(DownloadState.Failed, item.State);
        Assert.StartsWith("[fake] v2: Video unavailable.", item.Error);
        Assert.EndsWith("The rest of the playlist wasn't tried. Press Start to carry on with it.", item.Error);
        Assert.DoesNotContain("item 9 of 9", item.LogText);
        Assert.True(File.Exists(Path.Combine(_folder, "Fake video 1.mkv")));
    }));

    [Fact]
    public Task Open_folder_selects_the_downloaded_file_while_it_exists() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/playlist/2");
        Assert.False(item.OpenFolderCommand.CanExecute(null)); // no folder until its info is read

        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it downloads");
        await item.OpenFolderCommand.ExecuteAsync(null);
        var last = Path.Combine(_folder, "Fake video 2.mkv");
        Assert.Equal(last, _t.Dialogs.Opened[^1]);

        File.Delete(last);
        await item.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal(_folder, _t.Dialogs.Opened[^1]);
    });

    [Fact]
    public Task Pausing_stops_the_download_and_resume_carries_on_from_the_partial_file() => Headless.Run(() => Slowly(async () =>
    {
        var item = await AddAsync("https://fake.test/video/pausable");
        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.Progress >= 30, "it's part way");

        item.PauseCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Paused, "it pauses");
        Assert.Equal("Resume", item.StartText);
        Assert.Equal(0, _vm.ActiveCount); // no "quit while downloading?" for it
        var part = Path.Combine(_folder, "pausable.f1.mp4.part");
        using (File.Open(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // Opens only once the downloader has really exited; otherwise resuming would find the file still in use.
        }

        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it finishes");
        Assert.Contains("Resuming download at byte", item.LogText);
        Assert.True(File.Exists(Path.Combine(_folder, "pausable.mkv")));
    }));

    [Fact]
    public Task Cancelling_just_as_its_info_arrives_stops_it_from_downloading() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/unwanted");
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(item.Info))
            {
                item.CancelCommand.Execute(null); // the lookup has finished, so it can't notice by itself
            }
        };

        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);

        Assert.Equal(DownloadState.Cancelled, item.State);
        Assert.Equal(0, Runs(item));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_download_stopped_just_as_its_info_arrives_can_be_started_again(bool pause) => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/stopped");
        void Stop(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(item.Info))
            {
                item.PropertyChanged -= Stop;
                (pause ? item.PauseCommand : item.CancelCommand).Execute(null);
            }
        }

        item.PropertyChanged += Stop;
        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);
        Assert.Equal(pause ? DownloadState.Paused : DownloadState.Cancelled, item.State);

        item.StartCommand.Execute(null);
        Assert.Null(item.Error); // not "Choose a destination folder first."
        await WaitUntilStopped(item);
        Assert.Equal(DownloadState.Completed, item.State);
    });

    [Fact]
    public Task A_paused_queued_download_stays_paused_when_a_slot_frees_up() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.MaxConcurrentDownloads = 1;
        var first = await AddAsync("https://fake.test/video/first");
        var second = await AddAsync("https://fake.test/video/second");
        _vm.StartAllCommand.Execute(null);
        Assert.Equal(DownloadState.Resolving, second.State);

        second.PauseCommand.Execute(null); // while its info is read, one ahead of the download
        await Headless.WaitUntil(() => second.State == DownloadState.Paused, "it pauses");
        Assert.Contains("1 paused", _vm.Summary);

        await WaitUntilStopped(first);
        Assert.Equal(DownloadState.Completed, first.State);
        Assert.Equal(DownloadState.Paused, second.State);
    }));

    [Fact]
    public Task Pause_all_pauses_running_and_queued_downloads_and_start_all_resumes_them() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.MaxConcurrentDownloads = 1;
        var first = await AddAsync("https://fake.test/video/one");
        var second = await AddAsync("https://fake.test/video/two");
        _vm.StartAllCommand.Execute(null);
        await Headless.WaitUntil(() => first.Progress > 0, "the first is downloading");

        _vm.PauseAllCommand.Execute(null);
        await Headless.WaitUntil(() => first.State == DownloadState.Paused, "the first pauses");
        Assert.Equal(DownloadState.Paused, second.State);

        _vm.StartAllCommand.Execute(null);
        await Headless.WaitUntil(() => first.State == DownloadState.Completed && second.State == DownloadState.Completed,
            () => $"both finish (first: {first.State} {first.Error}; second: {second.State} {second.Error})", 60);
    }, stepMs: 500)); // about 10 seconds per video, so the first is still downloading when paused on a slow CI machine

    [Fact]
    public Task Ten_downloads_at_once_all_show_their_progress_while_running() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.MaxConcurrentDownloads = 10;
        for (var i = 0; i < 10; i++)
        {
            await AddAsync($"https://fake.test/video/v{i}");
        }

        _vm.StartAllCommand.Execute(null);
        // With too few threads (see Directory.Build.props), some show nothing until others are done.
        await Headless.WaitUntil(() => _vm.Items.All(i => i.Progress > 0), "all show progress");
        Assert.All(_vm.Items, i => Assert.Equal(DownloadState.Downloading, i.State));
    }, stepMs: 300));

    [Fact]
    public Task A_paused_download_is_still_paused_after_a_restart() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/later");
        item.StartCommand.Execute(null);
        item.PauseCommand.Execute(null); // queued for a moment, or already downloading
        await Headless.WaitUntil(() => item.State is DownloadState.Paused or DownloadState.Completed, "it pauses");
        Assert.Equal(DownloadState.Paused, item.State);

        _vm.SaveUnfinished();
        Assert.True(Assert.Single(_t.Settings.UnfinishedDownloads).Paused);

        var next = new DownloadsViewModel(_t.Host);
        next.RestoreUnfinished();
        next.StartupChecksFinished();
        var restored = Assert.Single(next.Items);
        Assert.Equal(DownloadState.Paused, restored.State);
        await Task.Delay(500); // long enough for a lookup to show
        Assert.Equal(DownloadState.Paused, restored.State);
        Assert.Null(restored.Info); // its info isn't read until it's resumed
    });

    [Fact]
    public Task A_paused_download_carries_on_in_its_folder_after_a_restart_even_if_the_rules_now_pick_another() =>
        Headless.Run(() => Slowly(async () =>
        {
            var item = await AddAsync("https://fake.test/video/moving");
            item.StartCommand.Execute(null);
            await Headless.WaitUntil(() => item.State == DownloadState.Downloading && item.Progress > 0, "it starts downloading");
            item.PauseCommand.Execute(null);
            await Headless.WaitUntil(() => item.State is DownloadState.Paused or DownloadState.Completed, "it pauses");
            Assert.Equal(DownloadState.Paused, item.State);
            _vm.SaveUnfinished();

            _t.Settings.FallbackDestination = Path.Combine(_folder, "elsewhere");
            var next = new DownloadsViewModel(_t.Host);
            next.RestoreUnfinished();
            next.StartupChecksFinished();
            var restored = Assert.Single(next.Items);
            restored.StartCommand.Execute(null);
            await WaitUntilStopped(restored);

            Assert.Equal(DownloadState.Completed, restored.State);
            Assert.Equal(_folder, restored.Destination);
            Assert.True(File.Exists(Path.Combine(_folder, "moving.mkv")));
        }));

    [Fact]
    public Task Resuming_a_restored_paused_download_reads_its_info_and_downloads_it() => Headless.Run(async () =>
    {
        _t.Settings.AutoStartDownloads = false;
        _t.Settings.UnfinishedDownloads = [new SavedDownload { Url = "https://fake.test/video/offline", Paused = true }];
        _vm.RestoreUnfinished();
        _vm.StartupChecksFinished();
        var item = Assert.Single(_vm.Items);
        Assert.Equal(DownloadState.Paused, item.State);
        _vm.SaveUnfinished();
        Assert.True(Assert.Single(_t.Settings.UnfinishedDownloads).Paused); // quitting now still keeps it paused

        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State is DownloadState.Completed or DownloadState.Paused, "it downloads");
        Assert.Equal(DownloadState.Completed, item.State);
    });

    [Fact]
    public Task A_failed_download_is_put_back_as_failed_without_reading_its_info() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/broken?fail");
        item.StartCommand.Execute(null);
        await WaitUntilStopped(item);
        _vm.SaveUnfinished();

        var next = new DownloadsViewModel(_t.Host);
        next.RestoreUnfinished();
        next.StartupChecksFinished();
        var restored = Assert.Single(next.Items);
        Assert.Equal(DownloadState.Failed, restored.State);
        Assert.Equal(item.Error, restored.Error);
        Assert.Null(restored.Info);

        restored.StartCommand.Execute(null); // reads its info, then tries again
        await Headless.WaitUntil(() => restored.Info is not null, "its info is read");
    });

    [Fact]
    public Task Clear_finished_also_clears_cancelled_downloads_but_not_failed_ones() => Headless.Run(async () =>
    {
        var done = await AddAsync("https://fake.test/video/done");
        var cancelled = await AddAsync("https://fake.test/video/cancelled");
        var failed = await AddAsync("https://fake.test/video/failed");
        done.State = DownloadState.Completed;
        cancelled.State = DownloadState.Cancelled;
        failed.State = DownloadState.Failed;

        _vm.ClearFinishedCommand.Execute(null);

        Assert.Equal([failed], _vm.Items);
    });

    [Fact]
    public Task Toolbar_buttons_are_only_enabled_when_they_have_something_to_act_on() => Headless.Run(async () =>
    {
        Assert.False(_vm.AddCommand.CanExecute(null));
        Assert.False(_vm.StartAllCommand.CanExecute(null));
        Assert.False(_vm.PauseAllCommand.CanExecute(null));
        Assert.False(_vm.CancelAllCommand.CanExecute(null));
        Assert.False(_vm.ClearFinishedCommand.CanExecute(null));
        Assert.False(_vm.ReapplyRulesCommand.CanExecute(null));

        _vm.UrlInput = "https://fake.test/video/one";
        Assert.True(_vm.AddCommand.CanExecute(null));

        var item = await AddAsync("https://fake.test/video/one");
        Assert.True(_vm.StartAllCommand.CanExecute(null));
        Assert.False(_vm.PauseAllCommand.CanExecute(null));
        Assert.False(_vm.ReapplyRulesCommand.CanExecute(null)); // no info to route it by until it's next to download
        item.Info = new MediaInfo { Url = item.Url, Channel = "Fake channel" };
        Assert.True(_vm.ReapplyRulesCommand.CanExecute(null));
        item.Destination = Path.Combine(_folder, "picked"); // picked by hand, so rules leave it alone
        Assert.False(_vm.ReapplyRulesCommand.CanExecute(null));

        item.State = DownloadState.Queued;
        Assert.False(_vm.StartAllCommand.CanExecute(null));
        Assert.True(_vm.PauseAllCommand.CanExecute(null));
        Assert.True(_vm.CancelAllCommand.CanExecute(null));

        item.State = DownloadState.Completed;
        Assert.False(_vm.CancelAllCommand.CanExecute(null));
        Assert.True(_vm.ClearFinishedCommand.CanExecute(null));

        _vm.ClearFinishedCommand.Execute(null);
        Assert.False(_vm.ClearFinishedCommand.CanExecute(null));
    });

    [Fact]
    public Task Cancel_all_asks_first_while_something_is_downloading_unless_turned_off() => Headless.Run(() => Slowly(async () =>
    {
        var item = await AddAsync("https://fake.test/video/long");
        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Downloading, "it starts");

        _t.Dialogs.Answers.Enqueue(false);
        await _vm.CancelAllCommand.ExecuteAsync(null);
        Assert.Single(_t.Dialogs.Questions);
        Assert.Equal(DownloadState.Downloading, item.State);

        _t.Settings.ConfirmCancelAll = false;
        await _vm.CancelAllCommand.ExecuteAsync(null);
        await WaitUntilStopped(item);
        Assert.Single(_t.Dialogs.Questions);
        Assert.Equal(DownloadState.Cancelled, item.State);
    }));

    [Fact]
    public Task Removing_several_selected_downloads_asks_once_if_one_is_still_downloading() => Headless.Run(() => Slowly(async () =>
    {
        var running = await AddAsync("https://fake.test/video/running");
        var waiting = await AddAsync("https://fake.test/video/waiting");
        var unselected = await AddAsync("https://fake.test/video/unselected");
        running.StartCommand.Execute(null);
        await Headless.WaitUntil(() => running.State == DownloadState.Downloading, "it starts");
        _vm.SelectedItems.Add(running);
        _vm.SelectedItems.Add(waiting);

        _t.Dialogs.Answers.Enqueue(false);
        await waiting.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal(3, _vm.Items.Count);
        Assert.Equal(DownloadState.Downloading, running.State);

        _t.Dialogs.Answers.Enqueue(true);
        await waiting.RemoveSelectedCommand.ExecuteAsync(null);
        Assert.Equal([unselected], _vm.Items);
        Assert.All(_t.Dialogs.Questions, q => Assert.Equal(
            "\"running\" is still downloading. Remove both and stop it? What's downloaded so far stays in its folder.", q));
        await WaitUntilStopped(running);
        Assert.Equal(DownloadState.Cancelled, running.State);
    }, stepMs: 1000));

    [Fact]
    public Task Pause_all_also_pauses_downloads_whose_info_is_still_being_read() => Headless.Run(async () =>
    {
        _t.Settings.AutoStartDownloads = true;
        _t.Settings.UnfinishedDownloads = [new SavedDownload { Url = "https://fake.test/video/waiting" }];
        _vm.RestoreUnfinished();
        var item = Assert.Single(_vm.Items);
        Assert.True(item.CanPause);

        _vm.PauseAllCommand.Execute(null);
        Assert.False(item.CanPause);
        _vm.SaveUnfinished();
        Assert.True(Assert.Single(_t.Settings.UnfinishedDownloads).Paused);

        _vm.StartupChecksFinished();
        await Task.Delay(500); // long enough for a lookup or an auto-start to show
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Null(item.Info);
    });

    [Fact]
    public Task A_link_added_during_the_startup_checks_waits_for_them() => Headless.Run(async () =>
    {
        // The downloader may still be being installed or updated.
        _t.Settings.AutoStartDownloads = true;
        _vm.RestoreUnfinished();
        var item = await AddAsync("https://fake.test/video/early");
        await Task.Delay(500); // long enough for a lookup to show
        Assert.Equal(DownloadState.Queued, item.State);
        Assert.Null(item.Info);

        _vm.StartupChecksFinished();
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it downloads");
    });

    [Fact]
    public Task A_long_list_reads_each_videos_info_only_when_it_is_next_to_download() => Headless.Run(() => Slowly(async () =>
    {
        // Looking up a whole list at once makes YouTube ask to sign in after a few videos.
        _t.Settings.AutoStartDownloads = true;
        _t.Settings.MaxConcurrentDownloads = 1;
        Assert.Equal(10, _vm.AddUrls(string.Join('\n', Enumerable.Range(1, 10).Select(i => $"https://fake.test/video/v{i}"))));

        var mostAhead = 0;
        while (_vm.Items.Count(i => i.State == DownloadState.Completed) < 3)
        {
            var downloading = _vm.Items.Count(i => i.State == DownloadState.Downloading);
            Assert.True(downloading <= 1);
            if (downloading == 1) // before the first starts, it and the three after it are read
            {
                var ahead = _vm.Items.Count(i => i.State == DownloadState.Resolving || (i.Info is not null && i.State == DownloadState.Queued));
                mostAhead = Math.Max(mostAhead, ahead);
            }
            await Task.Delay(10);
        }

        Assert.Equal(3, mostAhead);
        Assert.True(_vm.Items.Count(i => i.Info is not null) <= 7, "3 done, 1 downloading and 3 ahead at most");
        Assert.Contains(_vm.Items, i => i.Info is null && i.State == DownloadState.Queued);
    }));

    [Fact]
    public Task Start_all_and_last_sessions_list_read_info_only_for_the_next_download() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.MaxConcurrentDownloads = 1;
        _t.Settings.UnfinishedDownloads = Enumerable.Range(1, 6).Select(i => new SavedDownload { Url = $"https://fake.test/video/r{i}" }).ToList();
        _t.Settings.UnfinishedDownloads.AddRange(Enumerable.Range(1, 6).Select(i => new SavedDownload { Url = $"https://fake.test/video/f{i}", Error = "Could not read info" }));
        _vm.RestoreUnfinished();

        _vm.StartupChecksFinished(); // start on add is off: the unfinished ones wait for Start, unread
        Assert.All(_vm.Items, i => Assert.Null(i.Info));
        Assert.DoesNotContain(_vm.Items, i => i.State == DownloadState.Resolving);

        _vm.StartAllCommand.Execute(null);
        await Headless.WaitUntil(() => _vm.Items.Any(i => i.State == DownloadState.Downloading), "one downloads");
        await Task.Delay(500);
        Assert.Equal(1, _vm.Items.Count(i => i.State == DownloadState.Downloading));
        Assert.True(_vm.Items.Count(i => i.Info is not null) <= 4, string.Join(", ", _vm.Items.Select(i => i.State)));
    }));

    [Fact]
    public Task Pause_all_stops_a_long_list_from_reading_info_and_starting() => Headless.Run(async () =>
    {
        _t.Settings.AutoStartDownloads = true;
        Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_MS", "1000");
        try
        {
            Assert.Equal(9, _vm.AddUrls(string.Join('\n', Enumerable.Range(1, 9).Select(i => $"https://fake.test/video/v{i}"))));
            await Task.Delay(200); // the first few are reading their info
            _vm.PauseAllCommand.Execute(null);

            // All nine reads would take three seconds; stopped, they're over at once.
            await Headless.WaitUntil(() => _vm.Items.All(i => i.State == DownloadState.Paused),
                () => string.Join(", ", _vm.Items.Select(i => i.State)), seconds: 2);
            await Task.Delay(1500);
            Assert.All(_vm.Items, i => Assert.Equal(DownloadState.Paused, i.State));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_MS", null);
        }

        var item = _vm.Items[0];
        item.StartCommand.Execute(null); // Resume reads the info, then downloads
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it downloads");
    });

    [Fact]
    public Task A_finished_download_shows_the_thumbnail_saved_beside_it() => Headless.Run(async () =>
    {
        _t.Settings.DefaultPreset.Arguments = "--write-thumbnail";
        var item = await AddAsync("https://fake.test/video/pictured");
        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.Thumbnail is not null, "the thumbnail shows");
    });

    [Fact]
    public Task Starting_a_download_whose_info_failed_reads_it_again_and_then_downloads() => Headless.Run(async () =>
    {
        var item = await AddAsync("https://fake.test/video/later");
        Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", "1");
        try
        {
            item.StartCommand.Execute(null);
            await WaitUntilStopped(item);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", null);
        }

        Assert.Equal(DownloadState.Failed, item.State);
        Assert.StartsWith("Could not read info", item.Error);

        item.StartCommand.Execute(null);
        await Headless.WaitUntil(() => item.State == DownloadState.Completed, "it downloads");
    });

    [Fact]
    public Task A_download_whose_info_failed_is_in_the_all_done_notification() => Headless.Run(async () =>
    {
        _t.Settings.NotifyWhenDone = true;
        _t.Dialogs.IsWindowActive = false;
        var item = await AddAsync("https://fake.test/video/private");
        Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", "1");
        try
        {
            item.StartCommand.Execute(null);
            await WaitUntilStopped(item);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", null);
        }

        Assert.Equal(DownloadState.Failed, item.State);
        Assert.Equal(["Downloads finished, with errors: Failed: https://fake.test/video/private"], _t.Dialogs.Notifications);
    });

    [Fact]
    public Task A_download_that_fails_twice_while_others_run_counts_once() => Headless.Run(() => Slowly(async () =>
    {
        _t.Settings.NotifyWhenDone = true;
        _t.Dialogs.IsWindowActive = false;
        var running = await AddAsync("https://fake.test/video/long");
        running.StartCommand.Execute(null);
        await Headless.WaitUntil(() => running.State == DownloadState.Downloading, "it starts");

        var failing = await AddAsync("https://fake.test/video/private");
        Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", "1");
        try
        {
            for (var i = 0; i < 2; i++)
            {
                failing.StartCommand.Execute(null);
                await WaitUntilStopped(failing);
                Assert.Equal(DownloadState.Failed, failing.State);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKEYTDLP_INFO_FAIL", null);
        }

        Assert.Equal(DownloadState.Downloading, running.State); // both failures happened while it ran
        await Headless.WaitUntil(() => running.State == DownloadState.Completed, "it finishes");
        Assert.Equal(["Downloads finished, with errors: 1 finished, 1 failed."], _t.Dialogs.Notifications);
    }));
}
