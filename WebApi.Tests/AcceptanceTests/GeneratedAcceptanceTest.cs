using System.Text.Json;

namespace WebApi.Tests.AcceptanceTests;

internal abstract class GeneratedAcceptanceTest : AcceptanceTest
{
    protected async Task RunScenarioAsync(string scenarioId, string variantId, string stepsJson)
    {
        using var document = JsonDocument.Parse(stepsJson);
        foreach (var phase in new[] { "given", "when", "then" })
        {
            if (!document.RootElement.TryGetProperty(phase, out var steps) ||
                steps.ValueKind != JsonValueKind.Array)
                Assert.Fail($"{scenarioId}/{variantId}: phase '{phase}' must be an array.");

            foreach (var step in steps.EnumerateArray())
                await RunStepAsync(scenarioId, variantId, phase, step);
        }
    }

    private static Task RunStepAsync(string scenarioId, string variantId, string phase, JsonElement step)
    {
        if (step.ValueKind != JsonValueKind.Object ||
            !step.TryGetProperty("step", out var key) ||
            !step.TryGetProperty("args", out var args) ||
            key.ValueKind != JsonValueKind.String ||
            args.ValueKind != JsonValueKind.Object)
            Assert.Fail($"{scenarioId}/{variantId}/{phase}: malformed step.");

        var stepKey = key.GetString();
        if (stepKey is not ("specification.preconditions" or "specification.action" or "specification.expectation"))
            Assert.Fail($"{scenarioId}/{variantId}/{phase}: unknown step '{stepKey}'.");

        if (!args.EnumerateObject().Select(property => property.Name).SequenceEqual(new[] { "text" }) ||
            args.GetProperty("text").ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(args.GetProperty("text").GetString()))
            Assert.Fail($"{scenarioId}/{variantId}/{phase}/{stepKey}: expected exactly one non-empty 'text' argument.");

        // The current catalog contains specification placeholders rather than executable
        // Given/When/Then steps. Refuse to claim an unverified acceptance result.
        Assert.Fail($"{scenarioId}/{variantId}/{phase}/{stepKey}: specification placeholder is not executable.");
        return Task.CompletedTask;
    }
}
