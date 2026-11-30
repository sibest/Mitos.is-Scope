using MitosScope.Core.Api;

namespace MitosScope.Core.Stats;

/// <summary>
/// The battle pass with some experience not credited yet added on top (the live life's pass XP, or
/// the last life's until /v1/battlepass includes it). All experience values are cumulative for the
/// season, like season_exp. With no extra experience it's exactly what the API says.
/// </summary>
public sealed record BattlePassProgress
{
    /// <summary>season_exp + the uncredited experience.</summary>
    public long Exp { get; init; }
    /// <summary>season_exp as the API sends it (already credited).</summary>
    public long CreditedExp { get; init; }
    public long Extra => Exp - CreditedExp;

    public long Level { get; init; }
    public long LevelStartExp { get; init; }
    /// <summary>-1 when the pass is finished.</summary>
    public long NextLevel { get; init; }
    public long NextLevelExp { get; init; }
    public long MaxLevel { get; init; }
    public long MaxExp { get; init; }

    public bool IsFinished => NextLevel < 0;

    /// <summary>Experience inside the current level and the size of the level.</summary>
    public long LevelExp => Exp - LevelStartExp;
    public long LevelSize => NextLevelExp - LevelStartExp;

    /// <summary>0-1 inside the current level (with the extra experience); 1 when finished.</summary>
    public double LevelFraction => IsFinished ? 1 : Fraction(Exp - LevelStartExp, LevelSize);

    /// <summary>
    /// 0-1 inside the current level with only the credited experience. Lower than <see cref="LevelFraction"/>
    /// while experience is pending; 0 when the pending experience already reaches a new level.
    /// </summary>
    public double CreditedLevelFraction => IsFinished && Extra == 0 ? 1 : Fraction(CreditedExp - LevelStartExp, LevelSize);

    public double TotalFraction => Fraction(Exp, MaxExp);
    public double CreditedTotalFraction => Fraction(CreditedExp, MaxExp);

    private static double Fraction(long part, long whole) => whole > 0 ? Math.Clamp((double)part / whole, 0, 1) : 0;

    /// <summary>
    /// The pass with <paramref name="extraExp"/> added. The level is recomputed from the "levels"
    /// list, so live experience can cross levels before the game credits it.
    /// </summary>
    public static BattlePassProgress From(BattlePassInfo b, double extraExp)
    {
        var extra = (long)Math.Round(Math.Max(0, extraExp));
        var exp = b.SeasonExp + extra;
        var levels = b.Levels;

        long level = b.SeasonLevel, start = b.LevelStartExp, next = b.NextLevel, nextExp = b.NextLevelExp;
        if (extra > 0 && levels.Count > 0)
        {
            level = 0; start = 0; next = -1; nextExp = 0;
            foreach (var l in levels.OrderBy(l => l.Exp))
            {
                if (l.Exp <= exp)
                {
                    level = l.Level;
                    start = l.Exp;
                }
                else
                {
                    next = l.Level;
                    nextExp = l.Exp;
                    break;
                }
            }
            if (level < b.SeasonLevel) // never show less than the game says
                (level, start, next, nextExp) = (b.SeasonLevel, b.LevelStartExp, b.NextLevel, b.NextLevelExp);
        }

        return new BattlePassProgress
        {
            Exp = exp,
            CreditedExp = b.SeasonExp,
            Level = level,
            LevelStartExp = start,
            NextLevel = next,
            NextLevelExp = nextExp,
            MaxLevel = b.MaxLevel > 0 ? b.MaxLevel : levels.Count > 0 ? levels.Max(l => l.Level) : 0,
            MaxExp = b.MaxExp > 0 ? b.MaxExp : levels.Count > 0 ? levels.Max(l => l.Exp) : 0,
        };
    }
}

/// <summary>
/// Pass experience of a finished life that /v1/battlepass doesn't show yet: the game adds it to
/// season_exp when the life ends, and the next answer may still be the old one. Kept until an
/// answer's season_exp changes, or until <see cref="CreditWait"/> passed with no change (no XP given,
/// e.g. a mode that doesn't count). Thread-safe.
/// </summary>
public sealed class PendingPassExp
{
    public static readonly TimeSpan CreditWait = TimeSpan.FromSeconds(10);

    private readonly object _lock = new();
    private double _pending;
    private long _seasonExpAtDeath;
    private DateTimeOffset _since;

    public double Value { get { lock (_lock) return _pending; } }

    /// <summary>A life ended with <paramref name="passExp"/> pass XP; season_exp was <paramref name="seasonExp"/>.</summary>
    public void OnLifeEnded(double passExp, long seasonExp, DateTimeOffset now)
    {
        if (passExp <= 0)
            return;
        lock (_lock)
        {
            if (_pending <= 0)
                _seasonExpAtDeath = seasonExp; // two quick deaths: keep the first baseline
            _pending += passExp;
            _since = now;
        }
    }

    /// <summary>Feed every /v1/battlepass answer. Returns true when the pending experience was dropped.</summary>
    public bool OnBattlePass(long seasonExp, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_pending <= 0 || (seasonExp == _seasonExpAtDeath && now - _since < CreditWait))
                return false;
            _pending = 0;
            return true;
        }
    }
}
