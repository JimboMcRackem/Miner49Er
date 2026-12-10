using System;
using System.Collections.Generic;

namespace Miner49er.Core;

/// <summary>Mobile boss of the floor-51 arena. Hunts the nearest alive miner along the shortest
/// open route (through water and floor, never rock), one cardinal step per cooldown. Speed is
/// terrain-dependent: slow on dry floor, medium in shallow water, fast in deep water. Immune to
/// drowning. Takes several blast hits: each one makes it flash (briefly invulnerable) and
/// angrier, so it moves faster for the rest of the fight.</summary>
public sealed class Octopus
{
    public GridPos Pos          { get; private set; }
    public double  MoveCooldown { get; private set; }
    public int     Hp           { get; private set; }
    public int     MaxHp        { get; }
    public double  InvulRemaining { get; private set; }
    public bool    Flashing => InvulRemaining > 0;

    public const double LandCooldown    = 2.0;   // seconds/move on Floor
    public const double ShallowCooldown = 1.0;   // seconds/move on ShallowWater
    public const double DeepCooldown    = 0.4;   // seconds/move on DeepWater
    public const double HurtInvulSeconds = 2.0;  // after a hit, further blasts do nothing for this long
    public const double EnragePerHit    = 0.12;  // each hit takes this share off its move cooldown
    public const double MaxEnrage       = 0.55;  // ...down to at most this much faster

    /// <summary>Hit points for a party: 5, plus 2 for each extra miner.</summary>
    public static int HpFor(int players) => 5 + 2 * Math.Max(0, players - 1);

    public Octopus(GridPos pos, int hp = 5)
    {
        Pos          = pos;
        Hp = MaxHp   = Math.Max(1, hp);
        MoveCooldown = LandCooldown;
    }

    /// <summary>A blast caught it. Returns true if that hit killed it.</summary>
    public bool Hurt()
    {
        if (Flashing) return false;
        Hp--;
        InvulRemaining = HurtInvulSeconds;
        return Hp <= 0;
    }

    public double CooldownOn(TileType t) =>
        CooldownFor(t) * (1 - Math.Min(MaxEnrage, EnragePerHit * (MaxHp - Hp)));

    public void Advance(double dt, TileGrid grid, IEnumerable<Miner> miners)
    {
        if (InvulRemaining > 0) InvulRemaining = Math.Max(0, InvulRemaining - dt);
        MoveCooldown -= dt;
        if (MoveCooldown > 0) return;

        if (NextStepTowardNearestMiner(grid, miners) is { } step) Pos = step;
        MoveCooldown = CooldownOn(grid.Get(Pos));
    }

    private static readonly (int X, int Y)[] Steps = { (0, 1), (1, 0), (0, -1), (-1, 0) };

    // Breadth-first search out from the octopus; the first live miner reached is the nearest by
    // route, and the step taken is the first one on that route. Deterministic (fixed neighbour
    // order) so host replays agree.
    private GridPos? NextStepTowardNearestMiner(TileGrid grid, IEnumerable<Miner> miners)
    {
        var targets = new HashSet<GridPos>();
        foreach (var m in miners)
            if (m.Alive) targets.Add(m.Pos);
        if (targets.Count == 0 || targets.Contains(Pos)) return null;

        var firstStep = new Dictionary<GridPos, GridPos>();
        var queue = new Queue<GridPos>();
        foreach (var (sx, sy) in Steps)
        {
            var n = new GridPos(Pos.X + sx, Pos.Y + sy);
            if (!Passable(n, grid) || firstStep.ContainsKey(n)) continue;
            firstStep[n] = n;
            queue.Enqueue(n);
        }
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            if (targets.Contains(p)) return firstStep[p];
            foreach (var (sx, sy) in Steps)
            {
                var n = new GridPos(p.X + sx, p.Y + sy);
                if (n == Pos || !Passable(n, grid) || firstStep.ContainsKey(n)) continue;
                firstStep[n] = firstStep[p];
                queue.Enqueue(n);
            }
        }
        return null;   // nobody reachable: wait
    }

    private static bool Passable(GridPos p, TileGrid grid) =>
        grid.InBounds(p) &&
        grid.Get(p) is TileType.Floor or TileType.ShallowWater
                     or TileType.DeepWater or TileType.Plank;

    public static double CooldownFor(TileType t) => t switch
    {
        TileType.DeepWater    => DeepCooldown,
        TileType.ShallowWater => ShallowCooldown,
        _                     => LandCooldown,
    };
}
