namespace Miner49er.Core;

public sealed class SimConfig
{
    public double PickaxeSeconds { get; set; } = 3.0;
    public double PlantSeconds { get; set; } = 1.0;
    public double FuseSeconds { get; set; } = 3.0;
    public int BlastRockRadius { get; set; } = 1;   // Manhattan radius of rock destruction
    public int BlastKillRadius { get; set; } = 1;   // Chebyshev radius that kills miners
    public int MaxLiveChargesPerMiner { get; set; } = 3;

    // Thrown dynamite: a lit stick lobbed in the facing direction that lands up to
    // ThrownDynamiteRange tiles away (or the last open tile before a wall/edge) and
    // detonates after a short, dodgeable fuse. Gated by DynamiteEnabled + a cooldown.
    public int ThrownDynamiteRange { get; set; } = 5;
    public double ThrownDynamiteFuseSeconds { get; set; } = 1.2;
    public double ThrownDynamiteCooldownSeconds { get; set; } = 3.0;

    // Global prize events (competitive only). Mode lets the sim pick mode-appropriate rewards.
    public GameMode Mode { get; set; } = GameMode.GoldRush;
    public bool PrizeEventsEnabled { get; set; } = false;
    public double PrizeFirstDelaySeconds { get; set; } = 150.0;
    public double PrizeIntervalSeconds  { get; set; } = 150.0;
    public double PrizeJitterSeconds    { get; set; } = 30.0;
    public double PrizeTelegraphSeconds { get; set; } = 5.0;
    public double PrizeExpirySeconds    { get; set; } = 60.0;
    public double PrizeMineSeconds      { get; set; } = 4.0;
    public double PrizeHoldSeconds      { get; set; } = 5.0;
    public int    PrizeHoldRadius       { get; set; } = 3;
    public int    PrizeMinPlayerSpacing { get; set; } = 4;
    public int    PrizeGoldReward       { get; set; } = 20;

    // Maps a lobby frequency preset (0=Rare, 1=Occasional, 2=Frequent) onto the
    // first-delay / interval / jitter tunables. Occasional preserves the defaults.
    public void SetPrizeFrequency(int level)
    {
        switch (level)
        {
            case 0: // Rare
                PrizeFirstDelaySeconds = 240; PrizeIntervalSeconds = 240; PrizeJitterSeconds = 45; break;
            case 2: // Frequent
                PrizeFirstDelaySeconds = 60;  PrizeIntervalSeconds = 75;  PrizeJitterSeconds = 20; break;
            default: // 1 = Occasional
                PrizeFirstDelaySeconds = 150; PrizeIntervalSeconds = 150; PrizeJitterSeconds = 30; break;
        }
    }

    public double BaseMoveSeconds { get; set; } = 0.12;  // Standard preset (seconds per tile)
    public double MinMoveSeconds { get; set; } = 0.05;   // clamp floor — no teleporting
    public double MaxMoveSeconds { get; set; } = 0.40;   // clamp ceiling — never frozen
    public double MinerGiveWaySeconds { get; set; } = 1.5;   // standing idle this long, a miner can be swapped past

    public int VisionRadius { get; set; } = 5;   // base fog radius (migrated from MatchClient)

    public double SpeedPotionFactor { get; set; } = 0.6;   // move-cadence multiplier while active
    public double SpeedPotionSeconds { get; set; } = 8.0;
    public int VisionBonus { get; set; } = 3;              // +tiles of fog radius while active
    public double VisionSeconds { get; set; } = 12.0;
    public int BlastBonus { get; set; } = 1;               // +radius on charges planted while active
    public double BlastSeconds { get; set; } = 12.0;

    public double MoldSeconds { get; set; } = 20.0;      // patch lifetime before it decays
    public int MoldRadius { get; set; } = 2;             // Manhattan radius of the dropped patch spread
    public double MoldSlowFactor { get; set; } = 2.5;    // move-cadence multiplier when stepped on (>1 = slower)
    public double MoldSlowSeconds { get; set; } = 3.0;   // how long the slow lingers after stepping on

    public double CrackDwellSeconds { get; set; } = 0.75;   // linger this long on a crack and it gives way

    public double LavaSpreadIntervalSeconds { get; set; } = 1.5;   // seconds per spread ring once a vent is breached
    public int LavaVentBudget { get; set; } = 8;                    // max tiles a single vent converts before going inert

    public int ReelSafeDistance { get; set; } = 3;   // min Manhattan tiles from charge to detonate
    public int ReelMaxLength    { get; set; } = 10;  // max tiles before the wire snaps and charge is lost

    // Determinism: seeds the sim's monster RNG (wander steps, goat re-aim).
    public int Seed { get; set; }

    // Monsters (Expedition). Cadence = seconds per one-tile step; lower is faster.
    public double MonsterSlimeMoveSeconds { get; set; } = 0.5;
    public double MonsterGhostMoveSeconds { get; set; } = 1.0;
    public double PriestChantSeconds { get; set; } = 1.0;      // the warning before skeletons wake
    public double PriestChantCooldownSeconds { get; set; } = 10.0;
    public int PriestWakeRadius { get; set; } = 6;
    public double MonsterGoatMoveSeconds { get; set; } = 0.22;   // charging
    public double MonsterGoatWanderMoveSeconds { get; set; } = 0.5;
    public double GoatWindUpSeconds { get; set; } = 0.7;   // standing warning between spotting and charging
    public double GoatPostHitPauseSeconds { get; set; } = 1.0;   // stands on the tile after a kill, so the killer is seen
    public double MonsterZombieMoveSeconds { get; set; } = 0.6;  // slower than slime; relentless
    public double MonsterSkeletonMoveSeconds     { get; set; } = 0.7;
    public double MonsterSkeletonDinoMoveSeconds { get; set; } = 1.2;
    public double MonsterWaterSnakeWaterMoveSeconds { get; set; } = 0.35;  // full speed in water
    public double MonsterWaterSnakeLandMoveSeconds  { get; set; } = 0.70;  // half speed on land
    public int MonsterSenseRadius { get; set; } = 6;   // Manhattan range at which a monster locks on

    public double PortalCooldownSeconds { get; set; } = 2.0; // per-pair lockout after a traversal

    // Manhattan radii within which each noise kind wakes a dormant skeleton.
    public int SkeletonExplosionWakeRadius { get; set; } = 12;
    public int SkeletonPickaxeWakeRadius   { get; set; } = 3;
    public int SkeletonStoneWakeRadius     { get; set; } = 8;
    public int SkeletonProximityWakeRadius { get; set; } = 4; // miner steps within this many tiles

    public int LanternRadius { get; set; } = 3;   // Chebyshev radius — ghosts inside are killed; ghosts won't enter
    public int LanternVisionBonus { get; set; } = 2;   // +tiles of fog radius while holding a lantern

    public double PermSpeedFactor    { get; set; } = 0.85;  // per-level move-cadence multiplier
    public int    PermVisionBonus    { get; set; } = 1;      // +tiles of fog radius per level
    public int    PermBlastBonus     { get; set; } = 1;      // +radius per level
    public int    MaxPermSpeedLevel  { get; set; } = 5;
    public int    MaxPermVisionLevel { get; set; } = 5;
    public int    MaxPermBlastLevel  { get; set; } = 3;

    public bool RequireChestForEscape { get; set; } = false;

    // When set, the escape opens when this idol is picked up (not on 50% gold).
    public ItemKind? ExpeditionTreasureKind { get; set; } = null;
    // Temple floor: the floor only ends once a miner on the exit holds that idol.
    public bool RequireArtifactAtExit { get; set; } = false;
    public int ArtifactGoldBonus { get; set; } = 30;   // about two shop purchases
    public int JarGold { get; set; } = 3;
    public bool DynamiteEnabled { get; set; } = true;
    // Boss arena: its walls are unbreakable, so with nothing to plant on the plant key throws the
    // stick instead (the same as the throw key) rather than doing nothing.
    public bool PlantThrowsWhenNoWall { get; set; } = false;
    // Detonators-Only mode: the detonator is the miner's sole, permanent mining tool,
    // so a fresh one is re-granted whenever the reel is spent (detonated or wire-snapped).
    public bool UnlimitedDetonators { get; set; } = false;
    public bool TreasureHuntMode { get; set; } = false;

    // Treasure Heist: one buried treasure carried & held; winner decided by the treasure.
    public bool TreasureHeistMode { get; set; } = false;
    public bool TreasureWinByCumulative { get; set; } = false; // false = hold-at-buzzer
    public bool TreasureRespawnEnabled { get; set; } = true;   // false = death match (permadeath)
    public double TreasureCarrySlowFactor { get; set; } = 1.35; // move-cadence multiplier while carrying
    public double TreasureSneakSeconds { get; set; } = 8.0;
    public int    TreasureSneakRadius  { get; set; } = 6;      // Chebyshev tiles
    public double TreasureSneakCooldown { get; set; } = 10.0;
    public double SuddenDeathHoldSeconds { get; set; } = 3.0;
    public double RespawnSeconds { get; set; } = 5.0;
    public int    StartingStones { get; set; } = 9;

    public float MonsterCountMultiplier { get; set; } = 1.0f;

    // Floor traps — plant dynamite on floor tiles; triggers when a miner steps on it.
    public bool TripMinesEnabled { get; set; } = false;

    // LMS/Derby: players may pickaxe floor tiles to create cracks.
    public bool UnstableFloorEnabled { get; set; } = false;

    // Ceiling rock falls — drops Rock tiles when gold drops to ≤ 5%.
    public bool RockFallsEnabled { get; set; } = false;

    // Mine events: rare, so most stretches of play never see one, and only one at a time.
    public IReadOnlyList<MineEventKind> MineEventPool { get; set; } = Array.Empty<MineEventKind>();
    public double MineEventGraceSeconds { get; set; } = 90.0;      // quiet at the start of a floor or match
    public double MineEventMinIntervalSeconds { get; set; } = 240.0;
    public double MineEventMaxIntervalSeconds { get; set; } = 480.0;
    public double? MineEventFirstDelaySeconds { get; set; }        // fixes the first one, for testing

    public double TremorSeconds { get; set; } = 15.0;
    public double TremorRampSeconds { get; set; } = 5.0;           // each of the build-up and the drop-off
    public double TremorMaxSlow { get; set; } = 2.0;               // movement time multiplier at the peak
    public int TremorRockfallCount { get; set; } = 5;
    public int TremorRockfallRange { get; set; } = 12;             // tiles from a miner

    public double BlackoutSeconds { get; set; } = 25.0;
    public int BlackoutVisionRadius { get; set; } = 2;

    public double FiredampSeconds { get; set; } = 45.0;
    public double FiredampSpreadSeconds { get; set; } = 10.0;
    public int FiredampTiles { get; set; } = 50;

    public double FlashFloodWarningSeconds { get; set; } = 8.0;    // the area shows before the water comes
    public double FlashFloodSeconds { get; set; } = 35.0;          // ~11 s rising, ~13 s full, ~11 s draining
    public double FlashFloodTilesPerSecond { get; set; } = 4.0;
    public int FlashFloodTiles { get; set; } = 45;
    public double FlashFloodShallowSeconds { get; set; } = 3.0;    // a tile stays wadeable this long before it goes deep

    public double AwakeningSeconds { get; set; } = 30.0;
    public int AwakeningSenseMultiplier { get; set; } = 4;

    public double GoldSeamSeconds { get; set; } = 30.0;
    public int GoldSeamTiles { get; set; } = 6;
    public int GoldSeamMinDistance { get; set; } = 8;
    public int GoldSeamMaxDistance { get; set; } = 22;

    public double GhostShiftSeconds { get; set; } = 60.0;
    public int GhostShiftPhantoms { get; set; } = 3;
    public double GhostShiftStepSeconds { get; set; } = 0.7;
    public double RockFallMinDelay { get; set; } = 2.0;
    public double RockFallMaxDelay { get; set; } = 4.0;
    public double RockFallIntervalSeconds { get; set; } = 6.0;
}
