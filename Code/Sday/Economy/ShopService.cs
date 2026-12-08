using System;
using System.Linq;

namespace Sday;

/// <summary>
/// Host-authoritative Relax-phase shop backend.
/// Validates Relax window, credits, weapon ownership, and per-relax guard repair cap.
/// </summary>
[Title( "Sday Shop Service" ), Category( "Sday" ), Icon( "shopping_cart" )]
public sealed class ShopService : Component
{
	public static ShopService Current =>
		Game.ActiveScene?.GetAllComponents<ShopService>().FirstOrDefault( x => x.IsValid() );

	[Sync( SyncFlags.FromHost )] public int GuardRepairsUsedThisRelax { get; private set; }

	public int GuardRepairsRemaining => Math.Max( 0, ContentCatalog.MaxGuardRepairsPerRelax - GuardRepairsUsedThisRelax );

	public void ResetRelaxQuota()
	{
		if ( !Networking.IsHost ) return;
		GuardRepairsUsedThisRelax = 0;
	}

	[Rpc.Host]
	public void RequestBuyWeapon( string weaponIdent )
	{
		var buyer = ResolveCallerPlayer();
		if ( !ValidateRelaxShop( buyer ) ) return;

		var entry = ContentCatalog.FindWeapon( weaponIdent );
		if ( entry is null || entry.IsStarter )
		{
			buyer.SetStatus( "无效武器条目" );
			return;
		}

		if ( buyer.OwnsWeapon( entry ) )
		{
			buyer.SetStatus( $"已拥有 {entry.DisplayName}" );
			return;
		}

		if ( !buyer.TrySpendCredits( entry.Price ) )
		{
			buyer.SetStatus( $"资源不足：{entry.DisplayName} 需要 {entry.Price}G" );
			return;
		}

		buyer.Inventory.Pickup( entry.PrefabPath, notice: false, autoEquip: true );
		buyer.GrantWeaponAmmo( entry );
		buyer.SetStatus( $"已购入 {entry.DisplayName} (-{entry.Price}G)" );
	}

	[Rpc.Host]
	public void RequestBuyAmmoRefill()
	{
		var buyer = ResolveCallerPlayer();
		if ( !ValidateRelaxShop( buyer ) ) return;

		if ( buyer.Credits < ContentCatalog.AmmoRefillCost )
		{
			buyer.SetStatus( $"资源不足：弹药补给需要 {ContentCatalog.AmmoRefillCost}G" );
			return;
		}

		var totalAdded = 0;
		foreach ( var (ammoPath, amount) in ContentCatalog.AmmoRefillGrants )
		{
			var ammo = ResourceLibrary.Get<BaseAmmoResource>( ammoPath );
			if ( ammo is not null )
				totalAdded += buyer.Inventory.GiveAmmo( ammo, amount, notice: false );
		}

		if ( totalAdded <= 0 )
		{
			buyer.SetStatus( "当前弹药已满" );
			return;
		}

		buyer.TrySpendCredits( ContentCatalog.AmmoRefillCost );
		buyer.SetStatus( $"弹药已补满 (+{totalAdded})" );
	}

	[Rpc.Host]
	public void RequestRepairGuard()
	{
		var buyer = ResolveCallerPlayer();
		if ( !ValidateRelaxShop( buyer ) ) return;

		var guard = GuardNpc.Current;
		if ( !guard.IsValid() || !guard.IsAlive )
		{
			buyer.SetStatus( "守卫不可修复" );
			return;
		}

		if ( GuardRepairsRemaining <= 0 )
		{
			buyer.SetStatus( "本轮喘息修复次数已用尽" );
			return;
		}

		if ( guard.Health >= guard.MaxHealth )
		{
			buyer.SetStatus( "守卫当前已满血" );
			return;
		}

		if ( !buyer.TrySpendCredits( ContentCatalog.GuardRepairCost ) )
		{
			buyer.SetStatus( $"资源不足：修复守卫需要 {ContentCatalog.GuardRepairCost}G" );
			return;
		}

		var healAmount = guard.MaxHealth * ContentCatalog.GuardRepairRatio;
		var healed = guard.Repair( healAmount );
		GuardRepairsUsedThisRelax++;
		buyer.SetStatus( $"守卫已修复 +{healed:0} HP" );
	}

	private SdayPlayer ResolveCallerPlayer()
	{
		return Scene.GetAllComponents<SdayPlayer>()
			.FirstOrDefault( x => x.IsValid() && x.Network.Owner == Rpc.Caller );
	}

	private static bool ValidateRelaxShop( SdayPlayer buyer )
	{
		if ( !buyer.IsValid() || buyer.Player is not { IsAlive: true } || !buyer.Inventory.IsValid() )
			return false;

		if ( MatchSystem.Current is not { State: MatchState.Running } )
			return false;

		if ( DirectorSystem.Current is not { IsShopOpen: true } )
		{
			buyer.SetStatus( "商店仅在喘息整备期开放" );
			return false;
		}

		return true;
	}
}
