using System;

namespace ZombieDefense;

/// <summary>
/// Central tower objective that players must defend from zombies.
/// Host-authoritative health; when depleted, the match ends in defeat.
/// </summary>
[Title( "Defense Core" ), Category( "Zombie Defense" ), Icon( "shield" )]
public sealed class DefenseCore : Component, Component.IDamageable
{
	public static DefenseCore Current => Game.ActiveScene?.GetAllComponents<DefenseCore>().FirstOrDefault( x => x.IsValid() );

	[Property] public float InitialMaxHealth { get; set; } = DefenseCatalog.CoreMaxHealth;
	[Property] public ModelRenderer CrystalRenderer { get; set; }

	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = DefenseCatalog.CoreMaxHealth;
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; private set; } = DefenseCatalog.CoreMaxHealth;

	public float HealthFraction => MaxHealth > 0f ? Math.Clamp( Health / MaxHealth, 0f, 1f ) : 0f;
	public bool IsDestroyed => Health <= 0f;
	public bool IsUnderAttack => _timeSinceHit < 0.8f;

	private TimeSince _timeSinceHit = 10f;

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			ResetHealth();
		}

		CrystalRenderer ??= GetComponentInChildren<ModelRenderer>();
	}

	protected override void OnUpdate()
	{
		if ( !CrystalRenderer.IsValid() ) return;

		CrystalRenderer.LocalRotation = Rotation.FromYaw( Time.Now * 35f );

		var healthyColor = new Color( 0.15f, 0.78f, 1.0f );
		var criticalColor = new Color( 1.0f, 0.22f, 0.18f );
		var baseTint = Color.Lerp( criticalColor, healthyColor, HealthFraction );
		var hitFlash = Math.Clamp( 1f - _timeSinceHit / 0.18f, 0f, 1f );

		CrystalRenderer.Tint = Color.Lerp( baseTint, Color.White, hitFlash );
	}

	public void ResetHealth()
	{
		if ( !Networking.IsHost ) return;

		MaxHealth = InitialMaxHealth;
		Health = InitialMaxHealth;
	}

	public bool TryRepair( float amount )
	{
		if ( !Networking.IsHost || IsDestroyed || Health >= MaxHealth )
			return false;

		Health = MathF.Min( MaxHealth, Health + amount );
		return true;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsDestroyed ) return;

		Health = MathF.Max( 0f, Health - damage.Damage );
		NotifyHitVisual();

		if ( Health <= 0f )
		{
			DefenseGameManager.Current?.OnCoreDestroyed();
		}
	}

	[Rpc.Broadcast]
	private void NotifyHitVisual()
	{
		_timeSinceHit = 0f;
	}
}
