using VidArchiverGui.Core.Models;
using VidArchiverGui.Core.Services;

namespace VidArchiverGui.Core.Tests;

public class PresetExchangeTests
{
    private static AppSettings Settings(params Downloader[] custom)
    {
        var settings = new AppSettings { Downloaders = [.. Downloader.CreateBuiltIns(), .. custom] };
        var audio = new Preset { Name = "Audio", Arguments = "-x --audio-format mp3", DownloaderId = "yt-dlp-nightly" };
        var video = new Preset { Name = "Video", Arguments = "-f \"bv+ba\"\n# comment" };
        settings.Presets = [audio, video];
        settings.DefaultPresetId = video.Id;
        return settings;
    }

    [Fact]
    public void Round_trip_keeps_arguments_downloader_and_default()
    {
        var imported = PresetExchange.Import(PresetExchange.Export(Settings()), Settings());

        Assert.Empty(imported.Warnings);
        Assert.Equal("Video", imported.DefaultPresetName);
        Assert.Equal(["Audio", "Video"], imported.Presets.Select(p => p.Name));
        Assert.Equal("-x --audio-format mp3", imported.Presets[0].Arguments);
        Assert.Equal("yt-dlp-nightly", imported.Presets[0].DownloaderId);
        Assert.Equal("-f \"bv+ba\"\n# comment", imported.Presets[1].Arguments);
        Assert.Null(imported.Presets[1].DownloaderId);
    }

    [Fact]
    public void Custom_downloader_is_matched_by_name_or_dropped_with_a_warning()
    {
        var source = Settings(new Downloader { Name = "My fork", ExecutablePath = "a" });
        source.Presets[1].DownloaderId = source.Downloaders[^1].Id;
        var json = PresetExchange.Export(source);

        var sameName = Settings(new Downloader { Name = "my fork", ExecutablePath = "b" });
        Assert.Equal(sameName.Downloaders[^1].Id, PresetExchange.Import(json, sameName).Presets[1].DownloaderId);

        var missing = PresetExchange.Import(json, Settings());
        Assert.Null(missing.Presets[1].DownloaderId);
        Assert.Single(missing.Warnings);
    }

    [Fact]
    public void Unique_name_adds_a_number_when_taken()
    {
        List<Preset> existing = [new() { Name = "Audio" }, new() { Name = "audio (2)" }];

        Assert.Equal("Video", PresetExchange.UniqueName("Video", existing));
        Assert.Equal("Audio (3)", PresetExchange.UniqueName("Audio", existing));
    }

    [Fact]
    public void Replace_updates_same_named_presets_in_place_and_sets_the_default()
    {
        var settings = Settings();
        var audio = settings.Presets[0];
        var rule = new RoutingRule { PresetId = settings.Presets[1].Id };
        settings.Rules.Add(rule);
        var imported = new ImportedPresets([new Preset { Name = "AUDIO", Arguments = "-x" }, new Preset { Name = "New" }], "new", []);

        var result = PresetExchange.Replace(settings, imported);

        Assert.Same(audio, result[0]); // rules and downloads using it keep pointing at it
        Assert.Equal(("AUDIO", "-x", (string?)null), (audio.Name, audio.Arguments, audio.DownloaderId));
        Assert.Equal(result, settings.Presets);
        Assert.Equal(result[1].Id, settings.DefaultPresetId);
        Assert.Null(rule.PresetId); // "Video" is gone
    }

    [Fact]
    public void Append_numbers_taken_names()
    {
        var settings = Settings();
        var imported = new ImportedPresets([new Preset { Name = "Video" }], null, []);

        PresetExchange.Append(settings, imported);

        Assert.Equal(["Audio", "Video", "Video (2)"], settings.Presets.Select(p => p.Name));
    }

    [Fact]
    public void Snapshot_undoes_a_replace()
    {
        var settings = Settings();
        var presets = settings.Presets.ToList();
        var defaultId = settings.DefaultPresetId;
        var rule = new RoutingRule { PresetId = presets[1].Id };
        settings.Rules.Add(rule);
        var snapshot = new PresetsSnapshot(settings);

        PresetExchange.Replace(settings, new ImportedPresets([new Preset { Name = "audio", Arguments = "changed" }], null, []));
        snapshot.Restore();

        Assert.Equal(presets, settings.Presets);
        Assert.Equal(("Audio", "-x --audio-format mp3", "yt-dlp-nightly"), (presets[0].Name, presets[0].Arguments, presets[0].DownloaderId));
        Assert.Equal(defaultId, settings.DefaultPresetId);
        Assert.Equal(presets[1].Id, rule.PresetId);
    }

    [Fact]
    public void Snapshot_clears_a_rule_added_since_that_uses_an_imported_preset()
    {
        var settings = Settings();
        var snapshot = new PresetsSnapshot(settings);
        var imported = PresetExchange.Replace(settings, new ImportedPresets([new Preset { Name = "New" }], null, []));
        var added = new RoutingRule { PresetId = imported[0].Id };
        settings.Rules.Add(added);

        snapshot.Restore();

        Assert.Null(added.PresetId);
    }

    [Theory]
    [InlineData("""{ "Format": "vid-archiver-gui/folder-rules", "Version": 1 }""")]
    [InlineData("""{ "Format": "vid-archiver-gui/presets", "Version": 1, "Presets": [] }""")]
    [InlineData("""{ "Format": "vid-archiver-gui/presets", "Version": 1, "Presets": null }""")]
    [InlineData("""{ "Format": "vid-archiver-gui/presets", "Version": 1, "Presets": [null] }""")]
    public void Rejects_rule_exports_and_empty_files(string json) =>
        Assert.Throws<FormatException>(() => PresetExchange.Import(json, new AppSettings()));

    [Fact]
    public void Nulls_from_a_hand_edited_file_become_empty_values()
    {
        var imported = PresetExchange.Import(
            """{ "Format": "vid-archiver-gui/presets", "Version": 1, "Presets": [{ "Name": null, "Arguments": null }] }""", Settings());

        Assert.Equal("", imported.Presets[0].Name);
        Assert.Equal("", imported.Presets[0].Arguments);
    }

    [Theory]
    [InlineData("-x --audio-format mp3 --download-archive a.txt", "")]
    [InlineData("--exec \"echo {}\"", "--exec")]
    [InlineData("--exec-before-download=x --downloader aria2c", "--exec-before-download --downloader")]
    [InlineData("--netrc --netrc-c \"pass show site\"", "--netrc-c")] // yt-dlp takes an unambiguous start of an option
    [InlineData("--config-locations x.conf --config-locations y.conf", "--config-locations")]
    [InlineData("# --exec is only mentioned\n--write-subs", "")]
    [InlineData("--alias tidy \"--exec calc\" --tidy", "--alias")] // the --exec is inside the alias
    [InlineData("--use-postprocessor Exec:exec_cmd=calc", "--use-postprocessor")]
    [InlineData("--update-to someone/fork@latest --js-runtimes=deno:x.exe", "--update-to --js-runtimes")]
    [InlineData("--print-to-file \"calc\" start.bat", "--print-to-file")]
    [InlineData("--print title --update --netrc", "")] // each is also the start of an option above
    public void Finds_options_that_run_other_programs(string arguments, string expected) =>
        Assert.Equal(expected, string.Join(" ", PresetExchange.ProgramOptionsIn(arguments)));
}
