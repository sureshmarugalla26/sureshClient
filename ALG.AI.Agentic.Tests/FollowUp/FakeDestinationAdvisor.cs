using MCPClient.API.Interfaces;
using MCPClient.API.Services.Advisor;

namespace ALG.AI.Agentic.Tests.FollowUp;

/// <summary>Destination advisor fake (spec 0009): records each context, returns set advice or runs a custom handler.</summary>
public sealed class FakeDestinationAdvisor : IDestinationAdvisor
{
    private int _calls;

    public const string Intro = "A solo escape, great idea! Where are you thinking?";

    /// <summary>Aruba, Cancun and Curacao, each with a reason.</summary>
    public static DestinationAdvice ThreePicks() => new(
        Intro,
        [
            new DestinationPick("Aruba", "Easy-going, sunny and safe to explore alone"),
            new DestinationPick("Cancun", "Lively beaches and lots to do on your own"),
            new DestinationPick("Curacao", "Calm, green and good for unwinding")
        ]);

    /// <summary>The advice returned when <see cref="Custom"/> is not set; <see cref="ThreePicks"/> by default.</summary>
    public DestinationAdvice? Fixed { get; set; } = ThreePicks();

    /// <summary>When set, answers instead of <see cref="Fixed"/> (to hold, observe the token or fail).</summary>
    public Func<DestinationContext, CancellationToken, Task<DestinationAdvice?>>? Custom { get; set; }

    public List<DestinationContext> Contexts { get; } = new();

    public int Calls => Volatile.Read(ref _calls);

    public DestinationContext LastContext
    {
        get
        {
            lock (Contexts)
            {
                return Contexts[^1];
            }
        }
    }

    public Task<DestinationAdvice?> AdviseAsync(DestinationContext context, CancellationToken cancellationToken = default)
    {
        lock (Contexts)
        {
            Contexts.Add(context);
        }

        Interlocked.Increment(ref _calls);

        return Custom is null ? Task.FromResult(Fixed) : Custom(context, cancellationToken);
    }
}
