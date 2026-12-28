namespace LinkBraid.Core.Health;

public enum LineState { Offline, Checking, Online, NoInternet }

/// <summary>Turns probe results into "is this line working?".</summary>
public sealed class LineHealth
{
    private const int FailuresToGoDown = 3;
    private const int SuccessesToComeBack = 5;

    private int _failures;
    private int _successes;
    private int _successesNeeded = 1;

    public LineState State { get; private set; } = LineState.Offline;

    /// <summary>
    /// Safe to send traffic to. A line that went down shows as online after one good probe, but is not used until it has answered five in a row.
    /// </summary>
    public bool IsUsable => State == LineState.Online && _successesNeeded == 0;

    /// <summary>The state may be about to change, so probe quickly.</summary>
    public bool IsUnsettled => State switch
    {
        LineState.Checking => true,
        LineState.Online => _failures > 0 || !IsUsable,
        LineState.NoInternet => _successes > 0,
        _ => false,
    };

    public void Connected()
    {
        State = LineState.Checking;
        _failures = _successes = 0;
    }

    public void Disconnected()
    {
        if (State != LineState.Offline) _successesNeeded = SuccessesToComeBack;
        State = LineState.Offline;
    }

    public void Record(bool good)
    {
        if (State == LineState.Offline) return;
        if (good) RecordSuccess();
        else RecordFailure();
    }

    private void RecordSuccess()
    {
        _failures = 0;
        _successes++;
        if (_successes >= _successesNeeded) _successesNeeded = 0;
        if (State == LineState.Checking || _successesNeeded == 0) State = LineState.Online;
    }

    private void RecordFailure()
    {
        _successes = 0;
        _failures++;
        if (_failures < FailuresToGoDown) return;
        State = LineState.NoInternet;
        _successesNeeded = SuccessesToComeBack;
    }
}
