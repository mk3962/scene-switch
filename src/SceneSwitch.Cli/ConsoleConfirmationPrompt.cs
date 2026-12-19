using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Cli;

/// <summary>Console confirmation prompt for real CLI transitions (pending full UX in Slice 4.4).</summary>
public sealed class ConsoleConfirmationPrompt : IConfirmationPrompt
{
    public async Task<ConfirmDecision> WaitForDecisionAsync(
        string targetSceneName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        Console.WriteLine();
        Console.WriteLine($"PendingConfirm: target scene '{targetSceneName}' will commit in {timeout.TotalSeconds:0}s.");
        Console.WriteLine("Press Enter or Y to confirm, N or Esc to cancel; otherwise it rolls back on timeout.");

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (Console.KeyAvailable)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key is ConsoleKey.Enter or ConsoleKey.Y)
                {
                    return ConfirmDecision.Confirmed;
                }

                if (key.Key is ConsoleKey.N or ConsoleKey.Escape)
                {
                    return ConfirmDecision.Cancelled;
                }
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        return ConfirmDecision.TimedOut;
    }
}
