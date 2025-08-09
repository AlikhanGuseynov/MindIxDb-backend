using MindixDb.Domain.Entities;

namespace MindixDb.Application.DTOs
{
    public record MessageStepDto(
        Guid Id,
        string StepId,
        string Type,
        string? ArgsJson,
        string? OutputJson,
        string Status,
        DateTime StartedAt,
        DateTime? FinishedAt,
        string? Error
    );

    public static class MessageStepExtensions
    {
        public static MessageStepDto ToDto(this MessageStep step)
        {
            return new MessageStepDto(
                step.Id,
                step.StepId,
                step.Type,
                step.ArgsJson,
                step.OutputJson,
                step.Status,
                step.StartedAt,
                step.FinishedAt,
                step.Error
            );
        }
    }
}