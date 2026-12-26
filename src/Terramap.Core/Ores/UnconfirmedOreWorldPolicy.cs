using Terramap.Core.Model;

namespace Terramap.Core.Ores;

/// <summary>
/// Default policy for stage 2. It never manufactures a world-level ore family.
/// Below file version 279 the reason is the version gate; at 279+ there is
/// still no verified public coefficient table configured here.
/// </summary>
public sealed class UnconfirmedOreWorldPolicy : IOreWorldPolicy
{
    public string PolicyId => "unconfirmed";

    public OreWorldVerdict Evaluate(WorldHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);

        if (header.FileVersion < OreWorldPolicyGate.MinimumConfirmedFileVersion)
        {
            return OreWorldVerdict.Unconfirmed(
                "VersionBelow279",
                "World-level ore choice is unconfirmed for world file versions below 279.");
        }

        return OreWorldVerdict.Unconfirmed(
            "NoVerifiedConstants",
            "No verified public coefficient table is configured for this version; world-level ore choice remains unconfirmed.");
    }
}

