using System;
using System.Linq;
using Sandbox.Npcs;

namespace Sday;

/// <summary>
/// Attached by DirectorSystem to every spawned enemy NPC regardless of source (local or future mount).
/// Unifies faction to prevent cross-source infighting, guides out-of-LOS NPCs toward GuardNpc/players,
/// recycles stranded ranged units when the guard relocates, and funnels deaths to Director + Economy + Feed.
/// </summary>
[Title( "Sday Horde Agent" ), Category( "Sday" ), Icon( "groups" )]
public sealed class HordeAgent : Component, Component.IDamageable.IEvents
{
	public const string HordeFaction = "sday_horde";
	private const float GuideIntervalSeconds = 0.55f;
	private const float StrandedRangedDistance = 1150f;
	private const float StrandedRangedTimeout = 9f;

	[Sync( SyncFlags.FromHost )] public string EntryIdent { get; private set; } = ContentCatalog.BaselineNpcIdent;
	[Sync( SyncFlags.FromHost )] public string DisplayName { get; private set; } = "感染者";
	[Sync( SyncFlags.FromHost )] public NpcRole Role { get; private set; } = NpcRole.Melee;
	[Sync( SyncFlags.FromHost )] public bool IsTank { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ThreatEquivalent { get; private set; } = 1f;

	/// <summary>
	/// Higher weight biases horde pressure toward GuardNpc over players (tunable via DirectorConfig).
	/// </summary>
	public float GuardTargetWeight { get; set; } = 0.68f;
	public bool IsCalibrationSubject { get; set; }
	public bool IsAlive => IsValid && !_deathReported && !GameObject.IsDestroyed;

	private BaseNpc _baseNpc;
	private TimeSince _sinceGuide = 1f;
	private TimeSince _sinceRangedInRange = 0f;
	private bool _deathReported;

	public void Configure( NpcEntry entry, float guardTargetWeight = 0.68f )
	{
		EntryIdent = entry.Ident;
		DisplayName = entry.DisplayName;
		Role = entry.Role;
		IsTank = entry.IsTank;
		ThreatEquivalent = entry.ThreatEquivalent;
		GuardTargetWeight = guardTargetWeight;
	}

	protected override void OnStart()
	{
		_baseNpc = GetComponent<BaseNpc>();

		if ( Networking.IsHost && _baseNpc.IsValid() )
		{
			ApplyUnifiedHordeFaction( _baseNpc );
		}
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _deathReported || IsCalibrationSubject ) return;

		if ( _sinceGuide < GuideIntervalSeconds ) return;
		_sinceGuide = 0f;

		if ( Role == NpcRole.Ranged && TryRecycleStrandedRanged() )
			return;

		DriveOutOfSightBaseNpc();
	}

	public (GameObject Target, Component.IDamageable Damageable) PickWeightedTarget( float playerCloseAggroRadius = 240f )
	{
		var guard = GuardNpc.Current;
		Player bestPlayer = null;
		var bestPlayerScore = float.MaxValue;

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( !player.IsValid() || !player.IsAlive ) continue;

			var dist = player.WorldPosition.Distance( WorldPosition );
			if ( dist < bestPlayerScore )
			{
				bestPlayerScore = dist;
				bestPlayer = player;
			}
		}

		// Close-range player always pulls immediate melee attention.
		if ( bestPlayer.IsValid() && bestPlayerScore <= playerCloseAggroRadius )
			return (bestPlayer.GameObject, bestPlayer);

		if ( guard.IsValid() && guard.IsAlive )
		{
			var guardDist = guard.WorldPosition.Distance( WorldPosition );
			var weightedGuardDist = guardDist * Math.Clamp( 1.25f - GuardTargetWeight, 0.25f, 1.25f );

			if ( !bestPlayer.IsValid() || weightedGuardDist <= bestPlayerScore )
				return (guard.GameObject, guard);
		}

		if ( bestPlayer.IsValid() )
			return (bestPlayer.GameObject, bestPlayer);

		return (null, null);
	}

	/// <summary>
	/// Called either by ZombieNpc.Die or via IDamageable.IEvents.OnDied for BaseNpc-based enemies.
	/// Deduplicated so rewards and director counters are credited exactly once.
	/// </summary>
	public void ReportDeath( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _deathReported ) return;
		_deathReported = true;

		if ( IsCalibrationSubject ) return;

		DirectorSystem.Current?.ReportEnemyKilled( this );
		EconomySystem.Current?.AwardKillCredits( this, damage );
		PostKillFeed( damage );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( !Networking.IsHost || e.Victim != GameObject ) return;
		ReportDeath( e.DamageInfo );
	}

	private void ApplyUnifiedHordeFaction( BaseNpc npc )
	{
		npc.Faction = HordeFaction;

		if ( GuardNpc.Current is { } guard )
			npc.SetRelationship( guard.GameObject, Disposition.Hostile, priority: 10 );

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( player.IsValid() )
				npc.SetRelationship( player.GameObject, Disposition.Hostile, priority: 6 );
		}
	}

	private void DriveOutOfSightBaseNpc()
	{
		if ( !_baseNpc.IsValid() || _baseNpc.Health < 1f ) return;

		// Ensure newly spawned players and the current guard stay marked Hostile on BaseNpc.
		if ( GuardNpc.Current is { } guard )
			_baseNpc.SetRelationship( guard.GameObject, Disposition.Hostile, priority: 10 );

		var hasVisibleHostile = _baseNpc.Senses.IsValid() && _baseNpc.Senses.VisibleHostiles.Count > 0;
		if ( hasVisibleHostile ) return;

		var (targetObj, _) = PickWeightedTarget( playerCloseAggroRadius: 260f );
		if ( !targetObj.IsValid() ) return;

		var dist = targetObj.WorldPosition.Distance( WorldPosition );
		var stopDist = Role == NpcRole.Ranged ? 420f : 64f;
		if ( dist <= stopDist ) return;

		var canMove = _baseNpc.Movement is Sandbox.Npcs.Layers.FlyingLayer
			|| (_baseNpc.Movement is Sandbox.Npcs.Layers.NavigationLayer && _baseNpc.GetComponent<NavMeshAgent>().IsValid());

		if ( canMove && !_baseNpc.Movement.IsMoving )
		{
			_baseNpc.Movement.MoveTo( targetObj.WorldPosition, stopDistance: stopDist );
		}
	}

	private bool TryRecycleStrandedRanged()
	{
		var guard = GuardNpc.Current;
		if ( !guard.IsValid() ) return false;

		var dist = guard.WorldPosition.Distance( WorldPosition );
		if ( dist <= StrandedRangedDistance )
		{
			_sinceRangedInRange = 0f;
			return false;
		}

		if ( _sinceRangedInRange < StrandedRangedTimeout )
			return false;

		_deathReported = true;
		GameObject.Destroy();
		return true;
	}

	private void PostKillFeed( in DamageInfo damage )
	{
		var feed = Scene?.Get<Sandbox.Feed>();
		if ( !feed.IsValid() ) return;

		var killerPlayer = damage.Attacker?.Root?.GetComponent<Player>()
			?? DamageBlame.Find( damage );
		var killerName = killerPlayer?.Network.Owner?.DisplayName ?? "";
		var killerSteamId = (long)(killerPlayer?.Network.Owner?.SteamId ?? default);

		var weaponIcon = (damage.Weapon?.GetComponentInParent<IKillIcon>()
			?? killerPlayer?.GetComponent<PlayerInventory>()?.ActiveWeapon as IKillIcon)?.DisplayIcon;

		if ( !weaponIcon.IsValid() ) return;

		feed.NotifyKill( DisplayName, 0, killerName, killerSteamId, "", "", "", weaponIcon );
	}
}
