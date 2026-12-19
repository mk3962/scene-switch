using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Cli;

/// <summary>Formats a <see cref="TransitionReport"/> into readable console output.</summary>
public static class CliReportFormatter
{
    public static void PrintReport(TransitionReport report, bool dryRun, string modeLabel = "MOCK MODE - Slice 4.1")
    {
        Console.WriteLine($"[{modeLabel}] Transition {report.TransitionId}");
        Console.WriteLine($"Scene   : {report.SceneId}");
        Console.WriteLine($"Mode    : {(dryRun ? "dry-run" : "apply")}");
        Console.WriteLine($"Outcome : {report.Outcome}");
        Console.WriteLine();
        Console.WriteLine("Steps:");
        Console.WriteLine($"  {"Phase",-12} {"Order",5}  {"Action",-10} {"Decision",-28} Message");
        Console.WriteLine($"  {new string('-', 12)} {new string('-', 5)}  {new string('-', 10)} {new string('-', 28)} {new string('-', 24)}");

        foreach (var step in report.Steps)
        {
            var orderText = step.Order == int.MaxValue ? "-" : step.Order.ToString();
            Console.WriteLine($"  {step.Phase,-12} {orderText,5}  {step.ActionId,-10} {step.Decision,-28} {step.Message}");
        }

        if (report.Warnings.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Warnings:");
            foreach (var warning in report.Warnings)
            {
                Console.WriteLine($"  - {warning}");
            }
        }

        if (report.Errors.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Errors:");
            foreach (var error in report.Errors)
            {
                Console.WriteLine($"  - {error}");
            }
        }
    }

    public static int ToExitCode(TransitionOutcome outcome) => outcome switch
    {
        TransitionOutcome.NoOpAlreadySatisfied => 0,
        TransitionOutcome.DryRunPlanned => 0,
        TransitionOutcome.Committed => 0,
        TransitionOutcome.CommittedWithWarnings => 0,
        _ => 1,
    };
}
