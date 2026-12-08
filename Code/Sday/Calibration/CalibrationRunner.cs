using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Sday;

/// <summary>
/// Semi-automatic threat-equivalent calibration harness.
/// Measures each catalog NPC on two dimensions:
/// 1) Survival time under fixed reference DPS (100 DPS)
/// 2) Damage output against a stationary dummy target over a fixed sample window
/// Product (Survival * DamageOutput) normalized against BaselineNpcIdent (= 1.0) yields ThreatEquivalent.
/// </summary>
public sealed class CalibrationRunner : Component
{
	private const float ReferenceDps = 100f;
	private const float DpsTickSeconds = 0.25f;
	private const float MaxSurvivalTestSeconds = 20f;
	private const float OutputSampleSeconds = 6f;

	private sealed class CalibrationDummy : Component, Component.IDamageable
	{
		public float TotalDamageTaken { get; private set; }

		public void OnDamage( in DamageInfo damage )
		{
			if ( damage.Damage > 0f )
				TotalDamageTaken += damage.Damage;
		}
	}

	[ConCmd( "sday_calibrate", Help = "Run threat calibration for one catalog NPC ident." )]
	public static void CalibrateOneCommand( string ident )
	{
		var runner = GetOrCreateRunner();
		if ( !runner.IsValid() ) return;

		var entry = ContentCatalog.FindNpc( ident );
		if ( entry is null )
		{
			Log.Warning( $"[Sday.Calib] Unknown NPC ident: '{ident}'" );
			return;
		}

		_ = runner.RunSingleCalibrationAsync( entry );
	}

	[ConCmd( "sday_calibrate_all", Help = "Calibrate all catalog NPCs against baseline zombie and save sday_calibration.json." )]
	public static void CalibrateAllCommand()
	{
		var runner = GetOrCreateRunner();
		if ( !runner.IsValid() ) return;

		_ = runner.RunFullCalibrationAsync();
	}

	private static CalibrationRunner GetOrCreateRunner()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() || !Networking.IsHost )
		{
			Log.Warning( "[Sday.Calib] Calibration must run on the host in an active scene." );
			return null;
		}

		return scene.GetAllComponents<CalibrationRunner>().FirstOrDefault( x => x.IsValid() )
			?? MatchSystem.Current?.GameObject.Components.GetOrCreate<CalibrationRunner>();
	}

	private async Task RunSingleCalibrationAsync( NpcEntry entry )
	{
		var baseline = ContentCatalog.FindNpc( ContentCatalog.BaselineNpcIdent );
		if ( baseline is null ) return;

		var baseScore = await MeasureRawScoreAsync( baseline );
		var targetScore = entry == baseline ? baseScore : await MeasureRawScoreAsync( entry );
		var ratio = baseScore > 0.01f ? Math.Clamp( targetScore / baseScore, 0.2f, 20f ) : entry.ThreatEquivalent;

		ContentCatalog.ApplyCalibratedThreat( entry.Ident, ratio );
		Log.Info( $"[Sday.Calib] {entry.Ident}: raw={targetScore:0.0} vs base={baseScore:0.0} => ThreatEquivalent={ratio:0.00}" );
	}

	private async Task RunFullCalibrationAsync()
	{
		var baseline = ContentCatalog.FindNpc( ContentCatalog.BaselineNpcIdent );
		if ( baseline is null ) return;

		Log.Info( "[Sday.Calib] Starting full catalog calibration..." );
		var baseScore = await MeasureRawScoreAsync( baseline );
		if ( baseScore <= 0.01f )
		{
			Log.Warning( "[Sday.Calib] Baseline score was zero; aborting calibration save." );
			return;
		}

		var results = new Dictionary<string, float>();
		foreach ( var entry in ContentCatalog.Npcs )
		{
			var raw = entry == baseline ? baseScore : await MeasureRawScoreAsync( entry );
			var threat = MathF.Round( Math.Clamp( raw / baseScore, 0.2f, 20f ), 2 );
			ContentCatalog.ApplyCalibratedThreat( entry.Ident, threat );
			results[entry.Ident] = threat;
			Log.Info( $"[Sday.Calib] {entry.Ident,-20} raw={raw,7:0.0}  threat={threat:0.00}" );
		}

		ContentCatalog.SaveCalibrationOverrides( results );
		Log.Info( $"[Sday.Calib] Saved calibration overrides to Data/{ContentCatalog.CalibrationFileName}" );
	}

	private async Task<float> MeasureRawScoreAsync( NpcEntry entry )
	{
		var origin = new Vector3( 0f, 0f, 12f );
		var survival = await MeasureSurvivalSecondsAsync( entry, origin );
		var output = await MeasureDamageOutputAsync( entry, origin );

		// Ensure non-zero floor on output so passive/slow units still produce a meaningful ratio.
		return survival * MathF.Max( 10f, output );
	}

	private async Task<float> MeasureSurvivalSecondsAsync( NpcEntry entry, Vector3 origin )
	{
		var spawnPos = entry.Role == NpcRole.Air ? origin + Vector3.Up * 120f : origin;
		var subject = NpcFactory.SpawnEnemy( Scene, entry, new Transform( spawnPos, Rotation.Identity ), isCalibration: true );
		if ( !subject.IsValid() ) return 1f;

		var damageable = subject.GetComponent<Component.IDamageable>( true );
		var elapsed = 0f;

		while ( elapsed < MaxSurvivalTestSeconds && subject.IsValid() && !subject.IsDestroyed )
		{
			await Task.DelaySeconds( DpsTickSeconds );
			elapsed += DpsTickSeconds;

			if ( !subject.IsValid() || subject.IsDestroyed ) break;

			damageable?.OnDamage( new DamageInfo( ReferenceDps * DpsTickSeconds, GameObject, GameObject )
			{
				Position = subject.WorldPosition + Vector3.Up * 40f
			} );
		}

		if ( subject.IsValid() )
			subject.Destroy();

		return MathF.Max( DpsTickSeconds, elapsed );
	}

	private async Task<float> MeasureDamageOutputAsync( NpcEntry entry, Vector3 origin )
	{
		var dummyGo = Scene.CreateObject();
		dummyGo.Name = "CalibrationDummy";
		dummyGo.WorldPosition = origin;
		var dummyCollider = dummyGo.AddComponent<BoxCollider>();
		dummyCollider.Center = Vector3.Up * 36f;
		dummyCollider.Scale = new Vector3( 36f, 36f, 72f );
		var dummy = dummyGo.AddComponent<CalibrationDummy>();

		var offset = entry.Role == NpcRole.Ranged ? 220f : 52f;
		var spawnPos = origin + Vector3.Forward * offset + (entry.Role == NpcRole.Air ? Vector3.Up * 80f : Vector3.Zero);
		var subject = NpcFactory.SpawnEnemy( Scene, entry, new Transform( spawnPos, Rotation.LookAt( -Vector3.Forward, Vector3.Up ) ), isCalibration: true );

		// Fallback estimate if NPC uses stat overrides directly without attacking non-faction dummy.
		var nominalDps = entry.StatOverrides is { AttackDamage: { } dmg, AttackInterval: { } interval } && interval > 0.05f
			? (dmg / interval) * OutputSampleSeconds
			: 0f;

		var elapsed = 0f;
		while ( elapsed < OutputSampleSeconds && subject.IsValid() && !subject.IsDestroyed )
		{
			await Task.DelaySeconds( 0.25f );
			elapsed += 0.25f;
		}

		var measured = dummy.TotalDamageTaken;
		if ( subject.IsValid() ) subject.Destroy();
		if ( dummyGo.IsValid() ) dummyGo.Destroy();

		return measured > 1f ? measured : MathF.Max( 15f, nominalDps );
	}
}
