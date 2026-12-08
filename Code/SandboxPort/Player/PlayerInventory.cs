using Sandbox.Citizen;

/// <summary>
/// Ported Sandbox PlayerInventory built on Sandbox.Engine's BaseInventoryComponent.
/// Preserves compatibility with player.prefab, Inventory.razor, InventorySection, and BaseSandboxWeapon.
/// </summary>
public sealed partial class PlayerInventory : BaseInventoryComponent, Local.IPlayerEvents
{
	[RequireComponent] public Player Player { get; set; }

	public IEnumerable<BaseCombatWeapon> Weapons => Items.OfType<BaseCombatWeapon>();
	public BaseCombatWeapon ActiveWeapon => ActiveItem as BaseCombatWeapon;
	public new BaseCombatWeapon GetSlot( int slot ) => base.GetSlot( slot ) as BaseCombatWeapon;

	public bool HasWeapon( GameObject prefab )
	{
		if ( !prefab.IsValid() ) return false;

		var baseCarry = prefab.GetComponent<BaseCombatWeapon>( true );
		if ( !baseCarry.IsValid() ) return false;

		return Weapons.Any( x => x.GetType() == baseCarry.GetType() );
	}

	public bool HasWeapon( string prefabPath )
	{
		var prefab = GameObject.GetPrefab( prefabPath );
		return prefab.IsValid() && HasWeapon( prefab );
	}

	public bool HasWeapon<T>() where T : BaseCombatWeapon => GetItem<T>().IsValid();
	public T GetWeapon<T>() where T : BaseCombatWeapon => GetItem<T>();

	public bool Pickup( string prefabName, bool notice = true, bool autoEquip = true ) => Pickup( prefabName, -1, notice, autoEquip );
	public bool Pickup( GameObject prefab, bool notice = true, bool autoEquip = true ) => Pickup( prefab, -1, notice, autoEquip );

	public bool Pickup( string prefabName, int targetSlot, bool notice = true, bool autoEquip = true )
	{
		if ( !Networking.IsHost ) return false;

		var prefab = GameObject.GetPrefab( prefabName );
		if ( prefab is null )
		{
			Log.Warning( $"Prefab not found: {prefabName}" );
			return false;
		}

		return Pickup( prefab, targetSlot, notice, autoEquip );
	}

	public bool Pickup( GameObject prefab, int targetSlot, bool notice = true, bool autoEquip = true )
	{
		if ( !Networking.IsHost || !prefab.IsValid() ) return false;

		if ( base.Pickup( prefab, targetSlot ) is BaseCombatWeapon weapon )
		{
			Global.IPlayerEvents.Post( x => x.OnPlayerPickup( new PlayerPickupEvent
			{
				Player = Player,
				Weapon = weapon,
				Slot = weapon.Slot
			} ) );

			if ( autoEquip && !ActiveWeapon.IsValid() )
				SwitchWeapon( weapon );

			return true;
		}

		return false;
	}

	public void SwitchWeapon( BaseCombatWeapon weapon, bool allowHolster = false )
	{
		if ( weapon.IsValid() && weapon == ActiveWeapon && !allowHolster )
			return;

		var to = weapon == ActiveWeapon ? null : weapon;
		if ( !CanSwitchTo( to ) )
			return;

		Switch( weapon, allowHolster );
	}

	public bool CanSwitchTo( BaseCombatWeapon weapon )
	{
		if ( weapon.IsValid() && !weapon.CanSwitchTo() )
			return false;

		return true;
	}

	public void ClearAllWeapons()
	{
		if ( !Networking.IsHost ) return;

		foreach ( var weapon in Weapons.ToArray() )
		{
			Remove( weapon );
		}
	}
}
