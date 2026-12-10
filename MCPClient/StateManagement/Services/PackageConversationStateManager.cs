
using System.Text.RegularExpressions;
using MCPClient.API.Services;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Intent.Models;
using MCPClient.API.Intent.Root;
using MCPClient.API.Interfaces;
using MCPClient.API.Services.Advisor;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Origin;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Extractors;
using ALG.AI.Agentic.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MCPClient.API.StateManagement.Services;

public class PackageConversationStateManager : IPackageConversationStateManager
{
    private readonly IConversationStateMemory _memory;
    private readonly IPackageParamExtractService _parameterExtractor;

    // private readonly IIntentService _intentService;

    private readonly IConversationStateEvaluator _stateEvaluator;
    private readonly ITurnTimings _turnTimings;
    private readonly TimeProvider _timeProvider;
    private readonly ITripPartyReader _partyReader;
    private readonly TripPartySettings _partySettings;
    private readonly IDestinationAdvisor _destinationAdvisor;
    private readonly bool _adviseDestinations;
    private readonly OriginCatalog? _originCatalog;
    private readonly ILogger _logger;

    public PackageConversationStateManager(
        IConversationStateMemory memory,
        IPackageParamExtractService parameterExtractor,
         IIntentService intentService,
        IConversationStateEvaluator stateEvaluator,
        ITurnTimings turnTimings,
        TimeProvider? timeProvider = null,
        ITripPartyReader? partyReader = null,
        IOptions<TripPartySettings>? partyOptions = null,
        IDestinationAdvisor? destinationAdvisor = null,
        IOptions<DestinationAdvisorSettings>? destinationOptions = null,
        OriginCatalog? originCatalog = null,
        ILogger<PackageConversationStateManager>? logger = null)
    {
        // Spec 0014: no catalogue means an origin in a trip request is not read; the session origin stands.
        _originCatalog = originCatalog;
        _logger = logger ?? NullLogger<PackageConversationStateManager>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        // Spec 0009: no advisor options, no advisor - the destination question is call C's, as before.
        _destinationAdvisor = destinationAdvisor ?? NullDestinationAdvisor.Instance;
        _adviseDestinations = destinationOptions?.Value.Enabled == true;
        _partyReader = partyReader ?? NullTripPartyReader.Instance;
        _partySettings = partyOptions?.Value ?? new TripPartySettings { Ask = false };
        _memory = memory;
        _parameterExtractor = parameterExtractor;
        //  _intentService = intentService;
        _stateEvaluator = stateEvaluator;
        _turnTimings = turnTimings;
    }

    public Task<PackageConversationState> BuildStateAsync(
    string sessionId,
    string userPrompt,
    string origin,
    CancellationToken cancellationToken = default)
    {
        return BuildStateAsync(
            sessionId,
            userPrompt,
            origin,
            ExtractCurrentAsync(userPrompt, cancellationToken),
            PackageFollowUpPolicy.Always,
            cancellationToken: cancellationToken);
    }

    public async Task<PackageExtractionResult> ExtractCurrentAsync(
        string userPrompt,
        CancellationToken cancellationToken = default)
    {
        using (_turnTimings.Measure(TurnSteps.PackageExtract))
        {
            return await _parameterExtractor.ExtractCurrentParametersAsync(
                userPrompt,
                cancellationToken);
        }
    }

    public async Task<PackageConversationState> BuildStateAsync(
    string sessionId,
    string userPrompt,
    string origin,
    Task<PackageExtractionResult> currentExtraction,
    PackageFollowUpPolicy followUpPolicy,
    bool readParty = true,
    bool adviseDestination = true,
    bool readHolidays = true,
    CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentExtraction);

        var conversationState =
            _memory.Get(sessionId)
            ?? new ConversationState
            {
                SessionId = sessionId
            };

        var packageState =
            conversationState.PackageState
            ?? new PackageConversationState
            {
                SessionId = sessionId
            };

        // Spec 0007: this turn's question is this turn's read only.
        packageState.PartyQuestion = null;

        // Started now so it runs while extraction does (or adopted, when it was started with intent
        // detection); whatever happens below, it is released.
        var partyPlan = AdoptPrestarted(sessionId, userPrompt, readParty)
            ?? PlanPartyRead(userPrompt, readParty, conversationState, packageState, cancellationToken);

        try
        {
            return await BuildCoreAsync(
                sessionId, userPrompt, origin, currentExtraction, followUpPolicy, partyPlan, adviseDestination, readHolidays, conversationState, packageState, cancellationToken);
        }
        finally
        {
            partyPlan.Run?.Release();
        }
    }

    private async Task<PackageConversationState> BuildCoreAsync(
        string sessionId,
        string userPrompt,
        string origin,
        Task<PackageExtractionResult> currentExtraction,
        PackageFollowUpPolicy followUpPolicy,
        PartyPlan partyPlan,
        bool adviseDestination,
        bool readHolidays,
        ConversationState conversationState,
        PackageConversationState packageState,
        CancellationToken cancellationToken)
    {
        // Spec 0014: the trip's origin is set after the merge (ApplyOrigin), every turn - never frozen
        // at its first value.
        var previousContext = packageState.PackageParameters ?? new PackageExtractionResult();

        var currentContext = await currentExtraction;

        // Spec 0009 section 4.3 step 1: a chip around the destination advice is answered exactly. Nothing
        // the model read from the chip's words ("Nightlife", "Beach & relax") reaches the merge.
        var choice = DestinationChoices.Recognise(userPrompt, conversationState.FollowupOptions);

        if (choice.Kind != DestinationChoices.Kind.None)
        {
            currentContext = new PackageExtractionResult();
        }

        // The style is this turn's before the advisor starts; only its theme token waits for step A.
        if (choice.Kind == DestinationChoices.Kind.Style)
        {
            packageState.DestinationStyle = string.Equals(choice.Name, DestinationChoices.NotSureYet, StringComparison.OrdinalIgnoreCase)
                ? null
                : choice.Name;
        }

        // Spec 0015: only list themes, amenities and activities go on; the rest is dropped (the merge
        // then keeps the previous value). Only counts are logged, never the guest's words.
        currentContext.HotelThemes = ListValue(sessionId, nameof(currentContext.HotelThemes), currentContext.HotelThemes, PackageFilterValues.Field.Themes);
        currentContext.Amenities = ListValue(sessionId, nameof(currentContext.Amenities), currentContext.Amenities, PackageFilterValues.Field.Amenities);
        currentContext.Activities = ListValue(sessionId, nameof(currentContext.Activities), currentContext.Activities, PackageFilterValues.Field.Activities);

        // The dates the guest typed, read deterministically ("12-12-25", "October 1, 2026", "last
        // December"), so one the model missed or misread is still the one checked below. A date that
        // reads two ways (03/04/2026) or is no date is asked about, never guessed.
        var unclearDates = PackagePromptDates.Apply(
            PackagePromptDates.Read(userPrompt, Today()), currentContext, Today(), out var clarification);

        // A sold destination typed with a typo the model kept ("Cancn", "Punta Kana") is that destination,
        // spelled as we list it, so it is neither refused below nor searched misspelled.
        if (SupportedDestinations.Correct(currentContext.DestinationName) is { } corrected)
        {
            currentContext.DestinationName = corrected;
        }

        // Only the listed destinations are sold: another place ("Goa") is not searched, and does not
        // replace the trip's destination; the guest is offered the trending destinations instead.
        packageState.UnsupportedDestination = SupportedDestinations.IsUnsupported(currentContext.DestinationName, currentContext.DestinationCode);

        if (packageState.UnsupportedDestination)
        {
            currentContext.DestinationName = null;
            currentContext.DestinationCode = null;

            _logger.LogInformation("Unsupported destination requested. SessionId={SessionId}", LogSafe.Clean(sessionId));
        }

        // Spec 0015: a holiday named in the trip request is the departure date (a second one the return).
        var holiday = readHolidays ? HolidayDates.Find(userPrompt, Today()) : null;

        if (holiday is not null)
        {
            currentContext.DepartureDate = holiday.Departure.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            currentContext.ReturnDate = holiday.Return?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            currentContext.Month = null;

            _logger.LogInformation(
                "Holiday date applied. SessionId={SessionId}, Holiday={Holiday}, WithReturn={WithReturn}",
                LogSafe.Clean(sessionId),
                LogSafe.Clean(holiday.Name),
                holiday.Return is not null);
        }

        // Before the merge, so a date already past never replaces a good one.
        var pastDates = PackageTripDates.RollPastDates(currentContext, userPrompt, Today(), out var pastDate, out var pastReturnDate);

        // The same for a month said with a year that is over ("December 2025"): asked for, not
        // quietly searched as next December.
        var pastMonth = (DateOnly?)null;
        pastDates = pastDates || PackageTripDates.DropPastMonth(currentContext, userPrompt, Today(), out pastMonth);
        pastDates |= unclearDates;

        // Beyond the booking window ("December 2027"): asked for, not searched as this December.
        if (!pastDates && PackageTripDates.DropBeyondWindow(currentContext, userPrompt, Today(), out var beyondWindow))
        {
            pastDates = true;
            clarification = beyondWindow;
        }

        // Supplementary: a past year or relative period the checks above do not read ("in 2025",
        // "last year", "last week", "yesterday", "last month"). Asked for, never searched.
        if (!pastDates && PackagePastPeriods.DropPastPeriod(currentContext, userPrompt, Today(), out var pastPeriod))
        {
            pastDates = true;
            clarification = PackageTripDates.PastPeriodQuestion(pastPeriod!);
        }

        var latest =
                    _parameterExtractor.MergeContext(
                        previousContext,
                        currentContext);

        // Spec 0015: a holiday without a return replaces the whole "when"; the previous trip's return
        // date and month must not come back through the merge (Reconcile sets the return from the nights).
        if (holiday is not null)
        {
            if (holiday.Return is null)
            {
                latest.ReturnDate = null;
            }

            latest.Month = null;
        }

        ReplaceWholePreference(userPrompt, currentContext, latest);

        // A new destination by name only: the previous destination's code no longer applies, and
        // searching with it would search the old place.
        if (!string.IsNullOrWhiteSpace(currentContext.DestinationName)
            && string.IsNullOrWhiteSpace(currentContext.DestinationCode)
            && !string.Equals(currentContext.DestinationName.Trim(), previousContext.DestinationName?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            latest.DestinationCode = null;
        }

        // A passed date was meant to replace the earlier "when": the old dates and month must not
        // linger as if still chosen. The stay length said with it is kept.
        if (pastDates)
        {
            latest.DepartureDate = latest.ReturnDate = latest.Month = null;
        }

        packageState.PastTravelDate = pastDate;
        packageState.PastTravelReturnDate = pastReturnDate;
        packageState.PastTravelMonth = pastMonth;
        packageState.TravelDateClarification = clarification;

        // A tapped chip answers its question exactly (and replaces, never appends).
        PackageChipAnswer.Apply(userPrompt, conversationState.FollowupOptions, latest);

        // Spec 0009: a recommended destination tapped is that sold destination (not KindOf: the advice
        // list is mixed), set before the merge so the counts see it.
        if (choice.Kind == DestinationChoices.Kind.Pick)
        {
            latest.DestinationName = choice.Name;
            latest.DestinationCode = null; // the old destination's code would search the old place
        }

        // A hotel named for the old destination isn't at the new one; searching both finds nothing.
        if (!string.IsNullOrWhiteSpace(previousContext.DestinationName)
            && string.IsNullOrWhiteSpace(currentContext.HotelName)
            && !string.Equals(latest.DestinationName?.Trim(), previousContext.DestinationName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            latest.HotelName = null;
        }

        packageState.NeedsTravelDates =
            PackageTripDates.Reconcile(latest, currentContext) | pastDates;

        Merge(packageState, latest);

        ApplyOrigin(sessionId, origin, currentContext, packageState, latest);

        packageState.PackageParameters = latest;

        // Spec 0009 section 4.6: the style was only for choosing a destination.
        if (!string.IsNullOrWhiteSpace(packageState.Destination) || !string.IsNullOrWhiteSpace(packageState.DestinationCode))
        {
            packageState.DestinationStyle = null;
        }

        // The counts as they stand decide what asks the next question: the advisor, call C or a fixed
        // question. Step A cannot change MissingArguments (it touches only the party, the occasion and
        // the hotel themes), so the decision is final; the counts are taken again after step A.
        UpdateCounts(packageState);

        // An unsupported destination is answered with the trending list, so the advisor is not asked.
        var path = FollowUpPathFor(choice, adviseDestination && !packageState.UnsupportedDestination, packageState);

        // Spec 0009 section 4.3: the advisor starts now, in parallel with the party read (it does not
        // wait for step A), with the stored party only.
        Task<DestinationAdvice?>? advice = null;
        IDisposable? adviceTiming = null;

        if (path == FollowUpPath.Advisor)
        {
            adviceTiming = _turnTimings.Measure(TurnSteps.DestinationAdvise);
            advice = StartAdvice(
                new DestinationContext(
                    sessionId,
                    userPrompt,
                    packageState.OriginCode,
                    FirstOf(packageState.DepartureDate, packageState.Month),
                    packageState.Nights,
                    PackageParty.Describe(packageState.Party, packageState.Occasion),
                    packageState.DestinationStyle,
                    // Spec 0009 rev 12: "Not sure yet" tapped this turn.
                    Undecided: choice.Kind == DestinationChoices.Kind.Style
                        && string.Equals(choice.Name, DestinationChoices.NotSureYet, StringComparison.OrdinalIgnoreCase)),
                cancellationToken);
        }

        // Spec 0007 section 4.3: with a party read still to await, call C (when it runs) starts first,
        // so the two overlap. Only the call-C path may start it.
        Task<string>? followUp = null;
        IDisposable? followUpTiming = null;

        if (partyPlan.Run is not null
            && path == FollowUpPath.CallC
            && GeneratesFollowUp(followUpPolicy, packageState))
        {
            followUpTiming = _turnTimings.Measure(TurnSteps.PackageFollowUp);
            followUp = _parameterExtractor.GenerateFollowUpAsync(userPrompt, latest, cancellationToken);
        }

        try
        {
            if (partyPlan.Applies)
            {
                await ApplyPartyAsync(userPrompt, partyPlan, packageState, latest, currentContext, previousContext.HotelThemes, cancellationToken);
            }

            KeepAdultsOrFamily(packageState, latest, currentContext.HotelThemes);
        }
        catch
        {
            Observe(followUp);
            followUpTiming?.Dispose();
            Observe(advice);
            adviceTiming?.Dispose();
            throw;
        }

        // Spec 0009 section 4.6: a style's theme, applied or removed whether or not step A ran, and
        // released once its token is gone (a typed theme, "Change theme", "Search without filters").
        if (choice.Kind == DestinationChoices.Kind.Style)
        {
            PackageParty.ApplyTheme(packageState, DestinationChoices.ThemeFor(choice.Name), ThemeOwner.Style);
        }

        PackageParty.ReleaseGoneTheme(packageState, ThemeOwner.Style);

        UpdateCounts(packageState);

        switch (path)
        {
            case FollowUpPath.Advisor:
                using (adviceTiming)
                {
                    // Spec 0009 rev 12: advice that follows the style question does not offer it again.
                    latest.Assistant = await AdviceOrListAsync(
                        advice!,
                        offerHelpMeChoose: choice.Kind != DestinationChoices.Kind.Style,
                        cancellationToken);
                }

                // Also when it failed and the full list was shown: the advisor ran in place of call C.
                _turnTimings.Mark(TurnSteps.FollowUpMark, TurnSteps.DestinationAdvisor);
                break;

            case FollowUpPath.HelpMeChoose:
                // The heading has no date or price words, so the front end draws no control for it.
                latest.Assistant = FollowUpQuestionParser.Write(DestinationChoices.StyleQuestion, DestinationChoices.Styles, FollowUpFields.Other);
                _turnTimings.Mark(TurnSteps.FollowUpMark, TurnSteps.Skipped);
                break;

            case FollowUpPath.SeeAll:
                latest.Assistant = FullDestinationList();
                _turnTimings.Mark(TurnSteps.FollowUpMark, TurnSteps.Skipped);
                break;

            default:
                await CallCAsync(userPrompt, followUpPolicy, packageState, latest, followUp, followUpTiming, cancellationToken);
                break;
        }

        packageState.FollowUpQuestion = latest.Assistant;

        _memory.Save(
            sessionId,
            conversationState);

        return packageState;
    }

    // Call C only where its text is read (spec 0003 C2): the not-ready reply, and turns with fewer
    // than three filled arguments. Nothing above reads Assistant.
    private async Task CallCAsync(
        string userPrompt,
        PackageFollowUpPolicy followUpPolicy,
        PackageConversationState packageState,
        PackageExtractionResult latest,
        Task<string>? followUp,
        IDisposable? followUpTiming,
        CancellationToken cancellationToken)
    {
        var generateFollowUp = followUp is not null || GeneratesFollowUp(followUpPolicy, packageState);

        if (generateFollowUp)
        {
            using (followUpTiming ?? _turnTimings.Measure(TurnSteps.PackageFollowUp))
            {
                latest.Assistant = await (followUp ?? _parameterExtractor.GenerateFollowUpAsync(
                    userPrompt,
                    latest,
                    cancellationToken));

                // Call C chooses what to ask, and can ask again for what is already known ("Where
                // would you like to escape to?" with Punta Cana given). The server knows what is
                // missing, so it asks that instead - or nothing, when nothing is missing.
                if (AsksForWhatIsKnown(latest.Assistant, packageState))
                {
                    latest.Assistant = QuestionForFirstMissing(packageState);
                }

                // Call C does not know today's date, so its month chips can be past ones; a
                // travel-date question gets bookable months instead.
                if (AsksTravelDate(latest.Assistant, packageState))
                {
                    latest.Assistant = FollowUpQuestionParser.WithOptions(
                        latest.Assistant,
                        FollowUpFields.TravelDate,
                        PackageVocabulary.MonthQuickPicks(Today()));
                }
            }
        }
        else
        {
            latest.Assistant = string.Empty;
        }

        _turnTimings.Mark(TurnSteps.FollowUpMark, generateFollowUp ? TurnSteps.Generated : TurnSteps.Skipped);
    }

    // ---- Spec 0009: the destination advisor ----

    /// <summary>What asks this turn's question.</summary>
    private enum FollowUpPath
    {
        CallC,
        Advisor,
        HelpMeChoose,
        SeeAll
    }

    // The chips first (neither call C nor the advisor runs for them); then the advisor, in place of
    // call C, when it is on for this turn and no destination is known.
    private FollowUpPath FollowUpPathFor(DestinationChoices.Choice choice, bool adviseDestination, PackageConversationState packageState) =>
        choice.Kind switch
        {
            DestinationChoices.Kind.HelpMeChoose => FollowUpPath.HelpMeChoose,
            DestinationChoices.Kind.SeeAll => FollowUpPath.SeeAll,
            _ when adviseDestination
                && _adviseDestinations
                && packageState.MissingArguments.FirstOrDefault() == "Destination" => FollowUpPath.Advisor,
            _ => FollowUpPath.CallC
        };

    // Never throws: an advisor that fails as it starts is a failed task, awaited (or observed) like any other.
    private Task<DestinationAdvice?> StartAdvice(DestinationContext context, CancellationToken cancellationToken)
    {
        try
        {
            return _destinationAdvisor.AdviseAsync(context, cancellationToken);
        }
        catch (Exception ex)
        {
            return Task.FromException<DestinationAdvice?>(ex);
        }
    }

    // The advice as the destination question (field "destination", so the component is today's list),
    // or the full list when there is none; the caller's cancellation propagates. "Help me choose" is left
    // out when the advice already follows the style question.
    private static async Task<string> AdviceOrListAsync(Task<DestinationAdvice?> advice, bool offerHelpMeChoose, CancellationToken cancellationToken)
    {
        DestinationAdvice? result;

        try
        {
            result = await advice;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = null;
        }

        if (result is null || result.Picks.Count == 0)
        {
            return FullDestinationList();
        }

        var options = result.Picks
            .Select(pick => new FollowupOptions { Question = pick.Destination, Sublabel = pick.Reason })
            .ToList();

        if (offerHelpMeChoose)
        {
            options.Add(new FollowupOptions { Question = DestinationChoices.HelpMeChoose });
        }

        options.Add(new FollowupOptions { Question = DestinationChoices.SeeAll });

        return FollowUpQuestionParser.Write(result.Intro, options, FollowUpFields.Destination);
    }

    private static string FullDestinationList() =>
        FollowUpQuestionParser.Write(PackageControlRequest.DestinationQuestion, PackageVocabulary.Destinations, FollowUpFields.Destination);

    // ---- Spec 0007: who is travelling ----

    private PrestartedParty? _prestarted;

    public IDisposable PrestartPartyRead(string sessionId, string userPrompt, bool readParty, CancellationToken cancellationToken = default)
    {
        // Read-only: the stored state is planned from, never created or changed here.
        var conversationState = _memory.Get(sessionId) ?? new ConversationState { SessionId = sessionId };
        var packageState = conversationState.PackageState ?? new PackageConversationState { SessionId = sessionId };

        _prestarted?.Dispose();
        _prestarted = new PrestartedParty(
            this,
            sessionId,
            userPrompt,
            readParty,
            PlanPartyRead(userPrompt, readParty, conversationState, packageState, cancellationToken));

        return _prestarted;
    }

    // The prestarted plan, when it was made for this session, prompt and readParty; a prestarted run the
    // build cannot use is released now, and the build plans its own.
    private PartyPlan? AdoptPrestarted(string sessionId, string userPrompt, bool readParty)
    {
        var prestarted = _prestarted;

        if (prestarted is null || !prestarted.TryTake())
        {
            return null;
        }

        _prestarted = null;

        if (prestarted.ReadParty == readParty
            && string.Equals(prestarted.SessionId, sessionId, StringComparison.Ordinal)
            && string.Equals(prestarted.UserPrompt, userPrompt, StringComparison.Ordinal))
        {
            return prestarted.Plan;
        }

        prestarted.Plan.Run?.Release();
        return null;
    }

    /// <summary>A party plan started ahead of the build; owned by the build once taken, else released on dispose.</summary>
    private sealed class PrestartedParty : IDisposable
    {
        private readonly PackageConversationStateManager _owner;
        private int _taken;

        public PrestartedParty(PackageConversationStateManager owner, string sessionId, string userPrompt, bool readParty, PartyPlan plan)
        {
            _owner = owner;
            SessionId = sessionId;
            UserPrompt = userPrompt;
            ReadParty = readParty;
            Plan = plan;
        }

        public bool ReadParty { get; }

        public string SessionId { get; }

        public string UserPrompt { get; }

        public PartyPlan Plan { get; }

        public bool TryTake() => Interlocked.Exchange(ref _taken, 1) == 0;

        public void Dispose()
        {
            if (!TryTake())
            {
                return;
            }

            if (ReferenceEquals(_owner._prestarted, this))
            {
                _owner._prestarted = null;
            }

            Plan.Run?.Release();
        }
    }

    private PartyPlan PlanPartyRead(
        string userPrompt,
        bool readParty,
        ConversationState conversationState,
        PackageConversationState packageState,
        CancellationToken cancellationToken)
    {
        var reply = userPrompt?.Trim();

        if (!readParty || string.IsNullOrEmpty(reply))
        {
            return PartyPlan.Off;
        }

        var offered = conversationState.FollowupOptions ?? [];

        // A tap on one of the six party chips is answered exactly: no model call.
        if (PackageParty.WasAsked(offered) && PackageParty.ChipAnswer(reply) is { } chip)
        {
            return new PartyPlan(true, chip, null);
        }

        // Any other offered option (a month, a facet) is not about the party: only the question is wanted,
        // and only where the party question can still be asked.
        var questionOnly = offered.Any(option => string.Equals(option.Question?.Trim(), reply, StringComparison.OrdinalIgnoreCase));

        // The stored-state conditions step B checks (ConversationStateManager.AsksParty): when one holds,
        // the question cannot be asked, so its wording is not worth a model call.
        if (questionOnly
            && (!_partySettings.Ask
                || packageState.PartyAsked
                || packageState.PackageSearched
                || packageState.Party is not null
                || packageState.Occasion is not null
                // Spec 0009: a trip style's theme is not the guest's.
                || PackageParty.HasGuestTheme(packageState)))
        {
            return new PartyPlan(true, null, null);
        }

        var mode = questionOnly ? TripPartyMode.QuestionOnly : TripPartyMode.Full;
        var context = new TripPartyContext(
            reply,
            mode,
            PackageParty.WasAsked(offered),
            packageState.Destination,
            FirstOf(packageState.DepartureDate, packageState.Month),
            packageState.Party,
            packageState.Occasion);

        return new PartyPlan(true, null, PartyRun.Start(_partyReader, context, _partySettings.Timeout, cancellationToken));
    }

    private async Task ApplyPartyAsync(
        string userPrompt,
        PartyPlan plan,
        PackageConversationState packageState,
        PackageExtractionResult latest,
        PackageExtractionResult currentContext,
        string? previousThemes,
        CancellationToken cancellationToken)
    {
        Party? party = null;
        Occasion? occasion = null;
        string? question = null;

        if (plan.Chip is { } chip)
        {
            (party, occasion, _) = chip;

            // The chip's own words ("Family with kids") state the party, not a theme the guest chose:
            // whatever extraction read from them is discarded, so the party owns the theme it adds.
            if (!string.IsNullOrWhiteSpace(currentContext.HotelThemes))
            {
                latest.HotelThemes = packageState.HotelThemes = previousThemes;
            }
        }
        else if (plan.Run is { } run)
        {
            TripPartyRead? read;

            using (_turnTimings.Measure(TurnSteps.PartyRead))
            {
                read = await run.AwaitAsync(cancellationToken);
            }

            if (read is not null)
            {
                if (run.Mode == TripPartyMode.Full)
                {
                    party = read.Party;
                    occasion = read.Occasion;
                }

                question = PackageParty.CleanQuestion(read.Question);
            }
        }

        packageState.PartyQuestion = question;

        if (party is not null || occasion is not null)
        {
            // The party beats the model's theme: "honeymoon" is not a hotel theme.
            if (plan.Chip is null && !string.IsNullOrWhiteSpace(currentContext.HotelThemes))
            {
                latest.HotelThemes = packageState.HotelThemes = PackageParty.KnownThemesOrPrevious(currentContext.HotelThemes, previousThemes);
            }

            packageState.Party = party ?? packageState.Party;
            packageState.Occasion = occasion ?? packageState.Occasion;

            PackageParty.ApplyTheme(packageState, PackageParty.ThemeFor(packageState.Party, packageState.Occasion));
        }

        PackageParty.ReleaseGoneTheme(packageState);
    }

    /// <summary>
    /// Spec 0015 rev 6: Adults Only and Family are never searched together. The one this turn's typed
    /// themes name wins; otherwise a guest's theme beats the party's ("give adults only" after a family
    /// party). A party theme whose token is gone is no longer owned.
    /// </summary>
    private static void KeepAdultsOrFamily(PackageConversationState packageState, PackageExtractionResult latest, string? thisTurnThemes)
    {
        const string adults = "Adults Only";
        const string family = "Family";

        var tokens = SplitThemes(packageState.HotelThemes);

        if (Has(tokens, adults) && Has(tokens, family))
        {
            var named = SplitThemes(thisTurnThemes);
            var drop = (Has(named, adults), Has(named, family)) switch
            {
                (true, false) => family,
                (false, true) => adults,
                _ when string.Equals(packageState.PartyTheme, family, StringComparison.OrdinalIgnoreCase) => family,
                _ => null
            };

            if (drop is not null)
            {
                tokens.RemoveAll(token => string.Equals(token, drop, StringComparison.OrdinalIgnoreCase));
                latest.HotelThemes = packageState.HotelThemes = tokens.Count == 0 ? null : string.Join(", ", tokens);
            }
        }

        PackageParty.ReleaseGoneTheme(packageState);

        static bool Has(List<string> list, string theme) => list.Contains(theme, StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Regex UpperBoundCue = new(
        @"\b(?:under|below|less\s+than|up\s+to|no\s+more\s+than|cheaper\s+than|within)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    private static readonly Regex LowerBoundCue = new(
        @"\b(?:over|above|more\s+than|at\s+least|starting\s+at)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Spec 0015 rev 8: a changed preference replaces the old one whole, as the month and price chips
    /// do. A typed month (no date this turn) drops the old exact dates, keeping the nights; a typed
    /// departure drops the old month. A cued single price bound ("under $1500") drops the other end.
    /// </summary>
    private static void ReplaceWholePreference(string userPrompt, PackageExtractionResult current, PackageExtractionResult latest)
    {
        if (!string.IsNullOrWhiteSpace(current.Month)
            && string.IsNullOrWhiteSpace(current.DepartureDate)
            && string.IsNullOrWhiteSpace(current.ReturnDate))
        {
            latest.DepartureDate = latest.ReturnDate = null;
        }

        // Only an earlier month: a month said with the date this turn stays.
        if (!string.IsNullOrWhiteSpace(current.DepartureDate) && string.IsNullOrWhiteSpace(current.Month))
        {
            latest.Month = null;
        }

        var maxOnly = !string.IsNullOrWhiteSpace(current.MaximumPrice) && string.IsNullOrWhiteSpace(current.MinPrice);
        var minOnly = !string.IsNullOrWhiteSpace(current.MinPrice) && string.IsNullOrWhiteSpace(current.MaximumPrice);

        try
        {
            // The message is capped like the holiday read: a cue is near the start of any real request.
            var text = userPrompt.Length > 500 ? userPrompt[..500] : userPrompt;

            if (maxOnly && UpperBoundCue.IsMatch(text))
            {
                latest.MinPrice = null;
            }
            else if (minOnly && LowerBoundCue.IsMatch(text))
            {
                latest.MaximumPrice = null;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Unread: only the end named changes, as before.
        }
    }

    private static List<string> SplitThemes(string? themes) =>
        (themes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string? FirstOf(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    /// <summary>What this turn does about the party: nothing, a chip tap's exact answer, or a reader run.</summary>
    private sealed record PartyPlan(bool Applies, (Party? Party, Occasion? Occasion, bool Skipped)? Chip, PartyRun? Run)
    {
        public static readonly PartyPlan Off = new(false, null, null);
    }

    /// <summary>
    /// One party read: started with its own timeout, linked to the caller's token. Whoever starts it
    /// releases it, so a turn that fails or is cancelled leaves no running or unobserved task.
    /// </summary>
    private sealed class PartyRun
    {
        private readonly Task<TripPartyRead?> _task;
        private readonly CancellationTokenSource _source;

        private PartyRun(Task<TripPartyRead?> task, CancellationTokenSource source, TripPartyMode mode)
        {
            _task = task;
            _source = source;
            Mode = mode;
        }

        public TripPartyMode Mode { get; }

        public static PartyRun Start(ITripPartyReader reader, TripPartyContext context, TimeSpan timeout, CancellationToken caller)
        {
            var source = CancellationTokenSource.CreateLinkedTokenSource(caller);
            source.CancelAfter(timeout);

            Task<TripPartyRead?> task;

            try
            {
                task = reader.ReadAsync(context, source.Token);
            }
            catch (Exception ex)
            {
                task = Task.FromException<TripPartyRead?>(ex);
            }

            return new PartyRun(task, source, context.Mode);
        }

        /// <summary>The read, or null on the reader's own timeout or a model error; the caller's cancellation propagates.</summary>
        public async Task<TripPartyRead?> AwaitAsync(CancellationToken caller)
        {
            try
            {
                return await _task.WaitAsync(_source.Token);
            }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }
        }

        private int _released;

        /// <summary>
        /// Cancels the read and disposes its source - now, not when the reader ends, which a reader that
        /// ignores its token may never do - and observes the task. Once only.
        /// </summary>
        public void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
            {
                return;
            }

            if (!_task.IsCompleted)
            {
                _source.Cancel();
            }

            _source.Dispose();

            _task.ContinueWith(
                // Reading Exception observes a fault, so it is never reported as unobserved.
                task => _ = task.Exception,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void UpdateCounts(PackageConversationState packageState)
    {
        packageState.FilledArguments = CountFilledArguments(packageState);
        packageState.MissingArguments = GetMissingArguments(packageState);
        packageState.Mode = _stateEvaluator.Evaluate(packageState);
        packageState.ReadyForMcp = packageState.MissingArguments.Count == 0;
    }

    private static bool GeneratesFollowUp(PackageFollowUpPolicy policy, PackageConversationState packageState) => policy switch
    {
        PackageFollowUpPolicy.Always => true,
        PackageFollowUpPolicy.WhenUsed => !packageState.ReadyForMcp || packageState.FilledArguments < 3,
        _ => false
    };

    // A call C started early whose result is no longer wanted (the turn failed): never an unobserved fault.
    private static void Observe(Task? task) =>
        task?.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static bool AsksForWhatIsKnown(string? followUp, PackageConversationState state)
    {
        var field = FollowUpQuestionParser.ParseField(followUp)?.Trim();

        if (string.Equals(field, FollowUpFields.Destination, StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(state.Destination) || !string.IsNullOrWhiteSpace(state.DestinationCode);
        }

        if (string.Equals(field, FollowUpFields.TravelDate, StringComparison.OrdinalIgnoreCase))
        {
            return !state.NeedsTravelDates
                && (!string.IsNullOrWhiteSpace(state.DepartureDate) || !string.IsNullOrWhiteSpace(state.Month));
        }

        if (string.Equals(field, FollowUpFields.Nights, StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(state.Nights);
        }

        return false;
    }

    // The question for the first missing argument, in GetMissingArguments' order; empty when none is.
    private string QuestionForFirstMissing(PackageConversationState state)
    {
        var code = state.MissingArguments.FirstOrDefault() switch
        {
            "Destination" => FollowUpComponentCodes.Destinations,
            "TravelDate" => FollowUpComponentCodes.TravelDates,
            _ => null
        };

        var control = PackageControlRequest.For(code, PackageVocabulary.MonthQuickPicks(Today()));

        return control is null
            ? string.Empty
            : FollowUpQuestionParser.Write(control.Question, control.Options, control.Field);
    }

    // Call C's own field when it gave one. Without one, only month chips are swapped, and only where
    // the state fallback (spec 0005) reads the question as the date one: a destination is known and
    // there is no "when" yet. A question about anything else keeps its options.
    private static bool AsksTravelDate(string? followUp, PackageConversationState state)
    {
        if (string.IsNullOrWhiteSpace(followUp))
        {
            return false;
        }

        var field = FollowUpQuestionParser.ParseField(followUp);

        if (FollowUpFields.IsRecognised(field))
        {
            return string.Equals(field!.Trim(), FollowUpFields.TravelDate, StringComparison.OrdinalIgnoreCase);
        }

        return (!string.IsNullOrWhiteSpace(state.Destination) || !string.IsNullOrWhiteSpace(state.DestinationCode))
            && string.IsNullOrWhiteSpace(state.DepartureDate)
            && string.IsNullOrWhiteSpace(state.Month)
            && FollowUpQuestionParser.Parse(followUp).Options.Any(option => NamesAMonth(option.Question));
    }

    private static readonly string[] MonthNames =
        System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(name => name.Length > 0).ToArray();

    private static bool NamesAMonth(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && MonthNames.Any(month => text.Contains(month, StringComparison.OrdinalIgnoreCase));

    // Spec 0015: the list-checked value; an Information line when words were dropped (a count only).
    private string? ListValue(string sessionId, string field, string? value, PackageFilterValues.Field kind)
    {
        var list = PackageFilterValues.ToList(value, kind, out var dropped);

        if (dropped > 0)
        {
            _logger.LogInformation(
                "Package filter values not in list. SessionId={SessionId}, Field={Field}, Dropped={Count}",
                LogSafe.Clean(sessionId),
                LogSafe.Clean(field),
                dropped);
        }

        return list;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Spec 0014 section 4.2: the trip searches from the session origin, or from an origin this turn's
    /// own request named ("Cancun from Atlanta") when it is offered - reported in
    /// <see cref="PackageConversationState.ResolvedOrigin"/> for the session to adopt. Only this turn's
    /// extraction counts: an earlier "from Boston" carried in the merged context never comes back.
    /// </summary>
    private void ApplyOrigin(
        string sessionId,
        string origin,
        PackageExtractionResult currentContext,
        PackageConversationState packageState,
        PackageExtractionResult latest)
    {
        packageState.ResolvedOrigin = null;

        var named = !string.IsNullOrWhiteSpace(currentContext.OriginCode) || !string.IsNullOrWhiteSpace(currentContext.OriginName);

        if (_originCatalog is { Enabled: true } && named)
        {
            // The name decides when there is one: it is the guest's own words ("San Jose"), while the
            // code is the model's pick from a list and can be wrong (San Jose read as BDL). A name not
            // in the list keeps the current origin rather than falling back to that pick.
            var match = !string.IsNullOrWhiteSpace(currentContext.OriginName)
                ? _originCatalog.Resolve(currentContext.OriginName)
                : _originCatalog.Resolve(currentContext.OriginCode);

            if (match is not null)
            {
                packageState.ResolvedOrigin = match.Code;
                origin = match.Code;
            }
            else
            {
                // The reason only: never the guest's words.
                _logger.LogWarning(
                    "Origin from trip request not applied. SessionId={SessionId}, Reason={Reason}",
                    LogSafe.Clean(sessionId),
                    "NotFound");
            }
        }

        packageState.OriginCode = latest.OriginCode = origin;
        packageState.Origin = latest.OriginName = _originCatalog?.NameOf(origin);
    }

    // Taken as-is: latest already carries every previous value forward (MergeContext), and the steps
    // above may have changed or cleared one on purpose - a new destination's stale code, a stale
    // date, a filter dropped by "Search without filters" - which merging again would bring back.
    private static void Merge(
        PackageConversationState state,
        PackageExtractionResult latest)
    {
        state.OriginCode = latest.OriginCode;
        state.Origin = latest.OriginName;
        state.DestinationCode = latest.DestinationCode;
        state.Destination = latest.DestinationName;
        state.Month = latest.Month;
        state.DepartureDate = latest.DepartureDate;
        state.ReturnDate = latest.ReturnDate;
        state.Nights = latest.Nights;
        state.MinPrice = latest.MinPrice;
        state.MaxPrice = latest.MaximumPrice;
        state.MinHotelRating = latest.MinHotelRating;
        state.MaxHotelRating = latest.MaxHotelRating;
        state.HotelName = latest.HotelName;
        state.HotelThemes = latest.HotelThemes;
        state.Amenities = latest.Amenities;
        state.Activities = latest.Activities;
    }

    private static int CountFilledArguments(
    PackageConversationState state)
{
    int count = 0;

    if (!string.IsNullOrWhiteSpace(state.OriginCode))
        count++;

    // By code or by name: "Punta Cana" is a destination before the search resolves its code.
    if (!string.IsNullOrWhiteSpace(state.DestinationCode) || !string.IsNullOrWhiteSpace(state.Destination))
        count++;

    if (!string.IsNullOrWhiteSpace(state.Month))
        count++;

    if (!string.IsNullOrWhiteSpace(state.DepartureDate))
        count++;

    if (!string.IsNullOrWhiteSpace(state.ReturnDate))
        count++;

    if (!string.IsNullOrWhiteSpace(state.Nights))
        count++;

    if (!string.IsNullOrWhiteSpace(state.MinPrice) ||
        !string.IsNullOrWhiteSpace(state.MaxPrice))
        count++;

    if (!string.IsNullOrWhiteSpace(state.MinHotelRating) ||
        !string.IsNullOrWhiteSpace(state.MaxHotelRating))
        count++;

    if (!string.IsNullOrWhiteSpace(state.HotelName))
        count++;

    if (!string.IsNullOrWhiteSpace(state.HotelThemes))
        count++;

    if (!string.IsNullOrWhiteSpace(state.Amenities))
        count++;

    if (!string.IsNullOrWhiteSpace(state.Activities))
        count++;

    return count;
    }

    private static List<string> GetMissingArguments(
        PackageConversationState state)
    {
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(state.Destination) &&
        string.IsNullOrWhiteSpace(state.DestinationCode))
        {
            missing.Add("Destination");
        }

        // A search needs a "when": a departure date or at least a month. Unusable dates were cleared
        // this turn, so they are asked for even when a month is known. Nights stays optional: it
        // follows from the dates or is picked, but never blocks the search.
        if ((string.IsNullOrWhiteSpace(state.Month) &&
             string.IsNullOrWhiteSpace(state.DepartureDate))
            || state.NeedsTravelDates)
        {
            missing.Add("TravelDate");
        }

        // if (string.IsNullOrWhiteSpace(state.Nights))
        //     missing.Add("Nights");

        return missing;
    }
}