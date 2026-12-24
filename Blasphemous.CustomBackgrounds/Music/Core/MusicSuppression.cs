using System;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// What the adapter actually established. Only Applied can make the coordinator report
// SuppressionApplied=true, and only Released confirms that a withdrawal completed.
internal enum MusicSuppressionOutcome
{
    NotArmed,
    Applied,
    Released,
    Failed,
    Unknown,
}

// Identifies exactly one activated custom-music ownership generation. It deliberately carries no
// gain, volume, bus, event, parameter, playback or custom-channel target.
internal sealed class MusicSuppressionRequest
{
    public MusicSuppressionRequest(string backgroundId, long generation)
    {
        if (string.IsNullOrEmpty(backgroundId))
        {
            throw new ArgumentException("A suppression request needs the owning background id.", nameof(backgroundId));
        }

        if (generation <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(generation), "A suppression request needs a positive owner generation.");
        }

        BackgroundId = backgroundId;
        Generation = generation;
    }

    public string BackgroundId { get; private set; }

    public long Generation { get; private set; }
}

internal sealed class MusicSuppressionResult
{
    private MusicSuppressionResult(MusicSuppressionOutcome outcome, string detail)
    {
        Outcome = outcome;
        Detail = detail;
    }

    public MusicSuppressionOutcome Outcome { get; private set; }

    // Optional adapter-supplied diagnostic. The coordinator treats it as telemetry only.
    public string Detail { get; private set; }

    // A supplied adapter has no actuator wired and introduced no controls. The production default
    // has no adapter at all, so its policy-only path never calls an adapter or returns this result.
    public static MusicSuppressionResult NotArmed(string detail = null)
    {
        return new MusicSuppressionResult(MusicSuppressionOutcome.NotArmed, detail);
    }

    // Suppress only: verified that this request's per-source controls are engaged.
    public static MusicSuppressionResult Applied(string detail = null)
    {
        return new MusicSuppressionResult(MusicSuppressionOutcome.Applied, detail);
    }

    // Release only: verified that no control introduced for this request remains engaged.
    public static MusicSuppressionResult Released(string detail = null)
    {
        return new MusicSuppressionResult(MusicSuppressionOutcome.Released, detail);
    }

    // The attempted operation was not confirmed. The coordinator reports Applied=null rather
    // than guessing whether a partial control was introduced.
    public static MusicSuppressionResult Failure(string detail = null)
    {
        return new MusicSuppressionResult(MusicSuppressionOutcome.Failed, detail);
    }

    public static MusicSuppressionResult Unknown(string detail = null)
    {
        return new MusicSuppressionResult(MusicSuppressionOutcome.Unknown, detail);
    }
}

// Narrow, engine-independent actuator boundary. It exists so policy and failure handling can be
// proved deterministically; it is not evidence that a production per-source actuator exists.
//
// A production implementation may only be wired after running-game evidence identifies original
// music carrier(s) and proves that this exact control covers their output without affecting any
// other audio. It may only control each original-music source's own emitters (or dedicated routed
// groups owned exclusively by those sources). It must not mute, attenuate, pause or stop a shared
// music bus, master, all Studio events, or the custom channel. It must not alter custom output or
// independent gain. It must not snapshot/restore engine levels or parameters, restart/replay an
// event, or otherwise interfere with normal event advance, parameters, stopping, releasing and
// replacement. Suppression is a request to withhold only the original-music sources; release only
// withdraws controls this feature introduced for the same request.
//
// The coordinator calls these methods synchronously on its main thread and catches exceptions.
// Implementations must not call back into the coordinator and must scope controls by request.
internal interface IMusicSuppressionAdapter
{
    MusicSuppressionResult Suppress(MusicSuppressionRequest request);

    MusicSuppressionResult Release(MusicSuppressionRequest request);
}

// Pure control policy. The coordinator decides when the ownership/playback gate changes; this
// class turns only those edges into suppress/release requests and interprets reported outcomes.
// It never reads custom-channel level and never retries an operation on its own.
internal sealed class MusicSuppressionPolicy
{
    private readonly IMusicSuppressionAdapter _adapter;
    private bool _gateOpen;
    private bool _outstandingRequest;
    private bool _withdrawalUnconfirmed;
    private string _earliestUnconfirmedWithdrawalDetail;
    private MusicSuppressionRequest _activeRequest;
    private bool? _applied = false;
    private string _state = "not-permitted";
    private string _operation;
    private string _outcome;
    private string _detail;
    private bool _success = true;

    public MusicSuppressionPolicy(IMusicSuppressionAdapter adapter)
    {
        _adapter = adapter;
    }

    // True only while an adapter explicitly confirmed suppression for the active generation and
    // no earlier withdrawal remains unconfirmed. False means no controls were engaged or they
    // were confirmed released. Null means the overall actual state is unknown.
    public bool? Applied
    {
        get { return _applied; }
    }

    public string State
    {
        get { return _state; }
    }

    public string Operation
    {
        get { return _operation; }
    }

    public string Outcome
    {
        get { return _outcome; }
    }

    public string Detail
    {
        get { return _detail; }
    }

    // True only when the gate operation completed without an unresolved suppression failure:
    // not-permitted, confirmed applied or confirmed released. In particular, requesting
    // suppression but getting NotArmed (or the production default) is not a success.
    public bool Success
    {
        get { return _success; }
    }

    // permitted is the ownership/playback gate only. It is independent of game-owned temporary
    // ducking/muting of the custom channel. Repeated calls are idempotent and issue no new work.
    public void Observe(bool permitted, string backgroundId, long? generation)
    {
        if (permitted)
        {
            // Validate and construct before touching any policy state. An invalid owner identity
            // or generation throws with the previous gate, telemetry and request left intact.
            MusicSuppressionRequest request = new MusicSuppressionRequest(backgroundId, generation ?? 0);
            if (!_gateOpen)
            {
                _gateOpen = true;
                Open(request);
            }

            return;
        }

        _gateOpen = false;
        if (_outstandingRequest)
        {
            Withdraw();
            return;
        }

        _operation = null;
        _outcome = null;
        if (_applied != false)
        {
            // An earlier release was not confirmed. Keep Applied=null and its failure state;
            // there is no unresolved request handle to retry from the gate alone.
            return;
        }

        _state = "not-permitted";
        _detail = "no playing or naturally completed Once owner with a true suppression request";
        _success = true;
    }

    private void Open(MusicSuppressionRequest request)
    {
        _operation = null;
        _outcome = null;
        _success = true;

        if (_adapter == null)
        {
            // Production default: policy-only. No actuator is called and no control is claimed.
            _activeRequest = null;
            _outstandingRequest = false;
            _applied = false;
            _state = "permitted-policy-only";
            _outcome = OutcomeText(MusicSuppressionOutcome.NotArmed);
            _success = false;
            _detail = "no per-source suppression adapter is installed; the gate permits policy only, no control request was issued and suppression was not applied";
            return;
        }

        _operation = "suppress";
        _activeRequest = request;
        MusicSuppressionResult result;
        try
        {
            result = _adapter.Suppress(_activeRequest);
        }
        catch (Exception ex)
        {
            MarkSuppressUnknown("suppression adapter threw during suppress: " + ex.GetType().Name + ": " + ex.Message);
            return;
        }

        if (result == null)
        {
            MarkSuppressUnknown("suppression adapter returned no suppress result");
            return;
        }

        switch (result.Outcome)
        {
            case MusicSuppressionOutcome.NotArmed:
                if (_withdrawalUnconfirmed)
                {
                    _activeRequest = null;
                    _outstandingRequest = false;
                    _applied = null;
                    _state = "not-armed-withdrawal-unconfirmed";
                    _outcome = OutcomeText(MusicSuppressionOutcome.NotArmed);
                    _success = false;
                    _detail = WithEarlierWithdrawalDetail(WithAdapterDetail("the adapter reported not armed for this owner generation and introduced no new suppression control; the suppression request was not applied, and an earlier withdrawal remains unconfirmed, so overall Applied is unknown", result.Detail));
                    return;
                }

                _activeRequest = null;
                _outstandingRequest = false;
                _applied = false;
                _state = "not-armed";
                _outcome = OutcomeText(MusicSuppressionOutcome.NotArmed);
                _success = false;
                _detail = WithAdapterDetail("the installed adapter reported not armed; requested suppression was not applied and it introduced no suppression control", result.Detail);
                return;

            case MusicSuppressionOutcome.Applied:
                _outstandingRequest = true;
                _outcome = OutcomeText(MusicSuppressionOutcome.Applied);
                if (_withdrawalUnconfirmed)
                {
                    // A new confirmation cannot prove that controls from an older, different
                    // request are gone. Keep the overall state unknown rather than claiming true.
                    _applied = null;
                    _state = "applied-withdrawal-unconfirmed";
                    _success = false;
                    _detail = WithEarlierWithdrawalDetail(WithAdapterDetail("the adapter confirmed suppression for this owner generation, but an earlier withdrawal remains unconfirmed; overall suppression is unknown and is not reported as applied", result.Detail));
                    return;
                }

                _applied = true;
                _state = "applied";
                _detail = WithAdapterDetail("per-source suppression is confirmed for this owner generation; custom playback remains independently owned and its output is not controlled by this gate", result.Detail);
                return;

            case MusicSuppressionOutcome.Failed:
                _outstandingRequest = true;
                _applied = null;
                _outcome = OutcomeText(MusicSuppressionOutcome.Failed);
                _success = false;
                if (_withdrawalUnconfirmed)
                {
                    _state = "suppress-failed-withdrawal-unconfirmed";
                    _detail = WithEarlierWithdrawalDetail(WithAdapterDetail("the suppression adapter reported failure for a newer owner generation; actual suppression for that request is not confirmed, and an earlier withdrawal remains unconfirmed, so overall Applied is unknown", result.Detail));
                    return;
                }

                _state = "suppress-failed";
                _detail = WithAdapterDetail("the suppression adapter reported failure; actual suppression is not confirmed and a withdrawal will be requested when the gate closes", result.Detail);
                return;

            case MusicSuppressionOutcome.Unknown:
                MarkSuppressUnknown(WithAdapterDetail("the suppression adapter could not establish whether suppression was applied", result.Detail));
                return;

            default:
                MarkSuppressUnknown("suppression adapter returned " + result.Outcome + " for suppress, which is not a valid suppress outcome");
                return;
        }
    }

    private void Withdraw()
    {
        MusicSuppressionRequest request = _activeRequest;
        _activeRequest = null;
        _outstandingRequest = false;
        _operation = "release";
        _outcome = null;
        _success = true;

        if (_adapter == null)
        {
            // Unreachable with the read-only adapter field: no adapter means no outstanding call.
            MarkWithdrawalUnknown(MusicSuppressionOutcome.Unknown, "no suppression adapter is installed while a suppression withdrawal was outstanding");
            return;
        }

        MusicSuppressionResult result;
        try
        {
            result = _adapter.Release(request);
        }
        catch (Exception ex)
        {
            MarkWithdrawalUnknown(MusicSuppressionOutcome.Unknown, "suppression adapter threw during release: " + ex.GetType().Name + ": " + ex.Message);
            return;
        }

        if (result == null)
        {
            MarkWithdrawalUnknown(MusicSuppressionOutcome.Unknown, "suppression adapter returned no release result");
            return;
        }

        switch (result.Outcome)
        {
            case MusicSuppressionOutcome.Released:
                _outcome = OutcomeText(MusicSuppressionOutcome.Released);
                if (_withdrawalUnconfirmed)
                {
                    // Release is scoped to this request. It cannot confirm an older request's
                    // controls are gone, so the earlier unknown state remains sticky.
                    _applied = null;
                    _state = "released-withdrawal-unconfirmed";
                    _success = false;
                    _detail = WithEarlierWithdrawalDetail(WithAdapterDetail("the adapter confirmed withdrawal for this owner generation, but an earlier withdrawal remains unconfirmed; overall suppression is still unknown", result.Detail));
                    return;
                }

                _applied = false;
                _state = "released";
                _success = true;
                _detail = WithAdapterDetail("the adapter confirmed that controls introduced for this owner generation were withdrawn; no engine snapshot was restored and custom playback was not restarted", result.Detail);
                return;

            case MusicSuppressionOutcome.Failed:
                MarkWithdrawalUnknown(MusicSuppressionOutcome.Failed, WithAdapterDetail("the suppression adapter reported failure while releasing; whether controls remain is unknown, so Applied is not true", result.Detail));
                return;

            case MusicSuppressionOutcome.Unknown:
                MarkWithdrawalUnknown(MusicSuppressionOutcome.Unknown, WithAdapterDetail("the suppression adapter could not establish whether controls were withdrawn", result.Detail));
                return;

            default:
                MarkWithdrawalUnknown(MusicSuppressionOutcome.Unknown, "suppression adapter returned " + result.Outcome + " for release, which cannot confirm withdrawal; actual suppression is unknown");
                return;
        }
    }

    private void MarkSuppressUnknown(string detail)
    {
        bool earlierWithdrawalUnconfirmed = _withdrawalUnconfirmed;
        _outstandingRequest = true;
        _applied = null;
        _state = earlierWithdrawalUnconfirmed ? "suppress-unknown-withdrawal-unconfirmed" : "suppress-unknown";
        _outcome = OutcomeText(MusicSuppressionOutcome.Unknown);
        _success = false;
        _detail = earlierWithdrawalUnconfirmed ? WithEarlierWithdrawalDetail(detail) : detail;
    }

    private void MarkWithdrawalUnknown(MusicSuppressionOutcome? outcome, string detail)
    {
        bool earlierWithdrawalUnconfirmed = _withdrawalUnconfirmed;
        _applied = null;
        // Sticky: no later request's confirmation can establish that this request's controls
        // were withdrawn. Policy reports the residual uncertainty and does not retry on its own.
        _withdrawalUnconfirmed = true;
        if (!earlierWithdrawalUnconfirmed)
        {
            // Keep the complete first diagnostic as the anchor for every later sticky report.
            _earliestUnconfirmedWithdrawalDetail = detail;
            _state = outcome == MusicSuppressionOutcome.Failed ? "release-failed" : "release-unknown";
            _detail = detail;
        }
        else
        {
            _state = outcome == MusicSuppressionOutcome.Failed ? "release-failed-withdrawal-unconfirmed" : "release-unknown-withdrawal-unconfirmed";
            _detail = WithEarlierWithdrawalDetail(detail);
        }

        _outcome = OutcomeText(outcome ?? MusicSuppressionOutcome.Unknown);
        _success = false;
    }

    private string WithEarlierWithdrawalDetail(string detail)
    {
        if (string.IsNullOrEmpty(_earliestUnconfirmedWithdrawalDetail))
        {
            return detail;
        }

        return detail + "; earliest unconfirmed withdrawal remains: " + _earliestUnconfirmedWithdrawalDetail;
    }

    private static string OutcomeText(MusicSuppressionOutcome outcome)
    {
        switch (outcome)
        {
            case MusicSuppressionOutcome.NotArmed:
                return "not-armed";
            case MusicSuppressionOutcome.Applied:
                return "applied";
            case MusicSuppressionOutcome.Released:
                return "released";
            case MusicSuppressionOutcome.Failed:
                return "failed";
            default:
                return "unknown";
        }
    }

    private static string WithAdapterDetail(string message, string adapterDetail)
    {
        return string.IsNullOrEmpty(adapterDetail) ? message : message + "; adapter detail: " + adapterDetail;
    }
}
