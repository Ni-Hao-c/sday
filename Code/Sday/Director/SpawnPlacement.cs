using System;
using System.Collections.Generic;
using System.Linq;

namespace Sday;

/// <summary>
/// Role-aware spawn point resolver:
/// - Melee: NavMesh ring around GuardNpc preferring positions occluded from all alive players.
/// - Ranged: Fixed perches or NavMesh spots with line-of-sight to GuardNpc while keeping distance from players.
/// - Air: Open airspace ring above GuardNpc without requiring NavMesh.
/// </summary>
public static class SpawnPlacement
{
	private const int RingSampleAttempts = 18;
	private const float SightEyeHeight = 60f;

	public static Transform FindSpawnTransform( Scene scene, NpcRole role, Vector3 guardPos, MapEntry map, DirectorConfig config )
	{
		var players = scene.GetAllComponents<Player>()
			.Where( x => x.IsValid() && x.IsAlive )
			.ToList();

		var pos = role switch
		{
			NpcRole.Ranged => FindRangedPosition( scene, guardPos, players, map, config ),
			NpcRole.Air => FindAirPosition( guardPos, players, config ),
			_ => FindMeleePosition( scene, guardPos, players, config )
		};

		var flatDir = (guardPos - pos).WithZ( 0f );
		var rot = flatDir.LengthSquared > 1f ? Rotation.LookAt( flatDir.Normal, Vector3.Up ) : Rotation.Identity;
		return new Transform( pos, rot );
	}

	private static Vector3 FindMeleePosition( Scene scene, Vector3 guardPos, List<Player> players, DirectorConfig config )
	{
		Vector3? bestOccluded = null;
		var bestOccludedScore = float.MinValue;

		Vector3? bestFallback = null;
		var bestFallbackScore = float.MinValue;

		var spawnPoints = scene.GetAllComponents<ZombieDefense.ZombieSpawnPoint>()
			.Where( x => x.IsValid() )
			.Select( x => x.WorldPosition )
			.ToList();

		for ( var i = 0; i < RingSampleAttempts; i++ )
		{
			var raw = SampleMeleeCandidate( guardPos, spawnPoints, i, config );
			var candidate = scene.NavMesh.IsEnabled && scene.NavMesh.GetClosestPoint( raw ) is { } navPos
				? navPos
				: raw;

			var distToGuard = candidate.Distance( guardPos );
			if ( distToGuard < config.MeleeMinSpawnRadius * 0.55f ) continue;

			var nearestPlayerDist = GetNearestPlayerDistance( candidate, players );
			var visible = IsVisibleToAnyPlayer( scene, candidate + Vector3.Up * SightEyeHeight, players );

			if ( !visible && nearestPlayerDist > bestOccludedScore )
			{
				bestOccludedScore = nearestPlayerDist;
				bestOccluded = candidate;
			}
			else if ( nearestPlayerDist > bestFallbackScore )
			{
				bestFallbackScore = nearestPlayerDist;
				bestFallback = candidate;
			}
		}

		return bestOccluded ?? bestFallback ?? (guardPos + Vector3.Forward * config.MeleeMinSpawnRadius);
	}

	private static Vector3 SampleMeleeCandidate( Vector3 guardPos, List<Vector3> spawnPoints, int attempt, DirectorConfig config )
	{
		if ( attempt < spawnPoints.Count )
		{
			var jitter = new Vector3( Random.Shared.Float( -48f, 48f ), Random.Shared.Float( -48f, 48f ), 0f );
			return spawnPoints[attempt] + jitter;
		}

		var angle = Random.Shared.Float( 0f, MathF.Tau );
		var radius = Random.Shared.Float( config.MeleeMinSpawnRadius, config.MeleeMaxSpawnRadius );
		return guardPos + new Vector3( MathF.Cos( angle ) * radius, MathF.Sin( angle ) * radius, 8f );
	}

	private static Vector3 FindRangedPosition( Scene scene, Vector3 guardPos, List<Player> players, MapEntry map, DirectorConfig config )
	{
		var candidates = new List<Vector3>();
		if ( map?.RangedPerches is { Count: > 0 } )
			candidates.AddRange( map.RangedPerches );

		for ( var i = 0; i < 8; i++ )
		{
			var angle = Random.Shared.Float( 0f, MathF.Tau );
			var radius = Random.Shared.Float( 460f, 760f );
			var raw = guardPos + new Vector3( MathF.Cos( angle ) * radius, MathF.Sin( angle ) * radius, 8f );
			if ( scene.NavMesh.IsEnabled && scene.NavMesh.GetClosestPoint( raw ) is { } navPos )
				candidates.Add( navPos );
		}

		Vector3? bestLos = null;
		var bestScore = float.MinValue;
		var guardEye = guardPos + Vector3.Up * SightEyeHeight;

		foreach ( var point in candidates )
		{
			var playerDist = GetNearestPlayerDistance( point, players );
			if ( playerDist < config.RangedMinPlayerDistance ) continue;

			var hasLosToGuard = HasLineOfSight( scene, point + Vector3.Up * SightEyeHeight, guardEye );
			var score = playerDist + (hasLosToGuard ? 600f : 0f);
			if ( score > bestScore )
			{
				bestScore = score;
				bestLos = point;
			}
		}

		return bestLos ?? FindMeleePosition( scene, guardPos, players, config );
	}

	private static Vector3 FindAirPosition( Vector3 guardPos, List<Player> players, DirectorConfig config )
	{
		var bestPos = guardPos + new Vector3( config.AirSpawnMinRadius, 0f, config.AirSpawnHeight );
		var bestPlayerDist = float.MinValue;

		for ( var i = 0; i < 8; i++ )
		{
			var angle = Random.Shared.Float( 0f, MathF.Tau );
			var radius = Random.Shared.Float( config.AirSpawnMinRadius, config.AirSpawnMaxRadius );
			var height = config.AirSpawnHeight + Random.Shared.Float( -25f, 45f );
			var pos = guardPos + new Vector3( MathF.Cos( angle ) * radius, MathF.Sin( angle ) * radius, height );
			var playerDist = GetNearestPlayerDistance( pos, players );

			if ( playerDist > bestPlayerDist )
			{
				bestPlayerDist = playerDist;
				bestPos = pos;
			}
		}

		return bestPos;
	}

	private static float GetNearestPlayerDistance( Vector3 point, List<Player> players )
	{
		if ( players.Count == 0 ) return 9999f;

		var minDist = float.MaxValue;
		foreach ( var player in players )
		{
			var dist = point.Distance( player.WorldPosition );
			if ( dist < minDist ) minDist = dist;
		}
		return minDist;
	}

	private static bool IsVisibleToAnyPlayer( Scene scene, Vector3 targetPoint, List<Player> players )
	{
		foreach ( var player in players )
		{
			var eye = player.EyeTransform;
			var toTarget = targetPoint - eye.Position;
			if ( toTarget.LengthSquared < 1f ) return true;

			// Outside player's 110-degree forward cone counts as occluded.
			if ( eye.Forward.Dot( toTarget.Normal ) < 0.42f ) continue;

			if ( HasLineOfSight( scene, eye.Position, targetPoint ) )
				return true;
		}

		return false;
	}

	private static bool HasLineOfSight( Scene scene, Vector3 from, Vector3 to )
	{
		var trace = scene.Trace.Ray( from, to )
			.WithoutTags( "player", "npc", "zombie", "ragdoll", "trigger" )
			.Run();

		return !trace.Hit;
	}
}
