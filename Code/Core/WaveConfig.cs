using System;

namespace ZombieDefense;

public enum DefensePhase
{
	Waiting,
	Prep,
	Combat,
	Victory,
	Defeat
}

public enum ZombieKind
{
	Walker,
	Runner,
	Brute
}

public readonly record struct ZombieArchetype(
	ZombieKind Kind,
	string Name,
	float MaxHealth,
	float MoveSpeed,
	float AttackDamage,
	float AttackInterval,
	float AttackRange,
	int KillReward,
	float ModelScale,
	Color Tint
);

public readonly record struct WaveDefinition(
	int WaveNumber,
	int TotalZombies,
	float SpawnInterval,
	float HealthMultiplier,
	float RunnerChance,
	float BruteChance,
	int ClearBonus
);

public static class DefenseCatalog
{
	public const string ZombieModelPath = "models/player/sbzombie/zombie_male.vmdl";

	public const int StartingCredits = 150;
	public const int RepairCost = 80;
	public const float RepairAmount = 150f;
	public const int TurretCost = 120;
	public const int MaxTurretsPerPlayer = 6;
	public const float PrepDurationSeconds = 12f;
	public const float PlayerRespawnSeconds = 5f;
	public const float CoreMaxHealth = 500f;
	public const float PlayerMaxHealth = 100f;

	/// <summary>
	/// All 11 ported Sandbox combat weapons across Slots 0-4 (keys 1-5).
	/// </summary>
	public static readonly string[] AllWeaponPrefabs =
	[
		// Slot 0 (Key 1): Melee
		"weapons/crowbar/crowbar.prefab",
		"weapons/fists/fists.prefab",
		// Slot 1 (Key 2): Pistols & Revolver
		"weapons/colt1911/colt1911.prefab",
		"weapons/usp/usp.prefab",
		"weapons/revolver/revolver.prefab",
		// Slot 2 (Key 3): SMG & Assault Rifle
		"weapons/mp5/mp5.prefab",
		"weapons/m4a1/m4a1.prefab",
		// Slot 3 (Key 4): Shotgun & Sniper
		"weapons/shotgun/shotgun.prefab",
		"weapons/sniper/sniper.prefab",
		// Slot 4 (Key 5): Explosives
		"weapons/grenade/grenade.prefab",
		"weapons/rpg/rpg.prefab"
	];

	public static readonly (string ResourcePath, int Amount)[] AmmoRefillGrants =
	[
		( "ammo/9mm.ammo", 120 ),
		( "ammo/rifle.ammo", 150 ),
		( "ammo/shotgun.ammo", 24 ),
		( "ammo/sniper.ammo", 15 ),
		( "ammo/grenade.ammo", 5 ),
		( "ammo/rocket.ammo", 4 )
	];

	public static ZombieArchetype GetArchetype( ZombieKind kind ) => kind switch
	{
		ZombieKind.Runner => new(
			ZombieKind.Runner, "疾跑僵尸",
			MaxHealth: 55f, MoveSpeed: 215f, AttackDamage: 12f, AttackInterval: 0.85f, AttackRange: 72f,
			KillReward: 30, ModelScale: 0.92f, Tint: new Color( 1.0f, 0.72f, 0.65f ) ),

		ZombieKind.Brute => new(
			ZombieKind.Brute, "重装僵尸",
			MaxHealth: 240f, MoveSpeed: 95f, AttackDamage: 32f, AttackInterval: 1.45f, AttackRange: 90f,
			KillReward: 65, ModelScale: 1.28f, Tint: new Color( 0.72f, 0.68f, 0.88f ) ),

		_ => new(
			ZombieKind.Walker, "普通僵尸",
			MaxHealth: 90f, MoveSpeed: 135f, AttackDamage: 16f, AttackInterval: 1.1f, AttackRange: 76f,
			KillReward: 20, ModelScale: 1.0f, Tint: Color.White )
	};

	public static WaveDefinition GetWave( int waveNumber )
	{
		var index = Math.Max( 1, waveNumber );
		var total = 6 + index * 4;
		var interval = MathF.Max( 0.45f, 1.6f - index * 0.14f );
		var healthScale = 1f + (index - 1) * 0.18f;
		var runnerChance = index >= 2 ? MathF.Min( 0.35f, 0.12f + (index - 2) * 0.06f ) : 0f;
		var bruteChance = index >= 3 ? MathF.Min( 0.22f, 0.08f + (index - 3) * 0.04f ) : 0f;
		var clearBonus = 60 + index * 25;

		return new WaveDefinition( index, total, interval, healthScale, runnerChance, bruteChance, clearBonus );
	}
}
