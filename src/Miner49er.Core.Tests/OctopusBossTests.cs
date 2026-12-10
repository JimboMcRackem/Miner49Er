using System.Collections.Generic;
using System.Linq;
using Miner49er.Core;
using Xunit;

// The floor-51 boss: a maze arena with several routes, and an octopus that takes many hits.
public class OctopusBossTests
{
    // ---- Toughness ----

    [Fact]
    public void One_blast_wounds_the_octopus_but_does_not_kill_it()
    {
        var sim = new Simulation(new TileGrid(20, 20, TileType.Floor), new SimConfig());
        sim.AddOctopus(new GridPos(10, 10), hp: 5);

        sim.DetonateForTest(new GridPos(10, 10));

        Assert.NotNull(sim.Octopus);
        Assert.Equal(4, sim.Octopus!.Hp);
        Assert.True(sim.Octopus.Flashing);
    }

    [Fact]
    public void A_second_blast_while_it_flashes_does_no_harm()
    {
        var sim = new Simulation(new TileGrid(20, 20, TileType.Floor), new SimConfig());
        sim.AddOctopus(new GridPos(10, 10), hp: 5);

        sim.DetonateForTest(new GridPos(10, 10));
        sim.DetonateForTest(new GridPos(10, 10));

        Assert.Equal(4, sim.Octopus!.Hp);
    }

    [Fact]
    public void It_dies_after_its_last_hit_point()
    {
        var sim = new Simulation(new TileGrid(20, 20, TileType.Floor), new SimConfig());
        sim.AddOctopus(new GridPos(10, 10), hp: 3);

        for (int i = 0; i < 3; i++)
        {
            sim.DetonateForTest(sim.Octopus!.Pos);
            sim.Octopus?.Advance(Octopus.HurtInvulSeconds + 0.1, sim.Grid, System.Array.Empty<Miner>());
        }

        Assert.Null(sim.Octopus);
    }

    [Fact]
    public void Each_hit_makes_it_faster()
    {
        var oct = new Octopus(new GridPos(5, 5), hp: 5);
        double calm = oct.CooldownOn(TileType.ShallowWater);

        oct.Hurt();

        Assert.True(oct.CooldownOn(TileType.ShallowWater) < calm);
    }

    [Theory]
    [InlineData(1, 5)] [InlineData(2, 7)] [InlineData(4, 11)]
    public void More_players_means_more_hit_points(int players, int hp)
        => Assert.Equal(hp, Octopus.HpFor(players));

    [Fact]
    public void On_the_boss_floor_the_plant_key_throws_dynamite_when_there_is_no_wall_to_plant_on()
    {
        var grid = new TileGrid(12, 3, TileType.ImpermeableRock);
        for (int x = 1; x < 11; x++) grid.Set(new GridPos(x, 1), TileType.ShallowWater);
        var sim = new Simulation(grid, new SimConfig { PlantThrowsWhenNoWall = true });
        sim.AddMiner(1, new GridPos(1, 1));
        sim.TryMove(1, Direction.East);   // face along the channel
        sim.DrainEvents();

        Assert.True(sim.TryStartPlanting(1));
        Assert.Contains(sim.DrainEvents(), e => e is DynamiteThrown);
    }

    [Fact]
    public void Elsewhere_the_plant_key_still_does_nothing_without_a_wall()
    {
        var sim = new Simulation(new TileGrid(12, 3, TileType.Floor), new SimConfig());
        sim.AddMiner(1, new GridPos(1, 1));
        sim.DrainEvents();

        Assert.False(sim.TryStartPlanting(1));
        Assert.DoesNotContain(sim.DrainEvents(), e => e is DynamiteThrown);
    }

    // ---- Chasing through a maze ----

    [Fact]
    public void It_finds_its_way_round_a_wall_instead_of_pushing_into_it()
    {
        // A wall between octopus and miner with a gap at the far end.
        var grid = new TileGrid(9, 9, TileType.Floor);
        for (int x = 0; x < 8; x++) grid.Set(new GridPos(x, 4), TileType.ImpermeableRock);
        var oct   = new Octopus(new GridPos(2, 2), hp: 5);
        var miner = new Miner(1, new GridPos(2, 6));

        for (int i = 0; i < 40 && oct.Pos != miner.Pos; i++)
            oct.Advance(Octopus.LandCooldown + 0.01, grid, new[] { miner });

        Assert.Equal(miner.Pos, oct.Pos);
    }

    // ---- The arena ----

    private static readonly HashSet<TileType> Wadeable = new() { TileType.Floor, TileType.ShallowWater, TileType.Plank };

    private static Dictionary<GridPos, GridPos> Bfs(TileGrid g, GridPos from, ISet<GridPos>? blocked = null)
    {
        var prev = new Dictionary<GridPos, GridPos> { [from] = from };
        var q = new Queue<GridPos>();
        q.Enqueue(from);
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            foreach (var n in new[] { new GridPos(p.X + 1, p.Y), new GridPos(p.X - 1, p.Y), new GridPos(p.X, p.Y + 1), new GridPos(p.X, p.Y - 1) })
                if (g.InBounds(n) && Wadeable.Contains(g.Get(n)) && !(blocked?.Contains(n) ?? false) && prev.TryAdd(n, p))
                    q.Enqueue(n);
        }
        return prev;
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(77)]
    public void Arena_has_more_than_one_route_from_spawn_to_the_chest_and_on_to_the_exit(int seed)
    {
        var map   = MapGenerator.GenerateBossFloor(seed);
        var spawn = map.Spawns[0];
        var chest = map.Items.Single(i => i.Kind == ItemKind.BossChest).Pos;
        var exit  = map.EscapeTile!.Value;

        foreach (var (a, b) in new[] { (spawn, chest), (chest, exit) })
        {
            var prev = Bfs(map.Grid, a);
            Assert.True(prev.ContainsKey(b), $"seed {seed}: {b} unreachable from {a}");

            // Block the shortest route's corridor tiles (not the open island or landing) and
            // there must still be another way through.
            var path = new HashSet<GridPos>();
            for (var p = prev[b]; p != a; p = prev[p])
                if (map.Grid.Get(p) == TileType.ShallowWater) path.Add(p);
            Assert.True(Bfs(map.Grid, a, path).ContainsKey(b), $"seed {seed}: only one route {a} -> {b}");
        }
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void Arena_has_dead_ends_and_some_diggable_walls(int seed)
    {
        var g = MapGenerator.GenerateBossFloor(seed).Grid;
        int deadEnds = g.Positions().Count(p => g.Get(p) == TileType.ShallowWater
            && new[] { new GridPos(p.X + 1, p.Y), new GridPos(p.X - 1, p.Y), new GridPos(p.X, p.Y + 1), new GridPos(p.X, p.Y - 1) }
                .Count(n => g.InBounds(n) && Wadeable.Contains(g.Get(n))) == 1);

        Assert.True(deadEnds >= 4, $"seed {seed}: {deadEnds} dead ends");
        Assert.Contains(g.Positions(), p => g.Get(p) == TileType.Rock);
        Assert.Contains(g.Positions(), p => g.Get(p) == TileType.DeepWater);
    }

    [Fact]
    public void Arena_is_the_same_for_the_same_seed()
    {
        var a = MapGenerator.GenerateBossFloor(9).Grid;
        var b = MapGenerator.GenerateBossFloor(9).Grid;
        Assert.All(a.Positions(), p => Assert.Equal(a.Get(p), b.Get(p)));
    }
}
