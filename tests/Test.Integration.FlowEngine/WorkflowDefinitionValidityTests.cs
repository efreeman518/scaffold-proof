using EF.FlowEngine.Definition;
using EF.FlowEngine.Definition.NodeConfigs;
using EF.FlowEngine.Impl;
using EF.FlowEngine.Model;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using TaskFlow.Application.Contracts;

namespace Test.Integration.FlowEngine;

// Tier 1+2: Validate each shipped workflow JSON deserializes, passes WorkflowDefinitionValidator,
// and round-trips through an in-memory IWorkflowRegistry (which re-runs the validator on SaveAsync).
//
// These tests catch most authoring mistakes that would otherwise only surface at first-instance-start
// in dev - unknown node types, dangling edge.nextNodeId references, missing entryNodeId, malformed
// outputSchema / paramsSchema JSON.
[TestClass]
public class WorkflowDefinitionValidityTests
{
    private const string TriageId = "ai-task-triage";
    private const string DecomposerId = "ai-task-decomposer";
    private const string ComplianceId = "compliance-check";

    // The POST nodes that create or add a row, top-level and loop-body alike. The search POSTs (compliance n-query-due,
    // compliance-check-item n-find-evidence) read, and their routes do not honor the header (D-074 lists the keyed
    // routes), so they send none.
    private static readonly HashSet<string> KeyedPostNodes = ["n-compensate-reject", "n-loop-create-one", "n-mark-resolved", "n-remind"];

    /// <summary>Verifies all workflows behavior and protects the expected test contract.</summary>
    public static IEnumerable<object[]> AllWorkflows() =>
    [
        ["ai-task-triage.json",      TriageId,      "1.0.2"],
        ["ai-task-decomposer.json",  DecomposerId,  "1.0.1"],
        ["compliance-check.json",    ComplianceId,  "1.0.1"],
        ["compliance-check-item.json", "compliance-check-item", "1.0.2"],
    ];

    // Canonical options for FlowEngine workflow JSON - camelCase, string-named enums with
    // integer fallback. Both the seeding service and WorkflowDefinitionBuilder.FromJson use
    // this same instance; reusing it here keeps the test serializer in lock-step with runtime.
    private static readonly JsonSerializerOptions JsonOpts = WorkflowDefinitionJsonOptions.Default;

    /// <summary>Verifies each workflow JSON deserializes behavior and protects the expected test contract.</summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Workflow_Json_Deserializes(string fileName, string expectedId, string expectedVersion)
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile(fileName), JsonOpts)!;

        Assert.AreEqual(expectedId, def.Id, "Workflow Id mismatch");
        Assert.AreEqual(expectedVersion, def.Version, "Workflow Version mismatch");
        Assert.IsFalse(string.IsNullOrWhiteSpace(def.EntryNodeId), "EntryNodeId missing");
        Assert.IsTrue(def.Nodes.ContainsKey(def.EntryNodeId), "EntryNodeId does not reference an existing node");
    }

    /// <summary>Verifies each workflow passes definition validator behavior and protects the expected test contract.</summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Workflow_Passes_DefinitionValidator(string fileName, string _id, string _version)
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile(fileName), JsonOpts)!;

        // ValidateAndThrow surfaces validator errors (unknown node types, dangling edges,
        // missing required fields, malformed JSON schemas) as a typed exception.
        WorkflowDefinitionValidator.ValidateAndThrow(def);
    }

    /// <summary>
    /// Verifies the fixed Scaffold identity holds every role a human task is assigned to, and that one response completes
    /// the task: that identity is the only responder, so any other role or a higher quorum leaves the workflow waiting.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Human_Task_Can_Be_Completed_By_The_Scaffold_Principal(string fileName, string _id, string _version)
    {
        using var json = JsonDocument.Parse(ReadWorkflowFile(fileName));
        var held = ScaffoldPrincipal.Claims.Where(claim => claim.Type == ClaimTypes.Role).Select(claim => "role:" + claim.Value).ToHashSet();

        foreach (var node in json.RootElement.GetProperty("nodes").EnumerateObject().Where(n => n.Value.GetProperty("type").GetString() == "human"))
        {
            var config = node.Value.GetProperty("config");
            Assert.Contains(config.GetProperty("assignedTo").GetString()!, held, node.Name);
            Assert.AreEqual(1, config.GetProperty("quorum").GetInt32(), node.Name);
            Assert.IsFalse(config.TryGetProperty("escalation", out _), node.Name);
        }
    }

    /// <summary>
    /// Verifies the shipped definitions raise no advisory warning under the FlowEngine retry validation
    /// (for example an unsafe node listing an ambiguous status without an idempotency header).
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Workflow_Has_No_DefinitionValidator_Warnings(string fileName, string _id, string _version)
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile(fileName), JsonOpts)!;

        var warnings = WorkflowDefinitionValidator.GetWarnings(def);

        Assert.IsEmpty(warnings, $"{fileName}: {string.Join(" | ", warnings.Select(w => $"{w.Code} {w.NodeId}: {w.Message}"))}");
    }

    /// <summary>
    /// The node RetryPolicy is the only retry owner for the taskflow-api calls (the resilient HTTP adapter sends
    /// once per attempt), so every integration node declares one with exponential backoff, a loop-body node
    /// included: FlowEngine applies a body node's own policy (else the nearest enclosing loop's, else the workflow
    /// default) and keys each iteration separately. Every create or child-add POST sends the engine-generated key in
    /// the <c>Idempotency-Key</c> header the API deduplicates (D-074), which opts it into the full inherited status
    /// list (408, 409, 429, 500, 502, 503, 504) and transport retries. The PATCH nodes and the search POSTs
    /// send no key and keep the engine's 409/429/503 unsafe-method default. No node overrides the inherited list, and
    /// no list carries 412 (D-032: a stale precondition is never resent).
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Integration_Node_Declares_Exponential_RetryPolicy_And_Every_Write_Post_Is_Keyed(string fileName, string _id, string _version)
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile(fileName), JsonOpts)!;
        var integrationNodes = def.Nodes.Values.Where(n => n.Type == "integration").ToList();
        Assert.IsNotEmpty(integrationNodes, $"{fileName} has no integration node");

        foreach (var node in integrationNodes)
        {
            var config = JsonSerializer.Deserialize<IntegrationNodeConfig>(JsonSerializer.Serialize(node.Config, JsonOpts), JsonOpts)!;
            Assert.AreEqual("taskflow-api", config.ClientRef, $"{fileName}:{node.Id}");
            Assert.IsNull(config.RetryOnStatusCodes, $"{fileName}:{node.Id} must inherit the default status list");

            var policy = node.RetryPolicy;
            Assert.IsNotNull(policy, $"{fileName}:{node.Id} must declare a retryPolicy");
            Assert.AreEqual(BackoffType.Exponential, policy.Backoff, $"{fileName}:{node.Id}");
            Assert.AreEqual(3, policy.MaxAttempts, $"{fileName}:{node.Id}");
            Assert.DoesNotContain(412, policy.RetryOnHttpStatus, $"{fileName}:{node.Id}");
            var expectedHeader = KeyedPostNodes.Contains(node.Id) ? "Idempotency-Key" : null;
            Assert.AreEqual(expectedHeader, config.IdempotencyKeyHeader,
                $"{fileName}:{node.Id} ({config.Method}): exactly the create and child-add POST nodes send the key");
        }
    }

    /// <summary>
    /// D-075, defense in depth: the attachment-backed document store bounds every read to the instance's tenant, and this
    /// rule keeps the choice of attachment inside that tenant with the API search, so the attachment id a document read
    /// node takes comes from a tenant-scoped API response in the same definition: its <c>contentKey</c> is
    /// <c>$.context.{key}...</c>, and <c>{key}</c> is written by the <c>responseMapping</c> of an integration node that
    /// POSTs <c>/api/v1/attachments/search</c>. Never params, a message body or agent output.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Document_Read_Takes_Its_Key_From_An_Attachment_Search_Response(string fileName, string _id, string _version)
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile(fileName));
        var nodes = document.RootElement.GetProperty("nodes").EnumerateObject().Select(n => n.Value).ToList();
        var searchKeys = nodes
            .Where(n => n.GetProperty("type").GetString() == "integration")
            .Select(n => n.GetProperty("config"))
            .Where(c => string.Equals(c.GetProperty("method").GetString(), "POST", StringComparison.OrdinalIgnoreCase)
                && c.GetProperty("path").GetString() == "/api/v1/attachments/search"
                && c.TryGetProperty("responseMapping", out _))
            .SelectMany(c => c.GetProperty("responseMapping").EnumerateObject().Select(m => m.Name))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var node in nodes.Where(n => n.GetProperty("type").GetString() == "document"))
        {
            var config = node.GetProperty("config");
            var id = node.GetProperty("id").GetString();
            if (config.TryGetProperty("operation", out var operation)
                && string.Equals(operation.GetString(), "write", StringComparison.OrdinalIgnoreCase))
                continue;

            var contentKey = config.GetProperty("contentKey").GetString() ?? string.Empty;
            const string prefix = "$.context.";
            Assert.IsTrue(contentKey.StartsWith(prefix, StringComparison.Ordinal),
                $"{fileName}:{id} contentKey '{contentKey}' must read a context key (D-075)");
            var key = contentKey[prefix.Length..].Split('.')[0];
            Assert.Contains(key, searchKeys,
                $"{fileName}:{id} contentKey '{contentKey}' must come from an attachments/search responseMapping in the same definition (D-075)");
        }
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void ComplianceCheckItem_SearchesForEvidenceOnTheCurrentTask()
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile("compliance-check-item.json"));
        var filter = document.RootElement.GetProperty("nodes").GetProperty("n-find-evidence")
            .GetProperty("config").GetProperty("body").GetProperty("filter");
        Assert.AreEqual("TaskItem", filter.GetProperty("ownerType").GetString());
        Assert.AreEqual("$.params.currentItem.id", filter.GetProperty("ownerId").GetString());
    }

    /// <summary>The D-075 rule above has a subject: compliance-check-item reads its evidence through a document node.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void ComplianceCheckItem_Reads_Evidence_Through_A_Document_Node()
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile("compliance-check-item.json"));
        Assert.IsTrue(document.RootElement.GetProperty("nodes").EnumerateObject()
            .Any(n => n.Value.GetProperty("type").GetString() == "document"));
    }

    /// <summary>Verifies the FlowEngine validation refuses a 412 retry status, so the D-032 rule cannot regress silently.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void DefinitionValidator_Rejects_412_In_A_Node_Retry_List()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(ReadWorkflowFile("ai-task-triage.json"))!;
        json["nodes"]!["n-apply-priority"]!["retryPolicy"]!["retryOnHttpStatus"] = new System.Text.Json.Nodes.JsonArray(409, 412);
        var def = json.Deserialize<WorkflowDefinition>(JsonOpts)!;

        Assert.IsNotEmpty(WorkflowDefinitionValidator.Validate(def), "a node retry list containing 412 must fail validation");
    }

    /// <summary>
    /// The ambiguous-retry rule is reported as a structured warning: an unkeyed PATCH that lists 502 yields
    /// <c>UNSAFE_RETRY_WITHOUT_IDEMPOTENCY_HEADER</c> for that node, so the no-warnings check above has teeth.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void GetWarnings_Reports_An_Unkeyed_Unsafe_Node_Listing_An_Ambiguous_Status()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(ReadWorkflowFile("ai-task-triage.json"))!;
        json["nodes"]!["n-apply-priority"]!["config"]!["retryOnStatusCodes"] = new System.Text.Json.Nodes.JsonArray(409, 502);
        var def = json.Deserialize<WorkflowDefinition>(JsonOpts)!;

        var warning = WorkflowDefinitionValidator.GetWarnings(def)
            .Single(w => w.Code == WorkflowDefinitionWarning.UnsafeRetryWithoutIdempotencyHeader);
        Assert.AreEqual("n-apply-priority", warning.NodeId);
    }

    /// <summary>Validation rejects a node config key the node type does not define, so a misspelled key fails at build time.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void DefinitionValidator_Rejects_An_Unknown_Node_Config_Key()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(ReadWorkflowFile("ai-task-triage.json"))!;
        json["nodes"]!["n-apply-priority"]!["config"]!["over"] = "$.context.items";
        var def = json.Deserialize<WorkflowDefinition>(JsonOpts)!;

        Assert.IsNotEmpty(WorkflowDefinitionValidator.Validate(def), "an unknown integration config key must fail validation");
    }

    /// <summary>Verifies each workflow node has explicit config for SQL registry serialization behavior and protects the expected test contract.</summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void Each_Workflow_Node_Has_Explicit_Config_For_SqlRegistrySerialization(string fileName, string _id, string _version)
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile(fileName));
        var nodes = document.RootElement.GetProperty("nodes");

        foreach (var node in nodes.EnumerateObject())
        {
            Assert.IsTrue(
                node.Value.TryGetProperty("config", out _),
                $"{fileName}:{node.Name} must include explicit config, use {{}} when empty.");
        }
    }

    /// <summary>Verifies each workflow round trips through in memory registry behavior and protects the expected test contract.</summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public async Task Each_Workflow_Round_Trips_Through_InMemoryRegistry(string fileName, string id, string version)
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile(fileName), JsonOpts)!;

        var registry = new InMemoryWorkflowRegistry();
        await registry.SaveAsync(def, TestContext.CancellationToken);

        var loaded = await registry.GetAsync(id, version, TestContext.CancellationToken);
        Assert.IsNotNull(loaded, "Registry returned null for the version just saved");
        Assert.AreEqual(DefinitionStatus.Active, loaded!.Status, "Definition should be Active after save");
        Assert.HasCount(def.Nodes.Count, loaded.Nodes, "Node count drifted on round-trip");
    }

    /// <summary>Verifies workflow definition builder from JSON round trips behavior and protects the expected test contract.</summary>
    [TestMethod]
    [DynamicData(nameof(AllWorkflows))]
    [TestCategory("Integration")]
    public void WorkflowDefinitionBuilder_FromJson_Round_Trips(string fileName, string expectedId, string expectedVersion)
    {
        // WorkflowDefinitionBuilder.FromJson uses WorkflowDefinitionJsonOptions.Default and fails fast on shape mismatch.
        var def = WorkflowDefinitionBuilder.FromJson(ReadWorkflowFile(fileName)).Build();

        Assert.AreEqual(expectedId, def.Id, "Builder.FromJson hydrates Id");
        Assert.AreEqual(expectedVersion, def.Version, "Builder.FromJson hydrates Version");
        Assert.IsNotEmpty(def.Nodes, "Builder.FromJson hydrates Nodes");
    }

    /// <summary>Verifies every shipped workflow file is present in the test output.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void All_Shipped_Workflows_Are_Present_In_Output()
    {
        // Guard against the copy-on-build glob in the csproj silently dropping files.
        var dir = Path.Combine(AppContext.BaseDirectory, "Workflows");
        Assert.IsTrue(Directory.Exists(dir), $"Workflows directory missing at {dir}");

        string[] expected = ["ai-task-triage.json", "ai-task-decomposer.json", "compliance-check.json", "compliance-check-item.json"];
        foreach (var f in expected)
            Assert.IsTrue(File.Exists(Path.Combine(dir, f)), $"Missing workflow file: {f}");
    }

    /// <summary>
    /// FlowEngine resolves an idempotencyKey as one context path or as a {{template}}. It does not evaluate
    /// expressions, and definition validation accepts them: "$.params.taskId + '-x'" fails the node only at run time.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DynamicData(nameof(AllWorkflows))]
    public void IdempotencyKeys_ArePathsOrTemplates(string fileName, string workflowId, string version)
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile(fileName));
        foreach (var node in document.RootElement.GetProperty("nodes").EnumerateObject())
        {
            if (!node.Value.TryGetProperty("config", out var config) || !config.TryGetProperty("idempotencyKey", out var key)) continue;
            var value = key.GetString()!;
            Assert.IsTrue(!value.StartsWith("$.", StringComparison.Ordinal) || value.IndexOfAny([' ', '+', '\'']) < 0,
                $"{workflowId}@{version} {node.Name}: '{value}' is an expression; use a {{{{path}}}} template.");
        }
    }

    /// <summary>
    /// The PATCH nodes carry the "headers" config key that FlowEngine forwards
    /// (IntegrationNodeConfig.Headers -> IntegrationNodeExecutor -> ClientRequest.Headers),
    /// so If-Match travels through node config.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void AiTaskTriage_PatchNodes_CarryForwardCompatibleIfMatchHeader()
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile("ai-task-triage.json"));
        var nodes = document.RootElement.GetProperty("nodes");

        // The revert names the version the apply wrote, so it never overwrites a later edit.
        foreach (var (nodeId, ifMatch) in new[] { ("n-apply-priority", "*"), ("n-revert-priority", "\"{{$.context.appliedVersion}}\"") })
        {
            var config = nodes.GetProperty(nodeId).GetProperty("config");
            Assert.IsTrue(config.TryGetProperty("headers", out var headers), $"{nodeId} is missing the headers config key.");
            Assert.AreEqual(ifMatch, headers.GetProperty("If-Match").GetString());
        }
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void AiTaskTriage_ReadsTheTaskBeforeEveryApplyAndRevertsToItsPriority()
    {
        var def = JsonSerializer.Deserialize<WorkflowDefinition>(ReadWorkflowFile("ai-task-triage.json"), JsonOpts)!;
        const string readId = "n-read-priority";
        const string applyId = "n-apply-priority";
        var read = def.Nodes[readId];
        var apply = def.Nodes[applyId];
        var revert = def.Nodes[apply.CompensationNodeId!];
        Assert.AreEqual("n-revert-priority", revert.Id);
        Assert.AreEqual(readId, def.Nodes["n-priority-switch"].Edges.Single(e => e.Label == "Default").NextNodeId);
        Assert.AreEqual(readId, def.Nodes["n-critical-approval"].Edges.Single(e => e.Label == "Approved").NextNodeId);

        using var document = JsonDocument.Parse(ReadWorkflowFile("ai-task-triage.json"));
        var nodes = document.RootElement.GetProperty("nodes");
        var readConfig = nodes.GetProperty(readId).GetProperty("config");
        var applyConfig = nodes.GetProperty(applyId).GetProperty("config");
        var revertConfig = nodes.GetProperty(revert.Id).GetProperty("config");
        Assert.IsTrue(read.Edges.Any(e => e.NextNodeId == applyId));
        Assert.AreEqual("GET", readConfig.GetProperty("method").GetString());
        Assert.AreEqual(applyConfig.GetProperty("path").GetString(), readConfig.GetProperty("path").GetString());
        Assert.AreEqual(applyConfig.GetProperty("path").GetString(), revertConfig.GetProperty("path").GetString());
        Assert.AreEqual("$.item.priority", readConfig.GetProperty("responseMapping").GetProperty("originalPriority").GetString());
        Assert.IsTrue(nodes.GetProperty(applyId).GetProperty("contextRequirements").TryGetProperty("originalPriority", out _));
        Assert.AreEqual("$.item.version", applyConfig.GetProperty("responseMapping").GetProperty("appliedVersion").GetString());
        Assert.AreEqual("$.context.originalPriority",
            revertConfig.GetProperty("body").GetProperty("item").GetProperty("Priority").GetString());
    }

    /// <summary>
    /// Package request 19 asked for a stable per-iteration id so a retried loop iteration recreates the
    /// same subtask instead of a duplicate. It shipped as <c>LoopNodeConfig.IdAs</c>, but the value
    /// <c>LoopNodeExecutor.IterationId</c> stores is a deterministic RFC 4122 <b>version 5</b> UUID over
    /// instance id + loop node id + index. TaskFlow cannot send that as a create id: AR-01 rejects any
    /// caller-supplied id that is not a UUIDv7, because a hash-ordered key fragments the clustered index
    /// every create lands in - the exact cost AR-01 exists to avoid. The create endpoint answers 400 and
    /// the loop lands on <c>n-output-failed</c>.
    /// <para>
    /// So the body sends no <c>Id</c>; it sends the engine's per-iteration key in the <c>Idempotency-Key</c> header
    /// instead, which the API maps to a server-generated UUIDv7 id (D-074).
    /// </para>
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void AiTaskDecomposer_LoopBody_SendsTheIdempotencyKeyHeaderNotThePerIterationId()
    {
        using var document = JsonDocument.Parse(ReadWorkflowFile("ai-task-decomposer.json"));
        var nodes = document.RootElement.GetProperty("nodes");

        var loopConfig = nodes.GetProperty("n-create-subtasks").GetProperty("config");
        var loop = loopConfig.Deserialize<LoopNodeConfig>(JsonOpts)!;
        Assert.AreEqual("n-loop-create-one", loop.BodyEntryNodeId, "the loop must execute the create node inline");

        var body = nodes.GetProperty(loop.BodyEntryNodeId!).GetProperty("config");
        Assert.IsFalse(
            body.GetProperty("body").GetProperty("item").TryGetProperty("Id", out _),
            "the created subtask must not carry the loop's per-iteration id while that id is a UUIDv5 (AR-01)");
        Assert.AreEqual("Idempotency-Key", body.GetProperty("idempotencyKeyHeader").GetString());
    }

    /// <summary>
    /// Pins the package behavior the test above depends on: <c>LoopNodeExecutor.IterationId</c> still mints a version 5
    /// UUID. It is internal, so this reaches it by reflection on purpose: a FlowEngine release that moves it to UUIDv7,
    /// renames it or changes its signature fails here, which is the prompt to revisit package request 19 and send the
    /// iteration id as the create id.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void LoopIterationId_IsStillAVersion5Uuid_PackageRequest19()
    {
        var iterationId = typeof(LoopNodeConfig).Assembly
            .GetType("EF.FlowEngine.Executors.LoopNodeExecutor")?
            .GetMethod("IterationId", BindingFlags.NonPublic | BindingFlags.Static,
                [typeof(ExecutionInstance), typeof(NodeDefinition), typeof(int), typeof(string)]);
        Assert.IsNotNull(iterationId, "LoopNodeExecutor.IterationId changed shape: re-verify package request 19");

        var value = (JsonContextValue)iterationId.Invoke(null,
            [new ExecutionInstance { InstanceId = Guid.CreateVersion7().ToString() }, new NodeDefinition { Id = "n-loop" }, 0, null])!;

        Assert.AreEqual(5, Guid.Parse(value.Value.GetString()!).Version,
            "the loop iteration id is no longer a UUIDv5: revisit package request 19 (AR-01 accepts UUIDv7 create ids)");
    }

    /// <summary>Verifies read workflow file behavior and protects the expected test contract.</summary>
    private static string ReadWorkflowFile(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Workflows", fileName);
        return File.ReadAllText(path);
    }

    public TestContext TestContext { get; set; } = null!;
}
