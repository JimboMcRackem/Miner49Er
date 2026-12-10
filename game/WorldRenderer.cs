using Godot;
using System.Collections.Generic;
using System.Linq;
using Miner49er.Core;
using Miner49er.Core.Fx;
using Miner49er.Core.Net;

namespace Miner49er;

/// <summary>Draws non-terrain world objects: charges, items, mold patches, explosion
/// flashes, the Listen shimmer, and special tile overlays (LavaVent, cracks).</summary>
public partial class WorldRenderer : Node2D
{
	private MatchClient _client = null!;
	private readonly List<(GridPos pos, float life)> _flashes = new();
	private readonly List<(Vector2 center, float maxR, float life)> _rings = new();
	private readonly List<(GridPos center, int radius, float life)> _rockfallDusts = new();
	private readonly List<(Vector2 from, Vector2 to, float life)> _throws = new();
	private readonly List<(Vector2 from, Vector2 to, float life)> _dynamiteThrows = new();
	private readonly List<(Vector2 center, float life)> _stoneImpacts = new();

	private static readonly Color CrackColor     = new Color(0.15f, 0.08f, 0.0f, 0.70f);
	private static readonly Color LavaVentColor  = new("ff7a2a");
	private static readonly Color CrystalFacetA  = new("a060ff");
	private static readonly Color CrystalFacetB  = new("60c0ff");
	private static readonly Color CrystalFacetC  = new("c080ff");
	private static readonly Vector2[] _crystalPolyVerts  = new Vector2[4];
	private static readonly Color[]   _crystalPolyColors = new Color[4];
	private static readonly Color ChargeColor    = new("ff5530");
	private static readonly Color FlashColor     = new("ffd27f");
	private static readonly Color SpeedItemColor = new("4ad06a");
	private static readonly Color VisionItemColor = new("4ad0d0");
	private static readonly Color BlastItemColor = new("e08a2f");
	private static readonly Color ToolboxColor   = new("9a7b4f");
	private static readonly Color ShimmerColor   = new("f5f0c0");
	private static readonly Color ScreeColor     = new(1.0f, 0.67f, 0.0f, 1f);  // amber — probabilistic scree
	private static readonly Color UnstableColor  = new(1.0f, 0.27f, 0.07f, 1f); // light red — certain, radius 1
	private static readonly Color VolatileColor  = new(1.0f, 0.0f,  0.0f, 1f);  // bright red — certain, radius 2
	private static readonly Color RockfallDustColor = new(0.55f, 0.45f, 0.35f, 1f);
	private static readonly Color DetailCrackCol = new(0.13f, 0.11f, 0.10f, 0.60f);
	private static readonly Color DetailShadowCol = new(0.12f, 0.10f, 0.09f, 0.70f);
	private static readonly Color DetailLightCol = new(0.42f, 0.39f, 0.35f, 0.85f);
	private static readonly Color DetailStainCol = new(0.10f, 0.09f, 0.08f, 0.16f);
	private static readonly Color DetailDampCol = new(0.34f, 0.25f, 0.15f, 0.12f);
	private static readonly Color PlankItemColor = new("c8a060");
	private static readonly Color MoldItemColor  = new("8fae4f");
	private static readonly Color MoldColor      = new("6f8f3a");
	private static readonly Color SlimeColor        = new("5fbf4f");
	private static readonly Color SlimeOutlineColor = new("3a8f2a");
	private static readonly Color GhostColor        = new("dfe8ff");
	private static readonly Color GoatColor         = new("b08050");
	private static readonly Color GoatHornColor     = new("6a4828");
	private static readonly Color GoatWarningCol    = new(1.8f, 0.25f, 0.15f); // over-bright so it reads in the dark
	private static readonly Color ExitColor          = new("ffe24a");
	private static readonly Color LadderColor        = new Color(0.68f, 0.52f, 0.28f, 0.50f);
	private static readonly Color LadderLockedColor  = new Color(0.4f, 0.4f, 0.4f, 0.40f);
	private static readonly Color OctopusColor       = new Color(0.8f, 0.1f, 0.7f, 0.85f);
	private static readonly Color OctopusArmColor    = new Color(0.9f, 0.2f, 0.6f, 0.45f);
	private static readonly Color ChestColor         = new Color(0.9f, 0.8f, 0.1f, 0.95f);
	private static readonly Color TreasureChestColor = new Color(0.2f, 0.8f, 0.95f, 0.90f);
	private static readonly Color IdolColor          = new Color(0.9f, 0.72f, 0.2f, 0.95f);
	private static readonly Color ReelChargeColor   = new("ff3355");
	private static readonly Color WireColor         = new Color(0.9f, 0.55f, 0.1f, 0.75f);
	private static readonly Color DetonatorItemColor = new("ff3355");
	private const int ListenItemRevealRadius = 6;
	private const uint PitPropSalt = 0xB0A5u;
	private const uint PitPropThreshold = 38; // out of 256 → ≈15% of rock walls

	// Deterministic per-tile: does this rock wall carry a pit prop? Shared by the
	// draw pass and MatchClient's blast-debris check so the wall you SEE propped is
	// exactly the wall that splinters. Caller is responsible for the tile being Rock.
	public static bool HasPitProp(int x, int y)
	{
		uint h = (uint)(x * 2246822519u ^ y * 3266489917u ^ PitPropSalt);
		return (h & 0xFFu) < PitPropThreshold;
	}

	// A tile is an "exterior" wall face when any orthogonal neighbour is open (enterable)
	// space. Pit props — and the wood splinters when one is blasted — only belong on exposed
	// faces lining a tunnel, never on rock buried inside the mass. Looks only at the four
	// neighbours, so it works whether the centre tile is still Rock (draw) or already Floor
	// (post-blast). Shared by the draw pass and MatchClient's blast-splinter check.
	public static bool PitPropExteriorFace(TileGrid grid, int x, int y)
	{
		return Open(grid, x, y - 1) || Open(grid, x, y + 1)
		    || Open(grid, x + 1, y) || Open(grid, x - 1, y);

		static bool Open(TileGrid g, int nx, int ny)
		{
			var q = new GridPos(nx, ny);
			return g.InBounds(q) && g.Get(q).IsEnterable();
		}
	}
	private static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.30f);
	// HDR tints (>1.0) so these emissive draws bloom through the glow environment. Their own
	// alpha/falloff is preserved; only the bright core pushes past the 1.0 glow threshold.
	private static readonly Color LanternGlowBoost = new(0.86f, 0.72f, 0.44f);
	private static readonly Color SconceFlame  = new(0.75f, 0.35f, 1.5f);
	private static readonly Color CrystalGlowCore  = new(1.60f, 1.40f, 2.30f);
	private static readonly Color HeldCrystalGlow  = new(0.62f, 0.45f, 1.15f);
	private static readonly Color LavaGlowBoost    = new(1.55f, 1.10f, 0.65f);
	// Cool blue tint, kept under 1.0 so it never blooms and at half the texture's alpha so the
	// floor's texture shows through; the light-map does the brightening.
	private static readonly Color TorchGlowBoost = new(0.80f, 0.88f, 1.0f, 0.5f);
	private const int TorchGlowTiles = 4;

	// A soft flattened ellipse under an actor's feet — grounds sprites and adds depth. Static so
	// both the monster pass here and the miner pass in MatchClient share one definition.
	public static void DrawGroundShadow(CanvasItem ci, Vector2 feet, float rx, float ry)
	{
		const int N = 14;
		var pts = new Vector2[N];
		for (int i = 0; i < N; i++)
		{
			float a = i * Mathf.Tau / N;
			pts[i] = new Vector2(feet.X + Mathf.Cos(a) * rx, feet.Y + Mathf.Sin(a) * ry);
		}
		ci.DrawColoredPolygon(pts, ShadowColor);
	}

	// Cached water draw data — computed once on first draw, valid for map lifetime since water tiles never change.
	private GridPos[]? _waterTiles;
	private Vector2[][]? _waterPolys;
	private Vector2[]?[]? _waterUnderlays; // parallel to _waterTiles: shallow fill under deep tiles, rounded only against dry land
	private byte[]? _waterEdges; // parallel to _waterTiles: shoreline sides facing dry land (N=1,E=2,S=4,W=8)
	private HashSet<GridPos>? _staticWaterSet; // pool tiles, to tell settled flood water apart from pre-placed pools
	private readonly HashSet<GridPos> _animatingTiles = new(); // flood tiles mid-creep this frame (reused, cleared per draw)
	// Singleton color arrays shared across all shallow / deep tiles to avoid per-frame allocations.
	private static readonly Color[] _shallowWaterCol = { new Color(0.06f, 0.17f, 0.46f) };
	private static readonly Color[] _deepWaterCol    = { new Color(0.02f, 0.07f, 0.24f) };

	private const float GlintDriftSpeed = 0.8f;  // rad/sec centre drift
	private const float GlintDriftAmp   = 3.0f;  // px drift radius
	private const float GlintPulseSpeed = 1.4f;  // rad/sec brightness pulse
	private const float GlintAlpha      = 0.32f; // peak shallow-water glint alpha
	private const float GlintSize       = 13f;   // px, soft radial highlight diameter

	// Rising-flood animation: tiles the flood just conquered creep in with a wavy leading
	// edge over FloodAnimSeconds instead of popping a full square. MatchClient defers the
	// settled tilemap paint by the same duration so the fill hands off seamlessly.
	public const float FloodAnimSeconds = 0.6f;
	private readonly List<(GridPos pos, TileType type, int fromDir, float life)> _floodAdvances = new();

	// Particle pool + emitters (client-side cosmetic).
	private readonly ParticleSystem _particles = new(400);
	private readonly System.Random _fxRng = new();

	// Rock chunks: thrown up off the floor, bounce, roll to a stop, then fade. Z is height
	// above the floor, drawn as an upward offset with a shadow left on the ground.
	private struct Chunk { public Vector2 Pos, Vel; public float Z, Vz, Life, MaxLife, Size; public Color Col; }
	private readonly List<Chunk> _chunks = new();
	private const int ChunkCap = 220;
	private const float ChunkGravity = 420f;     // px/s² pulling Z down
	private const float ChunkBounce = 0.35f;     // share of fall speed kept on a bounce
	private static readonly Color ChunkShadowCol = new(0f, 0f, 0f, 0.35f);
	private readonly Dictionary<int, GridPos> _lastFootTile = new();
	private float _miningDustTimer;
	private float _moteTimer;
	private float _torchDustTimer;
	private readonly List<(Vector2 pos, float age)> _ripples = new();
	private const float TorchDustInterval = 0.07f;
	private const int TorchDustCap = 220;
	private const float TorchDustRadiusTiles = 3.5f;
	private const float RipplesPerTileSecond = 0.04f;
	private const float RippleSoundChance = 0.25f;
	private const float RippleSeconds = 0.9f;
	private const int MaxRipples = 12;
	private const float TremorRipplesPerTileSecond = 2.5f;   // added at the peak of a tremor
	private const float TremorRippleSoundChance = 0.01f;     // many more rings, so far fewer sounds
	private const int TremorExtraRipples = 100;
	private static readonly Color SplashCol = new(0.7f, 0.88f, 1f, 0.85f);
	private const float GritChancePerWall = 0.25f;
	private static readonly Color TorchDustCol = new(1.25f, 1.3f, 1.45f, 0.5f);
	private static readonly Color RippleCol = new(0.65f, 0.85f, 1f, 0.55f);
	private static readonly Color GritCol = new(0.5f, 0.43f, 0.34f, 0.9f);
	private static readonly Color PebbleCol = new(0.62f, 0.56f, 0.5f, 1f);
	private static readonly Color TremorDangerCol = new(1f, 0.15f, 0.08f, 0.32f);
	private static readonly Color GasCol = new(0.7f, 0.85f, 0.3f, 0.3f);
	private static readonly Color FloodWarningCol = new(0.1f, 0.55f, 1f, 0.6f); // strong enough not to read as torchlight
	private static readonly Color SeamSparkCol = new(1.5f, 1.2f, 0.4f, 1f);
	private const float TremorDebrisInterval = 0.12f;
	private float _tremorDebrisTimer;
	private const float FuseSparkRate = 10f; // avg sparks/sec per lit fuse

	// Floating pickup numbers (local player only; fed by MatchClient).
	private readonly List<(string text, Vector2 pos, Color color, float life, float maxLife)> _floatTexts = new();
	private const float FloatRiseSpeed = 26f; // px/sec upward
	private const float FloatLife      = 1.1f;

	public void AddFloatingText(Vector2 worldPos, string text, Color color)
		=> _floatTexts.Add((text, worldPos, color, FloatLife, FloatLife));
	private const float FloodWaveAmp   = 2.4f; // px, leading-edge ripple amplitude
	private const float FloodWaveLen   = 9f;   // px per wave along the front
	private const float FloodWaveSpeed = 6f;   // rad/sec front scroll
	// Living shoreline ripple on static pools: a wavy foam line just inside each dry-facing edge.
	private const float ShoreWaveAmp   = 1.6f; // px
	private const float ShoreWaveLen   = 11f;  // px per wave
	private const float ShoreWaveSpeed = 2.2f; // rad/sec
	// Soft and only faintly cyan: brighter, it outlined every pool as a hard rectangle.
	private static readonly Color ShoreFoamCol = new Color(0.62f, 0.78f, 0.92f, 0.25f);

	// Tiny specks of light that drift a few px across the water and fade in and out, each on its
	// own cycle, so the surface moves without a shader.
	private const int WaterSpecksPerTile = 3;
	private const float WaterSpeckDrift = 6f;   // px travelled over one cycle
	private const float WaterSpeckAlpha = 0.55f;

	private Texture2D? _shopLampTex;
	private Texture2D? _chargeTex;
	private Texture2D? _toolboxTex;
	private Texture2D? _moldPatchTex;
	private Texture2D? _goldRockTex;      // base rock texture drawn under gold veins
	private Texture2D? _rockBaseTex;      // plain dark rock, used as gold-vein base
	private Texture2D? _plankTex;
	private Texture2D? _lavaVentTex;
	private Texture2D? _crumbledTex;
	private Texture2D? _crackedTex;
	private readonly Texture2D?[] _prizeTex = new Texture2D?[4]; // indexed by PrizeType
	private readonly Dictionary<ItemKind, Texture2D> _itemTex = new();
	private ImageTexture _lanternGlowTex  = null!;
	private ImageTexture _torchGlowTex    = null!;
	private ImageTexture _crystalGlowTex  = null!;
	private ImageTexture _waterGlintTex   = null!;
	private Texture2D?   _crystalRockTex;
	private Texture2D?   _crystalShardTex;
	private Texture2D?   _portalTex; // colour-coded teleport gate archway (tinted per state)
	private Texture2D? _pitPropTex; // mine support timber overlay on rock walls
	private Texture2D? _railTex;    // straight rail segment (drawn along the track graph)
	private Texture2D? _cartTex;    // pushable mine cart
	private Texture2D?[] _octopusIdleTex = new Texture2D?[9]; // idle_0..idle_8

	// PixelLab monster sprites — [dir] order: 0=N 1=E 2=S 3=W
	private Texture2D?[] _ghostTex = new Texture2D?[4];
	private Texture2D?[] _priestTex = new Texture2D?[4];
	private Texture2D?[,] _priestWalkTex = new Texture2D?[4, 9];
	private Texture2D[] _marbleTex = null!, _panelTex = null!, _templeFloorTex = null!, _fallenColumnTex = null!;
	private Texture2D _columnTex = null!, _altarTex = null!, _jarTex = null!, _jarSmashedTex = null!;
	private Texture2D _sconceUnlitTex = null!, _sconceLitTex = null!;
	private Texture2D?[] _slimeTex = new Texture2D?[4];
	private Texture2D?[] _goatTex  = new Texture2D?[4];
	private Texture2D?[,] _ghostWalkTex = new Texture2D?[4, 9]; // [dir, frame 0-8]
	private Texture2D?[,] _goatWalkTex  = new Texture2D?[4, 9]; // [dir, frame 0-8]
	private Texture2D?[,] _slimeWalkTex = new Texture2D?[4, 9]; // [dir, frame 0-8]

	// Zombie miner: miner sprites fully tinted sickly green — no skin/hat preservation.
	private static readonly Color ZombieColor = new(0.42f, 0.78f, 0.38f);
	private Texture2D?[]  _zombieIdleTex = new Texture2D?[4];          // [dir]
	private Texture2D?[,] _zombieWalkTex = new Texture2D?[4, 4];       // [dir, frame]

	// Skeletons
	private Texture2D?   _bonesPileTex = null!;
	private Texture2D?[] _skeletonHumanTex     = new Texture2D?[4];
	private Texture2D?[] _skeletonDinoTex      = new Texture2D?[4];
	private Texture2D?[,] _skeletonHumanWalkTex = new Texture2D?[4, 4]; // [dir, frame 0-3]
	private Texture2D?[,] _skeletonDinoWalkTex  = new Texture2D?[4, 4]; // [dir, frame 0-3]

	// Water snake
	private static readonly Color WaterSnakeColor = new(0.15f, 0.72f, 0.62f);
	private Texture2D?[]  _waterSnakeTex     = new Texture2D?[4];
	private Texture2D?[,] _waterSnakeWalkTex = new Texture2D?[4, 9]; // [dir, frame 0-8]

	public void Init(MatchClient client)
	{
		_client = client;
		_shopLampTex  = GD.Load<Texture2D>("res://assets/objects/idol_lamp.png");
		_chargeTex    = GD.Load<Texture2D>("res://assets/objects/charge.png");
		_toolboxTex   = GD.Load<Texture2D>("res://assets/objects/toolbox.png");
		_moldPatchTex = GD.Load<Texture2D>("res://assets/objects/mold_patch.png");
		_goldRockTex  = GD.Load<Texture2D>("res://assets/tiles/singletiles/tile_6.png");
		_rockBaseTex  = GD.Load<Texture2D>("res://assets/tiles/singletiles/tile_0.png");
		_plankTex     = GD.Load<Texture2D>("res://assets/tiles/singletiles/tile_1.png");
		_lavaVentTex  = GD.Load<Texture2D>("res://assets/tiles/singletiles/tile_5.png");
		_crumbledTex  = GD.Load<Texture2D>("res://assets/tiles/singletiles/tile_11.png");
		_crackedTex   = GD.Load<Texture2D>("res://assets/tiles/cracked_floor.png");
		LoadPrizeTex(PrizeType.GrabAndGo,  "res://assets/objects/prize_coin.png");
		LoadPrizeTex(PrizeType.MineOut,    "res://assets/objects/prize_gem.png");
		LoadPrizeTex(PrizeType.HoldPoint,  "res://assets/objects/prize_flag.png");
		LoadPrizeTex(PrizeType.CarryRelic, "res://assets/objects/prize_relic.png");
		LoadItemTex(ItemKind.SpeedPotion,  "res://assets/objects/item_speed.png");
		LoadItemTex(ItemKind.LongerVision, "res://assets/objects/item_vision.png");
		LoadItemTex(ItemKind.BiggerBlast,  "res://assets/objects/item_blast.png");
		LoadItemTex(ItemKind.WaterPlank,   "res://assets/objects/item_plank.png");
		LoadItemTex(ItemKind.SlowMold,     "res://assets/objects/item_mold.png");
		LoadItemTex(ItemKind.Chest,        "res://assets/objects/chest.png");
		LoadItemTex(ItemKind.BossChest,    "res://assets/objects/chest_boss.png");
		LoadItemTex(ItemKind.LifePotion,   "res://assets/objects/item_lifepot.png");
		LoadItemTex(ItemKind.Detonator,    "res://assets/objects/item_detonator.png");
		LoadItemTex(ItemKind.Lantern,      "res://assets/objects/item_lantern.png");
		LoadItemTex(ItemKind.Stone,        "res://assets/objects/stone_pile.png");
		LoadItemTex(ItemKind.TreasureChest,   "res://assets/objects/treasure_chest.png");
		LoadItemTex(ItemKind.IdolVishnu,      "res://assets/objects/idol_vishnu.png");
		LoadItemTex(ItemKind.IdolZeus,        "res://assets/objects/idol_zeus.png");
		LoadItemTex(ItemKind.IdolAnubis,      "res://assets/objects/idol_anubis.png");
		LoadItemTex(ItemKind.IdolOdin,        "res://assets/objects/idol_odin.png");
		LoadItemTex(ItemKind.IdolShiva,       "res://assets/objects/idol_shiva.png");
		LoadItemTex(ItemKind.IdolBuddha,      "res://assets/objects/idol_buddha.png");
		LoadItemTex(ItemKind.IdolRa,          "res://assets/objects/idol_ra.png");
		LoadItemTex(ItemKind.IdolQuetzalcoatl,"res://assets/objects/idol_quetzalcoatl.png");
		LoadItemTex(ItemKind.IdolUrn,         "res://assets/objects/idol_urn.png");
		LoadItemTex(ItemKind.IdolLamp,        "res://assets/objects/idol_lamp.png");
		LoadItemTex(ItemKind.IdolMace,        "res://assets/objects/idol_mace.png");
		LoadItemTex(ItemKind.IdolSceptre,     "res://assets/objects/idol_sceptre.png");
		LoadItemTex(ItemKind.IdolGlobe,       "res://assets/objects/idol_globe.png");
		LoadItemTex(ItemKind.IdolTrophyCup,   "res://assets/objects/idol_trophycup.png");
		LoadItemTex(ItemKind.IdolChalice,     "res://assets/objects/idol_chalice.png");
		LoadItemTex(ItemKind.IdolCrown,       "res://assets/objects/idol_crown.png");
		LoadItemTex(ItemKind.IdolSkull,       "res://assets/objects/idol_skull.png");
		LoadMonsterTex(_ghostTex, "ghost");
		LoadMonsterTex(_priestTex, "priest_spirit");
		_marbleTex       = LoadTemple("marble_0", "marble_1", "marble_2");
		_panelTex        = LoadTemple("panel_0", "panel_1");
		_templeFloorTex  = LoadTemple("floor_0", "floor_1", "floor_2", "floor_0", "floor_1", "floor_2",
			"floor_0", "floor_1", "floor_2", "floor_3");   // the rune is the rare one
		_fallenColumnTex = LoadTemple("fallen_column_a", "fallen_column_b");
		_columnTex       = LoadTemple("column")[0];
		_altarTex        = LoadTemple("altar")[0];
		_jarTex          = LoadTemple("jar")[0];
		_jarSmashedTex   = LoadTemple("jar_smashed")[0];
		_sconceUnlitTex  = LoadTemple("sconce_unlit")[0];
		_sconceLitTex    = LoadTemple("sconce_lit")[0];
		LoadMonsterTex(_slimeTex, "slime");
		LoadMonsterTex(_goatTex,  "goat");
		BuildZombieTextures();
		BuildGhostWalkTextures();
		BuildGoatWalkTextures();
		BuildSlimeWalkTextures();
		_bonesPileTex = GD.Load<Texture2D>("res://assets/monsters/skeleton_bones_pile.png");
		LoadMonsterTex(_skeletonHumanTex, "skeleton_human");
		LoadMonsterTex(_skeletonDinoTex,  "skeleton_dino");
		BuildSkeletonWalkTextures(_skeletonHumanWalkTex, "skeleton_human");
		BuildSkeletonWalkTextures(_skeletonDinoWalkTex,  "skeleton_dino");
		LoadMonsterTex(_waterSnakeTex, "water_snake");
		BuildWaterSnakeWalkTextures();
		for (int f = 0; f <= 8; f++)
		{
			string p = $"res://assets/monsters/octopus/idle_{f}.png";
			if (ResourceLoader.Exists(p)) _octopusIdleTex[f] = GD.Load<Texture2D>(p);
		}
		_lanternGlowTex  = BuildRadialGlowTex();
		_torchGlowTex    = BuildRadialGlowTex(new Color(0.66f, 0.77f, 1.0f, 1f), new Color(0.48f, 0.60f, 0.92f, 1f));
		_crystalGlowTex  = BuildRadialGlowTex(new Color(0.65f, 0.35f, 1.0f, 1f), new Color(0.30f, 0.55f, 1.0f, 1f));
		_waterGlintTex   = BuildRadialGlowTex(new Color(0.78f, 0.90f, 1.0f, 1f), new Color(0.78f, 0.90f, 1.0f, 0f));
		_crystalRockTex  = ResourceLoader.Exists("res://assets/tiles/singletiles/crystal_rock.png")
		                   ? GD.Load<Texture2D>("res://assets/tiles/singletiles/crystal_rock.png") : null;
		_crystalShardTex = ResourceLoader.Exists("res://assets/objects/item_crystal_shard.png")
		                   ? GD.Load<Texture2D>("res://assets/objects/item_crystal_shard.png") : null;
		_portalTex       = ResourceLoader.Exists("res://assets/portals/gate.png")
		                   ? GD.Load<Texture2D>("res://assets/portals/gate.png") : null;
		_pitPropTex = ResourceLoader.Exists("res://assets/objects/pit_prop.png")
		              ? GD.Load<Texture2D>("res://assets/objects/pit_prop.png") : null;
		_railTex = ResourceLoader.Exists("res://assets/tiles/rail.png")
		           ? GD.Load<Texture2D>("res://assets/tiles/rail.png") : null;
		_cartTex = ResourceLoader.Exists("res://assets/objects/mine_cart.png")
		           ? GD.Load<Texture2D>("res://assets/objects/mine_cart.png") : null;
	}

	private static ImageTexture BuildRadialGlowTex(int size = 128) =>
		BuildRadialGlowTex(new Color(1f, 0.85f, 0.4f, 1f), new Color(1f, 0.60f, 0.1f, 1f), size);

	private static ImageTexture BuildRadialGlowTex(Color centre, Color edge, int size = 128)
	{
		var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
		float half = size / 2f;
		for (int y = 0; y < size; y++)
		for (int x = 0; x < size; x++)
		{
			float t = Mathf.Clamp(new Vector2(x - half, y - half).Length() / half, 0f, 1f);
			float a = Mathf.Pow(1f - t, 2.5f);
			img.SetPixel(x, y, new Color(
				Mathf.Lerp(centre.R, edge.R, t),
				Mathf.Lerp(centre.G, edge.G, t),
				Mathf.Lerp(centre.B, edge.B, t),
				a * 0.55f));
		}
		return ImageTexture.CreateFromImage(img);
	}

	private void LoadItemTex(ItemKind kind, string path)
	{
		var t = GD.Load<Texture2D>(path);
		if (t != null) _itemTex[kind] = t;
	}

	private void LoadPrizeTex(PrizeType type, string path)
	{
		if (ResourceLoader.Exists(path)) _prizeTex[(int)type] = GD.Load<Texture2D>(path);
	}

	/// <summary>Where a sprite's feet sit, relative to its tile centre. The ground
	/// shadows are drawn on this same line, so sprite and shadow stay together.</summary>
	public const float GroundLine = 11f;

	/// <summary>How much of a character sprite's source resolution reaches the screen.
	///
	/// Must stay an exact power-of-two fraction. Nearest filtering only looks right on
	/// an exact ratio: at 0.5 it takes every other texel, which is predictable and
	/// crisp, whereas the old fractional scales (0.47, 0.56, 0.71, 0.87) dropped texels
	/// on an irregular lattice and, with the old Linear filter, blurred the art into
	/// continuous tone.
	///
	/// 1.0 renders every authored pixel and is sharpest, but character art is drawn on
	/// 48-120px canvases against a 32px tile, so full size made them tower over the
	/// one-tile corridors. 0.5 costs half the authored detail and returns them to about
	/// their original size.</summary>
	public const float SpriteScale = 0.5f;

	/// <summary>Full source resolution, for creatures that half-scale leaves too small.
	///
	/// Only exact ratios are usable, so the available steps are 1.0 and 0.5 with nothing
	/// between — the old per-creature scales (0.71 for the goat, 0.87 for the ghost) are
	/// exactly the fractional values that resampled the art. Half-scale is relative to
	/// the source, so it shrinks the most generously-padded canvases furthest: it took
	/// the goat down 29% and left the ghost 5px wide, a sixth of a tile.
	///
	/// These render every authored pixel instead. Hitting the old sizes exactly would
	/// mean baking the scale into the art and drawing 1:1 — worth doing if the jump to
	/// full size reads too large.</summary>
	public const float FullScale = 1.0f;

	// Opaque-bottom row per texture. Reading the image is far too slow for a draw call,
	// and a sprite's art never changes, so each is measured once.
	private static readonly System.Collections.Generic.Dictionary<ulong, float> FootRowCache = new();

	/// <summary>The row of a sprite's lowest opaque pixel — its feet.</summary>
	public static float FootRow(Texture2D tex)
	{
		ulong key = tex.GetRid().Id;
		if (FootRowCache.TryGetValue(key, out var cached)) return cached;

		var img = tex.GetImage();
		float row = img.GetHeight();
		for (int y = img.GetHeight() - 1; y >= 0; y--)
		{
			bool any = false;
			for (int x = 0; x < img.GetWidth() && !any; x++)
				any = img.GetPixel(x, y).A > 0.02f;
			if (any) { row = y + 1; break; }
		}
		FootRowCache[key] = row;
		return row;
	}

	/// <summary>Draw a sprite at its own pixel size, standing on the ground line.
	///
	/// Pixel art only survives at a 1:1 ratio — every other scale resamples, and with
	/// filtering on that converts the sprite to continuous tone at display time: a
	/// 27-colour miner squeezed from a 68px source into a 32px rect arrived on screen
	/// as ~196 colours. Tiles looked crisp only because they alone were already 1:1.
	///
	/// Anchoring is by the feet, not the canvas centre. These canvases carry 7-11px of
	/// empty space below the sprite, so centring a full-size canvas drops the feet about
	/// 12px below the tile and away from their own shadow.</summary>
	public static void DrawSpriteGrounded(CanvasItem ci, Texture2D tex, Vector2 c,
		Color? modulate = null, float scale = SpriteScale)
	{
		var s = tex.GetSize() * scale;
		float top = c.Y + GroundLine - FootRow(tex) * scale;
		var rect = new Rect2(c.X - s.X / 2f, top, s.X, s.Y);
		if (modulate.HasValue) ci.DrawTextureRect(tex, rect, false, modulate.Value);
		else                   ci.DrawTextureRect(tex, rect, false);
		if (_hitFlash > 0f) ci.DrawTextureRect(WhiteSilhouette(tex), rect, false, HitFlashCol with { A = _hitFlash });
	}

	// Set around a struck monster's draw so its sprite gets a white silhouette laid over it.
	private static float _hitFlash;
	private static readonly Color HitFlashCol = new(1.6f, 1.6f, 1.6f);
	private static readonly Dictionary<Texture2D, Texture2D> _whiteTex = new();

	private static Texture2D WhiteSilhouette(Texture2D tex)
	{
		if (_whiteTex.TryGetValue(tex, out var white)) return white;
		var image = tex.GetImage();
		if (image.IsCompressed()) image.Decompress();
		image.Convert(Image.Format.Rgba8);
		for (int y = 0; y < image.GetHeight(); y++)
			for (int x = 0; x < image.GetWidth(); x++)
				image.SetPixel(x, y, new Color(1f, 1f, 1f, image.GetPixel(x, y).A));
		return _whiteTex[tex] = ImageTexture.CreateFromImage(image);
	}

	/// <summary>Draw a sprite at 1:1 centred on <paramref name="c"/> — for things that
	/// float or have no feet (the ghost, the octopus).</summary>
	private void DrawSpriteNative(Texture2D tex, Vector2 c)
	{
		var s = tex.GetSize() * SpriteScale;
		DrawTextureRect(tex, new Rect2(c - s / 2f, s), false);
	}

	// Loads n/e/s/w.png from assets/monsters/<folder>/ into a [4] array (0=N 1=E 2=S 3=W).
	private static void LoadMonsterTex(Texture2D?[] arr, string folder)
	{
		var dirs = new[] { "n", "e", "s", "w" };
		for (int i = 0; i < 4; i++)
			arr[i] = GD.Load<Texture2D>($"res://assets/monsters/{folder}/{dirs[i]}.png");
	}

	private void BuildGhostWalkTextures()
	{
		string[] dirName = { "north", "east", "south", "west" };
		for (int d = 0; d < 4; d++)
			for (int f = 0; f <= 8; f++)
			{
				string path = $"res://assets/monsters/ghost/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(path))
					_ghostWalkTex[d, f] = GD.Load<Texture2D>(path);
				string priestPath = $"res://assets/monsters/priest_spirit/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(priestPath))
					_priestWalkTex[d, f] = GD.Load<Texture2D>(priestPath);
			}
	}

	private void BuildGoatWalkTextures()
	{
		string[] dirName = { "north", "east", "south", "west" };
		for (int d = 0; d < 4; d++)
			for (int f = 0; f <= 8; f++)
			{
				string path = $"res://assets/monsters/goat/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(path))
					_goatWalkTex[d, f] = GD.Load<Texture2D>(path);
			}
	}

	private void BuildSlimeWalkTextures()
	{
		string[] dirName = { "north", "east", "south", "west" };
		for (int d = 0; d < 4; d++)
			for (int f = 0; f <= 8; f++)
			{
				string path = $"res://assets/monsters/slime/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(path))
					_slimeWalkTex[d, f] = GD.Load<Texture2D>(path);
			}
	}

	private void BuildSkeletonWalkTextures(Texture2D?[,] arr, string folder)
	{
		string[] dirName = { "north", "east", "south", "west" };
		for (int d = 0; d < 4; d++)
			for (int f = 0; f < 4; f++)
			{
				string path = $"res://assets/monsters/{folder}/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(path))
					arr[d, f] = GD.Load<Texture2D>(path);
			}
	}

	private void BuildWaterSnakeWalkTextures()
	{
		string[] dirName = { "north", "east", "south", "west" };
		for (int d = 0; d < 4; d++)
			for (int f = 0; f <= 8; f++)
			{
				string path = $"res://assets/monsters/water_snake/walk/{dirName[d]}_{f}.png";
				if (ResourceLoader.Exists(path))
					_waterSnakeWalkTex[d, f] = GD.Load<Texture2D>(path);
			}
	}

	private void BuildZombieTextures()
	{
		var dirLetter = new[] { "n", "e", "s", "w" };
		for (int d = 0; d < 4; d++)
		{
			var img = GD.Load<CompressedTexture2D>($"res://assets/miners/miner_{dirLetter[d]}.png")?.GetImage();
			if (img != null)
			{
				img.Convert(Image.Format.Rgba8);
				_zombieIdleTex[d] = ImageTexture.CreateFromImage(TintFull(img, ZombieColor));
			}
			for (int f = 0; f < 4; f++)
			{
				var wImg = GD.Load<CompressedTexture2D>($"res://assets/miners/walk/{dirLetter[d]}{f}.png")?.GetImage();
				if (wImg != null)
				{
					wImg.Convert(Image.Format.Rgba8);
					_zombieWalkTex[d, f] = ImageTexture.CreateFromImage(TintFull(wImg, ZombieColor));
				}
			}
		}
	}

	// Full-replacement tint: every non-transparent pixel becomes luminance × tint.
	// Used for monsters (zombie) where we want the whole sprite recoloured.
	private static Image TintFull(Image src, Color tint)
	{
		var img = (Image)src.Duplicate();
		for (int y = 0; y < img.GetHeight(); y++)
			for (int x = 0; x < img.GetWidth(); x++)
			{
				var px = img.GetPixel(x, y);
				if (px.A < 0.05f) continue;
				float lum = 0.299f * px.R + 0.587f * px.G + 0.114f * px.B;
				float l = lum * 0.6f + 0.4f;
				img.SetPixel(x, y, new Color(tint.R * l, tint.G * l, tint.B * l, px.A));
			}
		return img;
	}

	public void AddExplosionFlash(GridPos pos) => _flashes.Add((pos, 0.4f));
	public void AddExplosionRing(Vector2 center, float maxR) => _rings.Add((center, maxR, 0.5f));
	public void AddRockfallDust(GridPos center, int radius) => _rockfallDusts.Add((center, radius, 0.6f));
	public void AddThrownStone(Vector2 from, Vector2 to) => _throws.Add((from, to, 0f));
	public void AddThrownDynamite(Vector2 from, Vector2 to) => _dynamiteThrows.Add((from, to, 0f));

	// ── Particles ─────────────────────────────────────────────────────────────
	public void EmitExplosionDebris(Vector2 center)
	{
		for (int i = 0; i < 14; i++)
		{
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			float spd = 40f + _fxRng.NextSingle() * 90f;
			Spawn(center.X, center.Y,
				  Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd - 30f,
				  160f, 0.5f + _fxRng.NextSingle() * 0.4f, 1.6f,
				  new Color(0.92f, 0.6f, 0.3f, 1f));
		}
		// Rubble thrown high and wide that lands, bounces and lies about briefly.
		for (int i = 0; i < 26; i++)
		{
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			float shade = 0.7f + _fxRng.NextSingle() * 0.5f;
			SpawnChunk(center, new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (50f + _fxRng.NextSingle() * 110f),
				110f + _fxRng.NextSingle() * 130f, 1.5f + _fxRng.NextSingle() * 1f,
				1f + _fxRng.NextSingle() * 1.3f, new Color(0.44f * shade, 0.38f * shade, 0.31f * shade));
		}
		// Smoke that hangs and drifts up after the flash.
		for (int i = 0; i < 12; i++)
			Spawn(center.X + (_fxRng.NextSingle() - 0.5f) * 40f, center.Y + (_fxRng.NextSingle() - 0.5f) * 40f,
				  (_fxRng.NextSingle() - 0.5f) * 16f, -8f - _fxRng.NextSingle() * 12f,
				  -3f, 1f + _fxRng.NextSingle() * 0.6f, 4f + _fxRng.NextSingle() * 2f,
				  new Color(0.3f, 0.28f, 0.27f, 0.45f), fadeIn: 0.2f);
	}

	// Scorch streaks fanning out from a blast across the floor, fading after a while. Each streak
	// stops at the first wall it meets, so rock the blast didn't break stays clean.
	private sealed class Scorch { public Vector2 C; public float R, Left; public (float Ang, float Len, float Width)[] Rays = null!; }
	private readonly List<Scorch> _scorches = new();
	private const float ScorchSeconds = 5f, ScorchFadeSeconds = 2.5f, ScorchStepPx = 4f;
	private const int ScorchRays = 26;
	private static readonly Color ScorchCol = new(0.03f, 0.022f, 0.018f, 0.4f);

	public void AddScorch(Vector2 centre, float radius)
	{
		var rays = new (float, float, float)[ScorchRays];
		for (int i = 0; i < rays.Length; i++)
			rays[i] = (Mathf.Tau * (i + _fxRng.NextSingle() * 0.8f) / rays.Length,
					   0.55f + _fxRng.NextSingle() * 0.45f,
					   1.5f + _fxRng.NextSingle() * 2.5f);
		_scorches.Add(new Scorch { C = centre, R = radius, Left = ScorchSeconds, Rays = rays });
	}

	private void UpdateScorches(float dt)
	{
		for (int i = _scorches.Count - 1; i >= 0; i--)
			if ((_scorches[i].Left -= dt) <= 0f) _scorches.RemoveAt(i);
	}

	private static bool ScorchesFloor(TileGrid grid, Vector2 at, int ts)
	{
		var p = new GridPos(Mathf.FloorToInt(at.X / ts), Mathf.FloorToInt(at.Y / ts));
		return grid.InBounds(p) && grid.IsWalkable(p) && !grid.Get(p).IsWater();
	}

	private void DrawScorches(TileGrid grid)
	{
		int ts = MatchClient.TileSize;
		foreach (var s in _scorches)
		{
			float a = ScorchCol.A * Mathf.Min(1f, s.Left / ScorchFadeSeconds);
			foreach (var (ang, lenFrac, width) in s.Rays)
			{
				var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
				float len = s.R * lenFrac;
				var prev = s.C;
				for (float d = ScorchStepPx; d <= len; d += ScorchStepPx)
				{
					var next = s.C + dir * d;
					if (!ScorchesFloor(grid, next, ts))
					{
						if (d > ts * 0.5f) break; // hit a wall: the streak ends here
						prev = next;              // still inside the blasted tile at the centre
						continue;
					}
					float t = d / len; // thick and dark near the blast, thin and faint at the tip
					DrawLine(prev, next, ScorchCol with { A = a * (1f - t * 0.8f) }, width * (1f - t * 0.7f));
					prev = next;
				}
			}
		}
	}

	public void EmitWoodSplinters(Vector2 pos)
	{
		for (int i = 0; i < 8; i++)
		{
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			float spd = 45f + _fxRng.NextSingle() * 85f;
			float shade = 0.32f + _fxRng.NextSingle() * 0.22f;
			Spawn(pos.X, pos.Y,
			      Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd - 40f,
			      200f, 0.45f + _fxRng.NextSingle() * 0.35f, 2.6f,
			      new Color(0.30f + shade, 0.20f + shade * 0.7f, 0.10f + shade * 0.4f, 1f));
		}
	}

	public void EmitPickupBurst(Vector2 pos, Color color)
	{
		for (int i = 0; i < 8; i++)
		{
			float ang = -Mathf.Pi / 2f + (_fxRng.NextSingle() - 0.5f) * Mathf.Pi; // upward fan
			float spd = 30f + _fxRng.NextSingle() * 50f;
			Spawn(pos.X, pos.Y, Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd,
				  120f, 0.4f + _fxRng.NextSingle() * 0.3f, 1.3f,
				  new Color(color.R, color.G, color.B, 1f));
		}
	}

	public void EmitMonsterDeath(Vector2 pos, MonsterKind kind)
	{
		Color c = kind switch
		{
			MonsterKind.Slime      => new Color(0.5f, 0.9f, 0.5f, 1f),
			MonsterKind.WaterSnake => new Color(0.4f, 0.85f, 0.8f, 1f),
			_                      => new Color(0.95f, 0.95f, 1f, 1f),
		};
		for (int i = 0; i < 12; i++)
		{
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			float spd = 30f + _fxRng.NextSingle() * 70f;
			Spawn(pos.X, pos.Y, Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd,
				  60f, 0.35f + _fxRng.NextSingle() * 0.3f, 1.5f, c);
		}
	}

	public void EmitMinerDeath(Vector2 pos)
	{
		for (int i = 0; i < 12; i++)
		{
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			float spd = 12f + _fxRng.NextSingle() * 38f;
			Spawn(pos.X, pos.Y - 4f, Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd - 20f,
				  -6f, 0.6f + _fxRng.NextSingle() * 0.5f, 2.0f,
				  new Color(0.55f, 0.55f, 0.58f, 0.85f));
		}
	}

	private void Spawn(float x, float y, float vx, float vy, float gravity, float life, float size, Color c, float fadeIn = 0f)
		=> _particles.Emit(new Particle
		{
			X = x, Y = y, Vx = vx, Vy = vy, Gravity = gravity,
			Life = life, MaxLife = life, Size = size,
			R = c.R, G = c.G, B = c.B, A = c.A, FadeIn = fadeIn,
		});

	// Dust hanging in the local miner's torchlight. Particles sit under the darkness layer, so
	// these only show where the torch reaches. The over-bright colour lets the nearest catch the bloom.
	private void EmitTorchDust(TileGrid grid, int ts, float dt)
	{
		_torchDustTimer += dt;
		if (_torchDustTimer < TorchDustInterval || _particles.Count >= TorchDustCap) return;
		_torchDustTimer = 0f;
		foreach (var m in _client.Miners)
		{
			if (m.Id != _client.LocalMinerId || !m.Alive) continue;
			var vis = _client.MinerVisualPos(m.Id, m.X, m.Y);
			float angle = _fxRng.NextSingle() * Mathf.Tau;
			float dist = Mathf.Sqrt(_fxRng.NextSingle()) * TorchDustRadiusTiles * ts;
			float x = vis.X + Mathf.Cos(angle) * dist, y = vis.Y + Mathf.Sin(angle) * dist;
			var tile = new GridPos(Mathf.FloorToInt(x / ts), Mathf.FloorToInt(y / ts));
			if (!grid.InBounds(tile) || !grid.IsWalkable(tile) || !_client.Fog.IsVisible(tile)) return;
			Spawn(x, y, (_fxRng.NextSingle() - 0.5f) * 7f, (_fxRng.NextSingle() - 0.5f) * 4f,
				  0f, 3f + _fxRng.NextSingle() * 2.5f, 0.6f, TorchDustCol, fadeIn: 1.2f);
			return;
		}
	}

	// Drops landing on visible water: an expanding ring, and sometimes the sound of it.
	private void EmitWaterRipple(int x, int y, int ts)
	{
		float tremor = _client.TremorIntensity;
		if (_ripples.Count >= MaxRipples + (int)(TremorExtraRipples * tremor)) return;
		var pos = new Vector2(x * ts + ts * (0.2f + _fxRng.NextSingle() * 0.6f), y * ts + ts * (0.2f + _fxRng.NextSingle() * 0.6f));
		_ripples.Add((pos, 0f));
		if (_fxRng.NextSingle() < (tremor > 0f ? TremorRippleSoundChance : RippleSoundChance)) _client.RaiseAmbientDrip(pos);
		if (tremor <= 0f) return;
		for (int i = 0; i < 3; i++)   // the shaken surface throws up droplets
			Spawn(pos.X, pos.Y, (_fxRng.NextSingle() - 0.5f) * 36f, -30f - _fxRng.NextSingle() * 40f * tremor,
				  160f, 0.3f + _fxRng.NextSingle() * 0.2f, 1f, SplashCol);
	}

	private void UpdateRipples(float dt)
	{
		for (int i = _ripples.Count - 1; i >= 0; i--)
		{
			var r = _ripples[i];
			r.age += dt;
			if (r.age >= RippleSeconds) _ripples.RemoveAt(i);
			else _ripples[i] = r;
		}
	}

	private void DrawRipples(int ts)
	{
		foreach (var (pos, age) in _ripples)
		{
			float t = age / RippleSeconds;
			float reach = ts * (0.28f + 0.04f * _client.TremorIntensity);
			DrawArc(pos, 1f + t * reach, 0f, Mathf.Tau, 16, RippleCol with { A = RippleCol.A * (1f - t) }, 1f);
		}
	}

	/// <summary>A distant rumble shakes grit loose: it falls from the faces of visible walls.</summary>
	public void ShakeLooseGrit(float chancePerWall = GritChancePerWall, bool pebbles = false)
	{
		var grid = _client.Grid;
		int ts = MatchClient.TileSize;
		var (vx0, vx1, vy0, vy1) = VisibleTileRange(grid, ts);
		for (int y = vy0; y < vy1; y++)
			for (int x = vx0; x <= vx1; x++)
			{
				if (_fxRng.NextSingle() >= chancePerWall) continue;
				var wall = new GridPos(x, y);
				if (grid.IsWalkable(wall) || !_client.Fog.IsVisible(wall)) continue;
				if (!grid.IsWalkable(new GridPos(x, y + 1))) continue;
				for (int i = 0; i < 4; i++)
					Spawn(x * ts + _fxRng.NextSingle() * ts, (y + 1) * ts - _fxRng.NextSingle() * 6f,
						  (_fxRng.NextSingle() - 0.5f) * 8f, _fxRng.NextSingle() * 6f,
						  90f, 0.45f + _fxRng.NextSingle() * 0.35f, 0.7f, GritCol);
				if (pebbles)
					Spawn(x * ts + _fxRng.NextSingle() * ts, (y + 1) * ts - _fxRng.NextSingle() * 6f,
						  (_fxRng.NextSingle() - 0.5f) * 14f, _fxRng.NextSingle() * 10f,
						  220f, 0.4f, 1.5f, PebbleCol);
			}
	}

	// Gas drifts over its tiles; a coming flood pulses blue on the floor it will cover.
	private void DrawEventTiles(int ts)
	{
		bool gas = _client.MineEvent == MineEventKind.Firedamp;
		if (!gas && _client.MineEvent != MineEventKind.FlashFlood) return;
		float time = (float)Time.GetTicksMsec() * 0.002f;
		var grid = _client.Grid;
		foreach (var t in _client.EventTiles)
		{
			var p = new GridPos(t.X, t.Y);
			if (!_client.Fog.IsVisible(p) || (!gas && grid.Get(p) != TileType.Floor)) continue;
			var col = gas ? GasCol : FloodWarningCol;
			float wave = gas ? 0.65f + 0.35f * Mathf.Sin(time + (t.X + t.Y) * 0.9f)
			                 : 0.45f + 0.55f * Mathf.Sin(time * 2.5f + (t.X + t.Y) * 0.9f);   // a quicker, deeper pulse: danger
			DrawRect(new Rect2(t.X * ts, t.Y * ts, ts, ts), col with { A = col.A * wave });
		}
	}

	private void EmitSeamSparks(float dt)
	{
		if (_client.MineEvent != MineEventKind.GoldSeam) return;
		int ts = MatchClient.TileSize;
		foreach (var t in _client.EventTiles)
			if (_fxRng.NextSingle() < dt * 8f && _client.Fog.IsVisible(new GridPos(t.X, t.Y))
				&& _client.Grid.Get(new GridPos(t.X, t.Y)) == TileType.GoldRock)
				Spawn(t.X * ts + _fxRng.NextSingle() * ts, t.Y * ts + _fxRng.NextSingle() * ts,
					  0f, -18f, 0f, 0.6f, 1.2f, SeamSparkCol);
	}

	// The floor a marked rock will bury pulses red for as long as the rock is still up.
	private void DrawTremorDanger(int ts)
	{
		float pulse = 0.65f + 0.35f * Mathf.Sin((float)Time.GetTicksMsec() * 0.008f);
		var col = TremorDangerCol with { A = TremorDangerCol.A * pulse };
		var grid = _client.Grid;
		foreach (var t in _client.TremorTargets)
		{
			int radius = grid.Get(new GridPos(t.X, t.Y)).TremorFallRadius();
			for (int dy = -radius; dy <= radius; dy++)
				for (int dx = -radius; dx <= radius; dx++)
				{
					var p = new GridPos(t.X + dx, t.Y + dy);
					if (grid.InBounds(p) && grid.Get(p) == TileType.Floor && _client.Fog.IsVisible(p))
						DrawRect(new Rect2(p.X * ts, p.Y * ts, ts, ts), col);
				}
		}
	}

	// All visible walls shed dust; rock that's about to fall streams pebbles, which is the warning.
	private void EmitTremorDebris(float dt)
	{
		float intensity = _client.TremorIntensity;
		if (intensity <= 0f) return;
		_tremorDebrisTimer += dt;
		if (_tremorDebrisTimer < TremorDebrisInterval) return;
		_tremorDebrisTimer = 0f;

		ShakeLooseGrit(GritChancePerWall * intensity, pebbles: true);

		int ts = MatchClient.TileSize;
		foreach (var t in _client.TremorTargets)
		{
			if (!_client.Fog.IsVisible(new GridPos(t.X, t.Y))) continue;
			for (int i = 0; i < 5; i++)
				Spawn(t.X * ts + _fxRng.NextSingle() * ts, t.Y * ts + _fxRng.NextSingle() * ts,
					  (_fxRng.NextSingle() - 0.5f) * 30f, _fxRng.NextSingle() * 20f,
					  220f, 0.35f + _fxRng.NextSingle() * 0.3f, 1.5f, PebbleCol);
		}
	}

	private void EmitParticleEffects(float dt)
	{
		var grid = _client.Grid;
		int ts = MatchClient.TileSize;
		bool spectating = _client.FogRenderer?.SpectatorMode == true;

		_miningDustTimer += dt;
		bool emitDust = _miningDustTimer >= 0.06f;
		if (emitDust) _miningDustTimer = 0f;

		foreach (var m in _client.Miners)
		{
			if (!m.Alive) continue;
			var mp = new GridPos(m.X, m.Y);
			if (!spectating && !_client.Fog.IsVisible(mp)) continue;

			// Footstep: splash on water, dust puff on dry ground.
			// Keyed on the sprite, not m.X/m.Y: those jump to the next tile as a step starts,
			// a full cell ahead of the miner on screen.
			var vis = _client.MinerVisualPos(m.Id, m.X, m.Y);
			var foot = new GridPos(Mathf.FloorToInt(vis.X / ts), Mathf.FloorToInt(vis.Y / ts));
			if (_lastFootTile.TryGetValue(m.Id, out var last) && (last.X != foot.X || last.Y != foot.Y))
			{
				float fx = vis.X, fy = vis.Y + ts * 0.3f;
				if (grid.Get(foot).IsWater())
					for (int i = 0; i < 5; i++)
						Spawn(fx + (_fxRng.NextSingle() - 0.5f) * 10f, fy - 4f,
							  (_fxRng.NextSingle() - 0.5f) * 22f, -22f - _fxRng.NextSingle() * 18f,
							  70f, 0.3f + _fxRng.NextSingle() * 0.2f, 1.3f,
							  new Color(0.6f, 0.82f, 1f, 0.9f));
				else
					for (int i = 0; i < 3; i++)
						Spawn(fx + (_fxRng.NextSingle() - 0.5f) * 8f, fy,
							  (_fxRng.NextSingle() - 0.5f) * 14f, -6f - _fxRng.NextSingle() * 8f,
							  40f, 0.35f + _fxRng.NextSingle() * 0.2f, 1.3f,
							  new Color(0.62f, 0.58f, 0.5f, 0.7f));
			}
			_lastFootTile[m.Id] = foot;

			// Mining dust while actively mining (facing the wall being dug).
			if (emitDust && m.Activity == 1 && m.ActivityRemaining > 0)
			{
				int fdx = m.Facing == 1 ? 1 : m.Facing == 3 ? -1 : 0;
				int fdy = m.Facing == 0 ? -1 : m.Facing == 2 ? 1 : 0;
				float cx = (m.X + fdx) * ts + ts / 2f, cy = (m.Y + fdy) * ts + ts / 2f;
				for (int i = 0; i < 2; i++)
					Spawn(cx + (_fxRng.NextSingle() - 0.5f) * 10f, cy + (_fxRng.NextSingle() - 0.5f) * 10f,
						  (_fxRng.NextSingle() - 0.5f) * 24f, -20f - _fxRng.NextSingle() * 20f,
						  90f, 0.4f + _fxRng.NextSingle() * 0.3f, 1.5f,
						  new Color(0.55f, 0.45f, 0.34f, 0.9f));
			}
		}

		// Lava embers on visible lava/vent tiles.
		var (vx0, vx1, vy0, vy1) = VisibleTileRange(grid, ts);
		for (int y = vy0; y <= vy1; y++)
			for (int x = vx0; x <= vx1; x++)
			{
				var tt = grid.Get(new GridPos(x, y));
				if (tt.IsWater())
				{
					float ripples = RipplesPerTileSecond + TremorRipplesPerTileSecond * _client.TremorIntensity;
					if (_fxRng.NextSingle() < dt * ripples && _client.Fog.IsVisible(new GridPos(x, y)))
						EmitWaterRipple(x, y, ts);
					continue;
				}
				if (tt != TileType.Lava && tt != TileType.LavaVent) continue;
				if (_fxRng.NextSingle() >= dt * 1.6f) continue;   // ~1.6 embers/sec/tile
				float ex = x * ts + ts * 0.2f + _fxRng.NextSingle() * ts * 0.6f;
				float ey = y * ts + ts * 0.6f;
				Spawn(ex, ey, (_fxRng.NextSingle() - 0.5f) * 10f, -18f - _fxRng.NextSingle() * 22f,
					  -8f, 0.6f + _fxRng.NextSingle() * 0.5f, 1.2f,
					  new Color(1f, 0.55f, 0.16f, 1f));
			}

		// Ambient dust motes: keep a faint drifting population inside the viewport.
		_moteTimer += dt;
		if (_moteTimer >= 0.15f && _particles.Count < 140)
		{
			_moteTimer = 0f;
			float wx0 = vx0 * ts, wy0 = vy0 * ts;
			float ww = (vx1 - vx0 + 1) * ts, wh = (vy1 - vy0 + 1) * ts;
			Spawn(wx0 + _fxRng.NextSingle() * ww, wy0 + _fxRng.NextSingle() * wh,
				  (_fxRng.NextSingle() - 0.5f) * 6f, -3f - _fxRng.NextSingle() * 4f,
				  0f, 3.5f + _fxRng.NextSingle() * 2.5f, 1.0f,
				  new Color(0.82f, 0.85f, 0.9f, 0.35f));
		}
		EmitTorchDust(grid, ts, dt);
		UpdateRipples(dt);

		// Dynamite fuse crackle: a small spark off each lit, visible charge.
		foreach (var ch in _client.Charges)
		{
			if (ch.FuseRemaining <= 0) continue;
			var cp = new GridPos(ch.X, ch.Y);
			if (!spectating && !_client.Fog.IsVisible(cp)) continue;
			if (_fxRng.NextSingle() >= dt * FuseSparkRate) continue;
			float sx = ch.X * ts + ts / 2f + (_fxRng.NextSingle() - 0.5f) * 4f;
			float sy = ch.Y * ts + ts * 0.3f;
			Spawn(sx, sy, (_fxRng.NextSingle() - 0.5f) * 20f, -25f - _fxRng.NextSingle() * 20f,
				  40f, 0.2f + _fxRng.NextSingle() * 0.15f, 1.0f, new Color(1f, 0.8f, 0.25f, 1f));
		}
	}

	private void SpawnChunk(Vector2 pos, Vector2 vel, float vz, float life, float size, Color col)
	{
		if (_chunks.Count >= ChunkCap) _chunks.RemoveAt(0);   // oldest first: it has settled by now
		_chunks.Add(new Chunk { Pos = pos, Vel = vel, Vz = vz, Life = life, MaxLife = life, Size = size, Col = col });
	}

	private void UpdateChunks(float dt)
	{
		var grid = _client.Grid;
		int ts = MatchClient.TileSize;
		for (int i = _chunks.Count - 1; i >= 0; i--)
		{
			var c = _chunks[i];
			c.Life -= dt;
			if (c.Life <= 0f) { _chunks.RemoveAt(i); continue; }
			c.Vz -= ChunkGravity * dt;
			c.Z += c.Vz * dt;
			if (c.Z <= 0f)
			{
				c.Z = 0f;
				if (c.Vz < -30f) { c.Vz = -c.Vz * ChunkBounce; c.Vel *= 0.6f; }
				else { c.Vz = 0f; c.Vel *= Mathf.Max(0f, 1f - 7f * dt); }   // rolling to a stop
			}
			var next = c.Pos + c.Vel * dt;
			var tile = new GridPos(Mathf.FloorToInt(next.X / ts), Mathf.FloorToInt(next.Y / ts));
			if (grid.InBounds(tile) && grid.IsWalkable(tile)) c.Pos = next;
			else c.Vel = Vector2.Zero;   // hit a wall: drop where it is
			_chunks[i] = c;
		}
	}

	private void DrawChunks()
	{
		foreach (var c in _chunks)
		{
			float fade = Mathf.Min(1f, c.Life / (c.MaxLife * 0.3f));   // full until the last 30%
			float s = c.Size;
			if (c.Z > 0.5f)
				DrawRect(new Rect2(c.Pos.X - s, c.Pos.Y - s * 0.5f, s * 2f, s), ChunkShadowCol with { A = ChunkShadowCol.A * fade });
			var top = new Vector2(c.Pos.X - s, c.Pos.Y - s - c.Z);
			DrawRect(new Rect2(top, new Vector2(s * 2f, s * 2f)), c.Col with { A = c.Col.A * fade });
			// Darker lower-right edge so each chunk reads as a lump, not a pixel.
			DrawRect(new Rect2(top + new Vector2(s, s), new Vector2(s, s)),
				new Color(c.Col.R * 0.55f, c.Col.G * 0.55f, c.Col.B * 0.55f, c.Col.A * fade));
		}
	}

	// A mined-out tile breaks apart: lumps of its rock hop out and settle, under a puff of dust.
	// Gold throws bright flecks too; crystal and marble shatter in their own colours.
	public void EmitRockBreak(Vector2 center, TileType kind)
	{
		int ts = MatchClient.TileSize;
		Color baseCol = kind switch
		{
			TileType.GoldRock    => new Color(0.42f, 0.35f, 0.27f),
			TileType.CrystalRock => new Color(0.62f, 0.45f, 1.1f),
			TileType.MarblePanel => new Color(0.86f, 0.84f, 0.8f),
			_                    => new Color(0.44f, 0.38f, 0.31f),
		};
		for (int i = 0; i < 10; i++)
		{
			float shade = 0.8f + _fxRng.NextSingle() * 0.4f;
			var col = kind == TileType.GoldRock && i % 3 == 0
				? new Color(1.5f, 1.15f, 0.4f)                              // HDR: gold nuggets glow
				: new Color(baseCol.R * shade, baseCol.G * shade, baseCol.B * shade);
			float ang = _fxRng.NextSingle() * Mathf.Tau;
			var start = center + new Vector2((_fxRng.NextSingle() - 0.5f) * ts * 0.6f, (_fxRng.NextSingle() - 0.5f) * ts * 0.6f);
			SpawnChunk(start, new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (20f + _fxRng.NextSingle() * 45f),
				60f + _fxRng.NextSingle() * 80f, 1.4f + _fxRng.NextSingle() * 1.2f,
				1f + _fxRng.NextSingle() * 1.1f, col);
		}
		for (int i = 0; i < 7; i++)
			Spawn(center.X + (_fxRng.NextSingle() - 0.5f) * ts * 0.7f, center.Y + (_fxRng.NextSingle() - 0.5f) * ts * 0.7f,
				(_fxRng.NextSingle() - 0.5f) * 18f, -6f - _fxRng.NextSingle() * 10f,
				-4f, 0.7f + _fxRng.NextSingle() * 0.4f, 3f, new Color(0.58f, 0.52f, 0.44f, 0.4f), fadeIn: 0.05f);
		if (kind == TileType.GoldRock)
			for (int i = 0; i < 12; i++)
			{
				float ang = _fxRng.NextSingle() * Mathf.Tau;
				float spd = 30f + _fxRng.NextSingle() * 60f;
				Spawn(center.X, center.Y, Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd - 25f,
					90f, 0.4f + _fxRng.NextSingle() * 0.3f, 0.9f, new Color(2.2f, 1.8f, 0.7f, 1f));
			}
	}

	private void DrawParticles()
	{
		foreach (var p in _particles.Live)
		{
			float fade = p.Fade;
			if (fade <= 0f) continue;
			DrawRect(new Rect2(p.X - p.Size, p.Y - p.Size, p.Size * 2f, p.Size * 2f),
				new Color(p.R, p.G, p.B, p.A * fade));
		}
	}

	private void UpdateFloatingTexts(float dt)
	{
		for (int i = _floatTexts.Count - 1; i >= 0; i--)
		{
			var f = _floatTexts[i];
			f.life -= dt;
			f.pos.Y -= FloatRiseSpeed * dt;
			if (f.life <= 0f) _floatTexts.RemoveAt(i);
			else _floatTexts[i] = f;
		}
	}

	private void DrawFloatingTexts()
	{
		var font = ThemeDB.FallbackFont;
		const float w = 48f;
		foreach (var f in _floatTexts)
		{
			var col = f.color;
			col.A = f.maxLife > 0f ? f.life / f.maxLife : 0f;
			DrawString(font, new Vector2(f.pos.X - w / 2f, f.pos.Y), f.text,
				HorizontalAlignment.Center, w, 14, col);
		}
	}

	public override void _Process(double delta)
	{
		for (int i = _flashes.Count - 1; i >= 0; i--)
		{
			var f = _flashes[i];
			f.life -= (float)delta;
			if (f.life <= 0) _flashes.RemoveAt(i);
			else _flashes[i] = f;
		}
		for (int i = _rings.Count - 1; i >= 0; i--)
		{
			var r = _rings[i];
			r.life -= (float)delta;
			if (r.life <= 0) _rings.RemoveAt(i);
			else _rings[i] = r;
		}
		for (int i = _rockfallDusts.Count - 1; i >= 0; i--)
		{
			var d = _rockfallDusts[i];
			d.life -= (float)delta;
			if (d.life <= 0) _rockfallDusts.RemoveAt(i);
			else _rockfallDusts[i] = d;
		}
		float flightDur = (float)MatchClient.StoneFlightSeconds;
		for (int i = _throws.Count - 1; i >= 0; i--)
		{
			var t = _throws[i];
			t.life += (float)delta;
			if (t.life >= flightDur) { _stoneImpacts.Add((t.to, 0f)); _throws.RemoveAt(i); }
			else _throws[i] = t;
		}
		// Thrown dynamite arcs the same way; on landing the ticking stick + blast are driven
		// by the ChargeSnapshot and Explosion event, so we just retire the flight visual.
		for (int i = _dynamiteThrows.Count - 1; i >= 0; i--)
		{
			var t = _dynamiteThrows[i];
			t.life += (float)delta;
			if (t.life >= flightDur) _dynamiteThrows.RemoveAt(i);
			else _dynamiteThrows[i] = t;
		}
		const float ImpactDur = 0.45f;
		for (int i = _stoneImpacts.Count - 1; i >= 0; i--)
		{
			var s = _stoneImpacts[i];
			s.life += (float)delta;
			if (s.life >= ImpactDur) _stoneImpacts.RemoveAt(i);
			else _stoneImpacts[i] = s;
		}
		for (int i = _floodAdvances.Count - 1; i >= 0; i--)
		{
			var fa = _floodAdvances[i];
			fa.life += (float)delta;
			if (fa.life >= FloodAnimSeconds) _floodAdvances.RemoveAt(i);
			else _floodAdvances[i] = fa;
		}
		float dt = (float)delta;
		_particles.Update(dt);
		UpdateChunks(dt);
		UpdateScorches(dt);
		EmitParticleEffects(dt);
		EmitTremorDebris(dt);
		EmitSeamSparks(dt);
		UpdateFloatingTexts(dt);
		QueueRedraw();
	}

	// Visible tile range in grid coords, derived from the camera's world-space viewport
	// rect (the active Camera2D drives GetViewport().CanvasTransform). Every full-grid
	// _Draw pass culls to this so deep/flooded floors (up to ~112x112 ≈ 12k tiles) only
	// pay for on-screen tiles each frame instead of redrawing the whole map.
	private (int minX, int maxX, int minY, int maxY) VisibleTileRange(TileGrid grid, int ts)
	{
		Rect2 world = GetViewport().CanvasTransform.AffineInverse() * GetViewportRect();
		int minTx = Mathf.Max(0, (int)Mathf.Floor(world.Position.X / ts) - 1);
		int minTy = Mathf.Max(0, (int)Mathf.Floor(world.Position.Y / ts) - 1);
		int maxTx = Mathf.Min(grid.Width  - 1, (int)Mathf.Floor((world.Position.X + world.Size.X) / ts) + 1);
		int maxTy = Mathf.Min(grid.Height - 1, (int)Mathf.Floor((world.Position.Y + world.Size.Y) / ts) + 1);
		return (minTx, maxTx, minTy, maxTy);
	}

	// Iterate only the on-screen tile rectangle. Avoids walking the whole grid
	// (up to ~12k tiles) every frame just to skip off-screen tiles in _Draw.
	// Stamps spill onto neighbouring tiles, so each block checks it lands on walkable floor.
	private static bool IsDetailFloor(TileGrid grid, int worldX, int worldY, int ts)
	{
		var p = new GridPos(worldX / ts, worldY / ts);
		if (worldX < 0 || worldY < 0 || !grid.InBounds(p)) return false;
		var t = grid.Get(p);
		return t == TileType.Floor || t == TileType.Cracked || t == TileType.Crumbling;
	}

	// Wall depth: a face along the bottom of walls with open ground below, and a contact shadow on
	// open ground beside walls, heaviest under a wall since it is lit from the viewer's side.
	private const float WallFaceDepth = 0.2f;   // fraction of a tile
	// Alphas look high, but blending happens in linear light, which reads about half as dark.
	private static readonly Color WallFaceTop = new(0f, 0f, 0f, 0.25f);
	private static readonly Color WallFaceBottom = new(0f, 0f, 0f, 0.7f);
	private static readonly (int dx, int dy, float depth, float alpha)[] WallShadowSides =
	{
		(0, -1, 0.45f, 0.7f),    // wall above: the shadow it casts down-screen
		(-1, 0, 0.25f, 0.45f),
		(1,  0, 0.25f, 0.45f),
		(0,  1, 0.12f, 0.25f),   // wall below: its face is lit, so only a faint crease
	};
	private readonly Vector2[] _quadPts = new Vector2[4];
	private readonly Color[] _quadCols = new Color[4];

	private void DrawWallDepth(TileGrid grid, int vx0, int vx1, int vy0, int vy1, int ts)
	{
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			var t = grid.Get(p);
			if (t.BlocksSight())
			{
				var below = new GridPos(p.X, p.Y + 1);
				if (!grid.InBounds(below) || !TakesWallShadow(grid.Get(below))) continue;
				float face = ts * WallFaceDepth, top = (p.Y + 1) * ts - face;
				DrawGradientQuad(new Rect2(p.X * ts, top, ts, face), WallFaceTop, WallFaceTop, WallFaceBottom, WallFaceBottom);
				continue;
			}
			if (!TakesWallShadow(t)) continue;

			float x0 = p.X * ts, y0 = p.Y * ts;
			foreach (var (dx, dy, depth, alpha) in WallShadowSides)
			{
				var n = new GridPos(p.X + dx, p.Y + dy);
				if (!grid.InBounds(n) || !grid.Get(n).BlocksSight()) continue;
				float d = ts * depth;
				var dark = new Color(0f, 0f, 0f, alpha);
				var clear = new Color(0f, 0f, 0f, 0f);
				switch (dx, dy)
				{
					case (0, -1): DrawGradientQuad(new Rect2(x0, y0, ts, d), dark, dark, clear, clear); break;
					case (0, 1):  DrawGradientQuad(new Rect2(x0, y0 + ts - d, ts, d), clear, clear, dark, dark); break;
					case (-1, 0): DrawGradientQuad(new Rect2(x0, y0, d, ts), dark, clear, dark, clear); break;
					default:      DrawGradientQuad(new Rect2(x0 + ts - d, y0, d, ts), clear, dark, clear, dark); break;
				}
			}
		}
	}

	// Lava glows, so a shadow on it would read as cooling.
	private static bool TakesWallShadow(TileType t) =>
		t.IsEnterable() && t != TileType.Lava && t != TileType.LavaVent;

	private void DrawGradientQuad(Rect2 r, Color topLeft, Color topRight, Color bottomLeft, Color bottomRight)
	{
		_quadPts[0] = r.Position;
		_quadPts[1] = new Vector2(r.End.X, r.Position.Y);
		_quadPts[2] = r.End;
		_quadPts[3] = new Vector2(r.Position.X, r.End.Y);
		_quadCols[0] = topLeft;
		_quadCols[1] = topRight;
		_quadCols[2] = bottomRight;
		_quadCols[3] = bottomLeft;
		DrawPolygon(_quadPts, _quadCols);
	}

	private static System.Collections.Generic.IEnumerable<GridPos> VisibleTiles(int vx0, int vx1, int vy0, int vy1)
	{
		for (int y = vy0; y <= vy1; y++)
			for (int x = vx0; x <= vx1; x++)
				yield return new GridPos(x, y);
	}

	public override void _Draw()
	{
		if (_client == null) return;
		var grid = _client.Grid;
		int ts = MatchClient.TileSize;
		var (vx0, vx1, vy0, vy1) = VisibleTileRange(grid, ts);

		// Water: polygon-based tiles with procedurally rounded outer corners.
		// Polygons are cached after first draw since water tiles never change mid-game.
		EnsureWaterCache();
		float wTime = (float)Time.GetTicksMsec() / 1000f;
		for (int wi = 0; wi < _waterTiles!.Length; wi++)
		{
			var p = _waterTiles[wi];
			if (p.X < vx0 || p.X > vx1 || p.Y < vy0 || p.Y > vy1) continue; // off-screen: skip polygon + sparkles
			bool deep = grid.Get(p) == TileType.DeepWater;
			if (_waterUnderlays![wi] is { } underlay) DrawPolygon(underlay, _shallowWaterCol);
			DrawPolygon(_waterPolys![wi], deep ? _deepWaterCol : _shallowWaterCol);

			DrawWaterSurface(p, deep, _waterEdges![wi], ts, wTime);
		}

		// Rising-flood front: each conquered tile fills from its edge-ward side with a wavy
		// leading edge. The settled tilemap paint is deferred by MatchClient for the same
		// duration, so this animated fill is the only water shown until it hands off.
		_animatingTiles.Clear();
		for (int fi = 0; fi < _floodAdvances.Count; fi++)
		{
			var fa = _floodAdvances[fi];
			_animatingTiles.Add(fa.pos);
			if (fa.pos.X < vx0 || fa.pos.X > vx1 || fa.pos.Y < vy0 || fa.pos.Y > vy1) continue;
			DrawFloodAdvance(fa.pos, fa.type, fa.fromDir, fa.life, ts, wTime);
		}

		// Settled flood water: not in the static polygon cache, so only the base tilemap draws
		// it — and that layer can be depth-tinted, showing purple. Paint the pools' colour on top
		// with their glints, specks and shoreline. Tiles still creeping in are drawn by the pass
		// above, so skip them.
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			var tt = grid.Get(p);
			if (!tt.IsWater() || _staticWaterSet!.Contains(p) || _animatingTiles.Contains(p)) continue;
			bool deep = tt == TileType.DeepWater;
			DrawRect(new Rect2(p.X * ts, p.Y * ts, ts, ts), deep ? _deepWaterCol[0] : _shallowWaterCol[0]);
			byte e = 0;
			if (!IsWater(grid, p.X, p.Y - 1)) e |= 1; // N
			if (!IsWater(grid, p.X + 1, p.Y)) e |= 2; // E
			if (!IsWater(grid, p.X, p.Y + 1)) e |= 4; // S
			if (!IsWater(grid, p.X - 1, p.Y)) e |= 8; // W
			DrawWaterSurface(p, deep, e, ts, wTime);
		}

		// Procedural rough-stone floor — covers the PixelLab floor texture with per-tile brightness
		// variation and small grain marks, making the floor look like unworked natural stone.
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			var t = grid.Get(p);
			if (t != TileType.Floor && t != TileType.Cracked && t != TileType.Crumbling) continue;
			float x0 = p.X * ts, y0 = p.Y * ts;
			uint h = (uint)(p.X * 73856093 ^ p.Y * 19349663);
			float v = 0.97f + (h & 0x3Fu) * (0.06f / 63f); // brightness 0.97..1.03; any wider reads as a checkerboard
			DrawRect(new Rect2(x0, y0, ts, ts), new Color(0.27f * v, 0.25f * v, 0.23f * v));
			for (int g = 0; g < 3; g++)
			{
				uint h2 = h ^ (uint)(g * 2654435761u);
				DrawRect(
					new Rect2(x0 + (h2 & 0x1Fu) * (ts - 3) / 31f, y0 + ((h2 >> 8) & 0x1Fu) * (ts - 2) / 31f,
							  2 + (int)((h2 >> 16) & 3u), 1 + (int)((h2 >> 20) & 2u)),
					new Color(0.15f, 0.13f, 0.12f, 0.55f));
			}
		}

		// Hairline cracks, pebbles and stains that cross tile edges. Only anchored on plain floor,
		// and kept subtle, so they can't be mistaken for the Cracked and Crumbling hazard tiles.
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			if (grid.Get(p) != TileType.Floor) continue;
			if (!FloorDetail.TryPick(p.X, p.Y, out var stamp, out int ox, out int oy)) continue;
			int ax = p.X * ts + ox, ay = p.Y * ts + oy;
			foreach (var px in stamp!.Pixels)
			{
				int dx = ax + px.X, dy = ay + px.Y;
				if (!IsDetailFloor(grid, dx, dy, ts) || !IsDetailFloor(grid, dx + px.W - 1, dy + px.H - 1, ts)) continue;
				DrawRect(new Rect2(dx, dy, px.W, px.H), px.Light ? DetailLightCol : stamp.Kind switch
				{
					FloorDetailKind.Crack => DetailCrackCol,
					FloorDetailKind.Pebbles => DetailShadowCol,
					FloorDetailKind.Damp => DetailDampCol,
					_ => DetailStainCol,
				});
			}
		}

		DrawScorches(grid);

		// Scattered bone fragments on ~5% of floor tiles — 4 variants, seeded by position.
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			if (grid.Get(p) != TileType.Floor) continue;
			uint h = (uint)(p.X * 3266489917u ^ p.Y * 2246822519u ^ 0xBEEFu);
			if ((h & 0x13u) != 1u) continue; // ~5% of floor tiles
			float x0 = p.X * ts, y0 = p.Y * ts;
			float cx = x0 + ts * 0.5f + ((h >> 5) & 0x7u) - 3.5f;
			float cy = y0 + ts * 0.5f + ((h >> 9) & 0x7u) - 3.5f;
			var col = new Color(0.72f, 0.66f, 0.55f, 0.38f);
			float angle = ((h >> 16) & 0xFFu) * (Mathf.Tau / 255f); // random rotation
			var rot = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
			var perp = new Vector2(-rot.Y, rot.X);
			switch ((h >> 14) & 0x3u)
			{
				case 0: // Single rib — curved elongated bone
				{
					var a = new Vector2(cx, cy) - rot * 8f;
					var b = new Vector2(cx, cy) + rot * 8f;
					DrawLine(a, b, col, 2.5f);
					DrawCircle(a, 2f, col);
					DrawCircle(b, 1.5f, col);
					// Slight curve suggestion via a midpoint offset
					DrawCircle(new Vector2(cx, cy) + perp * 2f, 1.2f, col);
					break;
				}
				case 1: // Vertebrae cluster — 3–4 small ovals in a line
				{
					for (int i = -1; i <= 2; i++)
					{
						var vc = new Vector2(cx, cy) + rot * (i * 4.5f);
						DrawCircle(vc, 2.2f, col);
						DrawLine(vc - perp * 2f, vc + perp * 2f, col, 1f); // transverse process
					}
					break;
				}
				case 2: // Finger / toe bones — several short parallel bones
				{
					for (int i = -1; i <= 1; i++)
					{
						var off = perp * (i * 3.5f);
						DrawLine(new Vector2(cx, cy) + off - rot * 5f,
						         new Vector2(cx, cy) + off + rot * 5f, col, 1.5f);
						DrawCircle(new Vector2(cx, cy) + off - rot * 5f, 1.5f, col);
						DrawCircle(new Vector2(cx, cy) + off + rot * 5f, 1.2f, col);
					}
					break;
				}
				default: // Skull fragment — partial dome with eye socket
				{
					DrawArc(new Vector2(cx, cy), 5f, angle - Mathf.DegToRad(120f),
					        angle + Mathf.DegToRad(120f), 10, col, 2f);
					DrawCircle(new Vector2(cx, cy) + rot * 1.5f - perp * 1.5f, 1.8f, col);
					break;
				}
			}
		}

		// Single-pass tile overlays on top of TerrainMap (FogRenderer at ZIndex -5 covers these naturally).
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			var r = new Rect2(p.X * ts, p.Y * ts, ts, ts);
			switch (grid.Get(p))
			{
				case TileType.MarbleWall:
				case TileType.MarblePanel:
				case TileType.TempleFloor:
				case TileType.Column:
				case TileType.FallenColumn:
				case TileType.Altar:
				case TileType.Jar:
					DrawTempleTile(grid.Get(p), p, r);
					break;
				case TileType.GoldRock:
					// Draw plain rock base then overlay prominent gold ore veins.
					if (_rockBaseTex != null) DrawTextureRect(_rockBaseTex, r, false);
					DrawGoldVeins(p.X, p.Y, ts);
					break;
				case TileType.Plank:
					if (_plankTex != null) DrawTextureRect(_plankTex, r, false);
					break;
				case TileType.LavaVent:
					if (_lavaVentTex != null) DrawTextureRect(_lavaVentTex, r, false, LavaGlowBoost);
					else DrawRect(r, new Color(2.0f, 0.95f, 0.35f));
					break;
				case TileType.CrystalRock:
				{
					float cx = p.X * ts + ts * 0.5f, cy = p.Y * ts + ts * 0.5f;
					// The glow only shows when the crystal is in the local miner's current FOV —
					// an explored-but-unseen crystal would otherwise bleed its bright halo through
					// the dim fog overlay.
					if (_client.FogRenderer?.SpectatorMode == true || _client.Fog.IsVisible(p))
					{
						float crystalGlowPx = ts * 2.5f;
						float pulse = 0.70f + 0.30f * Mathf.Sin(wTime * Mathf.Pi * 2f / 1.65f);
						DrawTextureRect(_crystalGlowTex,
							new Rect2(cx - crystalGlowPx / 2f, cy - crystalGlowPx / 2f, crystalGlowPx, crystalGlowPx),
							false, CrystalGlowCore with { A = 0.40f * pulse });
					}
					if (_crystalRockTex != null)
					{
						DrawTextureRect(_crystalRockTex, r, false);
					}
					else
					{
						uint ch = (uint)(p.X * 2246822519u ^ p.Y * 3266489917u ^ 0xC7A1u);
						float brightness = 0.80f + 0.20f * Mathf.Sin(wTime * 3.1f + (ch & 0xFFu) * 0.025f);
						for (int fi = 0; fi < 4; fi++)
						{
							uint fh = ch ^ (uint)(fi * 1013904223u);
							float ang = ((fh >> 4) & 0xFFu) * (Mathf.Tau / 255f);
							float len = ts * (0.30f + ((fh >> 12) & 0x1Fu) * 0.007f);
							float wid = ts * 0.06f;
							var cen = new Vector2(cx, cy);
							var rot = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
							var perp = new Vector2(-rot.Y, rot.X) * wid;
							var tip1 = cen + rot * len;
							var tip2 = cen - rot * len;
							Color fc = (fi % 3) switch { 0 => CrystalFacetA, 1 => CrystalFacetB, _ => CrystalFacetC };
							fc = fc with { A = brightness * 0.85f };
							_crystalPolyVerts[0] = tip1; _crystalPolyVerts[1] = cen + perp;
							_crystalPolyVerts[2] = tip2; _crystalPolyVerts[3] = cen - perp;
							_crystalPolyColors[0] = _crystalPolyColors[1] = _crystalPolyColors[2] = _crystalPolyColors[3] = fc;
							DrawPolygon(_crystalPolyVerts, _crystalPolyColors);
						}
					}
					break;
				}
				case TileType.Cracked:
				{
					if (_crackedTex != null)
						DrawTextureRect(_crackedTex, r, false);
					else
					{
						float x0 = p.X * ts, y0 = p.Y * ts;
						var ca = new Vector2(x0 + ts * 0.45f, y0 + ts * 0.10f);
						var cb = new Vector2(x0 + ts * 0.52f, y0 + ts * 0.52f);
						var cc = new Vector2(x0 + ts * 0.60f, y0 + ts * 0.90f);
						DrawLine(ca, cb, CrackColor, 1.5f);
						DrawLine(cb, cc, CrackColor, 1.5f);
					}
					break;
				}
				case TileType.Crumbling:
				{
					if (_crumbledTex != null)
						DrawTextureRect(_crumbledTex, r, false);
					else
					{
						float x0 = p.X * ts, y0 = p.Y * ts;
						var cen = new Vector2(x0 + ts * 0.52f, y0 + ts * 0.48f);
						DrawLine(new Vector2(x0 + ts * 0.10f, y0 + ts * 0.10f), cen, CrackColor, 1.5f);
						DrawLine(cen, new Vector2(x0 + ts * 0.90f, y0 + ts * 0.90f), CrackColor, 1.5f);
						DrawLine(new Vector2(x0 + ts * 0.90f, y0 + ts * 0.10f), cen, CrackColor, 1.5f);
						DrawLine(cen, new Vector2(x0 + ts * 0.10f, y0 + ts * 0.90f), CrackColor, 1.5f);
					}
					break;
				}
			}
		}

		DrawWallDepth(grid, vx0, vx1, vy0, vy1, ts);
		DrawOreGlints(grid, vx0, vx1, vy0, vy1, ts, wTime);

		// Colour-coded teleport gates. A gate only draws once its tile is uncovered Floor.
		// State: black void until BOTH ends are revealed (partner still buried) — then the
		// pair goes live, stable gates cycle blue↔green and unstable gates pulse red. The
		// glow is gated on current FOV (like CrystalRock) so it doesn't bleed through fog.
		foreach (var gate in _client.Portals)
		{
			if (_client.IsPortalCollapsed(gate.Id)) continue;                     // used/gone
			var pos = gate.Pos;
			if (!grid.InBounds(pos) || grid.Get(pos) != TileType.Floor) continue;  // buried/hidden
			if (_client.FogRenderer?.SpectatorMode != true && !_client.Fog.IsVisible(pos)) continue;

			// Active only when the partner end is also revealed Floor and not collapsed.
			bool active = false;
			foreach (var link in _client.Portals)
				if (link.Id == gate.LinkId)
				{
					active = grid.InBounds(link.Pos) && grid.Get(link.Pos) == TileType.Floor
					         && !_client.IsPortalCollapsed(link.Id);
					break;
				}

			Color glow;
			if (!active)
				glow = new Color(0.05f, 0.05f, 0.08f);                             // black void
			else if (gate.Kind == PortalKind.Unstable)
			{
				float pulse = 0.5f + 0.5f * Mathf.Sin(wTime * Mathf.Pi * 2f);      // ~1s red pulse
				glow = new Color(1f, 0.25f, 0.2f, 0.55f + 0.45f * pulse);
			}
			else
			{
				float t = 0.5f + 0.5f * Mathf.Sin(wTime * Mathf.Pi * 2f / 1.5f);   // ~1.5s blue↔green
				glow = new Color(0.1f, 0.6f + 0.3f * t, 0.9f - 0.4f * t);
			}

			var pr = new Rect2(pos.X * ts, pos.Y * ts, ts, ts);
			if (_portalTex != null) DrawTextureRect(_portalTex, pr, false, glow);
			else DrawCircle(new Vector2(pos.X * ts + ts * 0.5f, pos.Y * ts + ts * 0.5f), ts * 0.35f, glow);
		}

		// Skeletal remains embedded in ~6% of rock walls — seeded, 4 archaeological variants.
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			if (grid.Get(p) != TileType.Rock) continue;
			uint h = (uint)(p.X * 2246822519u ^ p.Y * 3266489917u ^ 0xCAFEu);
			if ((h & 0xFu) != 1u) continue;
			float x0 = p.X * ts, y0 = p.Y * ts;
			float cx = x0 + ts * 0.5f + ((h >> 4) & 0x7u) - 3.5f;
			float cy = y0 + ts * 0.5f + ((h >> 8) & 0x5u) - 2.5f;
			var col = new Color(0.76f, 0.70f, 0.60f, 0.42f);
			switch ((h >> 12) & 0x3u)
			{
				case 0: // Human — side profile lying horizontally, spine + ribs visible
				{
					// Skull oval at left
					DrawArc(new Vector2(cx - 9f, cy), 4f, 0f, Mathf.Tau, 14, col, 1.5f);
					DrawRect(new Rect2(cx - 11f, cy - 1.5f, 2f, 2f), col); // eye socket
					// Jaw
					DrawLine(new Vector2(cx - 12.5f, cy + 2f), new Vector2(cx - 5.5f, cy + 2f), col, 1f);
					// Vertebrae (spine going right as small rectangles)
					for (int i = 0; i < 5; i++)
						DrawRect(new Rect2(cx - 3.5f + i * 3f, cy - 0.8f, 2f, 1.6f), col);
					// Ribs angling up and down from spine
					float[] ribXa = { cx - 2f, cx + 1f, cx + 4f, cx + 7f };
					foreach (float rx in ribXa)
					{
						DrawLine(new Vector2(rx, cy - 0.5f), new Vector2(rx - 1f, cy - 5f), col, 1f);
						DrawLine(new Vector2(rx, cy + 0.5f), new Vector2(rx - 1f, cy + 5f), col, 1f);
					}
					break;
				}
				case 1: // Dinosaur skull — long snout, teeth, large eye socket, neck vertebrae
				{
					// Upper skull ridge
					DrawLine(new Vector2(cx - 11f, cy + 1f), new Vector2(cx + 8f, cy - 5f), col, 1.5f);
					// Back of skull (rounded arc)
					DrawArc(new Vector2(cx + 7f, cy - 2f), 3.5f, Mathf.DegToRad(-110f), Mathf.DegToRad(90f), 8, col, 1.5f);
					// Lower jaw
					DrawLine(new Vector2(cx - 11f, cy + 1f), new Vector2(cx + 4f, cy + 3f), col, 1.5f);
					DrawLine(new Vector2(cx + 4f, cy + 3f), new Vector2(cx + 7f, cy + 1f), col, 1f);
					// Teeth along lower jaw
					for (int i = 0; i < 5; i++)
						DrawLine(new Vector2(cx - 9f + i * 3f, cy + 1.5f),
						         new Vector2(cx - 8.5f + i * 3f, cy + 4f), col, 1f);
					// Large eye socket
					DrawArc(new Vector2(cx + 3f, cy - 1.5f), 2.5f, 0f, Mathf.Tau, 10, col, 1f);
					// Neck vertebrae leaving skull
					for (int i = 0; i < 3; i++)
						DrawRect(new Rect2(cx - 12.5f - i * 3f, cy + 1.5f + i * 2f, 2f, 1.8f), col);
					break;
				}
				case 2: // Human — top-down ribcage (burial pit view)
				{
					// Skull above spine
					DrawArc(new Vector2(cx, cy - 10f), 3f, 0f, Mathf.Tau, 12, col, 1f);
					DrawRect(new Rect2(cx - 2.5f, cy - 11f, 1.5f, 2f), col); // L eye
					DrawRect(new Rect2(cx + 1f,   cy - 11f, 1.5f, 2f), col); // R eye
					// Spine down centre
					DrawLine(new Vector2(cx, cy - 7f), new Vector2(cx, cy + 8f), col, 1.5f);
					// Rib pairs arching outward from spine
					float[] ribYb = { cy - 5f, cy - 2f, cy + 1f, cy + 4f };
					foreach (float ry in ribYb)
					{
						DrawLine(new Vector2(cx, ry), new Vector2(cx - 5f, ry - 2f), col, 1f);
						DrawLine(new Vector2(cx - 5f, ry - 2f), new Vector2(cx - 7f, ry + 2.5f), col, 1f);
						DrawLine(new Vector2(cx, ry), new Vector2(cx + 5f, ry - 2f), col, 1f);
						DrawLine(new Vector2(cx + 5f, ry - 2f), new Vector2(cx + 7f, ry + 2.5f), col, 1f);
					}
					break;
				}
				default: // Partial excavation — single large femur + scattered vertebrae
				{
					// Femur: long bone lying diagonally with rounded epiphyses
					var fA = new Vector2(cx - 9f, cy - 6f);
					var fB = new Vector2(cx + 7f, cy + 5f);
					DrawLine(fA, fB, col, 2.5f);
					DrawCircle(fA, 3f, col);   // femoral head
					DrawCircle(fB, 2.5f, col); // condyle
					// Scattered vertebrae (not crossing the femur)
					DrawCircle(new Vector2(cx + 5f, cy - 7f), 2f, col);
					DrawCircle(new Vector2(cx - 6f, cy + 7f), 1.8f, col);
					DrawCircle(new Vector2(cx + 9f, cy + 6f), 1.5f, col);
					break;
				}
			}
		}

		// Pit props — mine support timbers embedded on ~15% of rock walls (seeded, stable per tile).
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			if (grid.Get(p) != TileType.Rock) continue;
			if (!HasPitProp(p.X, p.Y)) continue;
			// Only on exposed wall faces bordering open space, never buried in the rock mass.
			if (!PitPropExteriorFace(grid, p.X, p.Y)) continue;
			uint h = (uint)(p.X * 2246822519u ^ p.Y * 3266489917u ^ PitPropSalt);
			bool flip = ((h >> 8) & 1u) == 1u;
			var r = new Rect2(p.X * ts, p.Y * ts, ts, ts);
			if (_pitPropTex != null)
			{
				var dr = flip ? new Rect2(r.Position.X + ts, r.Position.Y, -ts, ts) : r;
				DrawTextureRect(_pitPropTex, dr, false);
			}
			else
			{
				// Procedural fallback: a single upright timber support beam.
				float x0 = p.X * ts, y0 = p.Y * ts;
				var timber = new Color(0.40f, 0.27f, 0.14f, 0.95f);
				var grain  = new Color(0.46f, 0.31f, 0.16f, 0.95f);
				float postW = ts * 0.16f;
				float postX = x0 + ts * (flip ? 0.60f : 0.24f); // seeded left/right placement on the wall
				DrawRect(new Rect2(postX, y0 + ts * 0.10f, postW, ts * 0.80f), timber);       // upright beam
				DrawRect(new Rect2(postX + postW * 0.4f, y0 + ts * 0.12f, ts * 0.03f, ts * 0.76f), grain); // grain line
			}
		}

		bool spectating = _client.FogRenderer?.SpectatorMode == true;

		// Mine-cart rails along the track graph (ground layer, under carts + entities).
		if (_client.TrackTiles.Count > 0)
		{
			var trackSet = new HashSet<GridPos>(_client.TrackTiles);
			foreach (var tp in _client.TrackTiles)
			{
				if (tp.X < vx0 || tp.X > vx1 || tp.Y < vy0 || tp.Y > vy1) continue;   // viewport cull
				var center = new Vector2(tp.X * ts + ts / 2f, tp.Y * ts + ts / 2f);
				bool horiz = trackSet.Contains(new GridPos(tp.X + 1, tp.Y)) || trackSet.Contains(new GridPos(tp.X - 1, tp.Y));
				if (_railTex != null)
				{
					float scale = ts / (float)_railTex.GetWidth();
					DrawSetTransform(center, horiz ? Mathf.Pi / 2f : 0f, new Vector2(scale, scale));
					DrawTexture(_railTex, -_railTex.GetSize() / 2f);
				}
				else
				{
					var rail = new Color(0.5f, 0.5f, 0.55f);
					if (horiz)
					{ DrawRect(new Rect2(tp.X * ts, tp.Y * ts + ts * 0.28f, ts, ts * 0.08f), rail);
					  DrawRect(new Rect2(tp.X * ts, tp.Y * ts + ts * 0.64f, ts, ts * 0.08f), rail); }
					else
					{ DrawRect(new Rect2(tp.X * ts + ts * 0.28f, tp.Y * ts, ts * 0.08f, ts), rail);
					  DrawRect(new Rect2(tp.X * ts + ts * 0.64f, tp.Y * ts, ts * 0.08f, ts), rail); }
				}
			}
			if (_railTex != null) DrawSetTransform(Vector2.Zero, 0f, Vector2.One);       // reset transform

			// Buffer stops at each rail endpoint (a track tile with exactly one rail neighbour).
			// Drawn in a second pass so the rail's texture transform doesn't warp these rects.
			var nbDirs = new[] { new GridPos(1, 0), new GridPos(-1, 0), new GridPos(0, 1), new GridPos(0, -1) };
			foreach (var tp in _client.TrackTiles)
			{
				if (tp.X < vx0 || tp.X > vx1 || tp.Y < vy0 || tp.Y > vy1) continue;
				int nb = 0; GridPos inward = default;
				foreach (var d in nbDirs)
					if (trackSet.Contains(new GridPos(tp.X + d.X, tp.Y + d.Y))) { nb++; inward = d; }
				if (nb != 1) continue;                                                   // only the two ends

				var center = new Vector2(tp.X * ts + ts / 2f, tp.Y * ts + ts / 2f);
				var barC = center + new Vector2(-inward.X, -inward.Y) * (ts * 0.40f);    // outer edge
				var beam = new Color(0.32f, 0.20f, 0.11f);
				var cap  = new Color(0.50f, 0.34f, 0.16f);
				if (inward.X != 0)   // rail runs horizontally → vertical bumper beam
				{
					DrawRect(new Rect2(barC.X - ts * 0.055f, barC.Y - ts * 0.32f, ts * 0.11f, ts * 0.64f), beam);
					DrawRect(new Rect2(barC.X - ts * 0.09f,  barC.Y - ts * 0.10f, ts * 0.18f, ts * 0.20f), cap);
				}
				else                 // rail runs vertically → horizontal bumper beam
				{
					DrawRect(new Rect2(barC.X - ts * 0.32f, barC.Y - ts * 0.055f, ts * 0.64f, ts * 0.11f), beam);
					DrawRect(new Rect2(barC.X - ts * 0.10f, barC.Y - ts * 0.09f,  ts * 0.20f, ts * 0.18f), cap);
				}
			}
		}

		// Mine carts, drawn above the rails and fog-gated like other entities. Gate on the
		// cart's VISUAL tile (not its snapshot tile) so a momentum launch stays visible as it
		// rolls across seen tiles instead of vanishing to its far destination tile.
		foreach (var ct in _client.Carts)
		{
			var center = _client.CartVisualPos(ct.Id, ct.X, ct.Y);
			var visualTile = new GridPos((int)(center.X / ts), (int)(center.Y / ts));
			if (!spectating && !_client.Fog.IsVisible(visualTile)) continue;
			DrawGroundShadow(this, center + new Vector2(0f, ts * 0.22f), ts * 0.34f, ts * 0.16f);
			if (_cartTex != null)
			{
				// Sprite is drawn vertically (native); rotate 90° for a horizontal (E/W) rail.
				var d = (Direction)ct.Dir;
				float rot = (d == Direction.East || d == Direction.West) ? Mathf.Pi / 2f : 0f;
				float scale = ts / (float)_cartTex.GetWidth();
				DrawSetTransform(center, rot, new Vector2(scale, scale));
				DrawTexture(_cartTex, -_cartTex.GetSize() / 2f);
				DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
			}
			else
				DrawRect(new Rect2(center - new Vector2(ts * 0.35f, ts * 0.30f), new Vector2(ts * 0.70f, ts * 0.60f)),
				         new Color(0.45f, 0.30f, 0.15f));

			// Cargo markers.
			if (ct.Cargo == CartCargo.Lantern)
			{
				float g = ts * 2.2f;
				DrawTextureRect(_lanternGlowTex, new Rect2(center - new Vector2(g, g) / 2f, new Vector2(g, g)),
				                false, LanternGlowBoost with { A = 0.85f * Flicker.Flame(LightRenderer.HeldSeed(ct.Id), Time.GetTicksMsec() / 1000.0) });
			}
			else if (ct.Cargo == CartCargo.Charge)
			{
				var stick = center - new Vector2(0f, ts * 0.30f);
				DrawRect(new Rect2(stick - new Vector2(ts * 0.09f, ts * 0.15f), new Vector2(ts * 0.18f, ts * 0.30f)),
				         new Color(0.78f, 0.16f, 0.12f)); // red dynamite stick
				DrawRect(new Rect2(stick - new Vector2(ts * 0.09f, ts * 0.02f), new Vector2(ts * 0.18f, ts * 0.04f)),
				         new Color(0.95f, 0.85f, 0.55f)); // band
				if (ct.FuseRemaining > 0)
					DrawCircle(stick - new Vector2(0f, ts * 0.20f), ts * 0.07f,
					           new Color(1f, 0.85f, 0.3f)); // lit fuse spark
			}
		}

		foreach (var c in _client.Charges)
		{
			if (!_client.Fog.IsVisible(new GridPos(c.X, c.Y)) && !spectating) continue;
			// Hide the ticking stick while a thrown-dynamite arc is still in the air toward this
			// tile — otherwise the bomb shows at the landing tile before the throw visually lands.
			if (DynamiteArcCoveringTile(new Vector2(c.X * ts + ts / 2f, c.Y * ts + ts / 2f), ts)) continue;
			float chargeScale = 0.60f;
			float chargePad   = ts * (1f - chargeScale) / 2f;
			var r = new Rect2(c.X * ts + chargePad, c.Y * ts + chargePad, ts * chargeScale, ts * chargeScale);
			if (_chargeTex != null)
				DrawTextureRect(_chargeTex, r, false);
			else
				DrawCircle(new Vector2(c.X * ts + ts / 2f, c.Y * ts + ts / 2f), ts * 0.25f, ChargeColor);

			// Animated fuse spark: jittering orange/yellow ember at fuse tip (top-centre of sprite).
			float tMs = (float)Time.GetTicksMsec();
			float flicker  = 0.5f + 0.5f * Mathf.Sin(tMs / 40f);
			float flicker2 = 0.5f + 0.5f * Mathf.Sin(tMs / 27f + 1.3f);
			float jx = Mathf.Sin(tMs / 33f) * 1.5f;
			float jy = Mathf.Sin(tMs / 41f) * 1.0f;
			var spark = new Vector2(c.X * ts + ts * 0.5f + jx, c.Y * ts + chargePad + ts * 0.07f + jy);
			DrawCircle(spark, 3.0f, new Color(1f, 0.35f, 0f, 0.50f + 0.38f * flicker));   // orange halo
			DrawCircle(spark, 1.8f, new Color(1f, 0.90f, 0.3f, 0.70f + 0.28f * flicker2)); // bright core
		}

		// Reel charges: red marker on wall tile + orange wire to owner.
		foreach (var rc in _client.ReelCharges)
		{
			if (!_client.Fog.IsVisible(new GridPos(rc.WallX, rc.WallY)) && !spectating) continue;
			var wallCenter = new Vector2(rc.WallX * ts + ts / 2f, rc.WallY * ts + ts / 2f);
			DrawCircle(wallCenter, ts * 0.22f, ReelChargeColor);
			DrawCircle(wallCenter, ts * 0.14f, new Color(1f, 0.85f, 0.1f, 0.9f));

			bool foundOwner = false;
			MinerSnapshot ownerSnap = default;
			foreach (var m in _client.Miners) if (m.Id == rc.OwnerId) { ownerSnap = m; foundOwner = true; break; }
			if (foundOwner && ownerSnap.Alive)
				DrawLine(wallCenter, _client.MinerVisualPos(ownerSnap.Id, ownerSnap.X, ownerSnap.Y), WireColor, 1.5f);
		}

		// Trip mines: only visible to the miner who planted them (or spectators).
		// Drawn as a small lying dynamite stick with a short fuse.
		if (_client.TripCharges != null)
		foreach (var tc in _client.TripCharges)
		{
			if (tc.OwnerId != _client.LocalMinerId && !spectating) continue;
			var tp = new GridPos(tc.X, tc.Y);
			if (!_client.Fog.IsVisible(tp) && !spectating) continue;

			float mx = tc.X * ts + ts * 0.5f;
			float my = tc.Y * ts + ts * 0.62f;
			float hw = ts * 0.18f;   // half-width of dynamite body
			float hh = ts * 0.07f;   // half-height

			// Body: red rectangle lying flat.
			DrawRect(new Rect2(mx - hw, my - hh, hw * 2f, hh * 2f), new Color(0.85f, 0.12f, 0.12f, 0.90f));
			// End cap: slightly darker band on left.
			DrawRect(new Rect2(mx - hw, my - hh, hw * 0.28f, hh * 2f), new Color(0.55f, 0.08f, 0.08f, 0.90f));
			// Fuse: thin line rising from right end.
			var fuseBase = new Vector2(mx + hw, my);
			var fuseTip  = new Vector2(mx + hw + ts * 0.10f, my - ts * 0.16f);
			DrawLine(fuseBase, fuseTip, new Color(0.75f, 0.65f, 0.35f, 0.95f), 1.5f);
			// Fuse spark: small orange dot at tip.
			DrawCircle(fuseTip, 2f, new Color(1f, 0.70f, 0.1f, 0.95f));
		}

		foreach (var it in _client.Items)
		{
			if (it.Placement == ItemPlacement.Buried) continue;
			var ip = new GridPos(it.X, it.Y);
			if (!_client.Fog.IsVisible(ip)) continue;

			var r = new Rect2(it.X * ts, it.Y * ts, ts, ts);
			var icenter = new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts / 2f);

			if (it.Kind == ItemKind.LifePotion)
			{
				if (_itemTex.TryGetValue(it.Kind, out var litex))
					DrawTextureRect(litex, r, false);
				else
				{
					var font = ThemeDB.FallbackFont;
					int fontSize = ts * 2 / 3;
					DrawString(font, new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts * 0.65f),
						"♥", HorizontalAlignment.Center, -1, fontSize, new Color(1f, 0.15f, 0.15f, 0.95f));
				}
				continue;
			}
			if (it.Kind == ItemKind.BossChest)
			{
				if (_itemTex.TryGetValue(it.Kind, out var bctex))
					DrawTextureRect(bctex, r, false);
				else
				{
					var font = ThemeDB.FallbackFont;
					int fontSize = ts * 2 / 3;
					DrawRect(r, new Color(0.9f, 0.75f, 0.1f, 0.9f));
					DrawString(font, new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts * 0.65f),
						"★", HorizontalAlignment.Center, -1, fontSize, Colors.Black);
				}
				continue;
			}
			if (it.Kind == ItemKind.Chest)
			{
				if (_itemTex.TryGetValue(it.Kind, out var ctex))
					DrawTextureRect(ctex, r, false);
				else
				{
					var font = ThemeDB.FallbackFont;
					int fontSize = ts * 2 / 3;
					DrawRect(r, ChestColor);
					DrawString(font, new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts * 0.65f),
						"♦", HorizontalAlignment.Center, -1, fontSize, Colors.Black);
				}
				continue;
			}

			if (it.Placement == ItemPlacement.Toolbox)
			{
				// Draw container, then the item large enough to stand out from the crate
				if (_toolboxTex != null)
					DrawTextureRect(_toolboxTex, r, false);
				else
				{
					float bs = ts * 0.5f;
					DrawRect(new Rect2(icenter.X - bs / 2f, icenter.Y - bs / 2f, bs, bs), ToolboxColor, false, 2f);
				}
				float hs = ts * 0.72f;
				var inner = new Rect2(icenter.X - hs / 2f, icenter.Y - hs / 2f, hs, hs);
				if (_itemTex.TryGetValue(it.Kind, out var itex2))
					DrawTextureRect(itex2, inner, false);
				else
					DrawCircle(icenter, ts * 0.15f, ItemColor(it.Kind));
			}
			else if (it.Kind == ItemKind.CrystalShard)
			{
				float shardGlowPx = ts * 1.4f;
				DrawTextureRect(_crystalGlowTex,
					new Rect2(icenter.X - shardGlowPx / 2f, icenter.Y - shardGlowPx / 2f, shardGlowPx, shardGlowPx),
					false, CrystalGlowCore with { A = 0.30f });
				if (_crystalShardTex != null)
					DrawTextureRect(_crystalShardTex, r, false);
				else
				{
					float hw = ts * 0.20f;
					DrawPolygon(
						new[] {
							new Vector2(icenter.X,       icenter.Y - hw),
							new Vector2(icenter.X + hw,  icenter.Y),
							new Vector2(icenter.X,       icenter.Y + hw),
							new Vector2(icenter.X - hw,  icenter.Y),
						},
						new[] { CrystalFacetB, CrystalFacetA, CrystalFacetC, CrystalFacetB });
					DrawCircle(icenter, hw * 0.5f, new Color(1f, 1f, 1f, 0.85f));
				}
			}
			else
			{
				if (_itemTex.TryGetValue(it.Kind, out var itex))
					DrawTextureRect(itex, r, false);
				else
					DrawCircle(icenter, ts * 0.22f, ItemColor(it.Kind));
			}
		}

		foreach (var mo in _client.Molds)
		{
			var mp = new GridPos(mo.X, mo.Y);
			if (!_client.Fog.IsVisible(mp)) continue;
			float alpha = Mathf.Clamp((float)mo.RemainingSeconds, 0f, 1f) * 0.5f + 0.25f;
			var r = new Rect2(mo.X * ts, mo.Y * ts, ts, ts);
			if (_moldPatchTex != null)
				DrawTextureRect(_moldPatchTex, r, false, new Color(1f, 1f, 1f, alpha));
			else
				DrawRect(r, MoldColor with { A = alpha });
		}

		if (_client.Listening && _client.ListenTime >= 2.0f && TryLocalTile(out var lt))
		{
			float t = (float)Time.GetTicksMsec() / 1000f;
			float baseA = 0.18f + 0.22f * (0.5f + 0.5f * Mathf.Sin(t * Mathf.Pi * 2f / 0.8f));
			// Wave expands from closest tile outward over 1 second (stage 3: 2–3s).
			float wavePos = Mathf.Clamp(_client.ListenTime - 2.0f, 0f, 1.0f) * ListenItemRevealRadius;
			foreach (var it in _client.Items)
			{
				if (it.Placement != ItemPlacement.Buried) continue;
				int dist = Mathf.Max(Mathf.Abs(lt.X - it.X), Mathf.Abs(lt.Y - it.Y));
				if (dist > ListenItemRevealRadius) continue;
				float fade = Mathf.Clamp(wavePos - dist + 1f, 0f, 1f);
				if (fade <= 0f) continue;
				DrawShimmer(it.X, it.Y, ShimmerColor with { A = baseA * fade }, ts);
			}
			foreach (var d in _client.Decoys)
			{
				if (_client.Grid.Get(d) != TileType.Rock) continue;
				int dist = Mathf.Max(Mathf.Abs(lt.X - d.X), Mathf.Abs(lt.Y - d.Y));
				if (dist > ListenItemRevealRadius) continue;
				float fade = Mathf.Clamp(wavePos - dist + 1f, 0f, 1f);
				if (fade <= 0f) continue;
				DrawShimmer(d.X, d.Y, ShimmerColor with { A = baseA * fade }, ts);
			}
			// Scree tiles shimmer in their tier colour (amber / light-red / bright-red).
			for (int dy = -ListenItemRevealRadius; dy <= ListenItemRevealRadius; dy++)
			for (int dx = -ListenItemRevealRadius; dx <= ListenItemRevealRadius; dx++)
			{
				int nx = lt.X + dx, ny = lt.Y + dy;
				var gp = new GridPos(nx, ny);
				if (!_client.Grid.InBounds(gp)) continue;
				Color screeCol;
				switch (_client.Grid.Get(gp))
				{
					case TileType.ScreeRock:    screeCol = ScreeColor;    break;
					case TileType.UnstableRock: screeCol = UnstableColor; break;
					case TileType.VolatileRock: screeCol = VolatileColor; break;
					default: continue;
				}
				int dist = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
				float fade = Mathf.Clamp(wavePos - dist + 1f, 0f, 1f);
				if (fade <= 0f) continue;
				DrawShimmer(nx, ny, screeCol with { A = baseA * fade }, ts);
			}
		}

		foreach (var (pos, life) in _flashes)
		{
			// HDR core so the blast blooms through the glow environment, fading via alpha.
			var col = new Color(2.6f, 2.0f, 1.2f, Mathf.Clamp(life / 0.4f, 0f, 1f));
			DrawRect(new Rect2(pos.X * ts, pos.Y * ts, ts, ts), col);
		}

		// Expanding shockwave ring — grows from 0 to maxR over 0.5 s, fading as it goes.
		const float RingDuration = 0.5f;
		foreach (var (center, maxR, life) in _rings)
		{
			float progress = 1f - life / RingDuration;           // 0 → 1
			float radius   = progress * maxR;
			float alpha    = Mathf.Pow(1f - progress, 0.6f);     // fast fade at edge
			// Outer bright ring
			DrawArc(center, radius, 0f, Mathf.Tau, 64,
				new Color(1f, 0.80f, 0.25f, alpha * 0.85f), 5f);
			// Inner softer halo — slightly smaller, whiter, thinner
			DrawArc(center, radius * 0.75f, 0f, Mathf.Tau, 48,
				new Color(1f, 1f, 0.70f, alpha * 0.40f), 3f);
		}

		// Rockfall dust burst — an earthy circle covering the collapse zone, fading over 0.6 s.
		const float DustDuration = 0.6f;
		foreach (var (dcenter, dradius, dlife) in _rockfallDusts)
		{
			float alpha = Mathf.Clamp(dlife / DustDuration, 0f, 1f) * 0.45f;
			var wc = new Vector2(dcenter.X * ts + ts / 2f, dcenter.Y * ts + ts / 2f);
			DrawCircle(wc, dradius * ts + ts * 0.5f, RockfallDustColor with { A = alpha });
		}
		// Thrown stones: a pebble arcing from thrower to landing tile, with a ground shadow.
		bool throwSpectating = _client.FogRenderer?.SpectatorMode == true;
		float throwDur = (float)MatchClient.StoneFlightSeconds;
		foreach (var (from, to, life) in _throws)
		{
			// Show the arc if either end is lit: the thrower is (almost) always visible,
			// so a stone lobbed into the dark still sails out from a seen origin. Culling
			// on the landing tile alone hid every throw that lands beyond vision range.
			var fromTile = new GridPos((int)(from.X / ts), (int)(from.Y / ts));
			var landTile = new GridPos((int)(to.X / ts), (int)(to.Y / ts));
			if (!throwSpectating && !_client.Fog.IsVisible(fromTile) && !_client.Fog.IsVisible(landTile)) continue;
			float tt   = Mathf.Clamp(life / throwDur, 0f, 1f);
			var flat   = from.Lerp(to, tt);
			float hop  = ts * 0.6f * 4f * tt * (1f - tt);
			float shadowR = ts * 0.16f * (1f - 0.5f * (hop / (ts * 0.6f)));
			DrawCircle(flat, shadowR, new Color(0f, 0f, 0f, 0.28f));
			DrawCircle(new Vector2(flat.X, flat.Y - hop), ts * 0.13f, new Color(0.62f, 0.60f, 0.56f));
			DrawCircle(new Vector2(flat.X, flat.Y - hop), ts * 0.13f, new Color(0.30f, 0.28f, 0.26f), false, 1.2f);
		}
		// Thrown dynamite: a red stick tumbling from thrower to landing tile with a lit fuse spark.
		float dynDur = (float)MatchClient.StoneFlightSeconds;
		foreach (var (from, to, life) in _dynamiteThrows)
		{
			var fromTile = new GridPos((int)(from.X / ts), (int)(from.Y / ts));
			var landTile = new GridPos((int)(to.X / ts), (int)(to.Y / ts));
			if (!throwSpectating && !_client.Fog.IsVisible(fromTile) && !_client.Fog.IsVisible(landTile)) continue;
			float tt   = Mathf.Clamp(life / dynDur, 0f, 1f);
			var flat   = from.Lerp(to, tt);
			float hop  = ts * 0.6f * 4f * tt * (1f - tt);
			var pos    = new Vector2(flat.X, flat.Y - hop);
			DrawCircle(flat, ts * 0.16f * (1f - 0.5f * (hop / (ts * 0.6f))), new Color(0f, 0f, 0f, 0.28f)); // shadow
			// Stick: a short rotating red capsule.
			float ang  = tt * Mathf.Tau * 2f;
			var axis   = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * ts * 0.22f;
			DrawLine(pos - axis, pos + axis, new Color(0.75f, 0.12f, 0.10f), ts * 0.16f);
			DrawLine(pos - axis, pos + axis, new Color(0.35f, 0.05f, 0.05f), ts * 0.05f);
			// Fuse spark at the leading end.
			float spark = 0.6f + 0.4f * Mathf.Sin((float)Time.GetTicksMsec() / 40f);
			DrawCircle(pos + axis, ts * 0.07f, new Color(1f, 0.85f, 0.30f, spark));
		}

		// Landing noise ping + dust puff.
		const float StoneImpactDur = 0.45f;
		foreach (var (center, life) in _stoneImpacts)
		{
			var impTile = new GridPos((int)(center.X / ts), (int)(center.Y / ts));
			if (!_client.Fog.IsVisible(impTile) && !throwSpectating) continue;
			float pp = Mathf.Clamp(life / StoneImpactDur, 0f, 1f);
			float alpha2 = 1f - pp;
			DrawCircle(center, ts * 0.30f * (1f - pp), new Color(0.55f, 0.50f, 0.42f, alpha2 * 0.35f));
			DrawArc(center, ts * 0.55f * pp, 0f, Mathf.Tau, 40, new Color(0.9f, 0.9f, 0.85f, alpha2 * 0.6f), 2f);
		}

		// Prize event: a pulsing gold marker on the tile, plus a claim-progress ring for
		// the channel/hold types (progress is 0 for grab-and-go). Visible when in view or spectating.
		if (_client.PrizeEvent is { } prize)
		{
			var pcell = new GridPos(prize.X, prize.Y);
			if (spectating || _client.Fog.IsVisible(pcell))
			{
				// A carried relic (HolderId >= 0) floats above the carrier's head; otherwise it sits on the tile.
				float lift = prize.HolderId >= 0 ? ts * 0.75f : 0f;
				var pc = new Vector2(prize.X * ts + ts / 2f, prize.Y * ts + ts / 2f - lift);
				float pulse = 0.6f + 0.4f * Mathf.Sin((float)Time.GetTicksMsec() / 200f);
				// Per-type accent so players can read the objective at a glance.
				Color fill = (PrizeType)prize.Type switch
				{
					PrizeType.MineOut    => new Color(0.35f, 0.85f, 1f),  // gem cyan
					PrizeType.HoldPoint  => new Color(1f, 0.55f, 0.15f),  // flag orange
					PrizeType.CarryRelic => new Color(0.85f, 0.4f, 1f),   // relic violet
					_                    => new Color(1f, 0.84f, 0.2f),   // coin gold
				};
				DrawCircle(pc, ts * 0.55f * pulse, fill with { A = 0.22f });
				var prizeTex = _prizeTex[prize.Type & 3];
				if (prizeTex != null)
				{
					// Sprite gently bobs on the pulse so it stays eye-catching.
					float sz = ts * (0.9f + 0.08f * (pulse - 0.6f) / 0.4f);
					DrawTextureRect(prizeTex, new Rect2(pc.X - sz / 2f, pc.Y - sz / 2f, sz, sz), false);
				}
				else
				{
					// Fallback marker if the sprite is missing: a per-type diamond.
					float r = ts * 0.30f;
					var diamond = new Vector2[] { pc + new Vector2(0, -r), pc + new Vector2(r, 0), pc + new Vector2(0, r), pc + new Vector2(-r, 0) };
					DrawColoredPolygon(diamond, fill);
					DrawPolyline(new[] { diamond[0], diamond[1], diamond[2], diamond[3], diamond[0] }, new Color(0f, 0f, 0f, 0.5f), 1.5f);
				}
				if (prize.ClaimProgress > 0.001f)
					DrawArc(pc, ts * 0.42f, -Mathf.Pi / 2f, -Mathf.Pi / 2f + Mathf.Tau * prize.ClaimProgress, 32,
						new Color(1f, 0.95f, 0.5f), 3f);
			}
		}

		// Treasure Heist: the unearthed treasure. Loose on the ground it shows as the urn so
		// players can see it to grab; carried, the urn is hidden and a small sack rides the
		// carrier instead. Buried treasure stays hidden until dug up.
		if (_client.Treasure is { } treasure && treasure.State != 0)
		{
			var tcell = new GridPos(treasure.X, treasure.Y);
			if (spectating || _client.Fog.IsVisible(tcell))
			{
				if (treasure.HolderId >= 0)
				{
					// Carried: hide the urn; show a sack slung on the carrier so rivals can spot
					// who holds it without the treasure itself floating out in the open.
					var carrier = _client.MinerVisualPos(treasure.HolderId, treasure.X, treasure.Y);
					DrawTreasureSack(carrier, ts);
				}
				else
				{
					// Loose on the ground: draw the urn so it clearly reads as there to pick up.
					var tc = new Vector2(treasure.X * ts + ts / 2f, treasure.Y * ts + ts / 2f);
					if (_itemTex.TryGetValue(ItemKind.IdolUrn, out var urnTex) && urnTex != null)
					{
						DrawTextureRect(urnTex, new Rect2(tc.X - ts / 2f, tc.Y - ts / 2f, ts, ts), false);
					}
					else
					{
						// Fallback marker if the sprite is missing: a gold diamond.
						float r = ts * 0.30f;
						var diamond = new Vector2[] { tc + new Vector2(0, -r), tc + new Vector2(r, 0), tc + new Vector2(0, r), tc + new Vector2(-r, 0) };
						DrawColoredPolygon(diamond, new Color(1f, 0.84f, 0.2f));
						DrawPolyline(new[] { diamond[0], diamond[1], diamond[2], diamond[3], diamond[0] }, new Color(0f, 0f, 0f, 0.5f), 1.5f);
					}
				}
			}
		}

		// (Dizzy stars over stunned miners are drawn by the shared DrawStunStars pass below,
		// which already covers all stunned miners — including those stunned in Treasure Heist.)

		// Player torch: a soft cool-blue pool under every living miner. Its own light-map
		// entry (LightRenderer) thins the darkness here so this glow reads through.
		int torchPx = TorchGlowTiles * ts * 2;
		foreach (var m in _client.Miners)
		{
			if (!m.Alive) continue;
			if (!_client.Fog.IsVisible(new GridPos(m.X, m.Y)) && !spectating) continue;
			var tc = _client.MinerVisualPos(m.Id, m.X, m.Y);
			DrawTextureRect(_torchGlowTex,
				new Rect2(tc.X - torchPx / 2f, tc.Y - torchPx / 2f, torchPx, torchPx),
				false, TorchGlowBoost);
		}

		// Lantern light: radial amber glow centered on each active lantern source
		int glowPx = 5 * ts * 2;
		double flameNow = Time.GetTicksMsec() / 1000.0;   // the glow moves with the light under it
		DrawSconces(ts, flameNow);
		foreach (var m in _client.Miners)
		{
			if (!m.Alive || m.Held != (int)ItemKind.Lantern) continue;
			if (!_client.Fog.IsVisible(new GridPos(m.X, m.Y)) && !spectating) continue;
			var center = new Vector2(m.X * ts + ts / 2f, m.Y * ts + ts / 2f);
			DrawTextureRect(_lanternGlowTex,
				new Rect2(center.X - glowPx / 2f, center.Y - glowPx / 2f, glowPx, glowPx),
				false, LanternGlowBoost with { A = Flicker.Flame(LightRenderer.HeldSeed(m.Id), flameNow) });
		}
		foreach (var it in _client.Items)
		{
			if (it.Kind != ItemKind.Lantern || it.Placement != ItemPlacement.Loose) continue;
			var center = new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts / 2f);
			DrawTextureRect(_lanternGlowTex,
				new Rect2(center.X - glowPx / 2f, center.Y - glowPx / 2f, glowPx, glowPx),
				false, LanternGlowBoost with { A = Flicker.Flame(LightRenderer.TileSeed(it.X, it.Y), flameNow) });
		}

		// Crystal shard: a wide violet glow round whoever carries one, breathing gently.
		int crystalPx = 9 * ts; // a little smaller than a lantern's glow
		foreach (var m in _client.Miners)
		{
			if (!m.Alive || m.Held != (int)ItemKind.CrystalShard) continue;
			if (!_client.Fog.IsVisible(new GridPos(m.X, m.Y)) && !spectating) continue;
			var center = _client.MinerVisualPos(m.Id, m.X, m.Y);
			float breathe = Flicker.Multiplier(LightRenderer.HeldSeed(m.Id), flameNow, Flicker.Crystal);
			DrawTextureRect(_lanternGlowTex,
				new Rect2(center.X - crystalPx / 2f, center.Y - crystalPx / 2f, crystalPx, crystalPx),
				false, HeldCrystalGlow with { A = 0.85f * breathe });
		}

		DrawTremorDanger(ts);
		DrawEventTiles(ts);

		foreach (var mo in _client.Monsters)
		{
			if (!mo.Alive) continue;
			var mp = new GridPos(mo.X, mo.Y);
			if (!spectating && !_client.Fog.IsVisible(mp)) continue;
			if (mo.Kind.IsSpirit()) continue;   // ghosts drawn by GhostOverlay, above the darkness
			var c = _client.MonsterVisualPos(mo.Id, mo.X, mo.Y);
			c = LeanIfAboutToStrike(mo, c, ts);
			var fwd  = FacingOffset(mo.Facing, ts * 0.12f);
			var side = PerpendicularOffset(mo.Facing, ts * 0.10f);
			if (mo.Kind != MonsterKind.Ghost) // ghosts float — no ground shadow
				DrawGroundShadow(this, new Vector2(c.X, c.Y + ts * 0.34f), ts * 0.30f, ts * 0.12f);
			_hitFlash = _client.MonsterHitFlash(mo.Id);
			switch (mo.Kind)
			{
				case MonsterKind.Slime:
				{
					int slimeFrame = (int)(Time.GetTicksMsec() / 150u) % 9;
					var tex = _slimeWalkTex[mo.Facing, slimeFrame] ?? _slimeTex[mo.Facing];
					if (tex != null)
					{
						DrawSpriteGrounded(this, tex, c, null, FullScale);
					}
					else
					{
						DrawCircle(c, ts * 0.34f, SlimeColor);
						DrawCircle(c, ts * 0.34f, SlimeOutlineColor, false, 1.5f);
					}
					break;
				}
				case MonsterKind.Goat:
				{
					int goatFrame = (int)(Time.GetTicksMsec() / (mo.Phase == GoatPhase.Charge ? 150u : 260u)) % 9;
					var tex = _goatWalkTex[mo.Facing, goatFrame] ?? _goatTex[mo.Facing];
					if (mo.Phase == GoatPhase.WindUp)
					{
						// Pawing the ground: rocks on the spot.
						c += FacingOffset(mo.Facing, ts * 0.06f * Mathf.Sin((float)Time.GetTicksMsec() * 0.03f));
					}
					if (tex != null)
					{
						DrawSpriteGrounded(this, tex, c, null, FullScale);
					}
					else
					{
						DrawCircle(c, ts * 0.28f, GoatColor);
						var headPos = c + FacingOffset(mo.Facing, ts * 0.22f);
						DrawCircle(headPos, ts * 0.16f, GoatColor);
						var hSide = PerpendicularOffset(mo.Facing, ts * 0.10f);
						var hFwd  = FacingOffset(mo.Facing, ts * 0.14f);
						DrawLine(headPos + hSide, headPos + hSide * 1.8f + hFwd, GoatHornColor, 2.5f);
						DrawLine(headPos - hSide, headPos - hSide * 1.8f + hFwd, GoatHornColor, 2.5f);
					}
					break;
				}
				case MonsterKind.ZombieMiner:
				{
					int dir   = mo.Facing;
					int frame = (int)(Time.GetTicksMsec() / 175u) % 4;
					var tex   = _zombieWalkTex[dir, frame] ?? _zombieIdleTex[dir];
					if (tex != null)
						DrawSpriteGrounded(this, tex, c);
					else
						DrawCircle(c, ts * 0.28f, ZombieColor);
					break;
				}
				case MonsterKind.SkeletonHuman:
				{
					if (mo.Dormant)
					{
						if (_bonesPileTex != null)
							DrawSpriteGrounded(this, _bonesPileTex, c);
						else
							DrawCircle(c, ts * 0.20f, Colors.White);
					}
					else
					{
						int dir   = mo.Facing;
						int frame = (int)(Time.GetTicksMsec() / 175u) % 4;
						var tex   = _skeletonHumanWalkTex[dir, frame] ?? _skeletonHumanTex[dir];
						if (tex != null)
						{
							DrawSpriteGrounded(this, tex, c);
						}
						else
							DrawCircle(c, ts * 0.28f, Colors.White);
					}
					break;
				}
				case MonsterKind.SkeletonDino:
				{
					if (mo.Dormant)
					{
						if (_bonesPileTex != null)
							DrawSpriteGrounded(this, _bonesPileTex, c);
						else
							DrawCircle(c, ts * 0.24f, Colors.White);
					}
					else
					{
						int dir   = mo.Facing;
						int frame = (int)(Time.GetTicksMsec() / 175u) % 4;
						var tex   = _skeletonDinoWalkTex[dir, frame] ?? _skeletonDinoTex[dir];
						if (tex != null)
						{
							DrawSpriteGrounded(this, tex, c, null, FullScale);
						}
						else
							DrawCircle(c, ts * 0.32f, Colors.White);
					}
					break;
				}
				case MonsterKind.WaterSnake:
				{
					int snakeFrame = (int)(Time.GetTicksMsec() / 150u) % 9;
					var snakeTex = _waterSnakeWalkTex[mo.Facing, snakeFrame] ?? _waterSnakeTex[mo.Facing];
					if (snakeTex != null)
					{
						// Square, at half the 120px source — the same 0.5x the rest of the art
						// is drawn at. This used to stretch 1.9x0.80 along the movement axis to
						// read "low and horizontal", but the source is square, so that made the
						// snake's pixels rectangular: a 2.37:1 distortion no other sprite has.
						// The sprite is already drawn coiled and low; the shape belongs in the
						// art, not in the draw rect.
						DrawSpriteGrounded(this, snakeTex, c);
					}
					else
					{
						DrawCircle(c, ts * 0.30f, WaterSnakeColor);
						DrawCircle(c + fwd * 1.2f, ts * 0.14f, WaterSnakeColor);
					}
					break;
				}
			}
		}
		_hitFlash = 0f;

		if (_client.Octopus is { } octSnap)
		{
			float bs = ts * 2f;
			var br = new Rect2(octSnap.X * ts - ts / 2f, octSnap.Y * ts - ts / 2f, bs, bs);
			int octFrame = (int)(Time.GetTicksMsec() / 150u) % 9;
			var octTex = _octopusIdleTex[octFrame] ?? _octopusIdleTex[0];
			if (octTex != null)
				DrawTextureRect(octTex, br, false,
					octSnap.Flashing && (Time.GetTicksMsec() / 80u) % 2 == 0 ? new Color(3f, 3f, 3f) : Colors.White);
			else
			{
				DrawRect(new Rect2(octSnap.X * ts, octSnap.Y * ts, ts, ts), OctopusColor);
				var font = ThemeDB.FallbackFont;
				DrawString(font, new Vector2(octSnap.X * ts + ts / 2f, octSnap.Y * ts + ts * 0.65f),
					"✦", HorizontalAlignment.Center, -1, ts * 2 / 3, Colors.White);
			}
		}

		if (_client.EscapeTile is { } exit)
		{
			float lx = exit.X * ts + ts * 0.31f;
			float rx = exit.X * ts + ts * 0.69f;
			float ty = exit.Y * ts + ts * 0.12f;
			float by = exit.Y * ts + ts * 0.88f;
			Color ladderCol;
			if (_client.EscapeOpen)
			{
				float pulse = 0.5f + 0.5f * Mathf.Sin((float)Time.GetTicksMsec() / 1000f * Mathf.Pi * 2f / 0.9f);
				DrawRect(new Rect2(exit.X * ts, exit.Y * ts, ts, ts), ExitColor with { A = 0.12f + 0.18f * pulse });
				DrawRect(new Rect2(exit.X * ts, exit.Y * ts, ts, ts), ExitColor with { A = 0.55f + 0.4f * pulse }, false, 3f);
				ladderCol = ExitColor with { A = 0.7f + 0.3f * pulse };
			}
			else
			{
				ladderCol = LadderLockedColor;
			}
			DrawLine(new Vector2(lx, ty), new Vector2(lx, by), ladderCol, 2.5f);
			DrawLine(new Vector2(rx, ty), new Vector2(rx, by), ladderCol, 2.5f);
			for (int i = 0; i <= 3; i++)
			{
				float ry = ty + (by - ty) * i / 3f;
				DrawLine(new Vector2(lx, ry), new Vector2(rx, ry), ladderCol, 2f);
			}
		}

		// Reach Center: reveal the goal tile only once the local player has collected their 5 gold.
		if (NetworkManager.Instance.MatchMode == GameMode.ReachCenter && _client.CenterTile is { } centerTile)
		{
			bool hasGold = false;
			foreach (var m in _client.Miners)
				if (m.Id == _client.LocalMinerId) { hasGold = m.Gold >= 5; break; }

			if (hasGold)
			{
				var cp = new GridPos(centerTile.X, centerTile.Y);
				if (_client.Fog.IsExplored(cp) || spectating)
				{
					float cx = centerTile.X * ts, cy = centerTile.Y * ts;
					float pulse = 0.5f + 0.5f * Mathf.Sin((float)Time.GetTicksMsec() * 0.003f);
					var railCol = new Color(0.95f, 0.80f, 0.15f, 0.60f + 0.35f * pulse);

					// Horizontal rails (top + bottom of tile).
					DrawRect(new Rect2(cx + 3, cy + 4,  ts - 6, 3), railCol);
					DrawRect(new Rect2(cx + 3, cy + ts - 7, ts - 6, 3), railCol);

					// Four vertical bars.
					for (int b = 0; b < 4; b++)
					{
						float bx = cx + 5 + b * 6;
						DrawRect(new Rect2(bx, cy + 4, 2.5f, ts - 8), railCol);
					}

					// Pulsing star — bright gold, signals "go here now".
					var font = ThemeDB.FallbackFont;
					DrawString(font, new Vector2(cx + ts / 2f, cy - 2f),
						"★", HorizontalAlignment.Center, -1, ts - 4,
						new Color(1f, 0.92f, 0.2f, 0.70f + 0.30f * pulse));
				}
			}
		}

		// Placed TreasureChests (treasure hunt mode)
		if (_client.PlacedChests != null)
			foreach (var pc in _client.PlacedChests)
			{
				if (!_client.Fog.IsVisible(new GridPos(pc.X, pc.Y)) && !spectating) continue;
				var pcRect   = new Rect2(pc.X * ts, pc.Y * ts, ts, ts);
				var pcCenter = new Vector2(pc.X * ts + ts / 2f, pc.Y * ts + ts / 2f);
				if (_itemTex.TryGetValue(ItemKind.TreasureChest, out var pctex))
					DrawTextureRect(pctex, pcRect, false);
				else
				{
					DrawRect(pcRect, TreasureChestColor);
					var font = ThemeDB.FallbackFont;
					DrawString(font, new Vector2(pcCenter.X, pc.Y * ts + ts * 0.68f),
						"⬆", HorizontalAlignment.Center, -1, ts * 2 / 3, Colors.Black);
				}
			}

		// Idol floor items: draw name label so players know what they found
		foreach (var it in _client.Items)
		{
			if (!it.Kind.IsIdol() || it.Placement == ItemPlacement.Buried) continue;
			var ip = new GridPos(it.X, it.Y);
			if (!_client.Fog.IsVisible(ip)) continue;
			var ir = new Rect2(it.X * ts, it.Y * ts, ts, ts);
			var icenter = new Vector2(it.X * ts + ts / 2f, it.Y * ts + ts / 2f);
			if (_itemTex.TryGetValue(it.Kind, out var idoltex))
				DrawTextureRect(idoltex, ir, false);
			else
			{
				DrawCircle(icenter, ts * 0.30f, IdolColor);
				var font = ThemeDB.FallbackFont;
				string label = IdolShortName(it.Kind);
				DrawString(font, new Vector2(icenter.X, it.Y * ts + ts * 0.68f),
					label, HorizontalAlignment.Center, -1, 9, Colors.Black);
			}
		}

		// Shopkeeper tile — arabian oil lamp sprite
		if (_client.ShopPos is GridPos sp && _client.Fog.IsVisible(sp))
		{
			float glow = 0.5f + 0.5f * Mathf.Sin((float)Time.GetTicksMsec() * 0.003f);
			DrawRect(new Rect2(sp.X * ts, sp.Y * ts, ts, ts),
				new Color(0.55f, 0.42f, 0.05f, 0.20f + 0.12f * glow));
			var shopRect = new Rect2(sp.X * ts, sp.Y * ts, ts, ts);
			if (_shopLampTex != null)
				DrawTextureRect(_shopLampTex, shopRect, false);
		}

		// Trip mines: pulsing red-orange ring on each trapped floor tile.
		if (_client.TripCharges != null)
		{
			float pulse = 0.55f + 0.45f * Mathf.Sin((float)(Time.GetTicksMsec() * 0.004));
			foreach (var tc in _client.TripCharges)
			{
				var tp = new GridPos(tc.X, tc.Y);
				if (!_client.Fog.IsVisible(tp) && _client.FogRenderer?.SpectatorMode != true) continue;
				float alpha = (tc.OwnerId == _client.LocalMinerId ? 0.85f : 0.45f) * pulse;
				var center = new Vector2(tc.X * ts + ts / 2f, tc.Y * ts + ts / 2f);
				DrawArc(center, ts * 0.38f, 0, Mathf.Tau, 32, new Color(1f, 0.30f, 0f, alpha), 2.5f);
				DrawArc(center, ts * 0.20f, 0, Mathf.Tau, 16, new Color(1f, 0.60f, 0f, alpha * 0.6f), 1.5f);
			}
		}

		// Pending rock falls: growing dark shadow circle, full opacity at impact.
		if (_client.PendingFalls != null)
			foreach (var pf in _client.PendingFalls)
			{
				var pfp = new GridPos(pf.X, pf.Y);
				if (!_client.Fog.IsVisible(pfp) && _client.FogRenderer?.SpectatorMode != true) continue;
				float radius = ts * 0.46f * pf.FractionElapsed;
				var center = new Vector2(pf.X * ts + ts / 2f, pf.Y * ts + ts / 2f);
				DrawCircle(center, radius, new Color(0f, 0f, 0f, 0.60f));
				DrawArc(center, radius, 0, Mathf.Tau, 32, new Color(0.4f, 0.2f, 0f, 0.8f), 1.5f);
			}

		// Stun stars: three yellow dots orbiting above stunned miners / Goat.
		double stunNow = Time.GetTicksMsec() / 1000.0;
		foreach (var m in _client.Miners)
		{
			if (!m.Alive || m.StunRemaining <= 0f) continue;
			var mp = new GridPos(m.X, m.Y);
			if (!_client.Fog.IsVisible(mp) && _client.FogRenderer?.SpectatorMode != true) continue;
			DrawStunStars(_client.MinerVisualPos(m.Id, m.X, m.Y), stunNow, ts);
		}
		foreach (var mo in _client.Monsters)
		{
			if (!mo.Alive || mo.Kind != MonsterKind.Goat || mo.StunRemaining <= 0f) continue;
			var mp = new GridPos(mo.X, mo.Y);
			if (!_client.Fog.IsVisible(mp) && _client.FogRenderer?.SpectatorMode != true) continue;
			DrawStunStars(_client.MonsterVisualPos(mo.Id, mo.X, mo.Y), stunNow, ts);
		}

		DrawRipples(ts);
		DrawChunks();
		DrawParticles();
		DrawFloatingTexts();
	}

	/// <summary>Draws every visible ghost onto <paramref name="target"/>. Called by GhostOverlay,
	/// which sits above the darkness overlay so ghosts stay full-bright (they emit no light and
	/// cast no shadow). Ghosts are skipped by the in-world monster pass in <see cref="_Draw"/>.</summary>
	private static void DrawWarningMark(CanvasItem target, Vector2 c, int ts)
	{
		// Beside the head, not above it, so it never lands on a miner standing just north.
		float x = c.X + ts * 0.42f, y = c.Y - ts * 0.75f;
		target.DrawRect(new Rect2(x - 1.5f, y, 3f, 8f), GoatWarningCol);
		target.DrawRect(new Rect2(x - 1.5f, y + 10f, 3f, 3f), GoatWarningCol);
	}

	/// <summary>Drawn with the miners, on top of them, or a monster to the south would hide
	/// its mark behind the miner it's warning.</summary>
	public void DrawWarningMarks(CanvasItem target)
	{
		int ts = MatchClient.TileSize;
		foreach (var mo in _client.Monsters)
		{
			if (!IsAboutToStrike(mo) && !(mo.Alive && mo.Kind is MonsterKind.Goat or MonsterKind.PriestSpirit && mo.Phase == GoatPhase.WindUp))
				continue;
			if (!_client.Fog.IsVisible(new GridPos(mo.X, mo.Y)) && _client.FogRenderer?.SpectatorMode != true)
				continue;
			DrawWarningMark(target, _client.MonsterVisualPos(mo.Id, mo.X, mo.Y), ts);
		}
	}

	private bool IsAboutToStrike(MonsterSnapshot mo) =>
		_client.LocalMinerTile() is { } miner && MonsterTelegraph.IsAboutToStrike(mo, miner);

	// A monster about to step onto the local miner leans toward them.
	private Vector2 LeanIfAboutToStrike(MonsterSnapshot mo, Vector2 c, int ts)
	{
		if (!IsAboutToStrike(mo)) return c;
		var miner = _client.LocalMinerTile()!.Value;
		var toward = new Vector2(miner.X - mo.X, miner.Y - mo.Y);
		return c + toward * ts * 0.07f * (1f + Mathf.Sin((float)Time.GetTicksMsec() * 0.02f));
	}

	// Temple tiles sit on the temple floor, except the marble itself.
	private void DrawTempleTile(TileType tile, GridPos p, Rect2 r)
	{
		int pick = LightRenderer.TileSeed(p.X, p.Y) & int.MaxValue;
		if (tile is TileType.MarbleWall or TileType.MarblePanel)
		{
			var wall = tile == TileType.MarbleWall ? _marbleTex : _panelTex;
			DrawTextureRect(wall[pick % wall.Length], r, false);
			return;
		}
		DrawTextureRect(_templeFloorTex[pick % _templeFloorTex.Length], r, false);
		var prop = tile switch
		{
			TileType.Column => _columnTex,
			TileType.FallenColumn => _fallenColumnTex[pick % _fallenColumnTex.Length],
			TileType.Altar => _altarTex,
			TileType.Jar => _jarTex,
			_ => _client.SmashedJars.Contains(p) ? _jarSmashedTex : null,
		};
		if (prop != null) DrawTextureRect(prop, r, false);
	}

	private Texture2D[] LoadTemple(params string[] names) =>
		names.Select(n => GD.Load<Texture2D>($"res://assets/temple/{n}.png")).ToArray();

	private void DrawSconces(int ts, double now)
	{
		float glowPx = ts * 3f;
		foreach (var s in _client.Sconces.Dark)
			if (_client.Fog.IsVisible(s) || _client.FogRenderer?.SpectatorMode == true)
				DrawTextureRect(_sconceUnlitTex, new Rect2(s.X * ts, s.Y * ts, ts, ts), false);
		foreach (var s in _client.Sconces.Lit)
		{
			if (!_client.Fog.IsVisible(s) && _client.FogRenderer?.SpectatorMode != true) continue;
			float flame = Flicker.Flame(LightRenderer.TileSeed(s.X, s.Y), now);
			var c = new Vector2(s.X * ts + ts / 2f, s.Y * ts + ts / 2f);
			DrawTextureRect(_lanternGlowTex, new Rect2(c.X - glowPx / 2f, c.Y - glowPx / 2f, glowPx, glowPx),
				false, SconceFlame with { A = flame });
			DrawTextureRect(_sconceLitTex, new Rect2(s.X * ts, s.Y * ts, ts, ts), false);
		}
	}

	// A shaft of light rising off the open exit, drawn above the darkness so it reads from across
	// the cave. It flares tall for a moment when the exit first opens.
	private static readonly Color BeamCol = new(1.5f, 1.3f, 0.5f);
	private const float BeamFlareSeconds = 2.5f;

	public void DrawExitBeam(CanvasItem target)
	{
		if (_client == null || !_client.EscapeOpen || _client.EscapeTile is not { } exit) return;
		if (!_client.Fog.IsExplored(exit) && _client.FogRenderer?.SpectatorMode != true) return;
		int ts = MatchClient.TileSize;
		float now = Time.GetTicksMsec() / 1000f;
		float sinceOpen = (Time.GetTicksMsec() - _client.EscapeOpenedAtMs) / 1000f;
		float flare = _client.EscapeOpenedAtMs > 0 ? Mathf.Max(0f, 1f - sinceOpen / BeamFlareSeconds) : 0f;
		float shimmer = 0.85f + 0.15f * Mathf.Sin(now * 3.1f);
		float height = ts * (2.6f + 4f * flare);
		float halfBase = ts * (0.32f + 0.12f * flare), halfTop = ts * (0.12f + 0.2f * flare);
		float a = (0.22f + 0.4f * flare) * shimmer;
		var foot = new Vector2(exit.X * ts + ts / 2f, exit.Y * ts + ts * 0.8f);
		var top = foot - new Vector2(0, height);
		target.DrawPolygon(
			new[] { foot + new Vector2(-halfBase, 0), foot + new Vector2(halfBase, 0),
					top + new Vector2(halfTop, 0), top + new Vector2(-halfTop, 0) },
			new[] { BeamCol with { A = a }, BeamCol with { A = a }, BeamCol with { A = 0f }, BeamCol with { A = 0f } });
		// A brighter core down the middle.
		target.DrawPolygon(
			new[] { foot + new Vector2(-halfBase * 0.35f, 0), foot + new Vector2(halfBase * 0.35f, 0),
					top + new Vector2(halfTop * 0.3f, height * 0.3f), top + new Vector2(-halfTop * 0.3f, height * 0.3f) },
			new[] { BeamCol with { A = a * 1.3f }, BeamCol with { A = a * 1.3f }, BeamCol with { A = 0f }, BeamCol with { A = 0f } });
		// Motes drifting up the shaft.
		for (int i = 0; i < 6; i++)
		{
			float ph = (now * 0.45f + i / 6f) % 1f;
			float x = Mathf.Sin(i * 2.4f + now * 1.3f) * halfBase * 0.7f * (1f - ph);
			target.DrawRect(new Rect2(foot.X + x - 1f, foot.Y - ph * height - 1f, 2f, 2f), BeamCol with { A = a * 2f * (1f - ph) });
		}
		if (flare > 0f)
		{
			float r = ts * (0.5f + 3f * (1f - flare));
			target.DrawArc(foot - new Vector2(0, ts * 0.3f), r, 0f, Mathf.Tau, 48, BeamCol with { A = flare * 0.8f }, 3f);
		}
	}

	public void DrawGhosts(CanvasItem target)
	{
		if (_client == null) return;
		int ts = MatchClient.TileSize;
		foreach (var mo in _client.Monsters)
		{
			if (!mo.Alive || !mo.Kind.IsSpirit()) continue;
			var mp = new GridPos(mo.X, mo.Y);
			if (!_client.Fog.IsVisible(mp) && _client.FogRenderer?.SpectatorMode != true) continue;
			var c = _client.MonsterVisualPos(mo.Id, mo.X, mo.Y);
			c = LeanIfAboutToStrike(mo, c, ts);
			int ghostFrame = (int)(Time.GetTicksMsec() / 150u) % 9;
			var tex = mo.Kind == MonsterKind.PriestSpirit
				? _priestWalkTex[mo.Facing, ghostFrame] ?? _priestTex[mo.Facing]
				: _ghostWalkTex[mo.Facing, ghostFrame] ?? _ghostTex[mo.Facing];
			if (tex != null)
			{
				// Same exact ratio as everything else, but centred rather than grounded —
				// a ghost hovers, which is also why it is the one monster drawn without a
				// shadow.
				var gs = tex.GetSize() * FullScale;
				target.DrawTextureRect(tex, new Rect2(c - gs / 2f, gs), false);
			}
			else
			{
				var ghostCol = GhostColor with { A = 0.6f };
				var headOff  = new Vector2(0, -ts * 0.10f);
				target.DrawCircle(c + headOff, ts * 0.28f, ghostCol);
				target.DrawRect(new Rect2(c.X - ts * 0.28f, c.Y - ts * 0.10f, ts * 0.56f, ts * 0.28f), ghostCol);
			}
		}
	}

	private static Color ItemColor(ItemKind kind) => kind switch
	{
		ItemKind.SpeedPotion  => SpeedItemColor,
		ItemKind.LongerVision => VisionItemColor,
		ItemKind.BiggerBlast  => BlastItemColor,
		ItemKind.WaterPlank   => PlankItemColor,
		ItemKind.SlowMold     => MoldItemColor,
		ItemKind.Detonator    => DetonatorItemColor,
		ItemKind.Stone        => new Color(0.60f, 0.58f, 0.54f),
		_ when kind.IsIdol()  => IdolColor,
		_                     => SpeedItemColor,
	};

	private static bool IsWater(TileGrid grid, int x, int y)
	{
		var p = new GridPos(x, y);
		return grid.InBounds(p) && grid.Get(p).IsWater();
	}

	private static bool IsDeepWater(TileGrid grid, int x, int y)
	{
		var p = new GridPos(x, y);
		return grid.InBounds(p) && grid.Get(p) == TileType.DeepWater;
	}

	// Builds a clockwise polygon for a water tile with rounded outer corners.
	// Each outer corner (both orthogonal neighbours of the same water class absent) is replaced
	// with a circular arc, giving smooth rounded edges instead of hard right angles.
	private static Vector2[] WaterTilePoly(float wx0, float wy0, float ts,
		bool nAdj, bool sAdj, bool wAdj, bool eAdj)
	{
		float r   = ts * 0.28f;
		const int ArcN = 5;
		var pts = new List<Vector2>(32);
		bool nw = !nAdj && !wAdj, ne = !nAdj && !eAdj;
		bool se = !sAdj && !eAdj, sw = !sAdj && !wAdj;
		// Each corner either emits one sharp point or an arc of ArcN+1 points.
		// Arc centres sit at the inset corner; arcs bow toward the actual corner,
		// cutting water away to create the rounded boundary.
		if (nw) WaterArc(pts, wx0 + r,      wy0 + r,      r, Mathf.Pi,          Mathf.Pi * 1.5f, ArcN);
		else    pts.Add(new Vector2(wx0,      wy0));
		if (ne) WaterArc(pts, wx0 + ts - r, wy0 + r,      r, -Mathf.Pi * 0.5f, 0f,              ArcN);
		else    pts.Add(new Vector2(wx0 + ts, wy0));
		if (se) WaterArc(pts, wx0 + ts - r, wy0 + ts - r, r, 0f,                Mathf.Pi * 0.5f, ArcN);
		else    pts.Add(new Vector2(wx0 + ts, wy0 + ts));
		if (sw) WaterArc(pts, wx0 + r,      wy0 + ts - r, r, Mathf.Pi * 0.5f,  Mathf.Pi,        ArcN);
		else    pts.Add(new Vector2(wx0,      wy0 + ts));
		return pts.ToArray();
	}

	private static void WaterArc(List<Vector2> pts, float cx, float cy, float r,
		float fromA, float toA, int n)
	{
		for (int k = 0; k <= n; k++)
		{
			float a = fromA + (toA - fromA) * k / n;
			pts.Add(new Vector2(cx + r * Mathf.Cos(a), cy + r * Mathf.Sin(a)));
		}
	}

	// Drifting glints, light specks and, along each dry-facing side in `edges` (bits N,E,S,W),
	// a wavy foam line: everything that makes a water tile read as water rather than paint.
	private void DrawWaterSurface(GridPos p, bool deep, byte edges, int ts, float wTime)
	{
		float wx0 = p.X * ts, wy0 = p.Y * ts;
		uint wh = (uint)(p.X * 2246822519u ^ p.Y * 3266489917u ^ 0xA71Bu);
		for (int g = 0; g < 2; g++)
		{
			uint gh = wh ^ (uint)(g * 2654435761u);
			float bx = wx0 + 4f + (gh & 0xFu) * (ts - 8) / 15f;
			float by = wy0 + 4f + ((gh >> 8) & 0xFu) * (ts - 8) / 15f;
			float ph = ((gh >> 16) & 0xFFu) * (Mathf.Tau / 255f);
			float gx = bx + Mathf.Sin(wTime * GlintDriftSpeed + ph) * GlintDriftAmp;
			float gy = by + Mathf.Cos(wTime * GlintDriftSpeed * 0.8f + ph) * GlintDriftAmp;
			float pulse = 0.4f + 0.6f * (0.5f + 0.5f * Mathf.Sin(wTime * GlintPulseSpeed + ph));
			float alpha = GlintAlpha * pulse;
			DrawTextureRect(_waterGlintTex,
				new Rect2(gx - GlintSize / 2f, gy - GlintSize / 2f, GlintSize, GlintSize), false,
				deep ? new Color(0.5f, 0.72f, 1f, alpha * 0.7f)
				     : new Color(0.68f, 0.86f, 1f, alpha));
		}
		DrawWaterSpecks(wx0, wy0, ts, wh, wTime, deep);

		if (edges != 0)
			for (int side = 0; side < 4; side++)
				if ((edges & (1 << side)) != 0)
					DrawShoreEdge(wx0, wy0, ts, side, wTime);
	}

	private void EnsureWaterCache()
	{
		if (_waterTiles != null) return;
		var grid = _client.Grid;
		int ts = MatchClient.TileSize;
		var tiles = new List<GridPos>();
		var polys = new List<Vector2[]>();
		var underlays = new List<Vector2[]?>();
		var edges = new List<byte>();
		foreach (var p in grid.Positions())
		{
			var wt = grid.Get(p);
			if (!wt.IsWater()) continue;
			bool deep = wt == TileType.DeepWater;
			bool nAdj = deep ? IsDeepWater(grid, p.X, p.Y - 1) : IsWater(grid, p.X, p.Y - 1);
			bool sAdj = deep ? IsDeepWater(grid, p.X, p.Y + 1) : IsWater(grid, p.X, p.Y + 1);
			bool wAdj = deep ? IsDeepWater(grid, p.X - 1, p.Y) : IsWater(grid, p.X - 1, p.Y);
			bool eAdj = deep ? IsDeepWater(grid, p.X + 1, p.Y) : IsWater(grid, p.X + 1, p.Y);
			tiles.Add(p);
			polys.Add(WaterTilePoly(p.X * ts, p.Y * ts, ts, nAdj, sAdj, wAdj, eAdj));
			// Deep rounds against shallow too, and those corners would expose the raw terrain tile.
			underlays.Add(deep
				? WaterTilePoly(p.X * ts, p.Y * ts, ts, IsWater(grid, p.X, p.Y - 1), IsWater(grid, p.X, p.Y + 1),
					IsWater(grid, p.X - 1, p.Y), IsWater(grid, p.X + 1, p.Y))
				: null);
			// Shoreline = sides facing any non-water tile (dry land), for the ripple pass.
			byte e = 0;
			if (!IsWater(grid, p.X, p.Y - 1)) e |= 1; // N
			if (!IsWater(grid, p.X + 1, p.Y)) e |= 2; // E
			if (!IsWater(grid, p.X, p.Y + 1)) e |= 4; // S
			if (!IsWater(grid, p.X - 1, p.Y)) e |= 8; // W
			edges.Add(e);
		}
		_waterTiles = tiles.ToArray();
		_waterPolys = polys.ToArray();
		_waterUnderlays = underlays.ToArray();
		_waterEdges = edges.ToArray();
		_staticWaterSet = new HashSet<GridPos>(tiles);
	}

	// Queues an animated flood fill for a tile the rising water just reached. The fill sweeps
	// in from whichever map border is nearest (the flood radiates inward from the edges).
	public void AddFloodAdvance(GridPos pos, TileType type)
	{
		for (int i = _floodAdvances.Count - 1; i >= 0; i--)
			if (_floodAdvances[i].pos.Equals(pos)) _floodAdvances.RemoveAt(i); // a re-flood supersedes
		_floodAdvances.Add((pos, type, SourceDir(pos), 0f));
	}

	// Direction (0=N,1=E,2=S,3=W) of the nearest map border — the side the flood advances from.
	private int SourceDir(GridPos p)
	{
		var g = _client.Grid;
		int top = p.Y, bottom = g.Height - 1 - p.Y, left = p.X, right = g.Width - 1 - p.X;
		int m = Mathf.Min(Mathf.Min(top, bottom), Mathf.Min(left, right));
		if (m == top) return 0;
		if (m == right) return 1;
		if (m == bottom) return 2;
		return 3;
	}

	// Draws one flood tile mid-fill: a water polygon growing from its source edge with a
	// sinusoidal leading edge, plus a foam crest line on the front.
	private void DrawFloodAdvance(GridPos pos, TileType type, int fromDir, float life, int ts, float wTime)
	{
		float c = Mathf.Clamp(life / FloodAnimSeconds, 0f, 1f);
		float depth = (1f - (1f - c) * (1f - c)) * ts; // ease-out: front decelerates as it fills
		float wx0 = pos.X * ts, wy0 = pos.Y * ts;
		Color col = type == TileType.DeepWater ? _deepWaterCol[0] : _shallowWaterCol[0];

		const int N = 8;
		var crest = new Vector2[N + 1];
		for (int k = 0; k <= N; k++)
		{
			float u = (float)k / N;
			float wave = Mathf.Sin(u * ts / FloodWaveLen * Mathf.Tau + wTime * FloodWaveSpeed) * FloodWaveAmp * c;
			float d = Mathf.Clamp(depth + wave, 0f, ts);
			crest[k] = fromDir switch
			{
				0 => new Vector2(wx0 + u * ts, wy0 + d),      // from N: front sweeps down
				1 => new Vector2(wx0 + ts - d, wy0 + u * ts), // from E: sweeps left
				2 => new Vector2(wx0 + u * ts, wy0 + ts - d), // from S: sweeps up
				_ => new Vector2(wx0 + d, wy0 + u * ts),      // from W: sweeps right
			};
		}
		// Close the polygon back along the source edge (two corners adjacent to the u=1 then u=0 ends).
		(Vector2 a, Vector2 b) = fromDir switch
		{
			0 => (new Vector2(wx0 + ts, wy0),      new Vector2(wx0, wy0)),
			1 => (new Vector2(wx0 + ts, wy0 + ts), new Vector2(wx0 + ts, wy0)),
			2 => (new Vector2(wx0 + ts, wy0 + ts), new Vector2(wx0, wy0 + ts)),
			_ => (new Vector2(wx0, wy0 + ts),      new Vector2(wx0, wy0)),
		};
		var poly = new Vector2[N + 3];
		System.Array.Copy(crest, poly, N + 1);
		poly[N + 1] = a;
		poly[N + 2] = b;
		DrawColoredPolygon(poly, col);
		DrawPolyline(crest, ShoreFoamCol, 1.5f);
	}

	// Draws a wavy foam line just inside a static water tile's dry-facing edge (side 0=N,1=E,2=S,3=W).
	private void DrawWaterSpecks(float wx0, float wy0, int ts, uint tileHash, float now, bool deep)
	{
		for (int s = 0; s < WaterSpecksPerTile; s++)
		{
			uint h = tileHash ^ (uint)((s + 1) * 0x9E3779B9u);
			float period = 3f + (h & 0xFu) * (3f / 15f);   // 3-6 s
			float life = ((now + ((h >> 4) & 0xFFu) * (period / 255f)) % period) / period;
			uint cycle = (uint)((now + ((h >> 4) & 0xFFu) * (period / 255f)) / period);
			uint ch = (h ^ cycle * 2654435761u) * 2246822519u;   // a new spot and heading every cycle
			float angle = ((ch >> 8) & 0xFFu) * (Mathf.Tau / 255f);
			float x = wx0 + 3f + ((ch >> 16) & 0xFFu) * (ts - 6) / 255f + Mathf.Cos(angle) * WaterSpeckDrift * life;
			float y = wy0 + 3f + ((ch >> 24) & 0xFFu) * (ts - 6) / 255f + Mathf.Sin(angle) * WaterSpeckDrift * life;
			if (x < wx0 + 1f || x > wx0 + ts - 3f || y < wy0 + 1f || y > wy0 + ts - 2f) continue;
			float alpha = Mathf.Sin(life * Mathf.Pi) * WaterSpeckAlpha * (deep ? 0.6f : 1f);
			DrawRect(new Rect2(x, y, 2f, 1f), new Color(0.85f, 0.95f, 1f, alpha));
		}
	}

	private void DrawShoreEdge(float wx0, float wy0, int ts, int side, float wTime)
	{
		const int N = 6;
		bool horiz = side == 0 || side == 2; // top/bottom edges run along X
		var pts = new Vector2[N + 1];
		for (int k = 0; k <= N; k++)
		{
			float along = (float)k / N * ts;
			float coord = horiz ? wx0 + along : wy0 + along;
			float inset = 2.0f + Mathf.Sin(coord / ShoreWaveLen * Mathf.Tau + wTime * ShoreWaveSpeed) * ShoreWaveAmp;
			pts[k] = side switch
			{
				0 => new Vector2(wx0 + along, wy0 + inset),
				1 => new Vector2(wx0 + ts - inset, wy0 + along),
				2 => new Vector2(wx0 + along, wy0 + ts - inset),
				_ => new Vector2(wx0 + inset, wy0 + along),
			};
		}
		DrawPolyline(pts, ShoreFoamCol, 1.2f);
	}

	private bool TryLocalTile(out GridPos tile)
	{
		foreach (var m in _client.Miners)
			if (m.Id == _client.LocalMinerId && m.Alive) { tile = new GridPos(m.X, m.Y); return true; }
		tile = default;
		return false;
	}

	private static bool WithinReveal(GridPos local, int x, int y) =>
		Mathf.Max(Mathf.Abs(local.X - x), Mathf.Abs(local.Y - y)) <= ListenItemRevealRadius;


	// Returns a unit-scaled offset in the facing direction (0=N, 1=E, 2=S, 3=W).
	private static Vector2 FacingOffset(int facing, float scale) => facing switch
	{
		0 => new Vector2(0f, -scale),
		1 => new Vector2(scale, 0f),
		2 => new Vector2(0f,  scale),
		3 => new Vector2(-scale, 0f),
		_ => Vector2.Zero,
	};

	// Returns a perpendicular offset 90° clockwise from facing.
	private static Vector2 PerpendicularOffset(int facing, float scale) => facing switch
	{
		0 => new Vector2(scale, 0f),
		1 => new Vector2(0f,  scale),
		2 => new Vector2(-scale, 0f),
		3 => new Vector2(0f, -scale),
		_ => Vector2.Zero,
	};

	private static string IdolShortName(ItemKind k) => k switch
	{
		ItemKind.IdolVishnu       => "Vis",
		ItemKind.IdolZeus         => "Zeus",
		ItemKind.IdolAnubis       => "Anu",
		ItemKind.IdolOdin         => "Odin",
		ItemKind.IdolShiva        => "Shv",
		ItemKind.IdolBuddha       => "Bud",
		ItemKind.IdolRa           => "Ra",
		ItemKind.IdolQuetzalcoatl => "Qtz",
		ItemKind.IdolUrn          => "Urn",
		ItemKind.IdolLamp         => "Lmp",
		ItemKind.IdolMace         => "Mce",
		ItemKind.IdolSceptre      => "Scp",
		ItemKind.IdolGlobe        => "Glb",
		ItemKind.IdolTrophyCup    => "Trp",
		ItemKind.IdolChalice      => "Cha",
		ItemKind.IdolCrown        => "Crn",
		ItemKind.IdolSkull        => "Skl",
		_                         => "?",
	};

	// Three yellow dots orbiting above a stunned miner's/goat's head, rotating at 180°/s.
	private void DrawStunStars(Vector2 pos, double t, int ts)
	{
		float cx = pos.X;
		float cy = pos.Y - ts * 0.60f;
		float orbitR = ts * 0.22f;
		for (int i = 0; i < 3; i++)
		{
			float angle = (float)(t * Mathf.Pi) + i * Mathf.Tau / 3f;
			var dot = new Vector2(cx + Mathf.Cos(angle) * orbitR, cy + Mathf.Sin(angle) * orbitR * 0.5f);
			DrawCircle(dot, 2.5f, new Color(1f, 0.95f, 0.15f));
		}
	}

	private void DrawShimmer(int x, int y, Color col, int ts)
	{
		var c = new Vector2(x * ts + ts / 2f, y * ts + ts / 2f);
		DrawCircle(c, ts * 0.42f, col);
	}

	// True while a thrown-dynamite flight visual is still arcing toward the given tile centre,
	// used to suppress the landed ticking-stick charge until the arc completes.
	private bool DynamiteArcCoveringTile(Vector2 tileCenter, int ts)
	{
		float tol = ts * 0.5f;
		foreach (var d in _dynamiteThrows)
			if (d.to.DistanceSquaredTo(tileCenter) < tol * tol) return true;
		return false;
	}

	// A small burlap sack slung on the miner carrying the Treasure Heist treasure —
	// shown in place of the urn itself while it is being carried.
	private void DrawTreasureSack(Vector2 minerCenter, int ts)
	{
		var p = minerCenter + new Vector2(ts * 0.24f, ts * 0.02f); // slung at the hip
		float r = ts * 0.20f;
		var body = new Color(0.60f, 0.45f, 0.25f);
		var tie  = new Color(0.42f, 0.30f, 0.16f);
		DrawCircle(p + new Vector2(0f, r * 0.35f), r, body);              // rounded body
		var nl  = p + new Vector2(-r * 0.5f, -r * 0.45f);
		var nr  = p + new Vector2( r * 0.5f, -r * 0.45f);
		var top = p + new Vector2( 0f,       -r * 1.15f);
		DrawColoredPolygon(new[] { nl, nr, top }, body);                 // cinched neck
		DrawLine(nl, nr, tie, 2f);                                        // tie band
		DrawCircle(top, r * 0.18f, tie);                                 // knot
		DrawCircle(p + new Vector2(0f, r * 0.35f), r * 0.30f, new Color(1f, 0.85f, 0.3f, 0.45f)); // gold glint
	}

	// Draws prominent diagonal gold ore veins on a GoldRock tile.
	// Two veins per tile — direction and offset are deterministic from tile position.
	// Ore glints: now and then a star catches the light somewhere along a gold vein. Only in the
	// current view, so a glint never marks gold under fog.
	private const float GlintSeconds = 0.35f;
	private const float GlintArm = 7f;   // px, at the flash's peak
	private static readonly Color OreGlintCol = new(2.2f, 1.8f, 0.8f);   // HDR, so it blooms

	private void DrawOreGlints(TileGrid grid, int vx0, int vx1, int vy0, int vy1, int ts, float now)
	{
		foreach (var p in VisibleTiles(vx0, vx1, vy0, vy1))
		{
			if (grid.Get(p) != TileType.GoldRock || !_client.Fog.IsVisible(p)) continue;
			uint h = (uint)(p.X * 2654435761u ^ p.Y * 40503u ^ 0x61u);
			float period = 2.5f + (h & 0xFFu) * (2f / 255f);   // 2.5-4.5 s, so tiles never flash together
			float since = (now + ((h >> 8) & 0xFFu) * (period / 255f)) % period;
			if (since > GlintSeconds) continue;
			float pulse = Mathf.Sin(since / GlintSeconds * Mathf.Pi);

			// Each flash lands at a different point along the tile's primary vein.
			var (va, vb) = GoldVeinEnds(p.X, p.Y, ts);
			float along = 0.15f + (((h >> 16) ^ (uint)(now / period)) * 2654435761u >> 24) * (0.7f / 255f);
			var c = va.Lerp(vb, along);
			float arm = GlintArm * pulse;
			var col = new Color(OreGlintCol.R, OreGlintCol.G, OreGlintCol.B, pulse);
			DrawLine(c - new Vector2(arm, 0f), c + new Vector2(arm, 0f), col, 1f);
			DrawLine(c - new Vector2(0f, arm), c + new Vector2(0f, arm), col, 1f);
			DrawRect(new Rect2(c - Vector2.One, new Vector2(2f, 2f)), col);
		}
	}

	private static (Vector2 a, Vector2 b) GoldVeinEnds(int tx, int ty, int ts)
	{
		uint h = (uint)(tx * 73856093 ^ ty * 19349663);
		float x0 = tx * ts, y0 = ty * ts;
		bool nw2se = (h & 1u) == 0;
		float inA = 5f + (h >> 2 & 7u);   // 5–12 px inset at start
		float inB = 5f + (h >> 6 & 7u);   // 5–12 px inset at end
		return nw2se
			? (new Vector2(x0 + inA, y0 + inA), new Vector2(x0 + ts - inB, y0 + ts - inB))
			: (new Vector2(x0 + ts - inA, y0 + inA), new Vector2(x0 + inB, y0 + ts - inB));
	}

	private void DrawGoldVeins(int tx, int ty, int ts)
	{
		uint h = (uint)(tx * 73856093 ^ ty * 19349663);
		float x0 = tx * ts, y0 = ty * ts;

		// Primary vein — diagonal, direction and inset randomised per tile
		var (va, vb) = GoldVeinEnds(tx, ty, ts);
		DrawLine(va, vb, new Color(0.90f, 0.72f, 0.04f, 0.55f), 2.0f);

		// Secondary short vein — only drawn on ~60 % of tiles to add variety
		if ((h >> 10 & 3u) != 0)
		{
			float ox = 6f + (h >> 4 & 7u);
			float oy = 4f + (h >> 8 & 5u);
			var vc = new Vector2(x0 + ox,          y0 + ts * 0.30f + oy * 0.5f);
			var vd = new Vector2(x0 + ts - ox - 2, y0 + ts * 0.65f + oy * 0.3f);
			DrawLine(vc, vd, new Color(0.80f, 0.65f, 0.06f, 0.40f), 1.5f);
		}
	}
}
