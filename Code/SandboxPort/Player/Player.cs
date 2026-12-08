using System;
using Sandbox.Movement;

/// <summary>
/// Ported Sandbox Player component for standalone Tower Defense.
/// Preserves the exact API expected by player.prefab, BaseSandboxWeapon, ViewModel, Inventory, and Vitals.
/// </summary>
public sealed partial class Player : Component, Component.IDamageable, PlayerController.IEvents, ICameraModifier, IKillSource, IHudEvents, IDamageBlame
{
	private static WeakReference<Player> _localPlayerRef;

	public static Player LocalPlayer
	{
		get
		{
			if ( _localPlayerRef is not null && _localPlayerRef.TryGetTarget( out var cached ) && cached.IsValid() && cached.Scene == Game.ActiveScene )
				return cached;

			return Game.ActiveScene?.GetAllComponents<Player>().FirstOrDefault( x => x.IsValid() && x.IsLocalPlayer );
		}
		private set => _localPlayerRef = value is not null ? new WeakReference<Player>( value ) : null;
	}

	public static Player Local => LocalPlayer;
	public static Player FindLocalPlayer() => LocalPlayer;

	Player IDamageBlame.Player => this;

	[RequireComponent]
	public PlayerController Controller { get; set; }

	[Property]
	public GameObject Body { get; internal set; }

	[Property, Range( 0, 100 ), Sync( SyncFlags.FromHost )]
	public float Health { get; set; } = 100f;

	[Property, Range( 0, 100 ), Sync( SyncFlags.FromHost )]
	public float MaxHealth { get; set; } = 100f;

	[Property, Range( 0, 100 ), Sync( SyncFlags.FromHost )]
	public float Armour { get; set; } = 0f;

	[Property, Range( 0, 100 ), Sync( SyncFlags.FromHost )]
	public float MaxArmour { get; set; } = 100f;

	[Sync( SyncFlags.FromHost )]
	public PlayerData PlayerData { get; internal set; }

	[Sync( SyncFlags.FromHost )]
	public bool IsDead { get; private set; }

	[Sync( SyncFlags.FromHost )]
	public float RespawnRemaining { get; private set; }

	[Sync( SyncFlags.FromHost )]
	public string DeathReason { get; private set; } = "";

	[Property] public float SeatedCameraDistance { get; set; } = 128f;
	[Property] public float SeatedCameraHeight { get; set; } = 40f;
	[Property] public float SeatedCameraPositionSpeed { get; set; } = 3f;
	[Property] public float SeatedCameraVelocityScale { get; set; } = 0.15f;

	private const string FlatlineSoundPath = "sounds/flatline.sound";
	private const string DamageTakenSoundPath = "sounds/damage_taken_shot.sound";
	private const string BloodSprayPrefabPath = "entities/particles/fx_blood_spray.prefab";
	private const float CorpseLifetimeSeconds = 15f;

	public float DamageFlash { get; private set; }
	public float DeathElapsed => IsDead ? _sinceDied : 0f;

	private BaseCombatWeapon _weaponBeforeDeath;
	private SkinnedModelRenderer _deathCorpse;
	private Angles _deathCameraAngles;
	private float _deathCameraDistance = 28f;
	private float _deathCameraRoll;
	private float _hitPunchRoll;
	private TimeSince _sinceDied = 10f;

	public bool IsLocalPlayer => !IsProxy;
	public bool IsAlive => !IsDead && Health > 0f;

	public Transform EyeTransform => Controller.IsValid() ? Controller.EyeTransform : WorldTransform;

	string IKillSource.DisplayName => Network.Owner?.DisplayName ?? "Player";
	long IKillSource.SteamId => (long)(Network.Owner?.SteamId ?? default);
	void IKillSource.OnKill( GameObject victim ) { }

	public HudElement HiddenHud
	{
		get
		{
			if ( IsDead )
				return HudElement.Crosshair | HudElement.Inventory | HudElement.Ammo;

			var weapon = GetComponent<PlayerInventory>()?.ActiveWeapon;
			if ( weapon is BaseSandboxWeapon sandboxWeapon && sandboxWeapon.IsValid() && sandboxWeapon.WantsHideHud )
				return sandboxWeapon.HiddenHudElements;

			return HudElement.None;
		}
	}

	void IHudEvents.OnHudVisibility( ref HudElement hidden )
	{
		if ( IsLocalPlayer )
			hidden |= HiddenHud;
	}

	protected override void OnStart()
	{
		if ( IsLocalPlayer )
			LocalPlayer = this;
	}

	protected override void OnDisabled()
	{
		if ( _localPlayerRef is not null && _localPlayerRef.TryGetTarget( out var cached ) && cached == this )
			_localPlayerRef = null;
	}

	protected override void OnDestroy()
	{
		if ( _localPlayerRef is not null && _localPlayerRef.TryGetTarget( out var cached ) && cached == this )
			_localPlayerRef = null;
	}

	protected override void OnUpdate()
	{
		if ( DamageFlash > 0f )
			DamageFlash = MathF.Max( 0f, DamageFlash - Time.Delta * 2.2f );

		if ( MathF.Abs( _hitPunchRoll ) > 0.01f )
			_hitPunchRoll = _hitPunchRoll.LerpTo( 0f, Time.Delta * 12f );

		if ( Controller.IsValid() && Controller.Renderer.IsValid() && !IsDead )
		{
			var parameters = Controller.Renderer.Animation.Parameters;
			if ( GetComponent<PlayerInventory>()?.ActiveWeapon.IsValid() != true )
			{
				parameters.TrySet( "holdtype", "none" );
				parameters.TrySet( "holdtype_handedness", 0 );
			}
		}

		if ( IsLocalPlayer && !IsDead )
		{
			var shopOpen = Sday.SdayPlayer.Local?.IsShopVisible == true;
			if ( !shopOpen )
			{
				var inventory = GetComponent<PlayerInventory>();
				var weaponSelection = Scene.Get<Sandbox.Inventory>();
				weaponSelection?.HandleInput();

				if ( inventory.IsValid() && inventory.ManualPumping )
					inventory.Pump();

				weaponSelection?.HandleScrollInput();
			}
		}

		if ( Networking.IsHost && IsDead )
		{
			RespawnRemaining = MathF.Max( 0f, RespawnRemaining - Time.Delta );
			var sdayMatch = Sday.MatchSystem.Current;
			var canRespawn = sdayMatch.IsValid()
				? sdayMatch.CanPlayerRespawn( this )
				: ZombieDefense.DefenseGameManager.Current is { Phase: ZombieDefense.DefensePhase.Prep or ZombieDefense.DefensePhase.Combat };

			if ( RespawnRemaining <= 0f && canRespawn )
			{
				RespawnAlive();
				GetComponent<Sday.SdayPlayer>()?.TopUpMinimumRespawnAmmo();
			}
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsDead ) return;

		var sdayMatch = Sday.MatchSystem.Current;
		if ( sdayMatch.IsValid() )
		{
			if ( sdayMatch.State != Sday.MatchState.Running ) return;
		}
		else if ( ZombieDefense.DefenseGameManager.Current is not { Phase: ZombieDefense.DefensePhase.Combat } )
		{
			return;
		}

		var accepted = damage.Damage;
		if ( Armour > 0f )
		{
			var absorbed = MathF.Min( Armour, accepted * 0.5f );
			Armour -= absorbed;
			accepted -= absorbed;
		}

		Health = MathF.Max( 0f, Health - accepted );
		Sday.DirectorSystem.Current?.ReportPlayerDamaged( accepted, MaxHealth );

		var hitOrigin = damage.Origin != Vector3.Zero
			? damage.Origin
			: (damage.Attacker.IsValid() ? damage.Attacker.WorldPosition : WorldPosition);

		if ( Health <= 0f )
		{
			Die( damage );
			return;
		}

		NotifyHitFeedback( accepted, hitOrigin, damage.Attacker );
	}

	private void Die( in DamageInfo damage )
	{
		IsDead = true;
		Health = 0f;
		RespawnRemaining = Sday.MatchSystem.Current?.GetRespawnDelay() ?? ZombieDefense.DefenseCatalog.PlayerRespawnSeconds;
		DeathReason = FormatDeathReason( damage );

		if ( PlayerData.IsValid() )
			PlayerData.Deaths++;

		var inventory = GetComponent<PlayerInventory>();
		if ( inventory.IsValid() )
		{
			_weaponBeforeDeath = inventory.ActiveWeapon;
			inventory.ForceHolster();
		}

		var motion = RagdollPush.FromDamage( damage, GameObject, 650f, 1400f );
		var hitPos = damage.Position != Vector3.Zero ? damage.Position : WorldPosition + Vector3.Up * 44f;
		BroadcastDeath( (int)motion.Mode, motion.Vector, motion.Point, motion.Bone, motion.PropMass, hitPos );

		Sday.MatchSystem.Current?.NotifyPlayerDied( this );
	}

	private static string FormatDeathReason( in DamageInfo damage )
	{
		if ( damage.Attacker.IsValid() )
		{
			var horde = damage.Attacker.GetComponentInParent<Sday.HordeAgent>();
			if ( horde.IsValid() && !string.IsNullOrEmpty( horde.DisplayName ) )
				return $"被 {horde.DisplayName} 击倒";

			var zombie = damage.Attacker.GetComponentInParent<ZombieDefense.ZombieNpc>();
			if ( zombie.IsValid() )
				return $"被 {ZombieDefense.DefenseCatalog.GetArchetype( zombie.Kind ).Name} 击倒";
		}

		if ( damage.Tags.Contains( DamageTags.Explosion ) ) return "被爆炸波及";
		if ( damage.Tags.Contains( DamageTags.Fall ) ) return "坠落身亡";
		return "在防线中倒下";
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	private void NotifyHitFeedback( float damageTaken, Vector3 origin, GameObject instigator )
	{
		DamageFlash = Math.Clamp( DamageFlash + damageTaken / 45f, 0.25f, 1f );
		var dir = Random.Shared.Next( 2 ) == 0 ? 1f : -1f;
		_hitPunchRoll = dir * Math.Clamp( damageTaken * 0.16f, 1.8f, 6f );

		Sound.Play( DamageTakenSoundPath );

		global::Local.IPlayerEvents.PostToGameObject( GameObject, x => x.OnDamage( new PlayerDamageParams
		{
			DamageTaken = damageTaken,
			Instigator = instigator,
			Origin = origin,
			Position = WorldPosition
		} ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastDeath( int motionMode, Vector3 motionVector, Vector3 motionPoint, int motionBone, float propMass, Vector3 hitPos )
	{
		var bloodPrefab = GameObject.GetPrefab( BloodSprayPrefabPath );
		if ( bloodPrefab.IsValid() )
		{
			var fx = bloodPrefab.Clone( hitPos );
			foreach ( var emitter in fx.GetComponentsInChildren<ParticleEmitter>( true ) )
			{
				emitter.Loop = false;
				emitter.Duration = 0.25f;
			}

			var cleanup = fx.Components.GetOrCreate<TemporaryEffect>();
			cleanup.WaitForChildEffects = false;
			cleanup.DestroyAfterSeconds = 1.2f;
			fx.Enabled = true;
		}

		var corpseRenderer = SpawnDeathRagdoll( new RagdollPush.Motion( (RagdollPush.Kind)motionMode, motionVector, motionPoint, motionBone, propMass ) );

		SetLiveBodyActive( false );

		if ( IsLocalPlayer )
		{
			DamageFlash = 1f;
			_sinceDied = 0f;
			_deathCorpse = corpseRenderer;
			_deathCameraDistance = 28f;
			_deathCameraRoll = Random.Shared.Next( 2 ) == 0 ? 16f : -16f;
			_deathCameraAngles = Scene.Camera.IsValid()
				? Scene.Camera.WorldRotation.Angles().WithRoll( 0f )
				: WorldRotation.Angles();

			Sound.Play( FlatlineSoundPath );
		}
	}

	private SkinnedModelRenderer SpawnDeathRagdoll( RagdollPush.Motion motion )
	{
		var playerRenderer = Controller.IsValid() && Controller.Renderer.IsValid()
			? Controller.Renderer
			: Body?.GetComponent<SkinnedModelRenderer>();

		if ( !playerRenderer.IsValid() || !playerRenderer.Model.IsValid() )
			return null;

		var batch = Scene.BatchGroup();

		var go = new GameObject( true, $"{GameObject.Name}_Ragdoll" );
		go.Tags.Add( "ragdoll" );
		go.WorldTransform = playerRenderer.WorldTransform;

		var mainBody = go.Components.Create<SkinnedModelRenderer>();
		mainBody.CopyFrom( playerRenderer );
		mainBody.UseAnimGraph = false;
		// First-person local body uses ShadowOnly; force full visibility on the ragdoll corpse.
		mainBody.RenderType = ModelRenderer.ShadowRenderType.On;

		foreach ( var clothing in playerRenderer.GameObject.Children
			.Where( x => x.Tags.Has( "clothing" ) )
			.SelectMany( x => x.Components.GetAll<SkinnedModelRenderer>() ) )
		{
			if ( !clothing.IsValid() ) continue;

			var child = new GameObject( true, clothing.GameObject.Name );
			child.Parent = go;

			var item = child.Components.Create<SkinnedModelRenderer>();
			item.CopyFrom( clothing );
			item.BoneMergeTarget = mainBody;
			item.RenderType = ModelRenderer.ShadowRenderType.On;
		}

		var physics = go.Components.Create<ModelPhysics>();
		physics.Model = mainBody.Model;
		physics.Renderer = mainBody;

		var target = go.Components.Create<DeathCameraTarget>();
		target.Connection = Network.Owner;
		target.Created = DateTime.Now;

		var cleanup = go.Components.Create<TemporaryEffect>();
		cleanup.DestroyAfterSeconds = CorpseLifetimeSeconds;

		batch.Dispose();

		physics.CopyBonesFrom( playerRenderer, true );
		motion.ApplyTo( physics );
		return mainBody;
	}

	private void SetLiveBodyActive( bool active )
	{
		if ( Controller.IsValid() )
		{
			Controller.Enabled = active;
			if ( Controller.ColliderObject.IsValid() )
				Controller.ColliderObject.Enabled = active;
		}

		if ( Body.IsValid() )
			Body.Enabled = active;
	}

	public void RespawnAlive()
	{
		if ( !Networking.IsHost ) return;

		IsDead = false;
		Health = MaxHealth;
		RespawnRemaining = 0f;
		DeathReason = "";

		if ( Sday.MatchSystem.Current is { } sdayMatch )
		{
			var respawnTx = sdayMatch.GetRespawnTransform();
			WorldPosition = respawnTx.Position;
			WorldRotation = respawnTx.Rotation;
		}
		else
		{
			var spawn = Scene.GetAllComponents<SpawnPoint>().FirstOrDefault( x => x.IsValid() );
			if ( spawn.IsValid() )
			{
				WorldPosition = spawn.WorldPosition;
				WorldRotation = spawn.WorldRotation;
			}
		}

		BroadcastRespawn();

		var inventory = GetComponent<PlayerInventory>();
		if ( inventory.IsValid() && !inventory.ActiveWeapon.IsValid() )
		{
			var restore = _weaponBeforeDeath.IsValid() && _weaponBeforeDeath.Inventory == inventory
				? _weaponBeforeDeath
				: (BaseCombatWeapon)inventory.GetWeapon<M4a1Weapon>()
				  ?? inventory.Weapons.FirstOrDefault();

			if ( restore.IsValid() )
				inventory.SwitchWeapon( restore );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastRespawn()
	{
		SetLiveBodyActive( true );
		_deathCorpse = null;
		DamageFlash = 0f;
		_hitPunchRoll = 0f;
	}

	public void OnEyeAngles( ref Angles ang )
	{
		var weapon = GetComponent<PlayerInventory>()?.ActiveWeapon as BaseSandboxWeapon;
		weapon?.OnCameraMove( this, ref ang );
	}

	int ICameraModifier.CameraOrder => 50;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( IsProxy || Scene.Camera != camera ) return;

		// Keep near clip tight (1 unit, matching Sandbox's system.scene) so first-person ViewModels never clip.
		view.ZNear = MathF.Min( view.ZNear, 1f );
		camera.FovAxis = CameraComponent.Axis.Vertical;
		view.FieldOfView = Screen.CreateVerticalFieldOfView( Preferences.FieldOfView, 9.0f / 16.0f );

		if ( IsDead )
		{
			ApplyDeathCamera( camera, ref view );
			return;
		}

		if ( !Controller.IsValid() ) return;

		camera.RenderExcludeTags.Add( "viewer" );
		camera.RenderExcludeTags.Set( "firstperson", Controller.ThirdPerson );

		if ( MathF.Abs( _hitPunchRoll ) > 0.01f && !Controller.ThirdPerson )
			view.Rotation *= Rotation.FromRoll( _hitPunchRoll );
	}

	private void ApplyDeathCamera( CameraComponent camera, ref CameraView view )
	{
		camera.RenderExcludeTags.Add( "firstperson" );
		camera.RenderExcludeTags.Remove( "viewer" );

		_deathCameraAngles += Input.AnalogLook;
		_deathCameraAngles.pitch = _deathCameraAngles.pitch.Clamp( -75f, 75f );
		_deathCameraAngles.roll = 0f;

		_deathCameraDistance = _deathCameraDistance.LerpTo( 148f, Time.Delta * 4.5f );
		_deathCameraRoll = _deathCameraRoll.LerpTo( MathF.Sign( _deathCameraRoll ) * 5f, Time.Delta * 3f );

		var center = WorldPosition + Vector3.Up * 36f;
		if ( _deathCorpse.IsValid() )
		{
			center = _deathCorpse.TryGetBoneTransform( "pelvis", out var pelvis )
				? pelvis.Position + Vector3.Up * 22f
				: _deathCorpse.WorldPosition + Vector3.Up * 24f;
		}

		var desiredPos = center - _deathCameraAngles.Forward * _deathCameraDistance;
		var tr = Scene.Trace.FromTo( center, desiredPos )
			.Radius( 2f )
			.WithoutTags( "ragdoll", "effect", "player", "playercontroller" )
			.Run();

		view.Position = tr.EndPosition;
		view.Rotation = _deathCameraAngles.WithRoll( _deathCameraRoll ).ToRotation();
	}

	public void OnCameraSetup( CameraComponent camera )
	{
		var weapon = GetComponent<PlayerInventory>()?.ActiveWeapon as BaseSandboxWeapon;
		weapon?.OnCameraSetup( this, camera );
	}

	private float _viewModelStrideDistance;
	private readonly List<(double Time, Rotation Facing)> _viewModelLookHistory = new();

	internal (float Vertical, float Lateral) GetViewModelBob()
	{
		if ( !Controller.IsValid() || Controller.ThirdPerson ) return default;

		const float strideLength = 288f;
		var speed = MathF.Min( Controller.Velocity.WithZ( 0 ).Length, 320f );
		_viewModelStrideDistance = (_viewModelStrideDistance + speed * Time.Delta) % strideLength;

		var phase = MathF.Tau * (_viewModelStrideDistance / strideLength);
		var amplitude = speed * 0.005f;
		var vertical = amplitude * (0.3f + 0.7f * MathF.Sin( phase * 2f ));
		var lateral = amplitude * (0.3f + 0.7f * MathF.Sin( phase ));
		return (vertical, lateral);
	}

	internal void ResetViewModelSway() => _viewModelLookHistory.Clear();

	internal Vector3 GetViewModelSway( Rotation facing )
	{
		var now = Time.NowDouble;
		var sampleTime = now - 0.1;
		var history = _viewModelLookHistory;

		if ( history.Count > 0 && now < history[^1].Time )
			history.Clear();

		if ( history.Count > 0 && now == history[^1].Time )
			history[^1] = (now, facing);
		else
			history.Add( (now, facing) );

		var first = 0;
		while ( first + 1 < history.Count && history[first + 1].Time <= sampleTime )
			first++;

		if ( first > 0 )
			history.RemoveRange( 0, first );

		var older = history[0];
		var pastFacing = older.Facing;
		if ( history.Count > 1 && sampleTime > older.Time )
		{
			var newer = history[1];
			var fraction = (float)((sampleTime - older.Time) / (newer.Time - older.Time));
			pastFacing = Rotation.Slerp( older.Facing, newer.Facing, fraction );
		}

		var turn = facing.Angles() - pastFacing.Angles();
		var offset = Vector3.Forward - turn.ToRotation().Forward;
		return facing * (offset * 1.5f);
	}

	public static Player FindForConnection( Connection connection )
	{
		if ( connection is null ) return null;
		return Game.ActiveScene?.GetAllComponents<Player>().FirstOrDefault( x => x.IsValid() && x.Network.Owner == connection );
	}
}
