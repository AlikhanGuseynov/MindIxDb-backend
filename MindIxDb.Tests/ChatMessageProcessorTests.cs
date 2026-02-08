using Xunit;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using MindIxDb.Application.Orchestration;

namespace MindIxDb.Tests;

public class ChatMessageProcessorTests
{
    [Fact]
    public void ParseAndValidatePlan_ValidPlan_WithSummarizeAtEnd_ShouldSucceed()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users LIMIT 10" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "Summarize", "args": { "use": ["s1", "s2"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.True(plan.IsValid, string.Join("; ", plan.ValidationErrors));
        Assert.Equal(3, plan.Steps.Count);
    }

    [Fact]
    public void ParseAndValidatePlan_MissingSummarizeAtEnd_ShouldFail()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users LIMIT 10" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("Last step MUST be 'Summarize'"));
    }

    [Fact]
    public void ParseAndValidatePlan_AnswerType_ShouldBeForbidden()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "Answer", "args": { "text": "Hello" } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("'Answer' is FORBIDDEN"));
    }

    [Fact]
    public void ParseAndValidatePlan_ExecuteSqlWithoutExplain_ShouldFail()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users LIMIT 10" } },
            { "id": "s2", "type": "Summarize", "args": { "use": ["s1"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("MUST be followed by 'Explain'"));
    }

    [Fact]
    public void ParseAndValidatePlan_SqlWithSemicolon_ShouldFail()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users; SELECT * FROM posts;" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "Summarize", "args": { "use": ["s1", "s2"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("ONLY ONE statement"));
    }

    [Fact]
    public void ParseAndValidatePlan_SqlWithComments_ShouldFail()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users -- comment\nLIMIT 10" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "Summarize", "args": { "use": ["s1", "s2"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("comments are not allowed"));
    }

    [Fact]
    public void ParseAndValidatePlan_SqlNotStartingWithSelect_ShouldFail()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "UPDATE users SET name = 'test'" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "Summarize", "args": { "use": ["s1", "s2"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.False(plan.IsValid);
        Assert.Contains(plan.ValidationErrors, e => e.Contains("must start with SELECT or WITH"));
    }

    [Fact]
    public void ParseAndValidatePlan_ExecuteSqlWithBuildChart_ShouldSucceed()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT date, value FROM metrics LIMIT 100" } },
            { "id": "s2", "type": "BuildChart", "args": { "sourceStepId": "s1", "chartType": "line" } },
            { "id": "s3", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s4", "type": "Summarize", "args": { "use": ["s1", "s2", "s3"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.True(plan.IsValid, string.Join("; ", plan.ValidationErrors));
    }

    [Fact]
    public void ParseAndValidatePlan_MultipleExecuteSqlWithExplains_ShouldSucceed()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM users LIMIT 10" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "ExecuteSql", "args": { "sql": "SELECT * FROM orders LIMIT 10" } },
            { "id": "s4", "type": "Explain", "args": { "sourceStepId": "s3" } },
            { "id": "s5", "type": "Summarize", "args": { "use": ["s1", "s2", "s3", "s4"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.True(plan.IsValid, string.Join("; ", plan.ValidationErrors));
    }

    [Fact]
    public void ParseAndValidatePlan_WithCTE_ShouldSucceed()
    {
        // Arrange
        var json = """
        {
          "version": "1.0",
          "steps": [
            { "id": "s1", "type": "ExecuteSql", "args": { "sql": "WITH cte AS (SELECT * FROM users) SELECT * FROM cte LIMIT 10" } },
            { "id": "s2", "type": "Explain", "args": { "sourceStepId": "s1" } },
            { "id": "s3", "type": "Summarize", "args": { "use": ["s1", "s2"] } }
          ]
        }
        """;

        // Act
        var plan = ChatMessageProcessor.ParseAndValidatePlan(json);

        // Assert
        Assert.True(plan.IsValid, string.Join("; ", plan.ValidationErrors));
    }

    // ═══════════════════════════════════════════════════
    // Tests for ApplyReplanOps (decision-loop replan logic)
    // ═══════════════════════════════════════════════════

    [Fact]
    public void ApplyReplanOps_SkipStep_ShouldMarkStepAsSkipped()
    {
        // Arrange
        var steps = new List<PlannedStep>
        {
            new() { Step = new Step("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s2", "Explain", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s3", "Summarize", JsonDocument.Parse("{}").RootElement) }
        };

        var replanOps = new List<ReplanOp>
        {
            new() { Op = "skipStep", TargetStepId = "s2" }
        };

        // Act
        ChatMessageProcessor.ApplyReplanOps(steps, replanOps, NullLogger.Instance);

        // Assert
        Assert.False(steps[0].Skipped);
        Assert.True(steps[1].Skipped);
        Assert.False(steps[2].Skipped);
    }

    [Fact]
    public void ApplyReplanOps_ReplaceStep_ShouldUpdateStepInPlace()
    {
        // Arrange
        var steps = new List<PlannedStep>
        {
            new() { Step = new Step("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s2", "Explain", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s3", "Summarize", JsonDocument.Parse("{}").RootElement) }
        };

        var newStepArgs = JsonDocument.Parse("""{"text": "New explain"}""").RootElement;
        var replanOps = new List<ReplanOp>
        {
            new()
            {
                Op = "replaceStep",
                TargetStepId = "s2",
                NewStep = new Step("s2", "Explain", newStepArgs)
            }
        };

        // Act
        ChatMessageProcessor.ApplyReplanOps(steps, replanOps, NullLogger.Instance);

        // Assert
        Assert.Equal(3, steps.Count);
        Assert.Equal("s2", steps[1].Step.Id);
        Assert.Equal("Explain", steps[1].Step.Type);
    }

    [Fact]
    public void ApplyReplanOps_AddStep_AtEnd_ShouldAppendStep()
    {
        // Arrange
        var steps = new List<PlannedStep>
        {
            new() { Step = new Step("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s2", "Summarize", JsonDocument.Parse("{}").RootElement) }
        };

        var newStepArgs = JsonDocument.Parse("""{"sourceStepId": "s1"}""").RootElement;
        var replanOps = new List<ReplanOp>
        {
            new()
            {
                Op = "addStep",
                NewStep = new Step("s1a", "Explain", newStepArgs)
            }
        };

        // Act
        ChatMessageProcessor.ApplyReplanOps(steps, replanOps, NullLogger.Instance);

        // Assert
        Assert.Equal(3, steps.Count);
        Assert.Equal("s1a", steps[2].Step.Id);
        Assert.Equal("Explain", steps[2].Step.Type);
    }

    [Fact]
    public void ApplyReplanOps_AddStep_AfterSpecificStep_ShouldInsertAtCorrectPosition()
    {
        // Arrange
        var steps = new List<PlannedStep>
        {
            new() { Step = new Step("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s2", "Summarize", JsonDocument.Parse("{}").RootElement) }
        };

        var newStepArgs = JsonDocument.Parse("""{"sourceStepId": "s1"}""").RootElement;
        var replanOps = new List<ReplanOp>
        {
            new()
            {
                Op = "addStep",
                InsertAfterStepId = "s1",
                NewStep = new Step("s1a", "Explain", newStepArgs)
            }
        };

        // Act
        ChatMessageProcessor.ApplyReplanOps(steps, replanOps, NullLogger.Instance);

        // Assert
        Assert.Equal(3, steps.Count);
        Assert.Equal("s1", steps[0].Step.Id);
        Assert.Equal("s1a", steps[1].Step.Id); // Inserted after s1
        Assert.Equal("s2", steps[2].Step.Id);
    }

    [Fact]
    public void ApplyReplanOps_MultipleOps_ShouldApplyInOrder()
    {
        // Arrange
        var steps = new List<PlannedStep>
        {
            new() { Step = new Step("s1", "ExecuteSql", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s2", "Explain", JsonDocument.Parse("{}").RootElement) },
            new() { Step = new Step("s3", "Summarize", JsonDocument.Parse("{}").RootElement) }
        };

        var newStepArgs = JsonDocument.Parse("""{"sourceStepId": "s1"}""").RootElement;
        var replanOps = new List<ReplanOp>
        {
            new() { Op = "skipStep", TargetStepId = "s2" },
            new()
            {
                Op = "addStep",
                InsertAfterStepId = "s1",
                NewStep = new Step("s1a", "BuildChart", newStepArgs)
            }
        };

        // Act
        ChatMessageProcessor.ApplyReplanOps(steps, replanOps, NullLogger.Instance);

        // Assert
        Assert.Equal(4, steps.Count);
        Assert.Equal("s1", steps[0].Step.Id);
        Assert.Equal("s1a", steps[1].Step.Id);
        Assert.Equal("s2", steps[2].Step.Id);
        Assert.True(steps[2].Skipped);
        Assert.Equal("s3", steps[3].Step.Id);
    }
}
