using System.Collections.Generic;

namespace Sday;

/// <summary>
/// Single catalog row describing a playable map's anchor, guard roam waypoints, and ranged perches.
/// </summary>
public sealed class MapEntry
{
	public string Ident { get; init; }
	public string DisplayName { get; init; }
	public string ScenePath { get; init; }
	public Vector3 GuardAnchor { get; init; }
	public Vector3 PlayerSpawnAnchor { get; init; }
	public IReadOnlyList<Vector3> GuardWaypoints { get; init; } = [];
	public IReadOnlyList<Vector3> RangedPerches { get; init; } = [];
}
