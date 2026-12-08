using System;
using Sandbox.UI;

/// <summary>
/// Lightweight compatibility shims so ported Sandbox Weapon, ViewModel, NPC, and HUD files
/// compile cleanly inside a standalone game without pulling in SpawnMenu, Physgun, or Toolgun.
/// </summary>
[AttributeUsage( AttributeTargets.Property | AttributeTargets.Field )]
public sealed class ClientEditableAttribute : Attribute { }

public static class GamePreferences
{
	public static bool ViewBobbing => true;
	public static Color HudColor => Sandbox.HudLayer.DefaultTint;
	public static float HudScale => 1.0f;
	public static Color CrosshairColor => Color.White;
	public static float CrosshairOpacity => 0.9f;
	public static bool AutoSwitchWeapon => true;
	public static HudElement HiddenHud => HudElement.None;
	public static Color PhysgunColorValue => new( 0.25f, 0.72f, 1.0f );
	public static float OutlineWidth => 0.2f;
	public static float OutlineObscuredOpacity => 0.35f;
}

public static class Physgun
{
	public static Color Tint( Color baseColor, Color tint ) => tint;
}

public sealed class SpawnMenuHost : PanelComponent
{
	public static bool IsOpen => false;
	public static object GetActiveMode() => null;
}

public sealed class ContextMenuHost
{
	public static bool IsOpen => false;
}

public static class InspectCursor
{
	public static bool IsOpen => false;
	public static Ray Ray => default;
}

public sealed class CameraViewSystem : GameObjectSystem<CameraViewSystem>
{
	public CameraViewSystem( Scene scene ) : base( scene ) { }
	public GameObject ActiveCamera => null;
	public static new CameraViewSystem Get( Scene scene ) => scene?.GetSystem<CameraViewSystem>();
}

public static class Permissions
{
	public const string Admin = "admin";
	public static bool Has( Connection connection, string permission ) => connection?.IsHost == true;
	public static void Refresh( PlayerData data ) { }
	public static void Refresh( Connection connection ) { }
}

public static class GameManager
{
	public static void RpcKickPlayer( Connection connection, string reason = null ) { }
}

public static class BanSystem
{
	public static void RpcBanPlayer( Connection connection, string reason = null ) { }
}

public static class ServerSettings
{
	public static bool PvP => false;
	public static bool InfiniteAmmo => false;
	public static bool FriendlyFire => false;
	public static bool KeepPlayerCorpses => false;

	[AttributeUsage( AttributeTargets.Property | AttributeTargets.Field )]
	public sealed class SectionAttribute : Attribute
	{
		public string Name { get; }
		public SectionAttribute( string name ) => Name = name;
	}
}

public sealed class Ownable : Component
{
	public Connection Owner => Network.Owner;
	public static void Set( GameObject go, Connection owner ) { }
}

public static class PhysicsHold
{
	public static Player GetHolder( GameObject go ) => null;
	public static Player FindHolder( GameObject go ) => null;
	public static void GetConnectedBodies( GameObject go, HashSet<Rigidbody> bodies ) { }
}

public interface IPlayerControllable
{
	bool CanControl( Player player ) => true;
	void OnControl() { }
}

public static class ControlContext
{
	public static Player Player => null;
}

public struct ClientInput
{
	public bool IsEnabled => false;
	public bool Pressed() => false;
	public bool Down() => false;
	public bool Released() => false;
}

public sealed class ManualLink : Component { }

public struct SignalEvent
{
	public bool Pressed { get; set; }
	public bool Down { get; set; }
	public bool Released { get; set; }
}

public static class SignalInput
{
	[AttributeUsage( AttributeTargets.Method )]
	public sealed class BoolAttribute : Attribute
	{
		public string Id { get; set; }
		public bool Default { get; set; }
	}
}

namespace Facepunch.UI
{
	public static class Voices
	{
		public static float ListHeight => 0f;
	}
}
