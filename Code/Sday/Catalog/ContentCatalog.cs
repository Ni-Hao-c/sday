using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Sday;

/// <summary>
/// Single source of truth for all NPCs, weapons, ammo pools, and maps.
/// Director, Shop, and Match systems query this registry and never hardcode content identities.
/// </summary>
public static class ContentCatalog
{
	public const string BaselineNpcIdent = "sday.zombie_base";
	public const string GuardVisualPrefabPath = "entities/sents/npc/scientist.prefab";
	public const string PlayerPrefabPath = "/prefabs/engine/player.prefab";
	public const string CalibrationFileName = "sday_calibration.json";

	public const string ZombieBaseToken = "builtin:zombie_walker";
	public const string ZombieRunnerToken = "builtin:zombie_runner";
	public const string ZombieTankToken = "builtin:zombie_tank";
	public const string AirDroneToken = "builtin:air_drone";

	public const int StartingCredits = 100;
	public const int AmmoRefillCost = 45;
	public const int GuardRepairCost = 90;
	public const float GuardRepairRatio = 0.25f;
	public const int MaxGuardRepairsPerRelax = 2;
	public const int BaseRewardPerThreat = 35;

	[SkipHotload] private static bool _calibrationLoaded;

	[SkipHotload] private static readonly List<NpcEntry> _npcs =
	[
		new NpcEntry
		{
			Ident = BaselineNpcIdent,
			DisplayName = "普通僵尸",
			PrefabPath = ZombieBaseToken,
			Role = NpcRole.Melee,
			IsTank = false,
			ThreatEquivalent = 1.0f,
			Source = "local",
			StatOverrides = new NpcStatOverrides
			{
				MaxHealth = 95f,
				MoveSpeed = 138f,
				AttackDamage = 16f,
				AttackInterval = 1.1f,
				AttackRange = 78f,
				ModelScale = 1.0f,
				Tint = Color.White
			}
		},
		new NpcEntry
		{
			Ident = "sday.zombie_runner",
			DisplayName = "疾跑僵尸",
			PrefabPath = ZombieRunnerToken,
			Role = NpcRole.Melee,
			IsTank = false,
			ThreatEquivalent = 1.25f,
			Source = "local",
			StatOverrides = new NpcStatOverrides
			{
				MaxHealth = 60f,
				MoveSpeed = 220f,
				AttackDamage = 13f,
				AttackInterval = 0.85f,
				AttackRange = 72f,
				ModelScale = 0.93f,
				Tint = new Color( 1.0f, 0.72f, 0.65f )
			}
		},
		new NpcEntry
		{
			Ident = "sday.rollermine",
			DisplayName = "滚雷突袭者",
			PrefabPath = "entities/sents/npc/rollermine.prefab",
			Role = NpcRole.Melee,
			IsTank = false,
			ThreatEquivalent = 1.4f,
			Source = "local"
		},
		new NpcEntry
		{
			Ident = "sday.ranged_gunner",
			DisplayName = "远程枪手",
			PrefabPath = "entities/sents/npc/combat_npc.prefab",
			Role = NpcRole.Ranged,
			IsTank = false,
			ThreatEquivalent = 1.9f,
			Source = "local"
		},
		new NpcEntry
		{
			Ident = "sday.air_drone",
			DisplayName = "空中猎杀无人机",
			PrefabPath = AirDroneToken,
			Role = NpcRole.Air,
			IsTank = false,
			ThreatEquivalent = 1.55f,
			Source = "local",
			StatOverrides = new NpcStatOverrides
			{
				MaxHealth = 65f,
				MoveSpeed = 230f,
				AttackDamage = 12f,
				AttackInterval = 1.0f,
				AttackRange = 95f
			}
		},
		new NpcEntry
		{
			Ident = "sday.zombie_tank",
			DisplayName = "重甲坦克",
			PrefabPath = ZombieTankToken,
			Role = NpcRole.Melee,
			IsTank = true,
			ThreatEquivalent = 5.5f,
			Source = "local",
			StatOverrides = new NpcStatOverrides
			{
				MaxHealth = 420f,
				MoveSpeed = 102f,
				AttackDamage = 36f,
				AttackInterval = 1.45f,
				AttackRange = 96f,
				ModelScale = 1.32f,
				Tint = new Color( 0.72f, 0.66f, 0.90f )
			}
		}
	];

	[SkipHotload] private static readonly List<WeaponEntry> _weapons =
	[
		// Starter loadout (free at match start)
		new WeaponEntry { Ident = "fists", DisplayName = "徒手", PrefabPath = "weapons/fists/fists.prefab", Slot = 0, Price = 0, IsStarter = true },
		new WeaponEntry { Ident = "crowbar", DisplayName = "撬棍", PrefabPath = "weapons/crowbar/crowbar.prefab", Slot = 0, Price = 0, IsStarter = true },
		new WeaponEntry { Ident = "colt1911", DisplayName = "M1911 手枪", PrefabPath = "weapons/colt1911/colt1911.prefab", Slot = 1, Price = 0, AmmoResourcePath = "ammo/9mm.ammo", StarterAmmo = 64, IsStarter = true },
		new WeaponEntry { Ident = "m4a1", DisplayName = "M4A1 步枪", PrefabPath = "weapons/m4a1/m4a1.prefab", Slot = 2, Price = 0, AmmoResourcePath = "ammo/rifle.ammo", StarterAmmo = 150, IsStarter = true },

		// Relax-phase shop tier progression
		new WeaponEntry { Ident = "usp", DisplayName = "USP 战术手枪", PrefabPath = "weapons/usp/usp.prefab", Slot = 1, Price = 80, AmmoResourcePath = "ammo/9mm.ammo", StarterAmmo = 72 },
		new WeaponEntry { Ident = "revolver", DisplayName = "左轮手枪", PrefabPath = "weapons/revolver/revolver.prefab", Slot = 1, Price = 140, AmmoResourcePath = "ammo/9mm.ammo", StarterAmmo = 48 },
		new WeaponEntry { Ident = "mp5", DisplayName = "MP5 冲锋枪", PrefabPath = "weapons/mp5/mp5.prefab", Slot = 2, Price = 180, AmmoResourcePath = "ammo/9mm.ammo", StarterAmmo = 120 },
		new WeaponEntry { Ident = "shotgun", DisplayName = "霰弹枪", PrefabPath = "weapons/shotgun/shotgun.prefab", Slot = 3, Price = 230, AmmoResourcePath = "ammo/shotgun.ammo", StarterAmmo = 24 },
		new WeaponEntry { Ident = "sniper", DisplayName = "狙击步枪", PrefabPath = "weapons/sniper/sniper.prefab", Slot = 3, Price = 340, AmmoResourcePath = "ammo/sniper.ammo", StarterAmmo = 20 },
		new WeaponEntry { Ident = "grenade", DisplayName = "破片手雷", PrefabPath = "weapons/grenade/grenade.prefab", Slot = 4, Price = 120, AmmoResourcePath = "ammo/grenade.ammo", StarterAmmo = 4 },
		new WeaponEntry { Ident = "rpg", DisplayName = "RPG 火箭筒", PrefabPath = "weapons/rpg/rpg.prefab", Slot = 4, Price = 420, AmmoResourcePath = "ammo/rocket.ammo", StarterAmmo = 4 }
	];

	[SkipHotload] private static readonly List<MapEntry> _maps =
	[
		new MapEntry
		{
			Ident = "local.arena_2333",
			DisplayName = "测试竞技场 2333",
			ScenePath = "2333.scene",
			GuardAnchor = new Vector3( 0f, 0f, 8f ),
			PlayerSpawnAnchor = new Vector3( 0f, -220f, 8f ),
			GuardWaypoints =
			[
				new Vector3( 0f, 0f, 8f ),
				new Vector3( 280f, 260f, 8f ),
				new Vector3( -280f, 260f, 8f ),
				new Vector3( -260f, -240f, 8f ),
				new Vector3( 260f, -240f, 8f )
			],
			RangedPerches =
			[
				new Vector3( 560f, 560f, 8f ),
				new Vector3( -560f, 560f, 8f ),
				new Vector3( 560f, -560f, 8f ),
				new Vector3( -560f, -560f, 8f )
			]
		}
	];

	public static readonly (string ResourcePath, int Amount)[] AmmoRefillGrants =
	[
		( "ammo/9mm.ammo", 120 ),
		( "ammo/rifle.ammo", 150 ),
		( "ammo/shotgun.ammo", 24 ),
		( "ammo/sniper.ammo", 15 ),
		( "ammo/grenade.ammo", 4 ),
		( "ammo/rocket.ammo", 3 )
	];

	public static IReadOnlyList<NpcEntry> Npcs
	{
		get
		{
			EnsureCalibrationLoaded();
			return _npcs;
		}
	}

	public static IReadOnlyList<WeaponEntry> Weapons => _weapons;
	public static IReadOnlyList<MapEntry> Maps => _maps;

	public static NpcEntry FindNpc( string ident ) =>
		Npcs.FirstOrDefault( x => string.Equals( x.Ident, ident, StringComparison.OrdinalIgnoreCase ) );

	public static WeaponEntry FindWeapon( string ident ) =>
		_weapons.FirstOrDefault( x => string.Equals( x.Ident, ident, StringComparison.OrdinalIgnoreCase ) );

	public static IEnumerable<NpcEntry> GetNpcsByRole( NpcRole role, bool includeTank ) =>
		Npcs.Where( x => x.Role == role && (includeTank || !x.IsTank) );

	public static IEnumerable<NpcEntry> GetTankNpcs() =>
		Npcs.Where( x => x.IsTank );

	public static MapEntry GetActiveMap( Scene scene )
	{
		var sceneName = scene?.Source?.ResourcePath ?? scene?.Name ?? "";
		return _maps.FirstOrDefault( m => sceneName.Contains( m.ScenePath, StringComparison.OrdinalIgnoreCase ) )
			?? _maps[0];
	}

	public static void ApplyCalibratedThreat( string ident, float threatEquivalent )
	{
		var entry = _npcs.FirstOrDefault( x => string.Equals( x.Ident, ident, StringComparison.OrdinalIgnoreCase ) );
		if ( entry is null || float.IsNaN( threatEquivalent ) || threatEquivalent <= 0.05f ) return;

		entry.ThreatEquivalent = MathF.Round( threatEquivalent, 2 );
	}

	public static void EnsureCalibrationLoaded()
	{
		if ( _calibrationLoaded ) return;
		_calibrationLoaded = true;

		if ( !FileSystem.Data.FileExists( CalibrationFileName ) ) return;

		try
		{
			var json = FileSystem.Data.ReadAllText( CalibrationFileName );
			var overrides = JsonSerializer.Deserialize<Dictionary<string, float>>( json );
			if ( overrides is null ) return;

			foreach ( var (ident, threat) in overrides )
				ApplyCalibratedThreat( ident, threat );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Sday.Catalog] Failed to read {CalibrationFileName}: {ex.Message}" );
		}
	}

	public static void SaveCalibrationOverrides( Dictionary<string, float> calibrated )
	{
		var json = JsonSerializer.Serialize( calibrated, new JsonSerializerOptions { WriteIndented = true } );
		FileSystem.Data.WriteAllText( CalibrationFileName, json );
		_calibrationLoaded = true;
	}
}
