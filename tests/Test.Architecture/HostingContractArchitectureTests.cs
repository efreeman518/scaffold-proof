namespace Test.Architecture;

[TestClass]
[TestCategory("Architecture")]
public sealed class HostingContractArchitectureTests
{
    [TestMethod]
    public void Given_AppHostSource_When_SecretParametersDeclared_Then_NoLiteralDefaults()
    {
        foreach (var path in RepoFiles.SourceFiles.Where(path => path.StartsWith(
                     RepoFiles.Path("src", "Host", "Aspire", "AppHost") + Path.DirectorySeparatorChar,
                     StringComparison.OrdinalIgnoreCase)))
        {
            var source = File.ReadAllText(path);
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(source,
                """AddParameter\s*\(\s*"[^"]+"\s*,\s*(?:value\s*:\s*)?"(?:\\.|[^"\\\r\n])*"\s*,\s*(?:persist\s*:\s*(?:true|false)\s*,\s*)?(?:secret\s*:\s*)?true\b"""),
                $"Literal secret parameter default in {Path.GetFileName(path)}.");
        }
    }

    [TestMethod]
    public void Given_SharedHostingProject_When_ProjectFileRead_Then_HasNoTaskFlowProjectDependency()
    {
        var project = File.ReadAllText(RepoFiles.Path(
            "src", "Shared", "TaskFlow.Hosting", "TaskFlow.Hosting.csproj"));

        Assert.IsFalse(project.Contains("ProjectReference", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("src", "Host", "Aspire", "AppHost", "AppHost.csproj")]
    [DataRow("src", "Host", "TaskFlow.Bootstrapper", "TaskFlow.Bootstrapper.csproj")]
    [DataRow("src", "Host", "TaskFlow.Gateway", "TaskFlow.Gateway.csproj")]
    [DataRow("src", "Infrastructure", "TaskFlow.Infrastructure.Data", "TaskFlow.Infrastructure.Data.csproj")]
    [DataRow("src", "Infrastructure", "TaskFlow.Infrastructure.AI", "TaskFlow.Infrastructure.AI.csproj")]
    [DataRow("tests", "Test.Support", "Test.Support.csproj")]
    public void Given_LaneContractConsumer_When_ProjectFileRead_Then_ReferencesSharedHostingProject(
        params string[] path)
    {
        var project = File.ReadAllText(RepoFiles.Path(path));

        StringAssert.Contains(project, "TaskFlow.Hosting.csproj");
    }
}
