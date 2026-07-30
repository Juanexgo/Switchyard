using System.Text.Json;
using Xunit;

namespace Switchyard.Api.Tests;

public sealed class AiTargetingTests
{
    [Fact]
    public void Structured_targeting_proposal_accepts_supported_typed_rules()
    {
        var proposal = JsonSerializer.Serialize(new
        {
            summary = "Enable the checkout for Pro customers in Mexico.",
            rules = new[]
            {
                new
                {
                    priority = 10,
                    name = "Mexico Pro customers",
                    match = "all",
                    conditions = new object[]
                    {
                        new { attribute = "country", @operator = "equals", value = "MX" },
                        new { attribute = "plan", @operator = "equals", value = "pro" }
                    },
                    value = true,
                    variant = "enabled",
                    percentage = (decimal?)20
                }
            }
        });

        Assert.True(AiTargetingEndpoints.TryValidateSuggestion(
            FlagType.Boolean, proposal, out var suggestion, out var error), error);
        Assert.NotNull(suggestion);
        Assert.Single(suggestion.Rules);
    }

    [Theory]
    [InlineData("password", "equals")]
    [InlineData("country", "runShell")]
    public void Structured_targeting_proposal_rejects_unsupported_contracts(string attribute, string @operator)
    {
        var proposal = JsonSerializer.Serialize(new
        {
            summary = "Unsafe proposal",
            rules = new[]
            {
                new
                {
                    priority = 10,
                    name = "Unsafe",
                    match = "all",
                    conditions = new[] { new { attribute, @operator, value = "secret" } },
                    value = true,
                    variant = "enabled",
                    percentage = (decimal?)null
                }
            }
        });

        Assert.False(AiTargetingEndpoints.TryValidateSuggestion(
            FlagType.Boolean, proposal, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Structured_targeting_proposal_enforces_flag_value_type()
    {
        const string proposal = """
        {
          "summary": "Wrong type",
          "rules": [{
            "priority": 10,
            "name": "Wrong type",
            "match": "all",
            "conditions": [{ "attribute": "country", "operator": "equals", "value": "MX" }],
            "value": "true",
            "variant": "enabled",
            "percentage": null
          }]
        }
        """;

        Assert.False(AiTargetingEndpoints.TryValidateSuggestion(
            FlagType.Boolean, proposal, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Provider_output_reader_supports_native_ollama_structured_content()
    {
        const string payload = """
        {
          "model": "qwen3:4b",
          "message": {
            "role": "assistant",
            "content": "{\"summary\":\"Local proposal\",\"rules\":[]}"
          }
        }
        """;

        Assert.True(AiTargetingEndpoints.TryReadProviderOutput("ollama", payload, out var output));
        Assert.Contains("\"summary\":\"Local proposal\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Provider_output_reader_rejects_missing_ollama_content()
    {
        Assert.False(AiTargetingEndpoints.TryReadProviderOutput(
            "ollama", """{"model":"qwen3:4b","message":{"role":"assistant"}}""", out _));
    }
}
