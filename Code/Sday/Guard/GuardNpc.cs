using System;
using System.Linq;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Sday;

/// <summary>
/// Primary defense objective implemented as a BaseNpc.
/// Holds an anchor early, relocates along MapEntry waypoints during Relax phases,
/// broadcasts health for HUD, blocks player friendly fire, and triggers match defeat on death.
/// </summary>
[Title( "Sday Guard NPC" ), Category( "Sday" ), Icon( "shield" )]
public sealed class GuardNpc : BaseNpc
{
	public const string GuardFaction = "sday_guard";
	public const float DefaultMaxHealth = 500f;
	private const float UnderAttackWindowSeconds = 1.2f;

	public static GuardNpc Current
	{
		get
		{
			var active = MatchSystem.Current?.ActiveGuard;
			if ( active.IsValid() && active.Active && active.IsAlive )
				return active;

			return Game.ActiveScene?.GetAllComponents<GuardNpc>()
				.FirstOrDefault( x => x.IsValid() && x.Active && x.IsAlive );
		}
	}

	[Sync( SyncFlags.FromHost )] public bool IsRoaming { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 ActiveWaypoint { get; private set; }
	[Sync( SyncFlags.FromHost )] public int WaypointIndex { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool IsUnderAttack { get; private set; }

	public bool IsAlive => IsValid && !_dead && Health >= 1f;
	public float HealthFraction => MaxHealth > 0f ? Math.Clamp( Health / MaxHealth, 0f, 1f ) : 0f;

	private TimeSince _sinceHit = 10f;
	private bool _dead;

	public GuardNpc()
	{
		DisplayName = "守卫";
		Faction = GuardFaction;
		Health = DefaultMaxHealth;
		MaxHealth = DefaultMaxHealth;
	}

	protected override void SetupRelationships()
	{
		// Explicitly avoid Citizen's default Fearful stance so the guard never flees from the horde.
		SetRelationship( Factions.Player, Disposition.Friendly );
		SetRelationship( Factions.Ally, Disposition.Friendly );
	}

	protected override void OnStart()
	{
		base.OnStart();

		if ( Networking.IsHost )
		{
			Faction = GuardFaction;
			if ( MaxHealth < DefaultMaxHealth )
				MaxHealth = DefaultMaxHealth;
			if ( Health <= 0f || Health > MaxHealth )
				Health = MaxHealth;
			if ( ActiveWaypoint == Vector3.Zero )
				ActiveWaypoint = WorldPosition;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( Networking.IsHost )
		{
			IsUnderAttack = _sinceHit < UnderAttackWindowSeconds;
		}
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( IsRoaming && ActiveWaypoint != Vector3.Zero )
		{
			var roam = GetSchedule<GuardRoamSchedule>();
			roam.Destination = ActiveWaypoint;
			roam.MoveSpeed = 135f;
			return roam;
		}

		var hold = GetSchedule<GuardHoldSchedule>();
		hold.HoldPosition = ActiveWaypoint != Vector3.Zero ? ActiveWaypoint : WorldPosition;
		return hold;
	}

	public void CommandRoamTo( Vector3 destination, int waypointIndex )
	{
		if ( !Networking.IsHost || !IsAlive ) return;

		ActiveWaypoint = destination;
		WaypointIndex = waypointIndex;
		IsRoaming = WorldPosition.Distance( destination ) > 60f;
		EndCurrentSchedule();
	}

	internal void NotifyArrivedAtWaypoint()
	{
		if ( !Networking.IsHost ) return;
		IsRoaming = false;
	}

	public float Repair( float amount )
	{
		if ( !Networking.IsHost || !IsAlive || amount <= 0f ) return 0f;

		var before = Health;
		Health = MathF.Min( MaxHealth, Health + amount );
		return Health - before;
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		if ( MatchSystem.Current is not { State: MatchState.Running } )
		{
			e.Cancelled = true;
			return;
		}

		// Protect guard from accidental player friendly fire.
		if ( e.Instigator.IsValid() && e.Instigator.Root.GetComponent<Player>().IsValid() )
		{
			e.Cancelled = true;
			return;
		}
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );

		_sinceHit = 0f;
		IsUnderAttack = true;
		DirectorSystem.Current?.ReportGuardDamaged( e.AcceptedDamage, MaxHealth );
		BroadcastHitFeedback();
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		_dead = true;
		IsRoaming = false;
		IsUnderAttack = false;
		base.OnDeath( e );

		MatchSystem.Current?.NotifyGuardDied();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastHitFeedback()
	{
		Sound.Play( "sounds/damage_taken_shot.sound", WorldPosition );
	}
}
