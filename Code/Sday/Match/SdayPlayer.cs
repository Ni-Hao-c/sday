using System;
using System.Linq;

namespace Sday;

/// <summary>
/// Sday per-player gameplay companion mounted alongside SandboxPort Player and PlayerInventory.
/// Owns synced credits, personal kills, shop toggle input, starter loadout, and status toast feedback.
/// </summary>
[Title( "Sday Player" ), Category( "Sday" ), Icon( "person" )]
public sealed class SdayPlayer : Component
{
	public static SdayPlayer Local =>
		Game.ActiveScene?.GetAllComponents<SdayPlayer>().FirstOrDefault( x => x.IsValid() && !x.IsProxy );

	[RequireComponent] public Player Player { get; set; }
	[RequireComponent] public PlayerInventory Inventory { get; set; }

	[Sync( SyncFlags.FromHost )] public int Credits { get; private set; } = ContentCatalog.StartingCredits;
	[Sync( SyncFlags.FromHost )] public int Kills { get; private set; }
	[Sync( SyncFlags.FromHost )] public string StatusBanner { get; private set; } = "";

	public bool IsShopVisible { get; set; }

	private TimeSince _sinceStatusBanner = 10f;

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			ResetForNewMatch();
		}
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !string.IsNullOrEmpty( StatusBanner ) && _sinceStatusBanner > 2.8f )
		{
			StatusBanner = "";
		}

		if ( IsProxy ) return;

		HandleLocalInput();
	}

	public void ResetForNewMatch()
	{
		if ( !Networking.IsHost ) return;

		Credits = ContentCatalog.StartingCredits;
		Kills = 0;
		StatusBanner = "";

		if ( Player?.PlayerData.IsValid() == true )
		{
			Player.PlayerData.Kills = 0;
			Player.PlayerData.Deaths = 0;
		}

		Player?.RespawnAlive();
		EquipStarterLoadout();
	}

	public void EquipStarterLoadout()
	{
		if ( !Networking.IsHost || !Inventory.IsValid() ) return;

		Inventory.ClearAllWeapons();

		foreach ( var entry in ContentCatalog.Weapons.Where( x => x.IsStarter ) )
		{
			Inventory.Pickup( entry.PrefabPath, notice: false, autoEquip: false );
			GrantWeaponAmmo( entry );
		}

		var initialWeapon = (BaseCombatWeapon)Inventory.GetWeapon<M4a1Weapon>()
			?? Inventory.GetWeapon<Colt1911Weapon>()
			?? Inventory.Weapons.FirstOrDefault();

		if ( initialWeapon.IsValid() )
			Inventory.SwitchWeapon( initialWeapon );
	}

	public void TopUpMinimumRespawnAmmo()
	{
		if ( !Networking.IsHost || !Inventory.IsValid() ) return;

		foreach ( var entry in ContentCatalog.Weapons.Where( x => x.IsStarter ) )
			GrantWeaponAmmo( entry );
	}

	public bool OwnsWeapon( WeaponEntry entry )
	{
		if ( entry is null || !Inventory.IsValid() ) return false;

		var expectedName = System.IO.Path.GetFileNameWithoutExtension( entry.PrefabPath );
		return Inventory.Weapons.Any( w => w.IsValid()
			&& (string.Equals( w.GameObject.Name, expectedName, StringComparison.OrdinalIgnoreCase )
				|| w.GetType().Name.Contains( entry.Ident, StringComparison.OrdinalIgnoreCase )) );
	}

	public bool TrySpendCredits( int cost )
	{
		if ( !Networking.IsHost || cost < 0 || Credits < cost ) return false;

		Credits -= cost;
		return true;
	}

	public void AddCredits( int amount )
	{
		if ( !Networking.IsHost || amount <= 0 ) return;
		Credits += amount;
	}

	public void RecordKill( int reward )
	{
		if ( !Networking.IsHost ) return;

		Kills++;
		if ( reward > 0 )
			Credits += reward;

		if ( Player?.PlayerData.IsValid() == true )
			Player.PlayerData.Kills++;
	}

	public void SetStatus( string message )
	{
		if ( !Networking.IsHost ) return;

		StatusBanner = message ?? "";
		_sinceStatusBanner = 0f;
	}

	public void GrantWeaponAmmo( WeaponEntry entry )
	{
		if ( string.IsNullOrEmpty( entry?.AmmoResourcePath ) || entry.StarterAmmo <= 0 || !Inventory.IsValid() )
			return;

		var ammo = ResourceLibrary.Get<BaseAmmoResource>( entry.AmmoResourcePath );
		if ( ammo is not null )
			Inventory.GiveAmmo( ammo, entry.StarterAmmo, notice: false );
	}

	private void HandleLocalInput()
	{
		var match = MatchSystem.Current;
		if ( match is { State: MatchState.Victory or MatchState.Defeat } )
		{
			IsShopVisible = false;
			return;
		}

		// Close shop automatically when dead or combat resumes.
		if ( Player is not { IsAlive: true } )
		{
			IsShopVisible = false;
			return;
		}

		if ( Input.Pressed( "Menu" ) || Input.Pressed( "Score" ) )
		{
			// Let Escape/Tab close the shop cleanly without blocking standard controls.
			if ( IsShopVisible )
				IsShopVisible = false;
		}

		// [B] toggles the tactical shop (visible anytime for balance inspection, purchasable during Relax).
		if ( Input.Pressed( "Buy" ) || Input.Pressed( "Slot7" ) )
		{
			IsShopVisible = !IsShopVisible;
		}

		if ( Input.Pressed( "Flashlight" ) && DirectorSystem.Current is { State: DirectorState.Relax } )
		{
			DirectorSystem.Current.RequestSkipRelax();
		}
	}
}
