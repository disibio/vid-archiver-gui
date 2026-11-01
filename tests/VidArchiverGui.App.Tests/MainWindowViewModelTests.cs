using VidArchiverGui.App.ViewModels;
using VidArchiverGui.Core.Models;

namespace VidArchiverGui.App.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly TestHost _t = new();

    public void Dispose() => _t.Dispose();

    [Fact]
    public Task Going_back_to_the_downloads_tab_replaces_a_preset_deleted_meanwhile() => Headless.Run(() =>
    {
        var vm = new MainWindowViewModel(_t.Host);
        var other = new Preset { Name = "Other" };
        _t.Settings.Presets.Add(other);
        vm.Downloads.SelectedPreset = other;

        vm.CurrentTab = MainTab.Presets;
        vm.Presets.SelectedPreset = other;
        vm.Presets.DeletePresetCommand.Execute(null);
        vm.CurrentTab = MainTab.Downloads;

        Assert.Same(_t.Settings.DefaultPreset, vm.Downloads.SelectedPreset);
        vm.Shutdown();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Closing_saves_the_settings_even_if_the_download_list_cannot_be_saved() => Headless.Run(() =>
    {
        var vm = new MainWindowViewModel(_t.Host);
        var item = new DownloadItemViewModel(vm.Downloads, "https://fake.test/video/a", _t.Settings.DefaultPreset);
        vm.Downloads.Items.Add(item);
        item.Preset = null!; // anything that makes saving the list throw
        _t.Settings.Proxy = "socks5://127.0.0.1:1080";

        Assert.Throws<NullReferenceException>(vm.Shutdown);

        Assert.Contains("socks5://127.0.0.1:1080", File.ReadAllText(_t.SettingsFile));
        return Task.CompletedTask;
    });
}
