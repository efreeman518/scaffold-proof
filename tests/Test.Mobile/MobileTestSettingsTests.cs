using EF.Testing.Environment;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Test.Mobile;

[TestClass]
[TestCategory("Unit")]
public sealed class MobileTestSettingsTests
{
    [TestMethod]
    public void Given_UnoProject_When_ReadingTargets_Then_AndroidTargetMatchesTheTestHost()
    {
        var repoRoot = RepositoryRoot.Find(markers: "TaskFlow.slnx");
        var projectPath = Path.Combine(repoRoot, "src", "UI", "TaskFlow.Uno", "TaskFlow.Uno.csproj");
        var targets = XDocument.Load(projectPath).Descendants("TaskFlowUnoTargetFrameworks").Single().Value;
        var androidTargets = targets.Split(';', StringSplitOptions.TrimEntries)
            .Where(target => Regex.IsMatch(target, @"-android(\d+(\.\d+)*)?$"))
            .ToArray();

        Assert.HasCount(1, androidTargets, $"Expected one Android target in {projectPath}. Targets reported: {targets}");
        Assert.AreEqual(MobileTestSettings.AndroidTargetFramework, androidTargets[0],
            $"Update the mobile test host to match the Android target in {projectPath}.");
    }
}
