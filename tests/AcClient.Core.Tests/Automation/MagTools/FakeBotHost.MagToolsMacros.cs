using AcClient.Core.Automation.MagTools.Macros;
using AcClient.Core.World;
using AcClient.Core.World.Character;

namespace AcClient.Core.Tests.Automation;

public sealed partial class FakeBotHost
{
    public event Action<ConfirmationRequest>? MagConfirmationRequested;
    public void RaiseConfirmation(ConfirmationRequest r) => MagConfirmationRequested?.Invoke(r);
    public void MagAnswerConfirmation(ConfirmationRequest request, bool yes) => Sent.Add($"Confirm {request.Context} {(yes ? "yes" : "no")}");

    public Dictionary<uint, SkillTraining> Training { get; } = new();
    public SkillTraining MagSkillTraining(uint skill) => Training.GetValueOrDefault(skill, SkillTraining.Untrained);

    public List<WorldObject> OpenContainerObjects { get; } = new();
    public IReadOnlyList<WorldObject> MagOpenContainerObjects => OpenContainerObjects;
}
