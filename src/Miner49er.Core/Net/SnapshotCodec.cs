using System.Collections.Generic;
using System.IO;

namespace Miner49er.Core.Net;

/// <summary>Compact binary serialization for a per-tick world update.
/// Engine-free so it is unit-testable; the Godot layer only transports bytes.</summary>
public static class SnapshotCodec
{
    public static byte[] Write(TickUpdate update)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        var snap = update.Snapshot;
        w.Write(snap.Tick);
        w.Write(snap.SecondsRemaining);

        w.Write(snap.Miners.Count);
        foreach (var m in snap.Miners)
        {
            w.Write(m.Id); w.Write(m.X); w.Write(m.Y); w.Write(m.Facing);
            w.Write(m.Alive); w.Write(m.Gold); w.Write(m.Activity); w.Write(m.ActivityRemaining);
            w.Write(m.MoveSeconds); w.Write(m.VisionRadius); w.Write(m.Held); w.Write((byte)m.Cause);
            w.Write(m.InvulRemaining); w.Write(m.StoneCount); w.Write(m.Listening); w.Write(m.Kills);
            w.Write(m.ChestsOpened); w.Write(m.ChestLoot);
        }

        w.Write(snap.Charges.Count);
        foreach (var c in snap.Charges)
        {
            w.Write(c.OwnerId); w.Write(c.X); w.Write(c.Y); w.Write(c.FuseRemaining);
        }

        w.Write(snap.Items.Count);
        foreach (var it in snap.Items)
        {
            w.Write(it.X); w.Write(it.Y); w.Write((int)it.Kind); w.Write((int)it.Placement);
        }

        w.Write(snap.Molds.Count);
        foreach (var mo in snap.Molds)
        {
            w.Write(mo.X); w.Write(mo.Y); w.Write(mo.RemainingSeconds);
        }

        w.Write(snap.Monsters.Count);
        foreach (var mo in snap.Monsters)
        {
            w.Write(mo.Id); w.Write(mo.X); w.Write(mo.Y);
            w.Write(mo.Facing); w.Write((int)mo.Kind); w.Write(mo.Alive);
            w.Write(mo.Dormant);
            w.Write((byte)mo.Phase);
        }

        w.Write(snap.EscapeOpen);
        w.Write(snap.Lives);

        w.Write(snap.ReelCharges?.Count ?? 0);
        foreach (var rc in snap.ReelCharges ?? System.Array.Empty<ReelChargeSnapshot>())
        { w.Write(rc.OwnerId); w.Write(rc.WallX); w.Write(rc.WallY); }

        w.Write(snap.Octopus is not null);
        if (snap.Octopus is { } oct)
        { w.Write(oct.X); w.Write(oct.Y); w.Write(oct.Hp); w.Write(oct.MaxHp); w.Write(oct.Flashing); }

        w.Write(snap.TreasureProgress?.Count ?? 0);
        foreach (var tp in snap.TreasureProgress ?? System.Array.Empty<TreasureProgressSnapshot>())
        { w.Write(tp.MinerId); w.Write(tp.Found); }

        w.Write(snap.PlacedChests?.Count ?? 0);
        foreach (var pc in snap.PlacedChests ?? System.Array.Empty<PlacedChestSnapshot>())
        { w.Write(pc.MinerId); w.Write(pc.X); w.Write(pc.Y); }

        w.Write(snap.TripCharges?.Count ?? 0);
        foreach (var tc in snap.TripCharges ?? System.Array.Empty<TripChargeSnapshot>())
        { w.Write(tc.OwnerId); w.Write(tc.X); w.Write(tc.Y); }

        w.Write(snap.ScreeCollapses?.Count ?? 0);
        foreach (var sc in snap.ScreeCollapses ?? System.Array.Empty<ScreeCollapseSnapshot>())
        { w.Write(sc.X); w.Write(sc.Y); w.Write(sc.Radius); }

        w.Write(snap.Whistles?.Count ?? 0);
        foreach (var wh in snap.Whistles ?? System.Array.Empty<WhistleSnapshot>())
        { w.Write(wh.X); w.Write(wh.Y); }

        w.Write(snap.PortalUses?.Count ?? 0);
        foreach (var pu in snap.PortalUses ?? System.Array.Empty<PortalUseSnapshot>())
        { w.Write(pu.X); w.Write(pu.Y); w.Write(pu.ToX); w.Write(pu.ToY); w.Write((int)pu.Kind); }

        w.Write(snap.Throws?.Count ?? 0);
        foreach (var th in snap.Throws ?? System.Array.Empty<StoneThrowSnapshot>())
        { w.Write(th.ThrowerId); w.Write(th.FromX); w.Write(th.FromY); w.Write(th.ToX); w.Write(th.ToY); }

        w.Write(snap.DynamiteThrows?.Count ?? 0);
        foreach (var dt in snap.DynamiteThrows ?? System.Array.Empty<DynamiteThrowSnapshot>())
        { w.Write(dt.ThrowerId); w.Write(dt.FromX); w.Write(dt.FromY); w.Write(dt.ToX); w.Write(dt.ToY); }

        w.Write(snap.PrizeEvent.HasValue);
        if (snap.PrizeEvent is { } pe)
        { w.Write(pe.Type); w.Write(pe.State); w.Write(pe.X); w.Write(pe.Y);
          w.Write(pe.ClaimProgress); w.Write(pe.HolderId); w.Write(pe.SecondsRemaining); }

        w.Write(snap.PrizeClaim.HasValue);
        if (snap.PrizeClaim is { } pclaim)
        { w.Write(pclaim.MinerId); w.Write(pclaim.Type); }

        w.Write(snap.PendingFalls?.Count ?? 0);
        foreach (var pf in snap.PendingFalls ?? System.Array.Empty<PendingFallSnapshot>())
        { w.Write(pf.X); w.Write(pf.Y); w.Write(pf.FractionElapsed); }

        w.Write(snap.Treasure.HasValue);
        if (snap.Treasure is { } tr)
        {
            w.Write(tr.State); w.Write(tr.X); w.Write(tr.Y); w.Write(tr.HolderId); w.Write(tr.SuddenDeathProgress);
        }
        var holds = snap.HoldTimes ?? System.Array.Empty<HoldTimeSnapshot>();
        w.Write(holds.Count);
        foreach (var h in holds) { w.Write(h.MinerId); w.Write(h.Seconds); }

        w.Write(snap.TreasureToast.HasValue);
        if (snap.TreasureToast is { } tt)
        { w.Write(tt.Kind); w.Write(tt.MinerId); }

        w.Write(snap.TremorIntensity);
        w.Write(snap.TremorTargets?.Count ?? 0);
        foreach (var tt2 in snap.TremorTargets ?? System.Array.Empty<TremorTargetSnapshot>())
        { w.Write(tt2.X); w.Write(tt2.Y); }

        w.Write((byte)snap.MineEvent);
        w.Write(snap.MineEventIntensity);
        WriteTiles(w, snap.EventTiles);
        WriteTiles(w, snap.Phantoms);
        w.Write(snap.ArtifactNeeded);
        w.Write(snap.TempleEntered);

        w.Write(snap.Carts?.Count ?? 0);
        foreach (var ct in snap.Carts ?? System.Array.Empty<CartSnapshot>())
        { w.Write(ct.Id); w.Write(ct.X); w.Write(ct.Y); w.Write(ct.Dir); w.Write((int)ct.Cargo); w.Write(ct.FuseRemaining); }

        w.Write(update.TileChanges.Count);
        foreach (var t in update.TileChanges)
        {
            w.Write(t.X); w.Write(t.Y); w.Write(t.FromBlast); w.Write((int)t.NewType);
        }

        w.Flush();
        return ms.ToArray();
    }

    public static TickUpdate Read(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var r = new BinaryReader(ms);

        int tick = r.ReadInt32();
        float secondsRemaining = r.ReadSingle();

        int minerCount = r.ReadInt32();
        var miners = new List<MinerSnapshot>(minerCount);
        for (int i = 0; i < minerCount; i++)
        {
            var msnap = new MinerSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
                r.ReadBoolean(), r.ReadInt32(), r.ReadInt32(), r.ReadDouble(), r.ReadDouble(),
                r.ReadInt32(), r.ReadInt32(), (DeathCause)r.ReadByte(), r.ReadSingle(), r.ReadInt32());
            miners.Add(msnap with { Listening = r.ReadBoolean(), Kills = r.ReadInt32(),
                ChestsOpened = r.ReadInt32(), ChestLoot = r.ReadInt32() });
        }

        int chargeCount = r.ReadInt32();
        var charges = new List<ChargeSnapshot>(chargeCount);
        for (int i = 0; i < chargeCount; i++)
            charges.Add(new ChargeSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadDouble()));

        int itemCount = r.ReadInt32();
        var items = new List<ItemSnapshot>(itemCount);
        for (int i = 0; i < itemCount; i++)
            items.Add(new ItemSnapshot(r.ReadInt32(), r.ReadInt32(), (ItemKind)r.ReadInt32(), (ItemPlacement)r.ReadInt32()));

        int moldCount = r.ReadInt32();
        var molds = new List<MoldSnapshot>(moldCount);
        for (int i = 0; i < moldCount; i++)
            molds.Add(new MoldSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadDouble()));

        int monsterCount = r.ReadInt32();
        var monsters = new List<MonsterSnapshot>(monsterCount);
        for (int i = 0; i < monsterCount; i++)
            monsters.Add(new MonsterSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
                r.ReadInt32(), (MonsterKind)r.ReadInt32(), r.ReadBoolean(),
                Dormant: r.ReadBoolean(), Phase: (GoatPhase)r.ReadByte()));

        bool escapeOpen = r.ReadBoolean();
        int lives = r.ReadInt32();

        int reelCount = r.ReadInt32();
        var reelCharges = new List<ReelChargeSnapshot>(reelCount);
        for (int i = 0; i < reelCount; i++)
            reelCharges.Add(new ReelChargeSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        OctopusSnapshot? octopus = null;
        if (r.ReadBoolean())
        {
            int ox = r.ReadInt32(), oy = r.ReadInt32(), ohp = r.ReadInt32(), omax = r.ReadInt32();
            octopus = new OctopusSnapshot(ox, oy, ohp, omax, r.ReadBoolean());
        }

        int tpCount = r.ReadInt32();
        List<TreasureProgressSnapshot>? treasureProgress = tpCount > 0
            ? new List<TreasureProgressSnapshot>(tpCount) : null;
        for (int i = 0; i < tpCount; i++)
            treasureProgress!.Add(new TreasureProgressSnapshot(r.ReadInt32(), r.ReadInt32()));

        int pcCount = r.ReadInt32();
        List<PlacedChestSnapshot>? placedChests = pcCount > 0
            ? new List<PlacedChestSnapshot>(pcCount) : null;
        for (int i = 0; i < pcCount; i++)
            placedChests!.Add(new PlacedChestSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        int tcCount = r.ReadInt32();
        List<TripChargeSnapshot>? tripCharges = tcCount > 0
            ? new List<TripChargeSnapshot>(tcCount) : null;
        for (int i = 0; i < tcCount; i++)
            tripCharges!.Add(new TripChargeSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        int screeCount = r.ReadInt32();
        List<ScreeCollapseSnapshot>? screeCollapses = screeCount > 0
            ? new List<ScreeCollapseSnapshot>(screeCount) : null;
        for (int i = 0; i < screeCount; i++)
            screeCollapses!.Add(new ScreeCollapseSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        int whistleCount = r.ReadInt32();
        List<WhistleSnapshot>? whistles = whistleCount > 0
            ? new List<WhistleSnapshot>(whistleCount) : null;
        for (int i = 0; i < whistleCount; i++)
            whistles!.Add(new WhistleSnapshot(r.ReadInt32(), r.ReadInt32()));

        int portalUseCount = r.ReadInt32();
        List<PortalUseSnapshot>? portalUses = portalUseCount > 0
            ? new List<PortalUseSnapshot>(portalUseCount) : null;
        for (int i = 0; i < portalUseCount; i++)
            portalUses!.Add(new PortalUseSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
                (PortalKind)r.ReadInt32()));

        int throwCount = r.ReadInt32();
        List<StoneThrowSnapshot>? throws = throwCount > 0
            ? new List<StoneThrowSnapshot>(throwCount) : null;
        for (int i = 0; i < throwCount; i++)
            throws!.Add(new StoneThrowSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        int dynThrowCount = r.ReadInt32();
        List<DynamiteThrowSnapshot>? dynamiteThrows = dynThrowCount > 0
            ? new List<DynamiteThrowSnapshot>(dynThrowCount) : null;
        for (int i = 0; i < dynThrowCount; i++)
            dynamiteThrows!.Add(new DynamiteThrowSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));

        PrizeEventSnapshot? prizeEvent = null;
        if (r.ReadBoolean())
            prizeEvent = new PrizeEventSnapshot(
                r.ReadByte(), r.ReadByte(), r.ReadInt32(), r.ReadInt32(),
                r.ReadSingle(), r.ReadInt32(), r.ReadSingle());

        PrizeClaimSnapshot? prizeClaim = null;
        if (r.ReadBoolean())
            prizeClaim = new PrizeClaimSnapshot(r.ReadInt32(), r.ReadByte());

        int pendingFallCount = r.ReadInt32();
        List<PendingFallSnapshot>? pendingFalls = pendingFallCount > 0
            ? new List<PendingFallSnapshot>(pendingFallCount) : null;
        for (int i = 0; i < pendingFallCount; i++)
            pendingFalls!.Add(new PendingFallSnapshot(r.ReadInt32(), r.ReadInt32(), r.ReadSingle()));

        TreasureSnapshot? treasure = null;
        if (r.ReadBoolean())
            treasure = new TreasureSnapshot(r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadSingle());
        int holdCount = r.ReadInt32();
        var holdTimes = new List<HoldTimeSnapshot>(holdCount);
        for (int i = 0; i < holdCount; i++) holdTimes.Add(new HoldTimeSnapshot(r.ReadInt32(), r.ReadSingle()));

        TreasureToastSnapshot? treasureToast = null;
        if (r.ReadBoolean())
            treasureToast = new TreasureToastSnapshot(r.ReadByte(), r.ReadInt32());

        float tremorIntensity = r.ReadSingle();
        int tremorTargetCount = r.ReadInt32();
        var tremorTargets = new List<TremorTargetSnapshot>(tremorTargetCount);
        for (int i = 0; i < tremorTargetCount; i++)
            tremorTargets.Add(new TremorTargetSnapshot(r.ReadInt32(), r.ReadInt32()));

        var mineEvent = (MineEventKind)r.ReadByte();
        float mineEventIntensity = r.ReadSingle();
        var eventTiles = ReadTiles(r);
        var phantoms = ReadTiles(r);
        bool artifactNeeded = r.ReadBoolean();
        bool templeEntered = r.ReadBoolean();

        int cartCount = r.ReadInt32();
        List<CartSnapshot>? carts = cartCount > 0 ? new List<CartSnapshot>(cartCount) : null;
        for (int i = 0; i < cartCount; i++)
            carts!.Add(new CartSnapshot(
                r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
                r.ReadInt32(), (CartCargo)r.ReadInt32(), r.ReadDouble()));

        int changeCount = r.ReadInt32();
        var changes = new List<TileChange>(changeCount);
        for (int i = 0; i < changeCount; i++)
            changes.Add(new TileChange(r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), (TileType)r.ReadInt32()));

        return new TickUpdate(new WorldSnapshot(tick, miners, charges, items, molds,
            monsters, secondsRemaining, escapeOpen, octopus, lives, reelCharges,
            treasureProgress, placedChests, tripCharges, ScreeCollapses: screeCollapses,
            Whistles: whistles, PortalUses: portalUses, Throws: throws,
            DynamiteThrows: dynamiteThrows, PrizeEvent: prizeEvent, PrizeClaim: prizeClaim,
            PendingFalls: pendingFalls, Treasure: treasure, HoldTimes: holdTimes,
            TreasureToast: treasureToast, Carts: carts,
            TremorIntensity: tremorIntensity, TremorTargets: tremorTargets,
            MineEvent: mineEvent, MineEventIntensity: mineEventIntensity,
            EventTiles: eventTiles, Phantoms: phantoms, ArtifactNeeded: artifactNeeded, TempleEntered: templeEntered), changes);
    }

    private static void WriteTiles(BinaryWriter w, IReadOnlyList<TileSnapshot>? tiles)
    {
        w.Write(tiles?.Count ?? 0);
        foreach (var t in tiles ?? System.Array.Empty<TileSnapshot>()) { w.Write(t.X); w.Write(t.Y); }
    }

    private static List<TileSnapshot> ReadTiles(BinaryReader r)
    {
        int count = r.ReadInt32();
        var tiles = new List<TileSnapshot>(count);
        for (int i = 0; i < count; i++) tiles.Add(new TileSnapshot(r.ReadInt32(), r.ReadInt32()));
        return tiles;
    }
}
