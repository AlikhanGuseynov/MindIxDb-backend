using System.Text.Json;
using MindixDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class AgentContractsTests
{
    [Fact]
    public void AgentJsonOptions_SerializesEnumsAsCamelCase()
    {
        var decision = new ControllerDecision
        {
            Decision = ControllerDecisionType.AskUser,
            Reason = "Need clarification"
        };

        var json = JsonSerializer.Serialize(decision, AgentJsonOptions.Default);

        Assert.Contains("\"decision\":\"askUser\"", json);
        Assert.Contains("\"reason\":\"Need clarification\"", json);
    }

    [Fact]
    public void AgentJsonOptions_RoundTripsPlan()
    {
        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "Fetch data",
                    Intent = "Get rows",
                    ExpectedOutput = "detail",
                    Status = PlanStepStatus.Pending,
                    DataVolume = DataVolumeHint.Large
                }
            }
        };

        var json = JsonSerializer.Serialize(plan, AgentJsonOptions.Default);
        var restored = JsonSerializer.Deserialize<Plan>(json, AgentJsonOptions.Default);

        Assert.NotNull(restored);
        Assert.Single(restored!.Steps);
        Assert.Equal("s1", restored.Steps[0].StepId);
        Assert.Equal(DataVolumeHint.Large, restored.Steps[0].DataVolume);
    }

    [Fact]
    public void AgentContractValidator_FlagsGoalIssues()
    {
        var goal = new Goal { Text = "Step 1: SELECT * FROM users." };

        var errors = AgentContractValidator.ValidateGoal(goal);

        Assert.Contains(errors, error => error.Contains("SELECT"));
        Assert.Contains(errors, error => error.Contains("steps", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AgentContractValidator_ValidatesDoneCriteriaCount()
    {
        var criteria = new DoneCriteria
        {
            Items = new List<string> { "One", "Two" }
        };

        var errors = AgentContractValidator.ValidateDoneCriteria(criteria);

        Assert.Contains(errors, error => error.Contains("3-6"));
    }

    [Fact]
    public void AgentContractValidator_WarnsOnLargeDetailOutput()
    {
        var plan = new Plan
        {
            Steps = new List<PlanStep>
            {
                new()
                {
                    StepId = "s1",
                    Type = "ExecuteSql",
                    Title = "Fetch data",
                    Intent = "Get rows",
                    ExpectedOutput = "detail",
                    Status = PlanStepStatus.Pending,
                    DataVolume = DataVolumeHint.Large
                }
            }
        };

        var errors = AgentContractValidator.ValidatePlan(plan);

        Assert.Contains(errors, error => error.StartsWith("Warning:", StringComparison.Ordinal));
    }
}
