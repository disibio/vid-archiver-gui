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
}
