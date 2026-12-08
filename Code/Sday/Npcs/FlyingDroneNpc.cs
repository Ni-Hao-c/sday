using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Sday;

/// <summary>
/// Built-in Air slot enemy powered by the engine's native FlyingLayer.
/// Bypasses ground geometry to pressure GuardNpc and nearby players; acts as the local stand-in
/// for future mounted flying units (e.g. HL2 Manhack) with identical Director Air-slot semantics.
/// </summary>
[Title( "Sday Flying Drone NPC" ), Category( "Sday" ), Icon( "flight" )]
public sealed class FlyingDroneNpc : BaseNpc
{
	private const float DefaultAttackDamage = 12f;
	private const float DefaultAttackInterval = 1.0f;
	private const float DefaultAttackRange = 105f;

	public float AttackDamage { get; set; } = DefaultAttackDamage;
	public float AttackInterval { get; set; } = DefaultAttackInterval;
	public float AttackRange { get; set; } = DefaultAttackRange;
	public float FlySpeed { get; set; } = 230f;

	private TimeSince _sinceAttack = 10f;
	private TimeSince _sinceHit = 10f;
	private ModelRenderer _shellRenderer;
	private Color _baseColor = new( 0.96f, 0.42f, 0.16f );

	public FlyingDroneNpc()
	{
		DisplayName = "空中猎杀无人机";
		Faction = HordeAgent.HordeFaction;
		Health = 65f;
		MaxHealth = 65f;
	}

	protected override void OnStart()
	{
		base.OnStart();
		_shellRenderer = GetComponentInChildren<ModelRenderer>();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( _shellRenderer.IsValid() )
		{
			var flash = Math.Clamp( 1f - _sinceHit / 0.15f, 0f, 1f );
			_shellRenderer.Tint = Color.Lerp( _baseColor, Color.White, flash );
		}

		if ( !Networking.IsHost || Health < 1f ) return;

		var agent = GetComponent<HordeAgent>();
		var (targetObj, targetDamageable) = agent.IsValid()
			? agent.PickWeightedTarget( playerCloseAggroRadius: 280f )
			: (GuardNpc.Current?.GameObject, (Component.IDamageable)GuardNpc.Current);

		if ( !targetObj.IsValid() ) return;

		var aimPos = targetObj.WorldPosition + Vector3.Up * 56f;
		var dist = WorldPosition.Distance( aimPos );

		var lookDir = (aimPos - WorldPosition).Normal;
		if ( lookDir.LengthSquared > 0.01f )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( lookDir, Vector3.Up ), Math.Clamp( Time.Delta * 8f, 0f, 1f ) );

		if ( dist <= AttackRange && _sinceAttack >= AttackInterval )
		{
			_sinceAttack = 0f;
			BroadcastZapSound();
			targetDamageable?.OnDamage( new DamageInfo( AttackDamage, GameObject, GameObject )
			{
				Position = aimPos,
				Origin = WorldPosition
			} );
			return;
		}

		if ( Movement is FlyingLayer flyer )
		{
			flyer.MoveTo( targetObj.WorldPosition, stopDistance: AttackRange * 0.75f, speed: FlySpeed );
		}
	}

	protected override BaseSchedule SelectSchedule() => null;

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		_sinceHit = 0f;
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		BroadcastExplodeEffect();
		base.OnDeath( e );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastZapSound()
	{
		Sound.Play( "sounds/damage_taken_shot.sound", WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastExplodeEffect()
	{
		Sound.Play( "sounds/weapons/grenade_explode.sound", WorldPosition );
	}
}
