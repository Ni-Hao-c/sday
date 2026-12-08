using System;

namespace ZombieDefense;

/// <summary>
/// Host-authoritative zombie unit using Sandbox's zombie_male character model driven by sandbox_player.ag.
/// Navigates toward DefenseCore, switches to nearby players within aggro range, swings in melee,
/// sprays blood on hit, and spawns a physics-driven ragdoll upon death.
/// </summary>
[Title( "Zombie NPC" ), Category( "Zombie Defense" ), Icon( "directions_walk" )]
public sealed class ZombieNpc : Component, Component.IDamageable
{
	private const string AnimGraphPath = "animations/sandbox_player.ag";
	private const string BloodSprayPrefabPath = "entities/particles/fx_blood_spray.prefab";
	private const float PlayerAggroRange = 220f;
	private const float RepathInterval = 0.25f;
	private const float TurnSpeed = 9f;
	private const float HitStaggerDuration = 0.22f;
	private const float RagdollLifetimeSeconds = 10f;

	[Sync( SyncFlags.FromHost )] public ZombieKind Kind { get; private set; } = ZombieKind.Walker;
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 90f;
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; private set; } = 90f;
	[Sync( SyncFlags.FromHost )] public bool IsDead { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 MoveVelocity { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LookTargetPosition { get; private set; }
	[Sync( SyncFlags.FromHost )] public float VariationSeed { get; private set; }

	public int KillReward { get; private set; } = 20;

	private NavMeshAgent _agent;
	private SkinnedModelRenderer _bodyRenderer;
	private Color _baseTint = Color.White;
	private float _baseMoveSpeed = 135f;
	private float _attackDamage = 16f;
	private float _attackInterval = 1.1f;
	private float _attackRange = 76f;
	private TimeSince _sinceAttack = 10f;
	private TimeSince _sinceRepath = 10f;
	private TimeSince _sinceHit = 10f;
	private Vector3 _smoothedVelocity;
	private float _lastYaw = float.NaN;
	private bool _alternateSwingHand;

	public void Initialize( ZombieArchetype archetype, float healthMultiplier )
	{
		Kind = archetype.Kind;
		MaxHealth = MathF.Round( archetype.MaxHealth * healthMultiplier );
		Health = MaxHealth;
		KillReward = archetype.KillReward;
		_baseMoveSpeed = archetype.MoveSpeed;
		_attackDamage = archetype.AttackDamage;
		_attackInterval = archetype.AttackInterval;
		_attackRange = archetype.AttackRange;
		_baseTint = archetype.Tint;
		VariationSeed = Random.Shared.Float( 0f, 100f );

		_agent = GetComponent<NavMeshAgent>() ?? AddComponent<NavMeshAgent>();
		_agent.MaxSpeed = archetype.MoveSpeed;
		_agent.Acceleration = archetype.MoveSpeed * 3.5f;
		_agent.Height = 68f * archetype.ModelScale;
		_agent.Radius = 18f * archetype.ModelScale;
		_agent.UpdatePosition = true;
		_agent.UpdateRotation = false;

		ApplyVisuals( archetype );
	}

	public void InitializeFromCatalog( Sday.NpcEntry entry )
	{
		var kind = entry.PrefabPath switch
		{
			Sday.ContentCatalog.ZombieRunnerToken => ZombieKind.Runner,
			Sday.ContentCatalog.ZombieTankToken => ZombieKind.Brute,
			_ => ZombieKind.Walker
		};

		var fallback = DefenseCatalog.GetArchetype( kind );
		var ov = entry.StatOverrides;

		var archetype = new ZombieArchetype(
			kind,
			entry.DisplayName,
			ov?.MaxHealth ?? fallback.MaxHealth,
			ov?.MoveSpeed ?? fallback.MoveSpeed,
			ov?.AttackDamage ?? fallback.AttackDamage,
			ov?.AttackInterval ?? fallback.AttackInterval,
			ov?.AttackRange ?? fallback.AttackRange,
			Math.Max( 10, (int)MathF.Round( entry.ThreatEquivalent * Sday.ContentCatalog.BaseRewardPerThreat ) ),
			ov?.ModelScale ?? fallback.ModelScale,
			ov?.Tint ?? fallback.Tint
		);

		Initialize( archetype, 1f );
	}

	protected override void OnStart()
	{
		_agent ??= GetComponent<NavMeshAgent>();
		_bodyRenderer ??= GetComponentInChildren<SkinnedModelRenderer>();
		var archetype = DefenseCatalog.GetArchetype( Kind );
		_baseTint = archetype.Tint;
		_baseMoveSpeed = archetype.MoveSpeed;
		ApplyVisuals( archetype );
	}

	protected override void OnUpdate()
	{
		UpdateVisuals();

		if ( !Networking.IsHost || IsDead ) return;

		// Brief hit stagger slows the zombie for tactile gunplay feedback.
		if ( _agent.IsValid() )
		{
			var staggerScale = _sinceHit < HitStaggerDuration ? 0.45f : 1f;
			_agent.MaxSpeed = _baseMoveSpeed * staggerScale;
		}

		MoveVelocity = _agent.IsValid() ? _agent.Velocity : Vector3.Zero;

		var (targetObj, targetDamageable) = SelectTarget();
		if ( !targetObj.IsValid() ) return;

		LookTargetPosition = targetObj.WorldPosition + Vector3.Up * 48f;

		var toTarget = targetObj.WorldPosition - WorldPosition;
		var flatDist = toTarget.WithZ( 0f ).Length;

		if ( flatDist <= _attackRange )
		{
			_agent?.Stop();
			SmoothFaceDirection( toTarget );
			TryAttack( targetDamageable );
			return;
		}

		var faceDir = MoveVelocity.WithZ( 0f ).LengthSquared > 25f ? MoveVelocity : toTarget;
		SmoothFaceDirection( faceDir );

		if ( _sinceRepath >= RepathInterval )
		{
			_sinceRepath = 0f;
			MoveToward( targetObj.WorldPosition );
		}
	}

	private void ApplyVisuals( ZombieArchetype archetype )
	{
		_bodyRenderer ??= GetComponentInChildren<SkinnedModelRenderer>();
		if ( !_bodyRenderer.IsValid() ) return;

		_bodyRenderer.GameObject.LocalPosition = Vector3.Zero;
		_bodyRenderer.GameObject.LocalScale = new Vector3( archetype.ModelScale );
		_bodyRenderer.Tint = archetype.Tint;

		if ( _bodyRenderer.Animation.Graph is null )
		{
			_bodyRenderer.UseAnimGraph = true;
			_bodyRenderer.Animation.Graph = ResourceLibrary.Get<Sandbox.Animation.Graph>( AnimGraphPath );
		}
	}

	private void UpdateVisuals()
	{
		if ( !_bodyRenderer.IsValid() ) return;

		var hitFlash = Math.Clamp( 1f - _sinceHit / 0.16f, 0f, 1f );
		_bodyRenderer.Tint = Color.Lerp( _baseTint, new Color( 1f, 0.25f, 0.25f ), hitFlash );

		if ( _bodyRenderer.Animation.Graph is null ) return;

		var blend = 1f - MathF.Exp( -12f * Time.Delta );
		_smoothedVelocity = Vector3.Lerp( _smoothedVelocity, MoveVelocity, blend );

		var forward = WorldRotation.Forward.Dot( _smoothedVelocity );
		var sideward = WorldRotation.Right.Dot( _smoothedVelocity );
		var groundSpeed = _smoothedVelocity.WithZ( 0f ).Length;

		var yaw = WorldRotation.Angles().yaw.NormalizeDegrees();
		var rotationSpeed = 0f;
		if ( !float.IsNaN( _lastYaw ) && Time.Delta > 0f )
			rotationSpeed = MathF.Abs( Angles.NormalizeAngle( yaw - _lastYaw ) ) / Time.Delta;
		_lastYaw = yaw;

		var (moveStyle, hunchDuck, animSpeedScale) = Kind switch
		{
			ZombieKind.Runner => ( "run_only", 0.24f, 1.25f ),
			ZombieKind.Brute => ( "walk_only", 0.06f, 0.85f ),
			_ => ( "walk_only", 0.14f, 1.05f )
		};

		var parameters = _bodyRenderer.Animation.Parameters;
		parameters.TrySet( "b_grounded", true );
		parameters.TrySet( "move_x", forward );
		parameters.TrySet( "move_y", sideward );
		parameters.TrySet( "move_z", _smoothedVelocity.z );
		parameters.TrySet( "wish_x", forward );
		parameters.TrySet( "wish_y", sideward );
		parameters.TrySet( "wish_z", _smoothedVelocity.z );
		parameters.TrySet( "wish_groundspeed", groundSpeed );
		parameters.TrySet( "move_rotationspeed", rotationSpeed );
		parameters.TrySet( "move_style", moveStyle );
		parameters.TrySet( "duck", hunchDuck );
		parameters.TrySet( "speed_scale", animSpeedScale );
		parameters.TrySet( "holdtype", "melee_punch" );
		parameters.TrySet( "holdtype_handedness", 0f );
		parameters.TrySet( "face_override", "angry" );
		parameters.TrySet( "variation_seed", VariationSeed );

		UpdateAimParameters( parameters );
	}

	private void UpdateAimParameters( Sandbox.Animation.GraphParameters parameters )
	{
		if ( LookTargetPosition == Vector3.Zero ) return;

		var eyeOrigin = WorldPosition + Vector3.Up * 56f;
		var toTarget = (LookTargetPosition - eyeOrigin).Normal;
		var localDir = WorldRotation.Inverse * toTarget;
		var aimAngles = Rotation.LookAt( localDir, Vector3.Up ).Angles();
		var aimPitch = Math.Clamp( aimAngles.pitch, -35f, 35f );
		var aimYaw = Math.Clamp( aimAngles.yaw, -55f, 55f );

		parameters.TrySet( "aim_body_pitch", aimPitch * 0.5f );
		parameters.TrySet( "aim_body_yaw", aimYaw * 0.5f );
		parameters.TrySet( "aim_body_weight", 0.45f );
		parameters.TrySet( "aim_head_pitch", aimPitch );
		parameters.TrySet( "aim_head_yaw", aimYaw );
		parameters.TrySet( "aim_head_weight", 0.85f );
	}

	private (GameObject Target, Component.IDamageable Damageable) SelectTarget()
	{
		var horde = GetComponent<Sday.HordeAgent>();
		if ( horde.IsValid() )
			return horde.PickWeightedTarget( PlayerAggroRange );

		Player nearestPlayer = null;
		var bestPlayerDistSq = PlayerAggroRange * PlayerAggroRange;

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( !player.IsValid() || !player.IsAlive ) continue;

			var distSq = player.WorldPosition.DistanceSquared( WorldPosition );
			if ( distSq < bestPlayerDistSq )
			{
				bestPlayerDistSq = distSq;
				nearestPlayer = player;
			}
		}

		if ( nearestPlayer.IsValid() )
			return (nearestPlayer.GameObject, nearestPlayer);

		var guard = Sday.GuardNpc.Current;
		if ( guard.IsValid() && guard.IsAlive )
			return (guard.GameObject, guard);

		var core = DefenseCore.Current;
		if ( core.IsValid() && !core.IsDestroyed )
			return (core.GameObject, core);

		return (null, null);
	}

	private void MoveToward( Vector3 destination )
	{
		if ( _agent.IsValid() && Scene.NavMesh.IsEnabled )
		{
			_agent.MoveTo( destination );
			return;
		}

		var dir = (destination - WorldPosition).WithZ( 0f ).Normal;
		WorldPosition += dir * (_agent?.MaxSpeed ?? 135f) * RepathInterval;
		SmoothFaceDirection( dir );
	}

	private void SmoothFaceDirection( Vector3 direction )
	{
		var flat = direction.WithZ( 0f );
		if ( flat.LengthSquared < 0.01f ) return;

		var targetRot = Rotation.LookAt( flat.Normal, Vector3.Up );
		var t = 1f - MathF.Exp( -TurnSpeed * Time.Delta );
		WorldRotation = Rotation.Slerp( WorldRotation, targetRot, t );
	}

	private void TryAttack( Component.IDamageable target )
	{
		if ( target is null || _sinceAttack < _attackInterval ) return;

		_sinceAttack = 0f;
		_alternateSwingHand = !_alternateSwingHand;
		BroadcastAttackVisual( _alternateSwingHand ? 1f : 2f );

		var info = new DamageInfo( _attackDamage, GameObject, GameObject )
		{
			Position = WorldPosition + Vector3.Up * 44f,
			Origin = WorldPosition + Vector3.Up * 44f
		};
		target.OnDamage( info );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsDead ) return;

		var finalDamage = damage.Tags.Contains( DamageTags.Headshot )
			? damage.Damage * 2f
			: damage.Damage;

		Health = MathF.Max( 0f, Health - finalDamage );
		var hitPos = damage.Position != Vector3.Zero ? damage.Position : WorldPosition + Vector3.Up * 44f;

		if ( Health <= 0f )
		{
			Die( damage );
			return;
		}

		BroadcastHitVisual( hitPos );
	}

	private void Die( in DamageInfo damage )
	{
		IsDead = true;
		_agent?.Stop();

		var motion = RagdollPush.FromDamage( damage, GameObject, 650f, 1400f );
		var hitPos = damage.Position != Vector3.Zero ? damage.Position : WorldPosition + Vector3.Up * 44f;
		BroadcastDeathRagdoll( (int)motion.Mode, motion.Vector, motion.Point, motion.Bone, motion.PropMass, hitPos );

		var horde = GetComponent<Sday.HordeAgent>();
		if ( horde.IsValid() )
			horde.ReportDeath( damage );
		else
			DefenseGameManager.Current?.RegisterZombieKill( this, damage );

		GameObject.Destroy();
	}

	[Rpc.Broadcast]
	private void BroadcastHitVisual( Vector3 hitPos )
	{
		_sinceHit = 0f;
		SpawnBloodSpray( hitPos );
	}

	[Rpc.Broadcast]
	private void BroadcastAttackVisual( float attackHand )
	{
		if ( !_bodyRenderer.IsValid() || _bodyRenderer.Animation.Graph is null ) return;

		var parameters = _bodyRenderer.Animation.Parameters;
		parameters.TrySet( "holdtype_attack", attackHand );
		parameters.TryTrigger( "b_attack" );
	}

	[Rpc.Broadcast]
	private void BroadcastDeathRagdoll( int motionMode, Vector3 motionVector, Vector3 motionPoint, int motionBone, float propMass, Vector3 hitPos )
	{
		SpawnBloodSpray( hitPos );

		if ( !_bodyRenderer.IsValid() || !_bodyRenderer.Model.IsValid() ) return;

		var batch = Scene.BatchGroup();

		var ragdoll = new GameObject( true, $"{GameObject.Name}_Ragdoll" );
		ragdoll.Tags.Add( "ragdoll" );
		ragdoll.WorldTransform = _bodyRenderer.WorldTransform;

		var renderer = ragdoll.Components.Create<SkinnedModelRenderer>();
		renderer.CopyFrom( _bodyRenderer );
		renderer.UseAnimGraph = false;
		renderer.Tint = _baseTint;

		var physics = ragdoll.Components.Create<ModelPhysics>();
		physics.Model = renderer.Model;
		physics.Renderer = renderer;

		var cleanup = ragdoll.Components.Create<TemporaryEffect>();
		cleanup.DestroyAfterSeconds = RagdollLifetimeSeconds;

		batch.Dispose();

		physics.CopyBonesFrom( _bodyRenderer, true );

		var motion = new RagdollPush.Motion( (RagdollPush.Kind)motionMode, motionVector, motionPoint, motionBone, propMass );
		motion.ApplyTo( physics );
	}

	private void SpawnBloodSpray( Vector3 position )
	{
		var bloodPrefab = GameObject.GetPrefab( BloodSprayPrefabPath );
		if ( !bloodPrefab.IsValid() ) return;

		var fx = bloodPrefab.Clone( position );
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
}
