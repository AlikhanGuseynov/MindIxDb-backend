using MindIxDb.Application.Orchestration;

namespace MindIxDb.Tests.Evals;

public class SmalltalkPromptTests
{
    private static PromptBuilder CreateBuilder() => new(null!);

    [Fact]
    public void Agent_plan_prompt_routes_non_analytical_requests_to_one_answer_step()
    {
        var prompt = CreateBuilder().BuildAgentPlanPrompt(
            "Привет",
            "intro",
            "schema",
            "rules",
            null,
            null,
            null,
            null);

        Assert.Contains("First classify the request as analytical or non-analytical", prompt);
        Assert.Contains("return exactly one Answer step", prompt);
        Assert.Contains("Do not request an analyst brief", prompt);
    }

    [Fact]
    public void Final_answer_prompt_disables_analyst_brief_for_non_analytical_requests()
    {
        var prompt = CreateBuilder().BuildFinalAnswerPrompt(
            "Привет",
            Array.Empty<AgentStepObservation>(),
            new AgentInvestigationState(),
            FinalAnswerPresentationContext.None);

        Assert.Contains("For a non-analytical request, answer directly", prompt);
        Assert.Contains("Do not use analyst-brief labels", prompt);
        Assert.Contains("Ignore the analyst brief rules below in this mode", prompt);
    }
}
