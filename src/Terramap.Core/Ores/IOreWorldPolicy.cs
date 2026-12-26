using Terramap.Core.Model;

namespace Terramap.Core.Ores;

public enum OreWorldVerdictStatus
{
    Unconfirmed = 0,
    Confirmed = 1,
}

/// <summary>
/// A world-level ore-family verdict. It is provenance metadata only: it never
/// creates, removes, or relabels the coordinate-based Ore markers.
/// </summary>
public sealed record OreWorldVerdict(
    OreWorldVerdictStatus Status,
    string? OreFamily,
    string ReasonCode,
    string Message)
{
    public static OreWorldVerdict Unconfirmed(string reasonCode, string message) =>
        new(OreWorldVerdictStatus.Unconfirmed, null, reasonCode, message);
}

public interface IOreWorldPolicy
{
    string PolicyId { get; }

    OreWorldVerdict Evaluate(WorldHeader header);
}

/// <summary>
/// Application-level guard for the version restriction agreed for stage 2:
/// Confirmed verdicts are never allowed before file version 279, no matter
/// which policy is injected.
/// </summary>
public static class OreWorldPolicyGate
{
    public const uint MinimumConfirmedFileVersion = 279;

    public static OreWorldVerdict ApplyVersionGate(OreWorldVerdict verdict, uint fileVersion)
    {
        if (fileVersion < MinimumConfirmedFileVersion && verdict.Status == OreWorldVerdictStatus.Confirmed)
        {
            return OreWorldVerdict.Unconfirmed(
                "VersionBelow279",
                $"World-level ore choice is unconfirmed for world file versions below {MinimumConfirmedFileVersion}.");
        }

        if (verdict.Status == OreWorldVerdictStatus.Confirmed && string.IsNullOrWhiteSpace(verdict.OreFamily))
        {
            return OreWorldVerdict.Unconfirmed(
                "MissingOreFamily",
                "A confirmed world-level ore verdict must provide an ore family.");
        }

        if (verdict.Status == OreWorldVerdictStatus.Unconfirmed)
            return verdict with { OreFamily = null };

        return verdict;
    }
}

