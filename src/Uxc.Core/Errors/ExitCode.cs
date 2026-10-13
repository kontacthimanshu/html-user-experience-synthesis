namespace Uxc.Core.Errors;

/// <summary>The <c>uxc</c> process exit codes (contracts/cli.md §8).</summary>
public enum ExitCode
{
    /// <summary>0 — success; for <c>compile</c>/<c>validate</c>, the run was accepted.</summary>
    Success = 0,

    /// <summary>1 — completed but not accepted: fidelity below threshold or a hard-gate failure; differences reported.</summary>
    NotAccepted = 1,

    /// <summary>2 — input unreadable or refused (format, size, corrupt PXR).</summary>
    InputRefused = 2,

    /// <summary>3 — region-ledger invariant violated: a region would have been silently lost (internal defect).</summary>
    LedgerViolation = 3,

    /// <summary>4 — invalid request: arguments, config, rules or overrides schema.</summary>
    InvalidRequest = 4,

    /// <summary>5 — required environment unavailable: pinned Chrome or OCR traineddata missing.</summary>
    EnvironmentUnavailable = 5,

    /// <summary>6 — internal error.</summary>
    InternalError = 6,
}

/// <summary>Exit-code ordering and mapping.</summary>
public static class ExitCodes
{
    /// <summary>
    /// Severity rank used when several conditions occur: "the most severe wins,
    /// 6 &gt; 3 &gt; 5 &gt; 2 &gt; 4 &gt; 1 &gt; 0" (contracts/cli.md §8). The order is not numeric.
    /// </summary>
    public static int Severity(ExitCode code) => code switch
    {
        ExitCode.InternalError => 6,
        ExitCode.LedgerViolation => 5,
        ExitCode.EnvironmentUnavailable => 4,
        ExitCode.InputRefused => 3,
        ExitCode.InvalidRequest => 2,
        ExitCode.NotAccepted => 1,
        ExitCode.Success => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown exit code."),
    };

    /// <summary>The most severe of <paramref name="codes"/>, or <see cref="ExitCode.Success"/> when there are none.</summary>
    public static ExitCode MostSevere(IEnumerable<ExitCode> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        ExitCode worst = ExitCode.Success;
        foreach (ExitCode code in codes)
        {
            if (Severity(code) > Severity(worst))
            {
                worst = code;
            }
        }

        return worst;
    }

    /// <summary>The exit code for an exception: its own for a <see cref="UxcException"/>, otherwise <see cref="ExitCode.InternalError"/>.</summary>
    public static ExitCode For(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is UxcException uxc ? uxc.ExitCode : ExitCode.InternalError;
    }
}
