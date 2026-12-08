namespace Sday;

public enum MatchState
{
	Waiting,
	Running,
	Victory,
	Defeat
}

public enum MatchEndReason
{
	None,
	FinaleSurvived,
	GuardDied,
	TeamWiped
}
