
using ALG.AI.Agentic.Core;
using MCPClient.API.Services;
using MCPClient.API.Intent.Interfaces;
using MCPClient.API.Interfaces;
using MCPClient.API.Models;
using MCPClient.API.Services.Diagnostics;
using MCPClient.API.Services.FollowUp;
using MCPClient.API.Services.Origin;
using MCPClient.API.Services.Streaming;
using MCPClient.API.Intent.Models;
using MCPClient.API.StateManagement.Models;
using MCPClient.API.StateManagement.Interfaces;
using MCPClient.API.StateManagement.Chat;
using MCPClient.API.StateManagement.Services;
using Microsoft.Extensions.Options;


namespace MCPClient.API.Intent.Root;

public sealed class ConversationStateManager : IConversationStateManager
{
    private readonly ConversationStateMemory _memory;
    private readonly IIntentService _intentService;
    private readonly IPackageConversationStateManager _packageStateManager;

    private readonly IResortConversationStateManager
        _resortStateManager;

    private readonly IRestaurantMenuConversationStateManager
        _restaurantMenuStateManager;

    private readonly ChatLatencySettings _latencySettings;
    private readonly ILogger<ConversationStateManager> _logger;
    private readonly ITurnTimings _turnTimings;
    private readonly TimeProvider _timeProvider;
    private readonly bool _askParty;
    private readonly ServiceRedirectSettings _redirectSettings;
    private readonly ServiceTopicContext? _topicContext;
    private readonly OriginCatalog? _originCatalog;


    public ConversationStateManager(
    ConversationStateMemory memory,
    IIntentService intentService,
    IPackageConversationStateManager packageStateManager,
    IResortConversationStateManager resortStateManager,
    IRestaurantMenuConversationStateManager restaurantMenuStateManager,
    IOptions<ChatLatencySettings> latencyOptions,
    ILogger<ConversationStateManager> logger,
    ITurnTimings turnTimings,
    TimeProvider? timeProvider = null,
    IOptions<TripPartySettings>? partyOptions = null,
    IOptions<ServiceRedirectSettings>? redirectOptions = null,
    ServiceTopicContext? topicContext = null,
    OriginCatalog? originCatalog = null)
{
    // Spec 0014: no catalogue means no origin-change recognition; the session origin still applies.
    _originCatalog = originCatalog;
    _timeProvider = timeProvider ?? TimeProvider.System;
    _askParty = partyOptions?.Value.Ask == true;
    // Spec 0013: no options means the in-code defaults (redirects on, default links).
    _redirectSettings = redirectOptions?.Value ?? new ServiceRedirectSettings();
    // Spec 0013 section 4.6: the topic the safety gate found; null (no gate ran) means the intent topic alone.
    _topicContext = topicContext;
    _memory = memory;
    _intentService = intentService;
    _packageStateManager = packageStateManager;
    _resortStateManager = resortStateManager;
    _restaurantMenuStateManager = restaurantMenuStateManager;
    _latencySettings = latencyOptions.Value;
    _logger = logger;
    _turnTimings = turnTimings;
}

    public Task<ConversationStateBuild> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        IChatEventSink sink,
        CancellationToken cancellationToken = default)
        => BuildStateAsync(sessionId, userPrompt, origin, null, sink, cancellationToken);

    public async Task<ConversationStateBuild> BuildStateAsync(
        string sessionId,
        string userPrompt,
        string origin,
        ChatRequestInputs? pickedDates,
        IChatEventSink sink,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var storedState = _memory.Get(sessionId);
        var state =
            storedState
            ?? new ConversationState
            {
                SessionId = sessionId
            };

        // Spec 0014 section 4.2: the one origin this session searches from, before anything reads it.
        SessionOrigin.Apply(state, origin, _originCatalog?.DefaultCode ?? "JFK");

        // Spec 0014: the origin this turn starts from, and no note left over from the last turn.
        var turnStartOrigin = state.OriginCode;
        state.TripChangeNote = null;

        // Spec 0014 section 4.3: read before speculation, which an origin change never needs.
        // Also the answer to "Which airport are you flying from?" ("Maui"), which needs no cue phrase.
        var originChange = _originCatalog is { } catalog
            ? OriginChangeRequest.Recognise(userPrompt, catalog)
                ?? OriginChangeRequest.RecogniseChoice(userPrompt, state.FollowUpQuestion, catalog)
            : null;

        // Spec 0010: whether the package flow is active is read once, from the stored state, before this
        // turn overwrites it.
        var packageFlowActive = ConversationResume.PackageFlowActive(state.Intent, state.ResumesPackage);
        var previousBridged = state.BridgeOffered;

        // Spec 0003 C4: start package call B now, in parallel with intent detection, when the gate
        // (rule 0) says this turn is likely a package turn. Call B reads only the user prompt. Every
        // exit that does not consume it discards it in the finally below.
        CancellationTokenSource? speculationSource = null;
        Task<PackageExtractionResult>? speculativeExtraction = null;
        var speculationHit = false;
        IDisposable? partyPrestart = null;

        if (_latencySettings.SpeculativePackageExtraction
            && originChange is null
            && PackageSpeculationGate.ShouldSpeculate(state.ResumesPackage ? UserIntent.Package : storedState?.Intent, userPrompt))
        {
            speculationSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            speculativeExtraction = _packageStateManager.ExtractCurrentAsync(userPrompt, speculationSource.Token);

            // Spec 0007: the party read starts with it, so it overlaps intent detection too.
            partyPrestart = _packageStateManager.PrestartPartyRead(sessionId, userPrompt, ReadsParty(pickedDates, userPrompt), cancellationToken);
        }
        else
        {
            _turnTimings.Mark(TurnSteps.SpeculationMark, TurnSteps.Off);
        }

        try
        {
            // Spec 0010: typed or tapped "Start a new trip", and a "yes"/"no" right after a closing, are
            // read before anything else: no classifier, no ResolveIntent, no control request.
            var startNewTrip = ConversationResume.IsStartNewTrip(userPrompt);
            var affirmed = !startNewTrip && previousBridged && packageFlowActive && ConversationResume.IsAffirmative(userPrompt);
            var negated = !startNewTrip && !affirmed && previousBridged && packageFlowActive && ConversationResume.IsNegative(userPrompt);
            var shortcut = startNewTrip || affirmed || negated;

            // The front end asked for a control by code: the turn is the package flow, and no model
            // needs to say so.
            // A code that comes with its control's value ("Selected price range…" sends PR and the
            // range) is the answer, not a request to show the control again.
            var requestedControl = !shortcut
                && originChange is null
                && pickedDates is { AnswersControl: false }
                && !PackageControlRequest.MessageAnswers(pickedDates.SuggestionCd, userPrompt)
                    ? PackageControlRequest.For(pickedDates.SuggestionCd, PackageVocabulary.MonthQuickPicks(Today()))
                    : null;

            UserIntent effectiveIntent;

            // Spec 0013: the service topic is local to the turn; the shortcut and requested-control
            // paths skip the classifier, so theirs is None.
            var topic = ServiceTopic.None;

            // Spec 0014: an origin change on a searched, ready trip is searched again from the new origin.
            var originSearch = false;

            // A pure passport question gets the fixed travel-document answer, whatever a model would call
            // it; a topic the safety gate found ("passport for Toronto") keeps its own reply.
            var passportLine = !shortcut && originChange is null && requestedControl is null
                && _topicContext is not { Topic: not ServiceTopic.None }
                    ? TravelDocuments.Answer(userPrompt, state.PackageState?.DestinationCode)
                    : null;

            if (shortcut)
            {
                effectiveIntent = UserIntent.Greeting;
            }
            else if (passportLine is not null)
            {
                // No classifier and no extraction; the trip is left as it was. During a trip it is the usual
                // side question (spec 0010: answered, then the trip question again) with the fixed answer;
                // otherwise a fixed reply, as a service topic's.
                effectiveIntent = packageFlowActive ? UserIntent.General : UserIntent.ServiceRedirect;
                _logger.LogInformation("Passport question answered. SessionId={SessionId}", LogSafe.Clean(sessionId));
            }
            else if (originChange is not null)
            {
                // Spec 0014 section 4.3: forced - no classifier, no control request and no topic, so
                // "fly from Toronto" is the origin reply, not the Canada one.
                originSearch = originChange.Found && state.PackageState is { PackageSearched: true, ReadyForMcp: true };

                if (originSearch)
                {
                    state.OriginCode = originChange.Match!.Code;
                }

                effectiveIntent = originSearch ? UserIntent.Package : UserIntent.OriginChange;
            }
            else
            {
                UserIntent detectedIntent;
                if (requestedControl is not null)
                {
                    detectedIntent = UserIntent.Package;
                }
                else
                {
                    using (_turnTimings.Measure(TurnSteps.Intent))
                    {
                        (detectedIntent, var intentTopic) =
                            await _intentService.ClassifyAsync(userPrompt, state, cancellationToken);

                        // Spec 0013 section 4.6: the gate's topic (rules, then the focused classifier) comes
                        // first; the intent classifier's topic only when the gate found none.
                        topic = _topicContext is { Topic: not ServiceTopic.None } gate ? gate.Topic : intentTopic;

                        // A group label from a model stands only when the message names a group or a
                        // party over nine ("family friendly packages" is a package request).
                        if (topic == ServiceTopic.GroupBooking && !ServiceTopicRules.NamesAGroup(userPrompt))
                        {
                            topic = ServiceTopic.None;
                        }
                    }
                }

                (effectiveIntent, var forced) =
                        ResolveIntent(
                            state,
                            detectedIntent,
                            userPrompt,
                            pickedDates,
                            packageFlowActive);

                // Spec 0013 section 4.2: a topic wins over everything but the three deterministic
                // package rules (own chips, exact follow-up answers, "Something different").
                if (_redirectSettings.Enabled && topic != ServiceTopic.None && !forced)
                {
                    effectiveIntent = UserIntent.ServiceRedirect;
                }
            }

            state.Intent = effectiveIntent;
            state.ResumesPackage = false;
            state.BridgeOffered = false;
            state.FixedAnswer = effectiveIntent == UserIntent.General ? passportLine : null;

            await sink.StepCompletedAsync(ChatStepKinds.UnderstandId, ChatStepDetails.Intent(effectiveIntent), cancellationToken);

            var extractsTripDetails = effectiveIntent is UserIntent.Package
                or UserIntent.Resort
                or UserIntent.RestaurantMenu
                or UserIntent.PowerReview;

            if (extractsTripDetails)
            {
                await sink.StatusAsync("extracting", null, cancellationToken);
                await sink.StepStartedAsync(ChatStepKinds.TripDetailsId, ChatStepKinds.TripDetails, null, cancellationToken);
            }

            var pickedDatesRejected = false;
            var refinementApplied = false;

            // A reply to the no-results options (or the front end's "Change Preferences" chip) is acted
            // on exactly, not left to the model. Read before this turn replaces the offered options.
            var (noResultsCommand, changeControlCd, shorterNights) = effectiveIntent == UserIntent.Package
                ? PackageNoResults.Recognise(userPrompt, state.FollowupOptions)
                : (PackageNoResults.Command.None, null, null);

            if (noResultsCommand != PackageNoResults.Command.None && state.PackageState != null)
            {
                PackageNoResults.Apply(noResultsCommand, state.PackageState!);
            }

            // "Try Dec 5 to Dec 9, 2026 (4 nights)" - a departure the last search found available - is
            // searched with exactly those dates (and without the filters, when that is how it was found).
            var pickedDeparture = effectiveIntent == UserIntent.Package
                && (state.FollowupOptions ?? []).Any(option => string.Equals(option.Question?.Trim(), userPrompt?.Trim(), StringComparison.OrdinalIgnoreCase))
                    ? PackageAvailability.Recognise(userPrompt)
                    : null;

            if (pickedDeparture is not null)
            {
                pickedDates = new ChatRequestInputs(pickedDeparture.DepartureDate, pickedDeparture.ReturnDate);

                if (pickedDeparture.WithoutFilters && state.PackageState != null)
                {
                    PackageNoResults.Apply(PackageNoResults.Command.SearchWithoutFilters, state.PackageState);
                }
            }

            // Spec 0009 section 4.6: a chip around the destination advice ("Nightlife" as a trip style,
            // "Help me choose", "See all") is never a facet. Read before this turn replaces the offered options.
            var destinationChoice = effectiveIntent == UserIntent.Package
                ? DestinationChoices.Recognise(userPrompt, state.FollowupOptions).Kind
                : DestinationChoices.Kind.None;

            // "Adults Only (4)", "Under $1,100 (8)" - a facet the last results offered - adds that
            // filter. Only when nothing above claimed the reply ("Change nights (3)" looks like one).
            if (noResultsCommand == PackageNoResults.Command.None
                && pickedDeparture is null
                && destinationChoice is not (DestinationChoices.Kind.Style or DestinationChoices.Kind.HelpMeChoose or DestinationChoices.Kind.SeeAll)
                && effectiveIntent == UserIntent.Package
                && state.PackageState != null
                && (state.FollowupOptions ?? []).Any(option => string.Equals(option.Question?.Trim(), userPrompt?.Trim(), StringComparison.OrdinalIgnoreCase))
                && PackageRefinements.Recognise(userPrompt) is { } refinement)
            {
                PackageRefinements.Apply(refinement, state.PackageState);
                refinementApplied = true;
            }

            // "Change dates (…)" opens the same control "Pick Dates" does.
            if (noResultsCommand == PackageNoResults.Command.ChangeFilter)
            {
                requestedControl = PackageControlRequest.For(changeControlCd, PackageVocabulary.MonthQuickPicks(Today()));

                // A typed "change my destination" offers the trending destinations; the chip keeps the full list.
                if (requestedControl is not null
                    && changeControlCd == FollowUpComponentCodes.Destinations
                    && PackageNoResults.IsChangeRequest(userPrompt))
                {
                    requestedControl = requestedControl with { Options = PackageVocabulary.TrendingDestinations };
                }
            }

            async Task<PackageExtractionResult> WithPickedDates(Task<PackageExtractionResult> extraction)
            {
                var current = await extraction;
                pickedDatesRejected = PackageTripDates.ApplyPicked(current, pickedDates);
                PackageRequestValues.Apply(current, pickedDates);

                if (shorterNights is not null)
                {
                    current.Nights = shorterNights.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return current;
            }

            var deferredExtraction = Task.CompletedTask;
            var isDeferred = false;
            var offerStartNewTrip = false;
            var offerBridge = false;

            switch (effectiveIntent)
            {

                case UserIntent.Greeting:
                case UserIntent.OutOfScope:

                                        offerStartNewTrip = HandleGreetingOrRedirect(
                                            state,
                                            effectiveIntent,
                                            packageFlowActive,
                                            startNewTrip,
                                            affirmed,
                                            negated);

                                        break;

                case UserIntent.Package:

                                        // Read before this turn replaces the offered options.
                                        var skippedParty = PackageParty.WasAsked(state.FollowupOptions)
                                            && PackageParty.ChipAnswer(userPrompt) is { Skipped: true };

                                        // Spec 0014: the trip as last searched, to tell the guest what this turn changed.
                                        var searchedBefore = state.PackageState is { PackageSearched: true };
                                        var previousDestination = state.PackageState?.Destination;
                                        var previousDestinationCode = state.PackageState?.DestinationCode;

                                        state.PackageState =
                                            await _packageStateManager.BuildStateAsync(
                                                sessionId,
                                                userPrompt,
                                                // Spec 0014: the session origin, not the raw request one.
                                                state.OriginCode!,
                                                // Spec 0014: an origin re-search reads nothing new from the
                                                // message; the trip stands as it was.
                                                originSearch
                                                    ? Task.FromResult(new PackageExtractionResult())
                                                    : WithPickedDates(speculativeExtraction ?? _packageStateManager.ExtractCurrentAsync(userPrompt, cancellationToken)),
                                                _latencySettings.SkipUnusedPackageFollowUp ? PackageFollowUpPolicy.WhenUsed : PackageFollowUpPolicy.Always,
                                                readParty: !originSearch && ReadsParty(pickedDates, userPrompt),
                                                // Spec 0009: a requested control is shown as asked, never advice.
                                                adviseDestination: requestedControl is null,
                                                // Spec 0015: a calendar-picked departure beats a holiday in the
                                                // message, and an origin re-search reads nothing new (rev 4).
                                                readHolidays: !originSearch && PackageTripDates.TryParseDate(pickedDates?.DepartureDate) is null,
                                                cancellationToken: cancellationToken);

                                        speculationHit = speculativeExtraction is not null;

                                        // Spec 0014: an origin named in the trip request ("Cancun from Atlanta").
                                        if (state.PackageState.ResolvedOrigin is { } requestOrigin)
                                        {
                                            state.OriginCode = requestOrigin;
                                        }

                                        // Spec 0014: only a searched trip searched again names what changed.
                                        if (searchedBefore && state.PackageState.ReadyForMcp)
                                        {
                                            state.TripChangeNote = TripChangeNote.Build(
                                                turnStartOrigin,
                                                state.OriginCode,
                                                previousDestination,
                                                state.PackageState.Destination,
                                                _originCatalog,
                                                previousDestinationCode,
                                                state.PackageState.DestinationCode);
                                        }

                                        // Also when not ready: the question is shown either way, and its chips
                                        // must be remembered for the reply to be read as an answer.
                                        if (state.PackageState.FilledArguments < 3 || !state.PackageState.ReadyForMcp)
                                        {
                                            var (followUpQuestion, followUpOptions) =
                                                FollowUpQuestionParser.Parse(
                                                    state.PackageState.FollowUpQuestion);

                                            state.FollowUpQuestion = followUpQuestion;

                                            // Spec 0005 E8: this turn's call C options only.
                                            state.FollowupOptions = followUpOptions;

                                            // Spec 0005 E17: call C's own field first, read from its raw output.
                                            var askedField =
                                                FollowUpQuestionParser.ParseField(
                                                    state.PackageState.FollowUpQuestion);

                                            state.FollowUpComponent =
                                                FollowUpComponentResolver.Resolve(
                                                    state.PackageState,
                                                    followUpQuestion,
                                                    followUpOptions,
                                                    askedField);

                                            // Spec 0005 E19: no user text and no raw call C output.
                                            _logger.LogInformation(
                                                "Follow-up component resolved. SessionId={SessionId}, Site={Site}, AskedField={AskedField}, Recognised={Recognised}, SuggestionCd={SuggestionCd}",
                                                LogSafe.Clean(sessionId),
                                                "state",
                                                LogSafe.Clean(askedField),
                                                FollowUpFields.IsRecognised(askedField),
                                                LogSafe.Clean(state.FollowUpComponent?.SuggestionCd) ?? "none");
                                        }
                                        else
                                        {
                                            state.FollowUpQuestion = string.Empty;
                                            state.FollowupOptions = [];
                                            state.FollowUpComponent = null;
                                        }

                                        // Unusable dates are cleared, never guessed: ask for them with the
                                        // calendar, whatever else is filled. Destination is still asked first.
                                        if ((pickedDatesRejected || state.PackageState.NeedsTravelDates)
                                            && !state.PackageState.MissingArguments.Contains("Destination"))
                                        {
                                            var passed = pickedDatesRejected ? null : state.PackageState.PastTravelDate;
                                            var passedMonth = pickedDatesRejected ? null : state.PackageState.PastTravelMonth;
                                            AskForTravelDates(
                                                state,
                                                passed is { } date
                                                    ? PackageTripDates.PastDateQuestion(date, state.PackageState.PastTravelReturnDate, state.PackageState.Nights)
                                                    : passedMonth is { } month
                                                        ? PackageTripDates.PastMonthQuestion(month, state.PackageState.Nights)
                                                        : pickedDatesRejected ? TravelDatesQuestion : state.PackageState.TravelDateClarification ?? TravelDatesQuestion);
                                        }

                                        // Spec 0007: ask who is travelling, once, before the first search.
                                        var partyAsked = AsksParty(
                                            state.PackageState,
                                            noResultsCommand == PackageNoResults.Command.None
                                                && requestedControl is null
                                                && pickedDeparture is null
                                                && !refinementApplied
                                                && !pickedDatesRejected
                                                && !state.PackageState.UnsupportedDestination);

                                        if (partyAsked)
                                        {
                                            AskWithOptions(state, state.PackageState.PartyQuestion ?? PackageParty.FallbackQuestion, PackageParty.Options);
                                            state.PackageState.PartyAsked = true;
                                        }

                                        _logger.LogInformation(
                                            "Trip party step. SessionId={SessionId}, Asked={Asked}, Skipped={Skipped}",
                                            LogSafe.Clean(sessionId),
                                            partyAsked,
                                            skippedParty);

                                        // A destination we do not sell: say so and offer the trending ones; nothing is searched.
                                        if (state.PackageState.UnsupportedDestination)
                                        {
                                            AskWithOptions(state, SupportedDestinations.UnsupportedQuestion, PackageVocabulary.TrendingDestinations, FollowUpFields.Destination);
                                        }

                                        if (noResultsCommand == PackageNoResults.Command.ChangePreferences)
                                        {
                                            // The applied filters, each changeable; nothing changed yet, so nothing is searched.
                                            var (question, options) = PackageNoResults.ForChangePreferences(state.PackageState);
                                            AskWithOptions(state, question, options);
                                        }

                                        // Last, so it wins: the user asked for this control by name.
                                        if (requestedControl is not null)
                                        {
                                            AskWithOptions(state, requestedControl.Question, requestedControl.Options, requestedControl.Field);
                                        }

                                        // Still ready after every question above: this turn goes on to the search.
                                        if (state.PackageState.ReadyForMcp)
                                        {
                                            state.PackageState.PackageSearched = true;
                                        }

                                        break;

                case UserIntent.Resort:

                                        if (_latencySettings.DeferResortAndMenuExtraction)
                                        {
                                            // Spec 0003 C3 ordering rule: save first, so the sub-manager's
                                            // _memory.Get returns this same object, even on a new session.
                                            _memory.Save(sessionId, state);
                                            deferredExtraction = ExtractResortDeferredAsync(sessionId, userPrompt, state, cancellationToken);
                                            isDeferred = true;
                                            break;
                                        }

                                        using (_turnTimings.Measure(TurnSteps.ResortExtract))
                                        {
                                        state.ResortState =
                                            await _resortStateManager.BuildStateAsync(
                                                sessionId,
                                                userPrompt,
                                                cancellationToken);
                                        }

                                        break;

                case UserIntent.RestaurantMenu:

                                if (_latencySettings.DeferResortAndMenuExtraction)
                                {
                                    _memory.Save(sessionId, state);
                                    deferredExtraction = ExtractMenuDeferredAsync(sessionId, userPrompt, state, cancellationToken);
                                    isDeferred = true;
                                    break;
                                }

                                using (_turnTimings.Measure(TurnSteps.MenuExtract))
                                {
                                state.RestaurantMenuState =
                                    await _restaurantMenuStateManager.BuildStateAsync(
                                        sessionId,
                                        userPrompt,
                                        cancellationToken);
                                }

                                break;

                case UserIntent.PowerReview:

                                state.PackageState =
                                            await _packageStateManager.BuildStateAsync(
                                                sessionId,
                                                userPrompt,
                                                // Spec 0014: the session origin, not the raw request one.
                                                state.OriginCode!,
                                                WithPickedDates(speculativeExtraction ?? _packageStateManager.ExtractCurrentAsync(userPrompt, cancellationToken)),
                                                _latencySettings.SkipUnusedPackageFollowUp ? PackageFollowUpPolicy.Never : PackageFollowUpPolicy.Always,
                                                readParty: false,
                                                adviseDestination: false,
                                                // Spec 0015 rev 4: a calendar-picked departure beats a holiday here too.
                                                readHolidays: PackageTripDates.TryParseDate(pickedDates?.DepartureDate) is null,
                                                cancellationToken: cancellationToken);

                                speculationHit = speculativeExtraction is not null;

                                if (state.PackageState.ResolvedOrigin is { } reviewOrigin)
                                {
                                    state.OriginCode = reviewOrigin;
                                }

                                break;

                case UserIntent.ServiceRequest:

                    // Existing service request flow.
                    break;

                case UserIntent.ServiceRedirect:

                    // Spec 0013: the fixed reply; no extraction, and the trip is left as it was.
                    offerStartNewTrip = passportLine is not null
                        ? HandlePassportQuestion(state, passportLine)
                        : HandleServiceRedirect(state, topic, packageFlowActive, _redirectSettings);
                    break;

                case UserIntent.OriginChange:

                    // Spec 0014: the fixed confirmation or "not offered" reply; no extraction, no search.
                    offerStartNewTrip = HandleOriginChange(state, originChange!, packageFlowActive, _originCatalog!);
                    break;

                case UserIntent.General:

                    // Spec 0010: a side question while the package flow is active carries the flow.
                    if (packageFlowActive)
                    {
                        state.ResumesPackage = true;
                        offerBridge = true;
                        offerStartNewTrip = state.FollowUpComponent == null;
                    }

                    break;

                default:
                    break;
            }

            // A deferred extraction's tripDetails.done is sent by the orchestrator once it has awaited
            // the extraction (DeferredExtractionRunner.CompleteAsync), never from the deferred task.
            if (extractsTripDetails && !isDeferred)
            {
                await sink.StepCompletedAsync(
                    ChatStepKinds.TripDetailsId,
                    ChatStepDetails.Trip(effectiveIntent, state.PackageState, state.ResortState),
                    cancellationToken);
            }

            _memory.Save(sessionId, state);

            return new ConversationStateBuild(state, deferredExtraction, isDeferred, offerStartNewTrip, offerBridge);
        }
        finally
        {
            // Adopted by the package build, this is a no-op; otherwise the read is cancelled and observed.
            partyPrestart?.Dispose();

            if (speculativeExtraction is not null && speculationSource is not null)
            {
                if (speculationHit)
                {
                    speculationSource.Dispose();
                    _turnTimings.Mark(TurnSteps.SpeculationMark, TurnSteps.Hit);
                }
                else
                {
                    DiscardSpeculation(speculativeExtraction, speculationSource);
                }
            }
        }
    }

    /// <summary>
    /// The non-hit exit for a speculative extraction: cancel it, and observe and dispose it when it
    /// ends. Never awaits it, so a miss adds no latency.
    /// </summary>
    private void DiscardSpeculation(Task<PackageExtractionResult> speculativeExtraction, CancellationTokenSource speculationSource)
    {
        _turnTimings.Mark(TurnSteps.SpeculationMark, TurnSteps.Miss);

        speculationSource.Cancel();

        speculativeExtraction.ContinueWith(
            task =>
            {
                // Reading Exception observes a fault, so it is never reported as unobserved.
                _ = task.Exception;
                _logger.LogDebug("Speculative package extraction discarded. Status={Status}", task.Status);
                speculationSource.Dispose();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // The deferred continuations only assign state; they make no sink or step calls (spec 0002 thread rule).
    private async Task ExtractResortDeferredAsync(string sessionId, string userPrompt, ConversationState state, CancellationToken cancellationToken)
    {
        using (_turnTimings.Measure(TurnSteps.ResortExtract))
        {
            state.ResortState = await _resortStateManager.BuildStateAsync(sessionId, userPrompt, cancellationToken);
        }
    }

    private async Task ExtractMenuDeferredAsync(string sessionId, string userPrompt, ConversationState state, CancellationToken cancellationToken)
    {
        using (_turnTimings.Measure(TurnSteps.MenuExtract))
        {
            state.RestaurantMenuState = await _restaurantMenuStateManager.BuildStateAsync(sessionId, userPrompt, cancellationToken);
        }
    }

    


    public const string TravelDatesQuestion =
        "Those travel dates don't quite work together. Which dates would you like to depart and return?";

    private void AskForTravelDates(ConversationState state, string question)
    {
        // Month quick-picks go with the calendar: the front end mounts a follow-up block only when it
        // has options (otherwise an empty package reply shows its "Change Preferences" dead end), and
        // it opens the calendar from the question's "dates" wording. A picked month is a valid "when".
        var options = PackageVocabulary.MonthQuickPicks(Today());

        state.FollowUpQuestion = question;
        state.FollowupOptions = options.Select(option => new FollowupOptions { Question = option }).ToList();
        state.FollowUpComponent =
            FollowUpComponentResolver.Resolve(state.PackageState, question, state.FollowupOptions, FollowUpFields.TravelDate);

        // The not-ready early return reads the package copy, with its field (spec 0005 E17).
        state.PackageState!.FollowUpQuestion = System.Text.Json.JsonSerializer.Serialize(new
        {
            question,
            options,
            field = FollowUpFields.TravelDate
        });
    }


    private DateOnly Today() => DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

    // A list control's answer (themes, amenities, activities) is its values, not a statement about the party.
    private static bool ReadsParty(ChatRequestInputs? pickedDates, string userPrompt)
    {
        var code = pickedDates?.SuggestionCd?.Trim().ToUpperInvariant();

        return !(code is FollowUpComponentCodes.Themes or FollowUpComponentCodes.Amenities or FollowUpComponentCodes.Activities
            && (pickedDates!.AnswersControl || PackageControlRequest.MessageAnswers(code, userPrompt)));
    }

    // Step B of spec 0007: the party question goes in the place of the search, once per conversation.
    private bool AsksParty(PackageConversationState package, bool nothingElseAsked) =>
        _askParty
        && nothingElseAsked
        && package.ReadyForMcp
        // Defence in depth: NeedsTravelDates puts TravelDate in MissingArguments, so ReadyForMcp is
        // already false whenever it is set; no turn reaches here with it true.
        && !package.NeedsTravelDates
        && !package.PackageSearched
        && !package.PartyAsked
        && package.Party is null
        && package.Occasion is null
        // Spec 0009: a trip style's theme never stands in for one the guest chose.
        && !PackageParty.HasGuestTheme(package);

    private static void AskWithOptions(
        ConversationState state, string question, IReadOnlyList<string> options, string field = FollowUpFields.Other)
    {
        state.FollowUpQuestion = question;
        state.FollowupOptions = options.Select(option => new FollowupOptions { Question = option }).ToList();
        state.FollowUpComponent =
            FollowUpComponentResolver.Resolve(state.PackageState, question, state.FollowupOptions, field);

        // Held back from the search: the early return shows the question and its options.
        state.PackageState!.ReadyForMcp = false;
        state.PackageState.FollowUpQuestion = System.Text.Json.JsonSerializer.Serialize(new
        {
            question,
            options,
            field
        });
    }

    /// <summary>
    /// The turn's intent. Spec 0013: <c>Forced</c> is true only on the deterministic package rules
    /// (own chip wording, a typed "change my preferences" with a trip, an exact follow-up answer,
    /// "Something different"), which a service topic never
    /// overrides. The heuristic rules and a trusted detected intent are not forced.
    /// </summary>
    private static (UserIntent Intent, bool Forced) ResolveIntent(ConversationState state, UserIntent detectedIntent, string userPrompt, ChatRequestInputs? pickedDates, bool packageFlowActive)
    {
        // Our own chip wording is the package flow even with no state to recognise it by (the
        // intent model read "Change nights (7)" as a service request, and "Skip, show me everything"
        // after a restart as a resort question).
        if (PackageNoResults.IsOwnCommand(userPrompt) || PackageParty.IsOwnChip(userPrompt))
        {
            return (UserIntent.Package, true);
        }

        // A typed "change my preferences" / "change the theme" with a trip to change asks for its options,
        // whatever the intent model calls it (it read them as general chat after the results).
        if (state.PackageState != null && PackageNoResults.IsChangeRequest(userPrompt))
        {
            return (UserIntent.Package, true);
        }

        // A reply to the package follow-up just shown stays in the package flow, whatever the model
        // calls it ("Are you looking for a 4-night stay?" reads like a question, not an answer).
        if (packageFlowActive
            && state.PackageState != null
            && AnswersPackageFollowUp(state, userPrompt, pickedDates))
        {
            return (UserIntent.Package, true);
        }

        // The reply to the party question (spec 0007), when it is not recognised as an answer: the guest
        // has a destination and a "when" already, so it goes on in the package flow.
        // Spec 0010: a side question ("do I need a passport?") is answered, not taken as that reply.
        if (state.PackageState != null
            && packageFlowActive
            && PackageParty.WasAsked(state.FollowupOptions)
            && detectedIntent == UserIntent.General
            && !ConversationResume.IsSideQuestion(userPrompt))
        {
            return (UserIntent.Package, false);
        }

        // The greeting's "Something different" chip starts vacation planning. Spec 0013: so does the
        // same chip under the first-visit question a redirect (OutOfScope or a service topic) shows.
        // Rev 6: checked before trusting the model, so the tap is Package whatever the model calls it.
        if (state.Intent is (UserIntent.Greeting or UserIntent.OutOfScope or UserIntent.ServiceRedirect or UserIntent.OriginChange) &&
            string.Equals(userPrompt?.Trim(), "Something different", StringComparison.OrdinalIgnoreCase))
        {
            return (UserIntent.Package, true);
        }

        // Always trust a non-General detected intent.
        if (detectedIntent != UserIntent.General)
            return (detectedIntent, false);

        // Only continue Package when it has an active pending question.
        if (packageFlowActive &&
            state.PackageState != null &&
            !state.PackageState.ReadyForMcp &&
            state.PackageState.MissingArguments.Count > 0 &&
            !ConversationResume.IsSideQuestion(userPrompt))
        {
            return (UserIntent.Package, false);
        }

        // Do NOT automatically continue Resort/Menu.
        // General remains General.
        return (UserIntent.General, false);
    }

    private static bool AnswersPackageFollowUp(ConversationState state, string userPrompt, ChatRequestInputs? pickedDates)
    {
        // A control's submitted value (price range, picked dates, list items) answers the package
        // question - and so does a value sent as text with its control's code ("Cancun" with TDS).
        if (pickedDates is { AnswersControl: true }
            || PackageControlRequest.MessageAnswers(pickedDates?.SuggestionCd, userPrompt))
        {
            return true;
        }

        // The front end's chip under an empty package result.
        if (string.Equals(userPrompt?.Trim(), PackageNoResults.ChangePreferences, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // The calendar answers with structured dates.
        if ((pickedDates?.DepartureDate is not null || pickedDates?.ReturnDate is not null)
            && state.FollowUpComponent?.SuggestionCd == FollowUpComponentCodes.TravelDates)
        {
            return true;
        }

        var reply = userPrompt?.Trim();

        if (string.IsNullOrEmpty(reply))
        {
            return false;
        }

        if ((state.FollowupOptions ?? []).Any(option =>
                string.Equals(option.Question?.Trim(), reply, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // The calendar answers with the picked dates as text.
        return state.FollowUpComponent?.SuggestionCd == FollowUpComponentCodes.TravelDates
            && IsoDate.IsMatch(reply);
    }

    private static readonly System.Text.RegularExpressions.Regex IsoDate =
        new(@"\b\d{4}-\d{2}-\d{2}\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    
    /// <summary>
    /// Spec 0010 step 6: the Greeting / OutOfScope handler. Returns whether the response should offer
    /// [Start a new trip] (only the resume branch, and only when no component is showing).
    /// </summary>
    private static bool HandleGreetingOrRedirect(
        ConversationState state,
        UserIntent intent,
        bool packageFlowActive,
        bool startNewTrip,
        bool affirmed,
        bool negated)
    {
        var isRedirect = intent == UserIntent.OutOfScope;

        // (a) Start a new trip: the trip is cleared and the first-visit question is shown.
        if (startNewTrip)
        {
            state.PackageState = null;
            ShowFirstVisit(state, ConversationResume.FreshStartLine);
            return false;
        }

        // (b) The flow is active: a line, then the pending follow-up exactly as it was.
        if (packageFlowActive)
        {
            string line;

            if (affirmed)
            {
                line = ConversationResume.AffirmLine(state.PackageState);
            }
            else if (negated)
            {
                line = ConversationResume.NegativeLine;
            }
            else
            {
                line = isRedirect
                    ? ConversationResume.RedirectLine(state.PackageState, withRecap: true)
                    : ConversationResume.GreetingLine(state.PackageState, state.ResumeCount);

                if (ConversationResume.Closing(state) == ConversationResume.ClosingMode.NothingPending)
                {
                    line += ConversationResume.OpenQuestionSuffix;
                }
            }

            state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
            state.ResumeCount++;
            state.ResumesPackage = true;

            return state.FollowUpComponent == null;
        }

        // (c) Not active, but a searched trip exists (e.g. after a resort question): recap, keep the
        // resort chips, and do not mark the trip active.
        if (state.PackageState?.PackageSearched == true)
        {
            state.GreetingResponse = new GreetingResponse
            {
                SummaryMessage = isRedirect
                    ? ConversationResume.RedirectLine(state.PackageState, withRecap: true)
                    : ConversationResume.GreetingLine(state.PackageState, state.ResumeCount)
            };
            state.ResumeCount++;

            return false;
        }

        // (d) Otherwise: today's first-visit welcome, or the redirect steering back to packages with the
        // trending destinations to pick from.
        if (isRedirect)
        {
            ShowReplyOnly(state, ConversationResume.RedirectLine(null, withRecap: false));
            state.FollowUpQuestion = ConversationResume.TrendingQuestion;
            state.FollowupOptions = PackageVocabulary.TrendingDestinations
                .Select(destination => new FollowupOptions { Question = destination })
                .ToList();
        }
        else
        {
            ShowFirstVisit(state, null);
        }

        return false;
    }

    /// <summary>
    /// Spec 0013 section 4.2: the service topic handler. The reply is the catalogue text, verbatim; it
    /// mirrors <see cref="HandleGreetingOrRedirect"/>'s branches so the conversation never dead-ends,
    /// and never clears or changes the trip. Returns whether the response should offer [Start a new trip].
    /// </summary>
    private static bool HandleServiceRedirect(
        ConversationState state,
        ServiceTopic topic,
        bool packageFlowActive,
        ServiceRedirectSettings settings)
    {
        var line = ServiceRedirects.Reply(topic, settings);

        // (b) The flow is active: the reply, then the pending follow-up exactly as it was. Deliberately
        // no "Back to {Recap}.": the re-shown question is the way back. The open question is the only
        // text ever appended, and only when nothing else would lead on (AC25).
        if (packageFlowActive)
        {
            if (ConversationResume.Closing(state) == ConversationResume.ClosingMode.NothingPending)
            {
                line += ConversationResume.OpenQuestionSuffix;
            }

            state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
            state.ResumeCount++;
            state.ResumesPackage = true;

            return state.FollowUpComponent == null;
        }

        // (c) Not active, but a searched trip exists: the reply, and the existing chips stay.
        if (state.PackageState?.PackageSearched == true)
        {
            state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
            state.ResumeCount++;

            return false;
        }

        // (d) Otherwise: the reply alone. It shows no follow-up, so none is stored for a later turn.
        ShowReplyOnly(state, line);

        return false;
    }

    /// <summary>
    /// Spec 0014 section 4.1 cases B-D: the origin is set (when the airport is offered) and the reply is
    /// fixed copy from the catalogue, never the guest's words. With no trip the first-visit question
    /// follows; otherwise the stored follow-ups stand, and a pending package question is still answered
    /// as the package flow. Returns whether to offer [Start a new trip]: never.
    /// </summary>
    private const string OriginChoiceLine = "We fly from more than one airport there.";

    private static bool HandleOriginChange(
        ConversationState state,
        OriginRecognition recognition,
        bool packageFlowActive,
        OriginCatalog catalog)
    {
        // Several airports fit ("Hawaii"): ask which, one option each; nothing changes until one is picked.
        if (recognition.Ambiguous)
        {
            state.GreetingResponse = new GreetingResponse { SummaryMessage = OriginChoiceLine };
            state.FollowUpQuestion = OriginChangeRequest.ChoiceQuestion;
            state.FollowupOptions = recognition.Choices!
                .Select(choice => new FollowupOptions { Question = catalog.Display(choice.Code) })
                .ToList();
            state.FollowUpComponent = null;
            state.ResumesPackage = false;
            return false;
        }

        // The question is answered: it is not shown again.
        if (string.Equals(state.FollowUpQuestion, OriginChangeRequest.ChoiceQuestion, StringComparison.Ordinal))
        {
            state.FollowUpQuestion = string.Empty;
            state.FollowupOptions = [];
            state.FollowUpComponent = null;
        }

        string line;

        if (recognition.Match is { } match)
        {
            state.OriginCode = match.Code;
            line = $"You're all set! You're now flying from {catalog.Display(match.Code)}.";
        }
        else
        {
            line = $"Sorry, we don't offer departures from that airport yet. You're still flying from {catalog.Display(state.OriginCode!)}.";
        }

        // (C) No trip: the first-visit question, so the reply leads on.
        if (recognition.Found && state.PackageState is null)
        {
            ShowFirstVisit(state, line);
            return false;
        }

        // (B, D) The stored follow-ups stand.
        state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
        state.ResumesPackage = packageFlowActive;

        return false;
    }

    /// <summary>
    /// The passport answer (<see cref="TravelDocuments"/>) outside an active trip; during one it is a General
    /// side question with a fixed answer instead. The trip is never changed: a searched trip's chips stay,
    /// and with no trip the trending destinations lead on to a package.
    /// </summary>
    private static bool HandlePassportQuestion(ConversationState state, string line)
    {
        if (state.PackageState?.PackageSearched == true)
        {
            state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
            state.ResumeCount++;

            return false;
        }

        ShowReplyOnly(state, line);
        state.FollowUpQuestion = ConversationResume.TrendingQuestion;
        state.FollowupOptions = PackageVocabulary.TrendingDestinations
            .Select(destination => new FollowupOptions { Question = destination })
            .ToList();

        return false;
    }

    /// <summary>A static or out-of-scope reply with no trip to resume: the line, and no follow-up stored.</summary>
    private static void ShowReplyOnly(ConversationState state, string line)
    {
        state.GreetingResponse = new GreetingResponse { SummaryMessage = line };
        state.FollowUpQuestion = string.Empty;
        state.FollowupOptions = [];
        state.FollowUpComponent = null;
    }

    private static void ShowFirstVisit(ConversationState state, string? summaryOverride)
    {
        var greetingResponse = BuildGreetingResponse();

        if (summaryOverride is not null)
        {
            greetingResponse.SummaryMessage = summaryOverride;
        }

        state.GreetingResponse = greetingResponse;

        state.FollowUpQuestion = greetingResponse.FollowUpQuestion;

        state.FollowupOptions =
            greetingResponse.FollowUpOptions
                .Select(x => new FollowupOptions { Question = x })
                .ToList();

        // Spec 0005 E13: the Greeting gets no component.
        state.FollowUpComponent = null;
    }

    private static GreetingResponse BuildGreetingResponse()
    {
        return new GreetingResponse
        {   
            SummaryMessage =
                "Welcome! Great to have you here.",

            FollowUpQuestion =
                "Tell me a little about the kind of beach vacation you're in the mood for.",

            FollowUpOptions =
            [
                "A relaxing escape",
                "A family adventure",
                "An adults-only",
                "Something different"
            ]
        };
    }


}