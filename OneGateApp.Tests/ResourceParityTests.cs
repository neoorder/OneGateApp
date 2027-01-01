using System.Xml.Linq;

namespace OneGateApp.Tests;

public sealed class ResourceParityTests
{
    [Fact]
    public void LocalizedStringResourcesExposeSameKeysAsNeutralResource()
    {
        string resourceDirectory = Path.Combine(AppContext.BaseDirectory, "Resources");
        string neutralPath = Path.Combine(resourceDirectory, "Strings.resx");
        string[] localizedPaths = Directory.GetFiles(resourceDirectory, "Strings.*.resx");

        SortedSet<string> neutralKeys = LoadResourceKeys(neutralPath);
        Assert.NotEmpty(localizedPaths);

        foreach (string localizedPath in localizedPaths)
        {
            SortedSet<string> localizedKeys = LoadResourceKeys(localizedPath);
            string[] missing = neutralKeys.Except(localizedKeys).ToArray();
            string[] extra = localizedKeys.Except(neutralKeys).ToArray();

            Assert.True(missing.Length == 0 && extra.Length == 0,
                $"{Path.GetFileName(localizedPath)} resource keys differ. Missing: {string.Join(", ", missing)}. Extra: {string.Join(", ", extra)}.");
        }
    }

    static SortedSet<string> LoadResourceKeys(string path)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var element in XDocument.Load(path).Root!.Elements("data"))
        {
            string? key = (string?)element.Attribute("name");
            Assert.False(string.IsNullOrWhiteSpace(key), $"{Path.GetFileName(path)} contains an unnamed resource.");
            Assert.True(keys.Add(key), $"{Path.GetFileName(path)} contains duplicate resource key '{key}'.");
        }
        return keys;
    }
}
