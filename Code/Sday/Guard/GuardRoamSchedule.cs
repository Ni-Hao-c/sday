using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Sday;

/// <summary>
/// Relax-phase relocation schedule: moves GuardNpc to the Director-assigned waypoint via NavigationLayer.
/// </summary>
public sealed class GuardRoamSchedule : BaseSchedule
{
	public Vector3 Destination { get; set; }
	public float MoveSpeed { get; set; } = 135f;

	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		AddTask( new MoveToTask( Destination, stopDistance: 44f ) { Speed = MoveSpeed } );
	}

	protected override void OnEnd()
	{
		if ( Npc is GuardNpc guard )
			guard.NotifyArrivedAtWaypoint();
	}
}
