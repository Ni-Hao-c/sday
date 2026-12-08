namespace Sday;

/// <summary>
/// Single catalog row describing a buyable or starter weapon.
/// </summary>
public sealed class WeaponEntry
{
	public string Ident { get; init; }
	public string DisplayName { get; init; }
	public string PrefabPath { get; init; }
	public int Slot { get; init; }
	public int Price { get; init; }
	public string AmmoResourcePath { get; init; }
	public int StarterAmmo { get; init; }
	public bool IsStarter { get; init; }
	public string Source { get; init; } = "local";
}
