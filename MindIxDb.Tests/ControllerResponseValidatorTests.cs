using MindixDb.Application.Agents;
using MindixDb.Domain.Agents;
using Xunit;

public class ControllerResponseValidatorTests
{
    [Fact]
    public void Validate_AcceptsValidReplanResponse()
    {
        var validator = new ControllerResponseValidator();
        var json = """
        {
          "decision": "REPLAN",
          "reason": "Need more detail",
          "replanOps": [
            {
              "type": "addStep",
              "triggerStepId": "s1",
              "reason": "drill down",
              "payload": {
                "afterStepId": "s1",
                "step": {
                  "stepId": "s2",
                  "type": "ExecuteSql",
                  "title": "Drill",
                  "intent": "Drill",
                  "expectedOutput": "table",
                  "status": "pending"
                }
              }
            }
          ]
        }
        """;

        var result = validator.Validate(json);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Decision);
        Assert.Equal(ControllerDecisionType.Replan, result.Decision!.Decision);
        Assert.NotNull(result.Decision.ReplanOps);
        Assert.Single(result.Decision.ReplanOps!);
    }

    [Fact]
    public void Validate_RejectsForbiddenTokens()
    {
        var validator = new ControllerResponseValidator();
        var json = """
        {
          "decision": "CONTINUE",
          "reason": "Need SQL detail"
        }
        """;

        var result = validator.Validate(json);

        Assert.False(result.IsValid);
        Assert.Null(result.Decision);
    }
}
