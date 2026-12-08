namespace ZombieDefense;

/// <summary>
/// Tower Defense economy and ability companion component mounted on Sandbox's player.prefab.
/// Works alongside Sandbox's ported Player and PlayerInventory (real weapons, ViewModels, and Inventory UI).
/// </summary>
[Title( "Defense Player" ), Category( "Zombie Defense" ), Icon( "person" )]
public sealed class DefensePlayer : Component
{
	public static DefensePlayer Local =>
		Game.ActiveScene?.GetAllComponents<DefensePlayer>().FirstOrDefault( x => x.IsValid() && !x.IsProxy );

	public const int AmmoRefillCost = 40;

	[RequireComponent] public Player Player { get; set; }
	[RequireComponent] public PlayerInventory Inventory { get; set; }

	[Sync( SyncFlags.FromHost )] public int Credits { get; private set; } = DefenseCatalog.StartingCredits;
	[Sync( SyncFlags.FromHost )] public int Kills { get; private set; }
	[Sync( SyncFlags.FromHost )] public string StatusBanner { get; private set; } = "";

	public int OwnedTurretCount =>
		Scene?.GetAllComponents<DefenseTurret>().Count( x => x.IsValid() && x.OwnerPlayerId == GameObject.Id ) ?? 0;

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
		if ( Networking.IsHost && !string.IsNullOrEmpty( StatusBanner ) && _sinceStatusBanner > 2.5f )
		{
			StatusBanner = "";
		}

		if ( !IsProxy )
		{
			HandleLocalInput();
		}
	}

	public void ResetForNewMatch()
	{
		if ( !Networking.IsHost ) return;

		Credits = DefenseCatalog.StartingCredits;
		Kills = 0;
		StatusBanner = "";

		if ( Player?.PlayerData.IsValid() == true )
		{
			Player.PlayerData.Kills = 0;
			Player.PlayerData.Deaths = 0;
		}

		Player?.RespawnAlive();
		EquipFullArsenal();
	}

	private void EquipFullArsenal()
	{
		if ( !Inventory.IsValid() ) return;

		Inventory.ClearAllWeapons();

		foreach ( var prefabPath in DefenseCatalog.AllWeaponPrefabs )
		{
			Inventory.Pickup( prefabPath, notice: false, autoEquip: false );
		}

		// Top up shared reserve pools so every weapon (including explosives and sniper) is ready immediately.
		foreach ( var (ammoPath, amount) in DefenseCatalog.AmmoRefillGrants )
		{
			var ammo = ResourceLibrary.Get<BaseAmmoResource>( ammoPath );
			if ( ammo is not null )
				Inventory.GiveAmmo( ammo, amount, notice: false );
		}

		var initialWeapon = (BaseCombatWeapon)Inventory.GetWeapon<M4a1Weapon>()
			?? Inventory.GetWeapon<Colt1911Weapon>()
			?? Inventory.Weapons.FirstOrDefault();

		if ( initialWeapon.IsValid() )
			Inventory.SwitchWeapon( initialWeapon );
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
		Credits += reward;

		if ( Player?.PlayerData.IsValid() == true )
			Player.PlayerData.Kills++;
	}

	private void HandleLocalInput()
	{
		if ( Player is not { IsAlive: true } ) return;

		var manager = DefenseGameManager.Current;
		if ( manager is { Phase: DefensePhase.Victory or DefensePhase.Defeat } ) return;

		// Slots 1-5 are reserved for Sandbox Inventory.razor across all 11 weapons.
		if ( Input.Pressed( "Slot8" ) ) RequestRefillAmmo();
		if ( Input.Pressed( "Slot9" ) ) RequestRepairCore();
		if ( Input.Pressed( "Use" ) ) TryRequestPlaceTurret();
		if ( Input.Pressed( "Flashlight" ) && manager is { Phase: DefensePhase.Prep } ) manager.RequestStartEarly();
	}

	private void TryRequestPlaceTurret()
	{
		var eye = Scene.Camera.IsValid() ? Scene.Camera.WorldTransform : Player.EyeTransform;
		var trace = Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 420f )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();

		if ( !trace.Hit || trace.Normal.z < 0.7f ) return;

		var yaw = Rotation.LookAt( eye.Forward.WithZ( 0f ).Normal, Vector3.Up );
		RequestPlaceTurret( trace.EndPosition, yaw );
	}

	[Rpc.Host]
	public void RequestRefillAmmo()
	{
		if ( Rpc.Caller != Network.Owner || !Player.IsAlive || !Inventory.IsValid() ) return;

		if ( Credits < AmmoRefillCost )
		{
			SetStatus( $"金币不足：补充弹药需要 {AmmoRefillCost}G" );
			return;
		}

		var totalAdded = 0;
		foreach ( var (ammoPath, amount) in DefenseCatalog.AmmoRefillGrants )
		{
			var ammo = ResourceLibrary.Get<BaseAmmoResource>( ammoPath );
			if ( ammo is not null )
				totalAdded += Inventory.GiveAmmo( ammo, amount );
		}

		if ( totalAdded <= 0 )
		{
			SetStatus( "所有弹药已满" );
			return;
		}

		Credits -= AmmoRefillCost;
		SetStatus( $"已补充全武器弹药 (+{totalAdded})" );
	}

	[Rpc.Host]
	public void RequestRepairCore()
	{
		if ( Rpc.Caller != Network.Owner || !Player.IsAlive ) return;

		var core = DefenseCore.Current;
		if ( !core.IsValid() || core.IsDestroyed ) return;

		if ( core.Health >= core.MaxHealth )
		{
			SetStatus( "核心已满血" );
			return;
		}

		if ( Credits < DefenseCatalog.RepairCost )
		{
			SetStatus( $"金币不足：修复核心需要 {DefenseCatalog.RepairCost}G" );
			return;
		}

		if ( core.TryRepair( DefenseCatalog.RepairAmount ) )
		{
			Credits -= DefenseCatalog.RepairCost;
			SetStatus( $"核心修复 +{DefenseCatalog.RepairAmount:0} HP" );
		}
	}

	[Rpc.Host]
	public void RequestPlaceTurret( Vector3 position, Rotation rotation )
	{
		if ( Rpc.Caller != Network.Owner || !Player.IsAlive ) return;

		var ownedCount = Scene.GetAllComponents<DefenseTurret>().Count( x => x.IsValid() && x.OwnerPlayerId == GameObject.Id );
		if ( ownedCount >= DefenseCatalog.MaxTurretsPerPlayer )
		{
			SetStatus( $"炮塔已达上限 ({DefenseCatalog.MaxTurretsPerPlayer})" );
			return;
		}

		if ( Credits < DefenseCatalog.TurretCost )
		{
			SetStatus( $"金币不足：建造炮塔需要 {DefenseCatalog.TurretCost}G" );
			return;
		}

		Credits -= DefenseCatalog.TurretCost;
		DefenseGameManager.Current?.SpawnTurret( position, rotation, GameObject.Id );
		SetStatus( "已部署自动炮塔" );
	}

	private void SetStatus( string message )
	{
		StatusBanner = message;
		_sinceStatusBanner = 0f;
	}
}
