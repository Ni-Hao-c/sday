namespace ZombieDefense;

/// <summary>
/// Marks a world position where zombies can spawn during combat waves.
/// </summary>
[Title( "Zombie Spawn Point" ), Category( "Zombie Defense" ), Icon( "location_on" )]
public sealed class ZombieSpawnPoint : Component
{
	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Color.Red.WithAlpha( 0.85f );
		Gizmo.Draw.LineCylinder( Vector3.Zero, Vector3.Up * 64f, 18f, 18f, 12 );
	}
}
