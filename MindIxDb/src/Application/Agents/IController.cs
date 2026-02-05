using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public interface IController
{
    ControllerDecision Decide(ControllerInput input);
}
