using System.Text.Json.Nodes;
using UnityCSharpFastLSP.Server.Mcp;
using UnityCSharpFastLSP.Workspace;
using Xunit;

namespace UnityCSharpFastLSP.Tests.Mcp;

/// <summary>--mcp-tool-mode grouped: 3 ツールで全メソッドに到達できることを確認する。</summary>
public class McpGroupedTests
{
    [Fact]
    public async Task ToolsList_ExposesThreeGroupsCoveringAllFortyMethods()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonObject result = McpTestSession.ResultOf(await mcp.RequestAsync("tools/list"));
        JsonArray tools = result["tools"]!.AsArray();
        var byName = tools.ToDictionary(t => t!["name"]!.GetValue<string>());

        Assert.Equal(3, tools.Count);
        Assert.True(byName.ContainsKey(McpToolTable.GroupReadName));
        Assert.True(byName.ContainsKey(McpToolTable.GroupEditName));
        Assert.True(byName.ContainsKey(McpToolTable.GroupCommandName));

        var methods = tools
            .SelectMany(t => t!["inputSchema"]!["properties"]!["method"]!["enum"]!.AsArray()
                .Select(v => v!.GetValue<string>()))
            .ToList();
        Assert.Equal(McpToolTable.All.Count, methods.Count);
        Assert.Equal(
            McpToolTable.All.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
            methods.OrderBy(n => n, StringComparer.Ordinal).ToArray());

        Assert.True(byName[McpToolTable.GroupReadName]!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.Null(byName[McpToolTable.GroupEditName]!["annotations"]);
        Assert.Null(byName[McpToolTable.GroupCommandName]!["annotations"]);
    }

    [Fact]
    public async Task Initialize_UsesShortGroupedInstructions()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonObject result = McpTestSession.ResultOf(await mcp.RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "0" },
        }));

        string instructions = result["instructions"]!.GetValue<string>();
        Assert.Contains("lsp_read", instructions);
        Assert.Contains("lsp_command", instructions);
        Assert.DoesNotContain("unity_guid_references", instructions);
    }

    [Fact]
    public async Task GroupedRead_DispatchesToUnderlyingTool()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        string enemyUri = WorkspaceManager.PathToFileUri(ws.FullPath("Assets/Scripts/Enemy.cs"));
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonObject result = McpTestSession.ResultOf(await mcp.CallToolAsync(McpToolTable.GroupReadName, new JsonObject
        {
            ["method"] = "textDocument_definition",
            ["params"] = new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = enemyUri },
                ["position"] = new JsonObject { ["line"] = 4, ["character"] = 27 },
            },
        }));

        Assert.False(result["isError"]?.GetValue<bool>() ?? false);
        JsonNode? definitions = McpTestSession.TextOf(result);
        Assert.NotNull(definitions);
        Assert.Contains("Player.cs", definitions!.ToJsonString());
    }

    [Fact]
    public async Task GroupedEdit_DispatchesToRenameAndKeepsStandaloneHint()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        string playerUri = WorkspaceManager.PathToFileUri(ws.FullPath("Assets/Scripts/Player.cs"));
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonObject result = McpTestSession.ResultOf(await mcp.CallToolAsync(McpToolTable.GroupEditName, new JsonObject
        {
            ["method"] = "textDocument_rename",
            ["params"] = new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = playerUri },
                ["position"] = new JsonObject { ["line"] = 2, ["character"] = 17 },
                ["newName"] = "Fighter",
            },
        }));

        Assert.True(result["isError"]!.GetValue<bool>());
        JsonNode error = McpTestSession.TextOf(result)!;
        Assert.Equal(-32601, error["code"]!.GetValue<int>());
        Assert.Contains("--proxy", error["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task GroupedCommand_DispatchesWithOptionalParams()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonObject result = McpTestSession.ResultOf(await mcp.CallToolAsync(McpToolTable.GroupCommandName, new JsonObject
        {
            ["method"] = "lsp_reset",
        }));

        Assert.False(result["isError"]?.GetValue<bool>() ?? false);
        Assert.Equal("null", result["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task GroupedCall_RejectsMethodFromAnotherGroup()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonNode response = await mcp.CallToolAsync(McpToolTable.GroupReadName, new JsonObject
        {
            ["method"] = "textDocument_rename",
            ["params"] = new JsonObject(),
        });

        Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
        Assert.Contains("lsp_read", response["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task GroupedCall_MissingMethod_ReturnsInvalidParams()
    {
        using var ws = TempUnityWorkspace.CreateSample();
        await using var mcp = McpTestSession.Grouped(ws.Root);

        JsonNode response = await mcp.CallToolAsync(McpToolTable.GroupReadName, new JsonObject());

        Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
        Assert.Contains("method", response["error"]!["message"]!.GetValue<string>());
    }
}
