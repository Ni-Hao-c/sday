using System;

namespace ZombieDefense;

/// <summary>
/// Host-authoritative Tower Defense match coordinator.
/// Manages lobby startup, Citizen player spawning, wave state transitions, Zombie spawning, and match reset.
/// </summary>
[Title( "Defense Game Manager" ), Category( "Zombie Defense" ), Icon( "sports_esports" )]
public sealed class DefenseGameManager : Component, Component.INetworkListener
{
	public static DefenseGameManager Current =>
		Game.ActiveScene?.GetAllComponents<DefenseGameManager>().FirstOrDefault( x => x.IsValid() );

	[Property] public int TotalWaves { get; set; } = 5;
	[Property] public float PrepDuration { get; set; } = DefenseCatalog.PrepDurationSeconds;

	[Sync( SyncFlags.FromHost )] public DefensePhase Phase { get; private set; } = DefensePhase.Waiting;
	[Sync( SyncFlags.FromHost )] public int CurrentWave { get; private set; }
	[Sync( SyncFlags.FromHost )] public int ZombiesRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float PhaseTimeRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public int TotalKills { get; private set; }

	private WaveDefinition _activeWave;
	private int _zombiesToSpawn;
	private TimeSince _sinceZombieSpawn;

	protected override void OnStart()
	{
		if ( !Networking.IsActive )
		{
			Networking.CreateLobby( new Sandbox.Network.LobbyConfig
			{
				Name = "Zombie Defense",
				MaxPlayers = 8,
				Privacy = Sandbox.Network.LobbyPrivacy.Public
			} );
		}

		if ( Networking.IsHost )
		{
			BeginPrepPhase( 1 );
		}
	}

	void Component.INetworkListener.OnActive( Connection channel )
	{
		SpawnPlayerFor( channel );
	}

	void Component.INetworkListener.OnDisconnected( Connection channel )
	{
		var player = Scene.GetAllComponents<DefensePlayer>()
			.FirstOrDefault( x => x.IsValid() && x.Network.Owner == channel );

		player?.GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;

		switch ( Phase )
		{
			case DefensePhase.Prep:
				TickPrep();
				break;
			case DefensePhase.Combat:
				TickCombat();
				break;
		}
	}

	private void TickPrep()
	{
		PhaseTimeRemaining = MathF.Max( 0f, PhaseTimeRemaining - Time.Delta );
		if ( PhaseTimeRemaining <= 0f )
		{
			BeginCombatPhase();
		}
	}

	private void TickCombat()
	{
		if ( _zombiesToSpawn > 0 && _sinceZombieSpawn >= _activeWave.SpawnInterval )
		{
			_sinceZombieSpawn = 0f;
			SpawnNextZombie();
		}

		var alive = Scene.GetAllComponents<ZombieNpc>().Count( x => x.IsValid() && !x.IsDead );
		ZombiesRemaining = alive + _zombiesToSpawn;

		if ( ZombiesRemaining > 0 ) return;

		AwardWaveClearBonus( _activeWave.ClearBonus );

		if ( CurrentWave >= TotalWaves )
		{
			Phase = DefensePhase.Victory;
			PhaseTimeRemaining = 0f;
		}
		else
		{
			BeginPrepPhase( CurrentWave + 1 );
		}
	}

	private void BeginPrepPhase( int waveNumber )
	{
		CurrentWave = waveNumber;
		_activeWave = DefenseCatalog.GetWave( waveNumber );
		_zombiesToSpawn = 0;
		ZombiesRemaining = _activeWave.TotalZombies;
		Phase = DefensePhase.Prep;
		PhaseTimeRemaining = PrepDuration;
	}

	private void BeginCombatPhase()
	{
		_activeWave = DefenseCatalog.GetWave( CurrentWave );
		_zombiesToSpawn = _activeWave.TotalZombies;
		ZombiesRemaining = _zombiesToSpawn;
		_sinceZombieSpawn = _activeWave.SpawnInterval;
		Phase = DefensePhase.Combat;
		PhaseTimeRemaining = 0f;
	}

	private void SpawnNextZombie()
	{
		var spawnPoints = Scene.GetAllComponents<ZombieSpawnPoint>().Where( x => x.IsValid() ).ToList();
		var spawnPos = spawnPoints.Count > 0
			? spawnPoints[Random.Shared.Next( spawnPoints.Count )].WorldPosition
			: new Vector3( 0f, 650f, 16f );

		var kind = RollZombieKind( _activeWave );
		var archetype = DefenseCatalog.GetArchetype( kind );

		var go = Scene.CreateObject();
		go.Name = $"Zombie_{kind}";
		go.WorldPosition = spawnPos + new Vector3( Random.Shared.Float( -32f, 32f ), Random.Shared.Float( -32f, 32f ), 0f );
		go.Tags.Add( "zombie" );

		var visual = Scene.CreateObject();
		visual.SetParent( go, false );
		visual.Name = "Body";
		visual.LocalPosition = Vector3.Zero;
		visual.LocalScale = new Vector3( archetype.ModelScale );

		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( DefenseCatalog.ZombieModelPath );
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = ResourceLibrary.Get<Sandbox.Animation.Graph>( "animations/sandbox_player.ag" );
		renderer.Tint = archetype.Tint;

		var collider = go.AddComponent<BoxCollider>();
		collider.Center = new Vector3( 0f, 0f, 34f * archetype.ModelScale );
		collider.Scale = new Vector3( 24f, 24f, 68f ) * archetype.ModelScale;

		var npc = go.AddComponent<ZombieNpc>();
		npc.Initialize( archetype, _activeWave.HealthMultiplier );

		go.NetworkSpawn();
		_zombiesToSpawn--;
	}

	private static ZombieKind RollZombieKind( WaveDefinition wave )
	{
		var roll = Random.Shared.Float( 0f, 1f );
		if ( roll < wave.BruteChance ) return ZombieKind.Brute;
		if ( roll < wave.BruteChance + wave.RunnerChance ) return ZombieKind.Runner;
		return ZombieKind.Walker;
	}

	private void SpawnPlayerFor( Connection channel )
	{
		var existing = Scene.GetAllComponents<Player>()
			.FirstOrDefault( x => x.IsValid() && x.Network.Owner == channel );
		if ( existing.IsValid() ) return;

		var spawn = Scene.GetAllComponents<SpawnPoint>().FirstOrDefault( x => x.IsValid() );
		var startTransform = spawn.IsValid()
			? spawn.Transform.World.WithScale( 1f )
			: new Transform( new Vector3( 0f, -220f, 8f ), Rotation.FromYaw( 90f ) );

		var playerGo = GameObject.Clone( "/prefabs/engine/player.prefab", new CloneConfig
		{
			Name = $"Player - {channel.DisplayName}",
			StartEnabled = false,
			Transform = startTransform
		} );

		if ( !playerGo.IsValid() )
		{
			Log.Warning( "Failed to clone /prefabs/engine/player.prefab" );
			return;
		}

		playerGo.Components.GetOrCreate<PlayerInventory>();
		playerGo.Components.GetOrCreate<DefensePlayer>();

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
	}

	public void SpawnTurret( Vector3 position, Rotation rotation, Guid ownerPlayerId )
	{
		if ( !Networking.IsHost ) return;

		var go = Scene.CreateObject();
		go.Name = "DefenseTurret";
		go.WorldPosition = position;
		go.WorldRotation = rotation;

		var baseObj = Scene.CreateObject();
		baseObj.SetParent( go, false );
		baseObj.LocalPosition = new Vector3( 0f, 0f, 16f );
		baseObj.LocalScale = new Vector3( 0.55f, 0.55f, 0.65f );
		var baseRenderer = baseObj.AddComponent<ModelRenderer>();
		baseRenderer.Model = Model.Load( "models/dev/box.vmdl" );
		baseRenderer.Tint = new Color( 0.28f, 0.32f, 0.38f );

		var headObj = Scene.CreateObject();
		headObj.SetParent( go, false );
		headObj.Name = "Head";
		headObj.LocalPosition = new Vector3( 0f, 0f, 42f );

		var headBox = Scene.CreateObject();
		headBox.SetParent( headObj, false );
		headBox.LocalScale = new Vector3( 0.75f, 0.32f, 0.32f );
		headBox.LocalPosition = new Vector3( 10f, 0f, 0f );
		var headRenderer = headBox.AddComponent<ModelRenderer>();
		headRenderer.Model = Model.Load( "models/dev/box.vmdl" );
		headRenderer.Tint = new Color( 0.92f, 0.72f, 0.18f );

		var turret = go.AddComponent<DefenseTurret>();
		turret.TurretHead = headObj;
		turret.OwnerPlayerId = ownerPlayerId;

		go.NetworkSpawn();
	}

	public void RegisterZombieKill( ZombieNpc zombie, in DamageInfo damage )
	{
		if ( !Networking.IsHost ) return;

		TotalKills++;

		var killer = damage.Attacker?.GetComponentInParent<DefensePlayer>()
			?? DamageBlame.Find( damage )?.GetComponent<DefensePlayer>();

		if ( killer.IsValid() )
		{
			killer.RecordKill( zombie.KillReward );
		}
		else
		{
			foreach ( var player in Scene.GetAllComponents<DefensePlayer>().Where( x => x.IsValid() ) )
			{
				player.AddCredits( zombie.KillReward );
			}
		}

		NotifyZombieKillFeed( zombie, killer, damage );
	}

	private void NotifyZombieKillFeed( ZombieNpc zombie, DefensePlayer killer, in DamageInfo damage )
	{
		var feed = Scene.Get<Sandbox.Feed>();
		if ( !feed.IsValid() ) return;

		var weaponIcon = (damage.Weapon?.GetComponentInParent<IKillIcon>()
			?? killer?.Inventory?.ActiveWeapon as IKillIcon)?.DisplayIcon;

		if ( !weaponIcon.IsValid() ) return;

		var victimName = DefenseCatalog.GetArchetype( zombie.Kind ).Name;
		var attackerName = killer?.Network.Owner?.DisplayName ?? "";
		var attackerSteamId = (long)(killer?.Network.Owner?.SteamId ?? default);
		feed.NotifyKill( victimName, 0, attackerName, attackerSteamId, "", "", "", weaponIcon );
	}

	public void OnCoreDestroyed()
	{
		if ( !Networking.IsHost ) return;
		if ( Phase is DefensePhase.Defeat or DefensePhase.Victory ) return;

		Phase = DefensePhase.Defeat;
		PhaseTimeRemaining = 0f;
	}

	private void AwardWaveClearBonus( int bonus )
	{
		foreach ( var player in Scene.GetAllComponents<DefensePlayer>().Where( x => x.IsValid() ) )
		{
			player.AddCredits( bonus );
		}
	}

	[Rpc.Host]
	public void RequestStartEarly()
	{
		if ( Phase != DefensePhase.Prep ) return;
		BeginCombatPhase();
	}

	[Rpc.Host]
	public void RequestRestart()
	{
		foreach ( var zombie in Scene.GetAllComponents<ZombieNpc>().ToArray() )
			zombie.GameObject.Destroy();

		foreach ( var turret in Scene.GetAllComponents<DefenseTurret>().ToArray() )
			turret.GameObject.Destroy();

		DefenseCore.Current?.ResetHealth();

		foreach ( var player in Scene.GetAllComponents<DefensePlayer>().ToArray() )
			player.ResetForNewMatch();

		TotalKills = 0;
		BeginPrepPhase( 1 );
	}
}
