using Content.IntegrationTests.Pair;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14;

/// <summary>
/// The integration ticker ignores SetGamePreset, so tests that depend on the running mode (Working Joes only
/// convert and meld in Colony Fall) set <see cref="GameTicker.CurrentPreset"/> directly.
/// </summary>
public static class CMUTestPreset
{
    /// <summary>Sets the preset and returns the previous one, so a clean pair can be given it back.</summary>
    public static async Task<GamePresetPrototype?> Set(TestPair pair, string? preset)
    {
        GamePresetPrototype? previous = null;
        await pair.Server.WaitPost(() => previous = Swap(pair, preset == null
            ? null
            : pair.Server.ResolveDependency<IPrototypeManager>().Index<GamePresetPrototype>(preset)));
        return previous;
    }

    public static async Task Restore(TestPair pair, GamePresetPrototype? previous)
    {
        await pair.Server.WaitPost(() => Swap(pair, previous));
    }

    private static GamePresetPrototype? Swap(TestPair pair, GamePresetPrototype? preset)
    {
        var ticker = pair.Server.System<GameTicker>();
        var previous = ticker.CurrentPreset;
        typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!.SetValue(ticker, preset);
        return previous;
    }
}
