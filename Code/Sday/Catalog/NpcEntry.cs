namespace Sday;

public enum NpcRole
{
	Melee,
	Ranged,
	Air
}

public sealed class NpcStatOverrides
{
	public float? MaxHealth { get; init; }
	public float? MoveSpeed { get; init; }
	public float? AttackDamage { get; init; }
	public float? AttackInterval { get; init; }
	public float? AttackRange { get; init; }
	public float? ModelScale { get; init; }
	public Color? Tint { get; init; }
}

/// <summary>
/// Single catalog row describing one enemy NPC archetype.
/// Adding a new mounted or local NPC is purely adding a data entry here.
/// </summary>
public sealed class NpcEntry
{
	public string Ident { get; init; }
	public string DisplayName { get; init; }
	public string PrefabPath { get; init; }
	public NpcRole Role { get; init; }
	public bool IsTank { get; init; }
	public float ThreatEquivalent { get; set; } = 1f;
	public string Source { get; init; } = "local";
	public NpcStatOverrides StatOverrides { get; init; }
}
