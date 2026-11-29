using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Completion;

namespace SecureLearn.Web.Background;

/// <summary>
/// Runs the automatic completion check once a day (and once shortly after start-up). It covers offerings whose last grade
/// publish happened BEFORE the semester ended: nothing triggers the check on the end date itself, so this job does. A
/// "publish all" runs the same check for its own offering at once.
/// <para><b>Safety.</b> One scope per offering (a fresh database session each time, so one failure cannot poison the next),
/// every failure is caught and logged (the loop never dies), shutdown (cancellation) ends it quietly, and it acts on no request
/// data. "Today" comes from <see cref="IClock"/>, never from the machine clock. The timing is a hosting detail: the rules
/// live in <see cref="CompletionService"/>.</para>
/// <para>Switch off with <c>Completion:RunDaily=false</c> (the integration-test host does, so tests never race a background run).</para>
/// </summary>
public sealed class CompletionBackgroundService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IClock clock,
    ILogger<CompletionBackgroundService> logger) : BackgroundService
{
    /// <summary>The daily run happens at this UTC time (a quiet hour).</summary>
    public static readonly TimeSpan DailyRunTime = TimeSpan.FromHours(2);

    private static readonly TimeSpan DefaultStartupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Completion:RunDaily", true))
        {
            logger.LogInformation("The daily completion job is switched off (Completion:RunDaily=false).");
            return;
        }

        try
        {
            // Let start-up (migrations, seeding) finish first.
            var startupDelay = TimeSpan.FromSeconds(Math.Max(0, configuration.GetValue("Completion:StartupDelaySeconds", DefaultStartupDelay.TotalSeconds)));
            await Task.Delay(startupDelay, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);
                await Task.Delay(DelayUntilNextRun(clock.UtcNow), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping: normal end.
        }
    }

    /// <summary>One run over every candidate offering. Never throws (except it stops quietly on cancellation).</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var checkedCount = 0;
        var completedCount = 0;
        try
        {
            IReadOnlyList<Guid> offeringIds;
            await using (var listScope = scopes.CreateAsyncScope())
            {
                offeringIds = await listScope.ServiceProvider.GetRequiredService<CompletionService>()
                    .ListOfferingsToEvaluateAsync(cancellationToken);
            }

            foreach (var offeringId in offeringIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    completedCount += await scope.ServiceProvider.GetRequiredService<CompletionService>()
                        .EvaluateOfferingAsync(offeringId, cancellationToken);
                    checkedCount++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The completion check of offering {OfferingId} failed; the next offering is still checked.", offeringId);
                }
            }

            logger.LogInformation(
                "Completion run finished: {Checked} of {Candidates} offering(s) checked, {Completed} enrolment(s) completed.",
                checkedCount, offeringIds.Count, completedCount);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // For example the database is down or not migrated yet: log and try again at the next run.
            logger.LogError(ex, "The daily completion run failed; it will try again at the next run.");
        }
    }

    /// <summary>Time from <paramref name="now"/> to the next <see cref="DailyRunTime"/> (UTC): always more than 0, at most 24 hours.</summary>
    public static TimeSpan DelayUntilNextRun(DateTimeOffset now)
    {
        var next = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero) + DailyRunTime;
        if (next <= now)
        {
            next = next.AddDays(1);
        }

        return next - now;
    }
}
