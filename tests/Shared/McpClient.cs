using System.Text.Json.Nodes;

namespace Thermi.Tests.Shared;

/// <summary>An MCP client of <c>thermi-cli mcp</c> on its standard streams, a JSON-RPC message a line, as an agent's tool is.</summary>
internal static class McpClient
{
    /// <summary>Says who the client is, as a client does before its first call, and waits for the server's answer.</summary>
    public static async Task HelloAsync(SessionProcess mcp, CancellationToken cancel)
    {
        var hello = new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "thermi-tests", ["version"] = "1" },
        };
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = hello }).ConfigureAwait(false);
        await AnswerAsync(mcp, 1, cancel).ConfigureAwait(false);
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }).ConfigureAwait(false);
    }

    /// <summary>The result of tool <paramref name="name"/> called with <paramref name="arguments"/>, as request <paramref name="id"/>.</summary>
    public static async Task<JsonNode> CallAsync(SessionProcess mcp, int id, string name, JsonObject arguments, CancellationToken cancel)
    {
        var call = new JsonObject { ["name"] = name, ["arguments"] = arguments };
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call", ["params"] = call }).ConfigureAwait(false);
        return await AnswerAsync(mcp, id, cancel).ConfigureAwait(false);
    }

    private static async Task SendAsync(SessionProcess mcp, JsonObject message)
    {
        await mcp.Input.WriteLineAsync(message.ToJsonString()).ConfigureAwait(false);
        await mcp.Input.FlushAsync().ConfigureAwait(false);
    }

    // The result of request id, past whatever the server notifies before it.
    private static async Task<JsonNode> AnswerAsync(SessionProcess mcp, int id, CancellationToken cancel)
    {
        while (await mcp.Out.ReadLineAsync(cancel).ConfigureAwait(false) is { } line)
        {
            if (JsonNode.Parse(line) is { } message && (int?)message["id"] == id)
            {
                return message["result"] ?? throw new InvalidOperationException($"The MCP server refused request {id}: {line}");
            }
        }

        throw new InvalidOperationException($"The MCP server ended before it answered request {id}.");
    }
}
