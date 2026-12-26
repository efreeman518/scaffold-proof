using System.Text.RegularExpressions;

namespace Test.Architecture;

[TestClass]
[TestCategory("Architecture")]
public sealed partial class CodeMapTests
{
    private const int MaxFileBytes = 30 * 1024;

    private static readonly string[] SkippedFolders =
        ["bin", "obj", "node_modules", ".git", ".scaffold-source", ".tmp", "TestResults", ".vs", "artifacts", "publish"];

    [GeneratedRegex(@"`(?<path>[A-Za-z0-9_.][A-Za-z0-9_./-]*\.(?:csproj|cs|razor|ps1|psm1|py|json|yml|yaml|md|css|js|jsx|ts|tsx|html|props|targets|slnx|slnf|sh|sql|xaml|txt|proto))`")]
    private static partial Regex NamedFile();

    [GeneratedRegex(@"\]\((?:<(?<target>[^>#]*)(?:#[^>]*)?>|(?<target>[^<)#\s]*)(?:#[^)\s]*)?)(?:\s+[^)]+)?\s*\)")]
    private static partial Regex Link();

    [TestMethod]
    [DataRow("[section](<#heading>)", "")]
    [DataRow("[section](#heading)", "")]
    [DataRow("[section](<topic.md#heading>)", "topic.md")]
    public void Link_extracts_the_file_path(string markdown, string expectedTarget)
    {
        var match = Link().Match(markdown);
        Assert.IsTrue(match.Success);
        Assert.AreEqual(expectedTarget, match.Groups["target"].Value);
    }

    [TestMethod]
    public void Every_file_the_map_names_exists()
    {
        var files = Walk(new DirectoryInfo(RepoFiles.Root))
            .Select(file => Path.GetRelativePath(RepoFiles.Root, file).Replace('\\', '/'))
            .ToList();

        var references = MapFiles()
            .SelectMany(map => NamedFile().Matches(File.ReadAllText(map))
                .Select(match => (Map: Path.GetFileName(map), Name: match.Groups["path"].Value)))
            .Distinct()
            .ToList();
        Assert.IsTrue(references.Count > 0, "The code map names no files.");

        var missing = references
            .Where(reference => reference.Name.Contains('/')
                ? !files.Contains(reference.Name, StringComparer.Ordinal)
                : files.Count(file => Path.GetFileName(file) == reference.Name) != 1)
            .Select(reference => $"docs/code-map/{reference.Map} names `{reference.Name}`")
            .ToList();

        Assert.IsEmpty(missing, "Correct missing or ambiguous file references:\n" + string.Join('\n', missing));
    }

    [TestMethod]
    public void The_index_lists_every_map_file_and_every_relative_link_resolves()
    {
        var maps = MapFiles();
        var index = RepoFiles.Path("docs", "code-map", "README.md");
        var links = maps
            .SelectMany(map => Link().Matches(File.ReadAllText(map))
                .Select(match => (Map: map, Target: match.Groups["target"].Value)))
            .Where(link => link.Target.Length > 0 && !Uri.TryCreate(link.Target, UriKind.Absolute, out _))
            .Select(link => (link.Map, link.Target,
                Full: Path.GetFullPath(Path.Combine(Path.GetDirectoryName(link.Map)!, link.Target))))
            .ToList();

        var dead = links.Where(link => !File.Exists(link.Full) && !Directory.Exists(link.Full))
            .Select(link => $"{Path.GetFileName(link.Map)} -> {link.Target}")
            .ToList();
        Assert.IsEmpty(dead, "Dead links in docs/code-map:\n" + string.Join('\n', dead));

        var listed = links.Where(link => link.Map == index)
            .Select(link => link.Full)
            .ToHashSet(StringComparer.Ordinal);
        var unlisted = maps.Where(map => map != index && !listed.Contains(map))
            .Select(Path.GetFileName)
            .ToList();
        Assert.IsEmpty(unlisted, "Add these to docs/code-map/README.md: " + string.Join(", ", unlisted));
    }

    [TestMethod]
    public void No_map_file_outgrows_one_read()
    {
        var large = MapFiles()
            .Where(map => new FileInfo(map).Length > MaxFileBytes)
            .Select(Path.GetFileName)
            .ToList();

        Assert.IsEmpty(large, $"Split these by topic, they are over {MaxFileBytes / 1024} KB: " + string.Join(", ", large));
    }

    private static List<string> MapFiles()
    {
        var folder = RepoFiles.Path("docs", "code-map");
        Assert.IsTrue(File.Exists(Path.Combine(folder, "README.md")), "The code map index is missing.");
        var maps = Walk(new DirectoryInfo(folder))
            .Where(file => Path.GetExtension(file) == ".md")
            .ToList();
        Assert.IsTrue(maps.Count > 1, "The code map has no topics.");
        return maps;
    }

    private static IEnumerable<string> Walk(DirectoryInfo folder) =>
        folder.EnumerateFiles().Select(file => file.FullName)
            .Concat(folder.EnumerateDirectories()
                .Where(directory => !SkippedFolders.Contains(directory.Name, StringComparer.OrdinalIgnoreCase)
                    && !directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .SelectMany(Walk));
}
