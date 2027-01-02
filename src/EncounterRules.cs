using System;
using System.Collections.Generic;
using System.Linq;

namespace DamageMeter;

internal static class EncounterRules
{
    public static bool ShouldShow(bool open, bool hideIdle, bool gameCombat, bool sessionActive, bool pinned)
        => open && (pinned || !hideIdle || gameCombat || sessionActive);

    // Recovery ticks and combat flags can persist through long cutscenes.
    public static bool ShouldSplit(DateTime? lastHit, DateTime now, int gapSeconds)
        => gapSeconds > 0 && lastHit.HasValue && (now - lastHit.Value).TotalSeconds >= gapSeconds;

    public static CombatSession? LastFight(IEnumerable<CombatSession> history)
        => history.LastOrDefault(s => !s.IsSummary);

    // PvE LB1/2 and job-specific LB3. Independent of localized ActionCategory names.
    public static bool KnownLimitBreak(uint id) => id is
        (>= 197 and <= 208) or (>= 4238 and <= 4248) or 7861 or 7862
        or 17105 or 17106 or 24858 or 24859 or 34866 or 34867;
}

internal sealed class CombatClock
{
    private long? _endMs;
    private bool _inCombat;

    public void Update(bool inCombat, long now)
    {
        if (inCombat && !_inCombat)
        {
            ContinueGroup = _endMs.HasValue && now - _endMs.Value < 30_000;
            _endMs = null;
        }
        else if (!inCombat && _inCombat)
        {
            _endMs = now;
        }
        _inCombat = inCombat;
    }

    public bool KeepVisible(long now)
    {
        return _endMs.HasValue && now - _endMs.Value < 60_000;
    }

    public bool ContinueGroup { get; private set; }
}
