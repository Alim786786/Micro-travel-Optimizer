using System.Text.Json;
using System.Text.Json.Nodes;
using Commute.Core.Contracts;

namespace Commute.Tests.Planning;

/// <summary>The frontend tests its copy of the contract against the same files, in contracts/fixtures.</summary>
public sealed class ContractTests
{
    [Theory]
    [InlineData("plan-request.json", typeof(PlanRequest))]
    [InlineData("plan-request-nulls.json", typeof(PlanRequest))]
    [InlineData("plan-response.json", typeof(PlanWithAlternatives))]
    [InlineData("plan-response-minimal.json", typeof(PlanWithAlternatives))]
    public void Fixtures_survive_a_round_trip(string fileName, Type type)
    {
        var original = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "contracts", fileName));

        var written = JsonSerializer.Serialize(
            JsonSerializer.Deserialize(original, type, ContractJson.Options), type, ContractJson.Options);

        // A null and a missing field mean the same, and nulls are never written
        var expected = WithoutNulls(JsonNode.Parse(original));
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(written)), $"Expected {expected}\nbut got {written}");
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{ "constraints": null }""")]
    [InlineData("""{ "constraints": {} }""")]
    [InlineData("""{ "constraints": { "stops": null } }""")]
    [InlineData("""{ "constraints": { "stops": [{}] } }""")]
    [InlineData("""{ "constraints": { "stops": [{ "name": null }] } }""")]
    [InlineData("""{ "constraints": { "stops": [{ "name": "A", "by": "bicycle" }] } }""")]
    [InlineData("""{ "constraints": { "stops": [{ "name": "A", "by": 1 }] } }""")]
    public void Requests_that_break_the_contract_are_rejected(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PlanRequest>(json, ContractJson.Options));

    private static JsonNode? WithoutNulls(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject item:
                foreach (var name in item.Where(p => p.Value is null).Select(p => p.Key).ToList())
                {
                    item.Remove(name);
                }

                item.ToList().ForEach(p => WithoutNulls(p.Value));
                break;
            case JsonArray items:
                items.ToList().ForEach(item => WithoutNulls(item));
                break;
        }

        return node;
    }
}
