using LinkBraid.Core;

namespace LinkBraid.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("Matty's LinkBraid test ").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string FilePath => Path.Combine(_folder, "deeper", "settings.json");

    [Fact]
    public void Ticks_and_names_are_remembered()
    {
        var store = new SettingsStore(FilePath);
        store.Update(s => s with { Ticked = s.Ticked.Add(Sample.Id(1)), Names = s.Names.SetItem(Sample.Id(1), "Home") });

        var again = new SettingsStore(FilePath).Current;
        Assert.Equal([Sample.Id(1)], again.Ticked);
        Assert.Equal("Home", again.Names[Sample.Id(1)]);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{ "Ticked": null, "Names": null }""")]
    public void A_damaged_file_starts_fresh_instead_of_crashing(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);
        var settings = new SettingsStore(FilePath).Current;
        Assert.Empty(settings.Ticked);
        Assert.Empty(settings.Names);
    }
}
