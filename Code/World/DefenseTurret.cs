using System;

namespace ZombieDefense;

/// <summary>
/// Automated sentry turret placed by a player.
/// Host scans for the nearest living zombie, rotates the head, and fires hitscan bursts.
/// </summary>
[Title( "Defense Turret" ), Category( "Zombie Defense" ), Icon( "gps_fixed" )]
public sealed class DefenseTurret : Component
{
	[Property] public float Range { get; set; } = 680f;
	[Property] public float Damage { get; set; } = 18f;
	[Property] public float FireInterval { get; set; } = 0.28f;
	[Property] public GameObject TurretHead { get; set; }

	[Sync( SyncFlags.FromHost )] public Guid OwnerPlayerId { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation AimRotation { get; private set; }

	private TimeSince _sinceFire;

	protected override void OnUpdate()
	{
		if ( TurretHead.IsValid() )
		{
			TurretHead.WorldRotation = Rotation.Slerp( TurretHead.WorldRotation, AimRotation, Time.Delta * 14f );
		}

		if ( !Networking.IsHost ) return;
		if ( DefenseGameManager.Current is not { Phase: DefensePhase.Combat } ) return;
		if ( _sinceFire < FireInterval ) return;

		var target = FindNearestZombie();
		if ( !target.IsValid() ) return;

		var muzzlePos = WorldPosition + Vector3.Up * 44f;
		var targetPos = target.WorldPosition + Vector3.Up * 38f;
		var dir = (targetPos - muzzlePos).Normal;
		AimRotation = Rotation.LookAt( dir, Vector3.Up );

		_sinceFire = 0f;
		FireAt( muzzlePos, targetPos, target );
	}

	private ZombieNpc FindNearestZombie()
	{
		var rangeSq = Range * Range;
		ZombieNpc best = null;
		var bestDistSq = rangeSq;

		foreach ( var zombie in Scene.GetAllComponents<ZombieNpc>() )
		{
			if ( !zombie.IsValid() || zombie.IsDead ) continue;

			var distSq = zombie.WorldPosition.DistanceSquared( WorldPosition );
			if ( distSq < bestDistSq )
			{
				bestDistSq = distSq;
				best = zombie;
			}
		}

		return best;
	}

	private void FireAt( Vector3 start, Vector3 end, ZombieNpc target )
	{
		var ownerObj = Scene.Directory.FindByGuid( OwnerPlayerId );
		var info = new DamageInfo( Damage, ownerObj ?? GameObject, GameObject )
		{
			Position = end
		};

		target.OnDamage( info );
		BroadcastTracer( start, end );
	}

	[Rpc.Broadcast]
	private void BroadcastTracer( Vector3 start, Vector3 end )
	{
		ShotTracerEffect.Spawn( Scene, start, end, new Color( 1.0f, 0.85f, 0.25f ) );
	}
}
