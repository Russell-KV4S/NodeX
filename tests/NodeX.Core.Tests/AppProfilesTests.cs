using NodeX.Core.Settings;
using NodeX.UI;

namespace NodeX.Core.Tests;

/// <summary>§4.11 desktop profiles: separate data folders so one PC can run NodeX as two nodes.</summary>
[Collection(AppProfilesCollection.Name)]
public sealed class AppProfilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nodex-profiles-" + Guid.NewGuid().ToString("N"));

    public AppProfilesTests() => AppProfiles.SetRootForTests(_root);

    public void Dispose()
    {
        AppProfiles.Use(null);
        AppProfiles.SetRootForTests(null);
        try { Directory.Delete(_root, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void MainProfile_KeepsTheOriginalFolder_SoExistingInstallsAreUnchanged()
    {
        AppProfiles.Use(null);
        Assert.Equal(_root, AppProfiles.CurrentDirectory);
        Assert.Equal(Path.Combine(_root, "settings.json"), JsonFileSettingsStore.DefaultPath);
    }

    [Fact]
    public void OtherProfile_HasItsOwnSettingsFolder()
    {
        AppProfiles.Use("Node 2");
        Assert.Equal(Path.Combine(_root, "profiles", "Node 2"), JsonFileSettingsStore.DefaultDirectory);
        Assert.NotEqual(AppProfiles.DirectoryFor(null), JsonFileSettingsStore.DefaultDirectory);
    }

    [Fact]
    public async Task TwoProfiles_SaveDifferentNodeNumbers_WithoutOverwritingEachOther()
    {
        AppProfiles.Use(null);
        await new JsonFileSettingsStore().SaveAsync(new NodeSettings { NodeNumber = "523802" });
        AppProfiles.Use("Node 2");
        AppProfiles.Create("Node 2");
        await new JsonFileSettingsStore().SaveAsync(new NodeSettings { NodeNumber = "47923" });

        AppProfiles.Use(null);
        Assert.Equal("523802", (await new JsonFileSettingsStore().LoadAsync()).NodeNumber);
        AppProfiles.Use("Node 2");
        Assert.Equal("47923", (await new JsonFileSettingsStore().LoadAsync()).NodeNumber);
    }

    [Theory]
    [InlineData("Node 2", true)]
    [InlineData("Club_Hub-1", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("main", false)]
    [InlineData("../evil", false)]
    [InlineData("a\\b", false)]
    [InlineData("Node:2", false)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXY", false)] // 25 characters
    public void IsValidName(string name, bool valid) => Assert.Equal(valid, AppProfiles.IsValidName(name, out _));

    [Theory]
    [InlineData(new[] { "--profile", "Node 2" }, "Node 2")]
    [InlineData(new[] { "--profile=Node  3" }, "Node 3")]
    [InlineData(new[] { "nodex://add?node=1999&host=x", "--PROFILE", "hub" }, "hub")]
    [InlineData(new[] { "--profile", "Main" }, null)]
    [InlineData(new string[0], null)]
    public void ParseArgs_PicksTheProfile(string[] args, string? expected)
    {
        Assert.Equal(expected, AppProfiles.ParseArgs(args, out string? error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("--profile")]
    [InlineData("--profile|../x")]
    public void ParseArgs_RejectsUnusableNames(string joinedArgs)
    {
        Assert.Null(AppProfiles.ParseArgs(joinedArgs.Split('|'), out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void List_Create_SuggestName()
    {
        Assert.Empty(AppProfiles.List());
        Assert.Equal("Node 2", AppProfiles.SuggestName());
        Assert.Equal("Node 2", AppProfiles.Create("  Node   2 "));
        Assert.True(AppProfiles.Exists("node 2"));
        Assert.Equal("Node 3", AppProfiles.SuggestName());
        AppProfiles.Create("Hub");
        Assert.Equal(["Hub", "Node 2"], AppProfiles.List());
    }

    [Fact]
    public void Settings_AddAndOpen_CreatesTheProfile_MakesTheShortcut_AndOpensIt()
    {
        var opened = new List<string?>();
        var shortcuts = new List<string>();
        AppServices.ProfileOpener = p => { opened.Add(p); return null; };
        AppServices.ProfileShortcutCreator = p => { shortcuts.Add(p); return null; };
        try
        {
            var vm = new NodeX.UI.ViewModels.SettingsViewModel(
                new NodeConfigService(new JsonFileSettingsStore(Path.Combine(_root, "s.json")), new InMemorySecretStore()));
            vm.RefreshProfiles();
            Assert.True(vm.ProfilesSupported);
            Assert.Equal("Node 2", vm.NewProfileName);
            Assert.Empty(vm.OtherProfiles);

            vm.AddProfileCommand.Execute(null);

            Assert.Equal(["Node 2"], opened);
            Assert.Equal(["Node 2"], shortcuts);
            Assert.True(Directory.Exists(AppProfiles.DirectoryFor("Node 2")));
            Assert.Equal(["Node 2"], vm.OtherProfiles.Select(p => p.DisplayName));
            Assert.Equal("Node 3", vm.NewProfileName);
            Assert.Contains("Node 2", vm.StatusText);
            Assert.False(vm.HasError);

            // The same name again is refused; the list's Open button opens it.
            vm.NewProfileName = "node 2";
            vm.AddProfileCommand.Execute(null);
            Assert.True(vm.HasError);
            vm.OtherProfiles[0].OpenCommand.Execute(null);
            Assert.Equal(["Node 2", "Node 2"], opened);
        }
        finally
        {
            AppServices.ProfileOpener = null;
            AppServices.ProfileShortcutCreator = null;
        }
    }

    [Fact]
    public void Settings_InAnotherProfile_OffersToOpenMain()
    {
        AppServices.ProfileOpener = _ => null;
        try
        {
            AppProfiles.Create("Node 2");
            AppProfiles.Use("Node 2");
            var vm = new NodeX.UI.ViewModels.SettingsViewModel(
                new NodeConfigService(new JsonFileSettingsStore(Path.Combine(_root, "s.json")), new InMemorySecretStore()));
            vm.RefreshProfiles();
            Assert.Equal(["Main"], vm.OtherProfiles.Select(p => p.DisplayName));
            Assert.Contains("Node 2", vm.CurrentProfileText);
        }
        finally { AppServices.ProfileOpener = null; }
    }

    [Fact]
    public void Delete_RemovesOnlyThatProfile_AndNeverTheMain()
    {
        Directory.CreateDirectory(AppProfiles.RootDirectory);
        File.WriteAllText(Path.Combine(AppProfiles.RootDirectory, "settings.json"), "{}");
        AppProfiles.Create("Node 2");
        AppProfiles.Create("Node 3");
        File.WriteAllText(Path.Combine(AppProfiles.DirectoryFor("Node 2"), "settings.json"), "{}");

        AppProfiles.Delete("node 2");

        Assert.Equal(["Node 3"], AppProfiles.List());
        Assert.True(File.Exists(Path.Combine(AppProfiles.RootDirectory, "settings.json")));
        Assert.Throws<ArgumentException>(() => AppProfiles.Delete("Main"));
        Assert.Throws<ArgumentException>(() => AppProfiles.Delete(""));
        Assert.Throws<ArgumentException>(() => AppProfiles.Delete(".."));
        AppProfiles.Delete("Node 9");   // not there: nothing happens
        Assert.True(Directory.Exists(AppProfiles.RootDirectory));
    }

    [Fact]
    public void Settings_Remove_AsksFirst_ThenDeletesTheProfileAndItsShortcut()
    {
        var removedShortcuts = new List<string>();
        AppServices.ProfileOpener = _ => null;
        AppServices.ProfileIsOpen = _ => false;
        AppServices.ProfileShortcutRemover = p => { removedShortcuts.Add(p); return null; };
        try
        {
            AppProfiles.Create("Node 2");
            AppProfiles.Create("Oops");
            var vm = new NodeX.UI.ViewModels.SettingsViewModel(
                new NodeConfigService(new JsonFileSettingsStore(Path.Combine(_root, "s.json")), new InMemorySecretStore()));
            vm.RefreshProfiles();
            var oops = vm.OtherProfiles.Single(p => p.DisplayName == "Oops");
            Assert.True(oops.ShowRemoveButton);

            // Delete does nothing until Remove has asked; Keep backs out.
            oops.ConfirmRemoveCommand.Execute(null);
            Assert.True(AppProfiles.Exists("Oops"));
            oops.AskRemoveCommand.Execute(null);
            Assert.True(oops.IsConfirmingRemove);
            Assert.False(oops.ShowRemoveButton);
            oops.KeepProfileCommand.Execute(null);
            Assert.False(oops.IsConfirmingRemove);
            Assert.True(AppProfiles.Exists("Oops"));

            oops.AskRemoveCommand.Execute(null);
            oops.ConfirmRemoveCommand.Execute(null);

            Assert.False(AppProfiles.Exists("Oops"));
            Assert.Equal(["Oops"], removedShortcuts);
            Assert.Equal(["Node 2"], vm.OtherProfiles.Select(p => p.DisplayName));
            Assert.Contains("Oops", vm.StatusText);
            Assert.False(vm.HasError);
        }
        finally
        {
            AppServices.ProfileOpener = null;
            AppServices.ProfileIsOpen = null;
            AppServices.ProfileShortcutRemover = null;
        }
    }

    [Fact]
    public void Settings_Remove_IsRefusedWhileThatWindowIsOpen_AndMainHasNoRemove()
    {
        AppServices.ProfileOpener = _ => null;
        AppServices.ProfileIsOpen = p => p == "Node 2";
        try
        {
            AppProfiles.Create("Node 2");
            AppProfiles.Create("Node 3");
            AppProfiles.Use("Node 3");
            var vm = new NodeX.UI.ViewModels.SettingsViewModel(
                new NodeConfigService(new JsonFileSettingsStore(Path.Combine(_root, "s.json")), new InMemorySecretStore()));
            vm.RefreshProfiles();

            // This window ("Node 3") is not listed, and Main is listed without Remove.
            Assert.Equal(["Main", "Node 2"], vm.OtherProfiles.Select(p => p.DisplayName));
            Assert.False(vm.OtherProfiles[0].CanRemove);

            var node2 = vm.OtherProfiles[1];
            node2.AskRemoveCommand.Execute(null);
            node2.ConfirmRemoveCommand.Execute(null);

            Assert.True(AppProfiles.Exists("Node 2"));
            Assert.True(vm.HasError);
            Assert.Contains("Close that window", vm.ErrorText);
        }
        finally
        {
            AppServices.ProfileOpener = null;
            AppServices.ProfileIsOpen = null;
        }
    }

    [Fact]
    public void PipeNames_MainKeepsTheLinkPipe_OthersGetTheirOwn()
    {
        Assert.Equal(DeepLinkForwarder.DefaultPipeName, DeepLinkForwarder.PipeNameFor(null));
        Assert.NotEqual(DeepLinkForwarder.DefaultPipeName, DeepLinkForwarder.PipeNameFor("Node 2"));
        Assert.Equal(DeepLinkForwarder.PipeNameFor("Node 2"), DeepLinkForwarder.PipeNameFor("node 2"));
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AppProfilesCollection
{
    public const string Name = "AppProfiles (global state)";
}
