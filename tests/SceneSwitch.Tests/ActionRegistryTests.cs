using SceneSwitch.Application;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

public sealed class ActionRegistryTests
{
    [Fact]
    public void ActionRegistry_RejectsDuplicateActionIds()
    {
        var registry = new ActionRegistry();
        registry.Register(new FakeSwitchAction("display", ActionPhase.PreConfirm, 10));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeSwitchAction("display", ActionPhase.PreConfirm, 20)));

        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new FakeSwitchAction("DISPLAY", ActionPhase.PostConfirm, 10)));
    }

    [Fact]
    public void ActionRegistry_OrdersByPhaseThenOrderThenId()
    {
        var registry = new ActionRegistry(
        [
            new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10),
            new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20),
            new FakeSwitchAction("display-b", ActionPhase.PreConfirm, 10),
            new FakeSwitchAction("display-a", ActionPhase.PreConfirm, 10),
        ]);

        var orderedIds = registry.GetAllOrdered().Select(a => a.Id).ToArray();
        Assert.Equal(["display-a", "display-b", "audio", "steam"], orderedIds);

        var preIds = registry.GetActions(ActionPhase.PreConfirm).Select(a => a.Id).ToArray();
        Assert.Equal(["display-a", "display-b", "audio"], preIds);

        var postIds = registry.GetActions(ActionPhase.PostConfirm).Select(a => a.Id).ToArray();
        Assert.Equal(["steam"], postIds);
    }
}
