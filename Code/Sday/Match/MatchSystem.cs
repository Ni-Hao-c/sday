using System;
using System.Linq;
using Sandbox.Npcs;
using Sandbox.Npcs.Scientist;

namespace Sday;

/// <summary>
/// Host-authoritative match coordinator and sole judge of victory and defeat.
/// Enforces dual defeat lines (GuardNpc death OR all active players simultaneously dead),
/// handles player delayed respawn, lobby setup, and full match restarts.
/// </summary>
[Title( "Sday Match System" ), Category( "Sday" ), Icon( "sports_esports" )]
public sealed class MatchSystem : Component, Component.INetworkListener
{
	public static MatchSystem Current =>
		Game.ActiveScene?.GetAllComponents<MatchSystem>().FirstOrDefault( x => x.IsValid() );

	[Property] public float NormalRespawnDelay { get; set; } = 12f;
	[Property] public float FinaleRespawnDelay { get; set; } = 15f;
	[Property] public float GuardMaxHealth { get; set; } = GuardNpc.DefaultMaxHealth;

	[Sync( SyncFlags.FromHost )] public MatchState State { get; private set; } = MatchState.Waiting;
	[Sync( SyncFlags.FromHost )] public MatchEndReason EndReason { get; private set; } = MatchEndReason.None;
	[Sync( SyncFlags.FromHost )] public float MatchElapsedSeconds { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AlivePlayerCount { get; private set; }
	[Sync( SyncFlags.FromHost )] public int TotalPlayerCount { get; private set; }

	public MapEntry ActiveMap { get; private set; }
	public GuardNpc ActiveGuard { get; private set; }

	protected override void OnStart()
	{
		ActiveMap = ContentCatalog.GetActiveMap( Scene );

		if ( !Networking.IsActive )
		{
			Networking.CreateLobby( new Sandbox.Network.LobbyConfig
			{
				Name = "sday Co-op Defense",
				MaxPlayers = 4,
				Privacy = Sandbox.Network.LobbyPrivacy.Public
			} );
		}

		if ( Networking.IsHost )
		{
			BeginMatch();
		}
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		RefreshPlayerCounts();

		if ( State != MatchState.Running ) return;

		MatchElapsedSeconds += Time.Delta;

		// Safety check: if all active players are dead, enforce TeamWiped defeat immediately.
		if ( TotalPlayerCount > 0 && AlivePlayerCount == 0 )
		{
			EndMatch( MatchState.Defeat, MatchEndReason.TeamWiped );
		}
	}

	void Component.INetworkListener.OnActive( Connection channel )
	{
		SpawnPlayerFor( channel );
	}

	void Component.INetworkListener.OnDisconnected( Connection channel )
	{
		var player = Scene.GetAllComponents<Player>()
			.FirstOrDefault( x => x.IsValid() && x.Network.Owner == channel );

		player?.GameObject.Destroy();

		if ( Networking.IsHost && State == MatchState.Running )
		{
			RefreshPlayerCounts();
			if ( TotalPlayerCount > 0 && AlivePlayerCount == 0 )
				EndMatch( MatchState.Defeat, MatchEndReason.TeamWiped );
		}
	}

	public void BeginMatch()
	{
		if ( !Networking.IsHost ) return;

		ActiveMap = ContentCatalog.GetActiveMap( Scene );
		MatchElapsedSeconds = 0f;
		EndReason = MatchEndReason.None;
		State = MatchState.Running;

		ClearRuntimeEntities();
		SpawnFreshGuard();

		foreach ( var sp in Scene.GetAllComponents<SdayPlayer>().Where( x => x.IsValid() ) )
			sp.ResetForNewMatch();

		EconomySystem.Current?.ResetForNewMatch();
		DirectorSystem.Current?.ResetAndStart();
		RefreshPlayerCounts();
	}

	public float GetRespawnDelay()
	{
		return DirectorSystem.Current is { State: DirectorState.Finale }
			? FinaleRespawnDelay
			: NormalRespawnDelay;
	}

	public bool CanPlayerRespawn( Player player )
	{
		if ( State != MatchState.Running ) return false;

		// At least one teammate must still be alive; otherwise TeamWiped ends the match.
		RefreshPlayerCounts();
		return AlivePlayerCount > 0;
	}

	public Transform GetRespawnTransform()
	{
		var guard = GuardNpc.Current;
		if ( guard.IsValid() && guard.IsAlive )
		{
			var candidate = guard.WorldPosition + new Vector3( Random.Shared.Float( -140f, 140f ), Random.Shared.Float( -140f, 140f ), 8f );
			if ( Scene.NavMesh.IsEnabled && Scene.NavMesh.GetClosestPoint( candidate ) is { } navPos )
				return new Transform( navPos + Vector3.Up * 6f, Rotation.LookAt( (guard.WorldPosition - navPos).WithZ( 0f ).Normal, Vector3.Up ) );
		}

		var spawn = Scene.GetAllComponents<SpawnPoint>().FirstOrDefault( x => x.IsValid() );
		if ( spawn.IsValid() )
			return spawn.Transform.World.WithScale( 1f );

		var fallbackPos = ActiveMap?.PlayerSpawnAnchor ?? new Vector3( 0f, -220f, 8f );
		return new Transform( fallbackPos, Rotation.FromYaw( 90f ) );
	}

	public void NotifyPlayerDied( Player player )
	{
		if ( !Networking.IsHost || State != MatchState.Running ) return;

		RefreshPlayerCounts();
		if ( TotalPlayerCount > 0 && AlivePlayerCount == 0 )
		{
			EndMatch( MatchState.Defeat, MatchEndReason.TeamWiped );
		}
	}

	public void NotifyGuardDied()
	{
		if ( !Networking.IsHost || State != MatchState.Running ) return;
		EndMatch( MatchState.Defeat, MatchEndReason.GuardDied );
	}

	public void NotifyFinaleSurvived()
	{
		if ( !Networking.IsHost || State != MatchState.Running ) return;

		var guard = GuardNpc.Current;
		if ( !guard.IsValid() || !guard.IsAlive ) return;

		RefreshPlayerCounts();
		if ( TotalPlayerCount > 0 && AlivePlayerCount == 0 ) return;

		EndMatch( MatchState.Victory, MatchEndReason.FinaleSurvived );
	}

	[Rpc.Host]
	public void RequestRestartMatch()
	{
		if ( State is not (MatchState.Victory or MatchState.Defeat) ) return;
		BeginMatch();
	}

	private void EndMatch( MatchState finalState, MatchEndReason reason )
	{
		State = finalState;
		EndReason = reason;
		DirectorSystem.Current?.StopDirector();
	}

	private void RefreshPlayerCounts()
	{
		var total = 0;
		var alive = 0;

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( !player.IsValid() || player.GameObject.IsDestroyed ) continue;
			total++;
			if ( player.IsAlive ) alive++;
		}

		TotalPlayerCount = total;
		AlivePlayerCount = alive;
	}

	private void SpawnPlayerFor( Connection channel )
	{
		var existing = Scene.GetAllComponents<Player>()
			.FirstOrDefault( x => x.IsValid() && x.Network.Owner == channel );
		if ( existing.IsValid() ) return;

		var startTransform = GetRespawnTransform();
		var playerGo = GameObject.Clone( ContentCatalog.PlayerPrefabPath, new CloneConfig
		{
			Name = $"Player - {channel.DisplayName}",
			StartEnabled = false,
			Transform = startTransform
		} );

		if ( !playerGo.IsValid() )
		{
			Log.Warning( $"[Sday.Match] Failed to clone {ContentCatalog.PlayerPrefabPath}" );
			return;
		}

		playerGo.Components.GetOrCreate<PlayerInventory>();
		playerGo.Components.GetOrCreate<SdayPlayer>();

		var playerData = PlayerData.For( channel );
		if ( !playerData.IsValid() )
		{
			var pdObj = Scene.CreateObject();
			pdObj.Name = $"PlayerInfo - {channel.DisplayName}";
			playerData = pdObj.AddComponent<PlayerData>();
			pdObj.NetworkSpawn( channel );
		}

		var playerComp = playerGo.Components.Get<Player>( true );
		if ( playerComp.IsValid() )
			playerComp.PlayerData = playerData;

		playerGo.NetworkSpawn( channel );
		RefreshPlayerCounts();
	}

	private void SpawnFreshGuard()
	{
		ActiveGuard = null;
		foreach ( var oldGuard in Scene.GetAllComponents<GuardNpc>().Where( x => x.IsValid() ).ToList() )
		{
			oldGuard.Enabled = false;
			oldGuard.GameObject.Enabled = false;
			oldGuard.GameObject.Destroy();
		}

		var anchor = ActiveMap?.GuardAnchor ?? new Vector3( 0f, 0f, 8f );
		if ( Scene.NavMesh.IsEnabled && Scene.NavMesh.GetClosestPoint( anchor ) is { } navAnchor )
			anchor = navAnchor;

		var guardGo = GameObject.Clone( ContentCatalog.GuardVisualPrefabPath, new CloneConfig
		{
			Name = "GuardNpc",
			StartEnabled = false,
			Transform = new Transform( anchor, Rotation.FromYaw( -90f ) )
		} );

		if ( !guardGo.IsValid() )
		{
			Log.Error( $"[Sday.Match] Failed to clone guard prefab {ContentCatalog.GuardVisualPrefabPath}" );
			return;
		}

		// Swap ScientistNpc out for GuardNpc while keeping the visual rig, clothes, collider, and NavMeshAgent.
		SkinnedModelRenderer bodyRenderer = null;
		foreach ( var scientist in guardGo.GetComponents<ScientistNpc>( true ).ToList() )
		{
			bodyRenderer ??= scientist.Renderer;
			scientist.Destroy();
		}

		bodyRenderer ??= guardGo.GetComponentInChildren<SkinnedModelRenderer>( true );

		var guard = guardGo.Components.Create<GuardNpc>();
		guard.Renderer = bodyRenderer;
		guard.DisplayName = "守卫";
		guard.MaxHealth = GuardMaxHealth;
		guard.Health = GuardMaxHealth;
		guard.Faction = GuardNpc.GuardFaction;

		guardGo.Tags.Add( "npc" );
		guardGo.Tags.Add( "sday_guard" );
		guardGo.Enabled = true;
		guardGo.NetworkSpawn();

		ActiveGuard = guard;
	}

	private void ClearRuntimeEntities()
	{
		foreach ( var horde in Scene.GetAllComponents<HordeAgent>().Where( x => x.IsValid() ).ToList() )
		{
			horde.Enabled = false;
			horde.GameObject.Enabled = false;
			horde.GameObject.Destroy();
		}

		foreach ( var legacyZombie in Scene.GetAllComponents<ZombieDefense.ZombieNpc>().Where( x => x.IsValid() ).ToList() )
		{
			legacyZombie.Enabled = false;
			legacyZombie.GameObject.Enabled = false;
			legacyZombie.GameObject.Destroy();
		}
	}
}
