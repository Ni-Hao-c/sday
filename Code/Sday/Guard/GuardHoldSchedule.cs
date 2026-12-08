using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Sday;

/// <summary>
/// Stationary hold schedule for GuardNpc: holds its assigned post and stays alert without fleeing.
/// </summary>
public sealed class GuardHoldSchedule : BaseSchedule
{
	public Vector3 HoldPosition { get; set; }
	public float ReturnThreshold { get; set; } = 72f;
	public float WalkSpeed { get; set; } = 100f;

	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( HoldPosition != Vector3.Zero && Npc.WorldPosition.Distance( HoldPosition ) > ReturnThreshold )
		{
			AddTask( new MoveToTask( HoldPosition, stopDistance: 36f ) { Speed = WalkSpeed } );
		}

		AddTask( new WaitTask( 1.25f ) );
	}
}
