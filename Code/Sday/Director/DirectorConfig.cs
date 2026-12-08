namespace Sday;

/// <summary>
/// Single tuning entry point for Director intensity curve, pacing timers, budget weights,
/// placement radii, and finale length.
/// </summary>
public sealed class DirectorConfig
{
	// Intensity curve
	public float IntensityDecayPerSecond { get; set; } = 0.032f;
	public float IntensityPerKillThreat { get; set; } = 0.055f;
	public float IntensityPerPlayerDamageRatio { get; set; } = 0.35f;
	public float IntensityPerGuardDamageRatio { get; set; } = 0.75f;
	public float PeakIntensityThreshold { get; set; } = 0.78f;

	// State pacing
	public float InitialRelaxSeconds { get; set; } = 10f;
	public float BaseRelaxSeconds { get; set; } = 22f;
	public float RelaxShrinkPerCycle { get; set; } = 3f;
	public float MinRelaxSeconds { get; set; } = 12f;

	public float MaxBuildupSeconds { get; set; } = 32f;
	public float BuildupSpawnInterval { get; set; } = 3.2f;
	public float BuildupBaseBudget { get; set; } = 1.6f;

	public float BasePeakBudget { get; set; } = 7.5f;
	public float PeakBudgetPerCycle { get; set; } = 3.5f;
	public float PeakSpawnInterval { get; set; } = 0.65f;
	public float MaxPeakSeconds { get; set; } = 48f;
	public float PeakClearThreatThreshold { get; set; } = 1.2f;

	// Finale
	public int CyclesBeforeFinale { get; set; } = 3;
	public float FinaleDurationSeconds { get; set; } = 55f;
	public float FinalePulseInterval { get; set; } = 16f;
	public float FinalePulseBudget { get; set; } = 10.5f;

	// Placement & caps
	public float MeleeMinSpawnRadius { get; set; } = 420f;
	public float MeleeMaxSpawnRadius { get; set; } = 820f;
	public float RangedMinPlayerDistance { get; set; } = 280f;
	public float AirSpawnMinRadius { get; set; } = 360f;
	public float AirSpawnMaxRadius { get; set; } = 680f;
	public float AirSpawnHeight { get; set; } = 190f;

	public int MaxAliveEnemies { get; set; } = 28;
	public float MaxAliveThreat { get; set; } = 26f;
	public float GuardTargetWeight { get; set; } = 0.68f;
}
