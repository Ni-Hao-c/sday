using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Sday;

/// <summary>
/// Single factory turning any ContentCatalog NpcEntry (builtin or prefab/mount path)
/// into a networked scene GameObject wrapped with a configured HordeAgent.
/// </summary>
public static class NpcFactory
{
	private const string ZombieAnimGraphPath = "animations/sandbox_player.ag";
	private const string ZombieModelPath = "models/player/sbzombie/zombie_male.vmdl";

	public static GameObject SpawnEnemy(
		Scene scene,
		NpcEntry entry,
		Transform transform,
		float guardTargetWeight = 0.68f,
		bool isCalibration = false )
	{
		if ( !scene.IsValid() || entry is null ) return null;

		var go = entry.PrefabPath switch
		{
			ContentCatalog.ZombieBaseToken or ContentCatalog.ZombieRunnerToken or ContentCatalog.ZombieTankToken
				=> BuildZombieObject( scene, entry, transform ),
			ContentCatalog.AirDroneToken
				=> BuildAirDroneObject( scene, entry, transform ),
			_ => ClonePrefabEnemy( entry, transform )
		};

		if ( !go.IsValid() ) return null;

		var agent = go.Components.GetOrCreate<HordeAgent>();
		agent.Configure( entry, guardTargetWeight );
		agent.IsCalibrationSubject = isCalibration;

		go.NetworkSpawn();
		return go;
	}

	private static GameObject BuildZombieObject( Scene scene, NpcEntry entry, Transform transform )
	{
		var overrides = entry.StatOverrides;
		var scale = overrides?.ModelScale ?? 1f;
		var tint = overrides?.Tint ?? Color.White;

		var go = scene.CreateObject();
		go.Name = $"Sday_{entry.Ident}";
		go.WorldTransform = transform;
		go.Tags.Add( "zombie" );
		go.Tags.Add( "npc" );

		var visual = scene.CreateObject();
		visual.SetParent( go, false );
		visual.Name = "Body";
		visual.LocalPosition = Vector3.Zero;
		visual.LocalScale = new Vector3( scale );

		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( ZombieModelPath );
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = ResourceLibrary.Get<Sandbox.Animation.Graph>( ZombieAnimGraphPath );
		renderer.Tint = tint;

		var collider = go.AddComponent<BoxCollider>();
		collider.Center = new Vector3( 0f, 0f, 34f * scale );
		collider.Scale = new Vector3( 24f, 24f, 68f ) * scale;

		var zombie = go.AddComponent<ZombieDefense.ZombieNpc>();
		zombie.InitializeFromCatalog( entry );
		return go;
	}

	private static GameObject BuildAirDroneObject( Scene scene, NpcEntry entry, Transform transform )
	{
		var overrides = entry.StatOverrides;

		var go = scene.CreateObject( false );
		go.Name = $"Sday_{entry.Ident}";
		go.WorldTransform = transform;
		go.Tags.Add( "npc" );
		go.Tags.Add( "sday_air" );

		var body = go.AddComponent<Rigidbody>();
		body.Gravity = false;
		body.LinearDamping = 2f;
		body.AngularDamping = 4f;

		var collider = go.AddComponent<SphereCollider>();
		collider.Radius = 18f;

		var shell = scene.CreateObject();
		shell.SetParent( go, false );
		shell.Name = "DroneShell";
		shell.LocalScale = new Vector3( 0.62f );
		var shellRenderer = shell.AddComponent<ModelRenderer>();
		shellRenderer.Model = Model.Load( "models/dev/sphere.vmdl" );
		shellRenderer.Tint = new Color( 0.96f, 0.42f, 0.16f );

		var wing = scene.CreateObject();
		wing.SetParent( go, false );
		wing.Name = "DroneRotor";
		wing.LocalPosition = new Vector3( 0f, 0f, 12f );
		wing.LocalScale = new Vector3( 1.05f, 0.16f, 0.08f );
		var wingRenderer = wing.AddComponent<ModelRenderer>();
		wingRenderer.Model = Model.Load( "models/dev/box.vmdl" );
		wingRenderer.Tint = new Color( 0.18f, 0.2f, 0.24f );

		// Add BaseNpc (FlyingDroneNpc) before FlyingLayer so FlyingLayer.OnEnabled finds Npc immediately.
		var drone = go.AddComponent<FlyingDroneNpc>();
		drone.DisplayName = entry.DisplayName;
		drone.MaxHealth = overrides?.MaxHealth ?? 65f;
		drone.Health = drone.MaxHealth;
		drone.FlySpeed = overrides?.MoveSpeed ?? 230f;
		drone.AttackDamage = overrides?.AttackDamage ?? 12f;
		drone.AttackInterval = overrides?.AttackInterval ?? 1.0f;
		drone.AttackRange = overrides?.AttackRange ?? 105f;

		var flyer = go.AddComponent<FlyingLayer>();
		flyer.HoverHeight = 68f;
		flyer.Acceleration = 480f;
		flyer.RunSpeed = overrides?.MoveSpeed ?? 230f;
		flyer.WalkSpeed = overrides?.MoveSpeed ?? 230f;

		go.Enabled = true;
		return go;
	}

	private static GameObject ClonePrefabEnemy( NpcEntry entry, Transform transform )
	{
		var go = GameObject.Clone( entry.PrefabPath, new CloneConfig
		{
			Name = $"Sday_{entry.Ident}",
			StartEnabled = false,
			Transform = transform
		} );

		if ( !go.IsValid() )
		{
			Log.Warning( $"[Sday.NpcFactory] Failed to clone enemy prefab '{entry.PrefabPath}' for '{entry.Ident}'." );
			return null;
		}

		var baseNpc = go.GetComponent<BaseNpc>( true );
		if ( baseNpc.IsValid() )
		{
			baseNpc.DisplayName = entry.DisplayName;
			baseNpc.Faction = HordeAgent.HordeFaction;

			if ( entry.StatOverrides?.MaxHealth is { } hp )
			{
				baseNpc.MaxHealth = hp;
				baseNpc.Health = hp;
			}
		}

		go.Tags.Add( "npc" );
		return go;
	}
}
