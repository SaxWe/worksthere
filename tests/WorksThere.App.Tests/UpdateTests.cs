using WorksThere.App.ViewModels;
using Xunit;

namespace WorksThere.App.Tests;

public sealed class UpdateTests
{
    private sealed class Fake(string? newest) : IUpdates
    {
        public int Checks { get; private set; }
        public bool? OpensAgain { get; private set; }
        public bool Fails { get; init; }
        public bool IsInstalled { get; init; } = true;
        public string? Version => "1.0.0";
        public string? Waiting { get; init; }

        public Task<string?> FindAsync()
        {
            Checks++;
            return Fails ? throw new HttpRequestException("No internet") : Task.FromResult(newest);
        }

        public Task DownloadAsync(Action<int> percent) => Task.CompletedTask;
        public void InstallAfterClosing(bool opensAgain) => OpensAgain = opensAgain;
    }

    [Fact]
    public async Task A_new_version_installs_after_closing()
    {
        var updates = new Fake("1.1.0");
        var page = new UpdatesViewModel(new(), updates);
        await page.StartAsync();
        Assert.Equal("1.1.0", page.Ready);
        Assert.Null(updates.OpensAgain);
        page.Closed();
        Assert.False(updates.OpensAgain);
    }

    [Fact]
    public async Task Restart_now_closes_and_opens_again()
    {
        var updates = new Fake("1.1.0");
        var page = new UpdatesViewModel(new(), updates);
        page.CloseRequested += page.Closed;
        await page.StartAsync();
        page.RestartNowCommand.Execute(null);
        Assert.True(updates.OpensAgain);
    }

    [Fact]
    public async Task Turned_off_never_goes_online_by_itself()
    {
        var updates = new Fake("1.1.0");
        var page = new UpdatesViewModel(new() { CheckForUpdates = false }, updates);
        await page.StartAsync();
        Assert.Equal(0, updates.Checks);
        await page.CheckCommand.ExecuteAsync(null);
        Assert.Equal((1, "1.1.0"), (updates.Checks, page.Ready));
    }

    [Fact]
    public async Task A_version_downloaded_earlier_is_offered_without_going_online()
    {
        var updates = new Fake("1.1.0") { Waiting = "1.1.0" };
        var page = new UpdatesViewModel(new(), updates);
        await page.StartAsync();
        Assert.Equal((0, "1.1.0"), (updates.Checks, page.Ready));
    }

    [Theory]
    [InlineData(false, "newest version")]
    [InlineData(true, "couldn't get updates")]
    public async Task Nothing_to_install_is_explained(bool fails, string expected)
    {
        var updates = new Fake(null) { Fails = fails };
        var page = new UpdatesViewModel(new(), updates);
        await page.StartAsync();
        Assert.Contains(expected, page.Status);
        page.Closed();
        Assert.Null(updates.OpensAgain);
    }

    [Fact]
    public async Task A_copy_that_was_not_installed_says_so()
    {
        var updates = new Fake("1.1.0") { IsInstalled = false };
        var page = new UpdatesViewModel(new(), updates);
        await page.StartAsync();
        Assert.Null(page.Status);
        await page.CheckCommand.ExecuteAsync(null);
        Assert.Contains("can't update itself", page.Status);
        Assert.Equal(0, updates.Checks);
    }

    [Fact]
    public void The_store_version_leaves_updates_to_the_store()
    {
        Assert.True(new UpdatesViewModel(new()).UpdatesItself);
        var page = new UpdatesViewModel(new(), isFromStore: true);
        Assert.False(page.UpdatesItself);
        Assert.Contains("never goes online", page.OnlineNote);
    }

    [Theory]
    [InlineData(@"SaxWe.WorksThere_1.0.0.0_x64__8wekyb3d8bbwe", "SaxWe.WorksThere_8wekyb3d8bbwe")]
    [InlineData("current", null)]
    public void The_store_package_is_recognized_by_its_folder(string folder, string? family) =>
        Assert.Equal(family, Menu.StoreMenu.FamilyOf(Path.Combine(Path.GetTempPath(), folder) + Path.DirectorySeparatorChar));
}
