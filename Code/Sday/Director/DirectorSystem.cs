using System;
using System.Collections.Generic;
using System.Linq;

namespace Sday;

/// <summary>
/// L4D2-style AI Director driving Buildup -> Peak -> Relax cycles and the climactic Finale.
/// Sole pressure source in the match; draws enemies strictly by Role slot and ThreatEquivalent budget.
/// </summary>
[Title( "Sday Director System" ), Category( "Sday" ), Icon( "psychology" )]
public sealed class DirectorSystem : Component
{
	public static DirectorSystem Current =>
		Game.ActiveScene?.GetAllComponents<DirectorSystem>().FirstOrDefault( x => x.IsValid() );

	[Property] public DirectorConfig Config { get; set; } = new();

	[Sync( SyncFlags.FromHost )] public DirectorState State { get; private set; } = DirectorState.Idle;
	[Sync( SyncFlags.FromHost )] public float Intensity { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CycleIndex { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public int CyclesBeforeFinale => Config?.CyclesBeforeFinale ?? 3;
	[Sync( SyncFlags.FromHost )] public float StateTimeRemaining { get; private set; }
	[Sync( SyncFlags.FromHost )] public float FinaleProgress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int AliveEnemyCount { get; private set; }
	[Sync( SyncFlags.FromHost )] public float AliveThreat { get; private set; }
	[Sync( SyncFlags.FromHost )] public int TotalKills { get; private set; }
	[Sync( SyncFlags.FromHost )] public string BannerTitle { get; private set; } = "";
	[Sync( SyncFlags.FromHost )] public string BannerSubtitle { get; private set; } = "";
	[Sync( SyncFlags.FromHost )] public int BannerSerial { get; private set; }

	public bool IsShopOpen => State == DirectorState.Relax;

	private readonly Queue<NpcEntry> _spawnQueue = new();
	private float _stateElapsed;
	private float _finaleElapsed;
	private float _nextFinalePulseAt;
	private int _finalePulseIndex;
	private TimeSince _sinceSpawn = 10f;
	private int _nextWaypointIndex;

	public void ResetAndStart()
	{
		if ( !Networking.IsHost ) return;

		Config ??= new DirectorConfig();
		_spawnQueue.Clear();
		Intensity = 0f;
		CycleIndex = 1;
		TotalKills = 0;
		FinaleProgress = 0f;
		_stateElapsed = 0f;
		_finaleElapsed = 0f;
		_nextWaypointIndex = 0;

		EnterRelax( Config.InitialRelaxSeconds, relocateGuard: false, subtitle: "按 [B] 查看商店 · 按 [F] 立即迎战" );
	}

	public void StopDirector()
	{
		if ( !Networking.IsHost ) return;

		_spawnQueue.Clear();
		State = DirectorState.Idle;
		StateTimeRemaining = 0f;
	}

	public void ReportEnemyKilled( HordeAgent agent )
	{
		if ( !Networking.IsHost || agent is null ) return;

		TotalKills++;
		AddIntensity( agent.ThreatEquivalent * Config.IntensityPerKillThreat );
	}

	public void ReportPlayerDamaged( float acceptedDamage, float maxHealth )
	{
		if ( !Networking.IsHost || maxHealth <= 0f ) return;
		AddIntensity( (acceptedDamage / maxHealth) * Config.IntensityPerPlayerDamageRatio );
	}

	public void ReportGuardDamaged( float acceptedDamage, float maxHealth )
	{
		if ( !Networking.IsHost || maxHealth <= 0f ) return;
		AddIntensity( (acceptedDamage / maxHealth) * Config.IntensityPerGuardDamageRatio );
	}

	[Rpc.Host]
	public void RequestSkipRelax()
	{
		if ( State != DirectorState.Relax ) return;
		if ( MatchSystem.Current is not { State: MatchState.Running } ) return;

		StateTimeRemaining = 0f;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( MatchSystem.Current is not { State: MatchState.Running } ) return;

		RefreshAliveMetrics();

		Intensity = MathF.Max( 0f, Intensity - Config.IntensityDecayPerSecond * Time.Delta );
		_stateElapsed += Time.Delta;

		switch ( State )
		{
			case DirectorState.Relax:
				TickRelax();
				break;
			case DirectorState.Buildup:
				TickBuildup();
				break;
			case DirectorState.Peak:
				TickPeak();
				break;
			case DirectorState.Finale:
				TickFinale();
				break;
		}
	}

	private void TickRelax()
	{
		StateTimeRemaining = MathF.Max( 0f, StateTimeRemaining - Time.Delta );
		if ( StateTimeRemaining > 0f ) return;

		if ( CycleIndex > Config.CyclesBeforeFinale )
		{
			EnterFinale();
		}
		else
		{
			EnterBuildup();
		}
	}

	private void TickBuildup()
	{
		StateTimeRemaining = MathF.Max( 0f, Config.MaxBuildupSeconds - _stateElapsed );

		if ( _sinceSpawn >= Config.BuildupSpawnInterval && CanSpawnMore() )
		{
			_sinceSpawn = 0f;
			var budget = Config.BuildupBaseBudget * (1f + (CycleIndex - 1) * 0.25f) * GetPlayerScale();
			EnqueueSlotBudget( NpcRole.Melee, budget, allowTank: false );
			DrainOneQueuedSpawn();
		}

		if ( Intensity >= Config.PeakIntensityThreshold || _stateElapsed >= Config.MaxBuildupSeconds )
		{
			EnterPeak();
		}
	}

	private void TickPeak()
	{
		StateTimeRemaining = MathF.Max( 0f, Config.MaxPeakSeconds - _stateElapsed );

		if ( _spawnQueue.Count > 0 && _sinceSpawn >= Config.PeakSpawnInterval && CanSpawnMore() )
		{
			_sinceSpawn = 0f;
			DrainOneQueuedSpawn();
		}

		var queueEmpty = _spawnQueue.Count == 0;
		var threatCleared = AliveThreat <= Config.PeakClearThreatThreshold;
		var timedOut = _stateElapsed >= Config.MaxPeakSeconds;

		if ( (queueEmpty && threatCleared) || timedOut )
		{
			CycleIndex++;
			var relaxDuration = MathF.Max(
				Config.MinRelaxSeconds,
				Config.BaseRelaxSeconds - (CycleIndex - 2) * Config.RelaxShrinkPerCycle );

			var nextLabel = CycleIndex > Config.CyclesBeforeFinale
				? "终局前最后整备 · 按 [B] 打开商店"
				: "商店已开放 [B] · 守卫准备转移阵地";

			EnterRelax( relaxDuration, relocateGuard: true, subtitle: nextLabel );
		}
	}

	private void TickFinale()
	{
		_finaleElapsed += Time.Delta;
		FinaleProgress = Math.Clamp( _finaleElapsed / Config.FinaleDurationSeconds, 0f, 1f );
		StateTimeRemaining = MathF.Max( 0f, Config.FinaleDurationSeconds - _finaleElapsed );

		if ( _finaleElapsed < Config.FinaleDurationSeconds && _finaleElapsed >= _nextFinalePulseAt )
		{
			_finalePulseIndex++;
			_nextFinalePulseAt += Config.FinalePulseInterval;
			QueueFinalePulse( _finalePulseIndex );
		}

		if ( _spawnQueue.Count > 0 && _sinceSpawn >= Config.PeakSpawnInterval * 0.85f && CanSpawnMore() )
		{
			_sinceSpawn = 0f;
			DrainOneQueuedSpawn();
		}

		var finaleTimerDone = _finaleElapsed >= Config.FinaleDurationSeconds;
		var noRemainingThreats = _spawnQueue.Count == 0 && AliveEnemyCount == 0;

		if ( finaleTimerDone && noRemainingThreats )
		{
			MatchSystem.Current?.NotifyFinaleSurvived();
		}
	}

	private void EnterRelax( float duration, bool relocateGuard, string subtitle )
	{
		_spawnQueue.Clear();
		State = DirectorState.Relax;
		_stateElapsed = 0f;
		StateTimeRemaining = duration;
		Intensity *= 0.35f;

		ShopService.Current?.ResetRelaxQuota();

		if ( relocateGuard )
			RelocateGuardToNextWaypoint();

		PushBanner( "喘息整备期", subtitle );
	}

	private void EnterBuildup()
	{
		_spawnQueue.Clear();
		State = DirectorState.Buildup;
		_stateElapsed = 0f;
		StateTimeRemaining = Config.MaxBuildupSeconds;
		_sinceSpawn = Config.BuildupSpawnInterval;

		PushBanner( $"第 {CycleIndex} 轮 · 蓄压试探", "尸潮正在逼近，保护守卫" );
	}

	private void EnterPeak()
	{
		_spawnQueue.Clear();
		State = DirectorState.Peak;
		_stateElapsed = 0f;
		StateTimeRemaining = Config.MaxPeakSeconds;
		_sinceSpawn = Config.PeakSpawnInterval;

		var totalBudget = (Config.BasePeakBudget + (CycleIndex - 1) * Config.PeakBudgetPerCycle) * GetPlayerScale();
		BuildMixedBurst( totalBudget, includeSupportRoles: CycleIndex >= 2, includeTank: CycleIndex >= 2 );

		PushBanner( $"第 {CycleIndex} 轮 · 尸潮爆发", $"高危威胁来袭 · 预算 {totalBudget:0.0}" );
	}

	private void EnterFinale()
	{
		_spawnQueue.Clear();
		State = DirectorState.Finale;
		_stateElapsed = 0f;
		_finaleElapsed = 0f;
		_finalePulseIndex = 0;
		_nextFinalePulseAt = 0f;
		FinaleProgress = 0f;
		StateTimeRemaining = Config.FinaleDurationSeconds;

		PushBanner( "终局防线 · 最后坚守", "守住守卫直至终局尸潮全部肃清！" );
	}

	private void QueueFinalePulse( int pulseNumber )
	{
		var budget = (Config.FinalePulseBudget + pulseNumber * 2.5f) * GetPlayerScale();
		BuildMixedBurst( budget, includeSupportRoles: true, includeTank: pulseNumber == 1 || pulseNumber >= 3 );
	}

	private void BuildMixedBurst( float totalBudget, bool includeSupportRoles, bool includeTank )
	{
		var remaining = totalBudget;

		if ( includeTank )
		{
			var tank = PickRandomEntry( ContentCatalog.GetTankNpcs() );
			if ( tank is not null && remaining >= tank.ThreatEquivalent * 0.8f )
			{
				_spawnQueue.Enqueue( tank );
				remaining = MathF.Max( 0f, remaining - tank.ThreatEquivalent );
			}
		}

		if ( includeSupportRoles && remaining > 2f )
		{
			var rangedBudget = remaining * 0.22f;
			var airBudget = remaining * 0.20f;
			remaining -= rangedBudget + airBudget;

			EnqueueSlotBudget( NpcRole.Ranged, rangedBudget, allowTank: false );
			EnqueueSlotBudget( NpcRole.Air, airBudget, allowTank: false );
		}

		EnqueueSlotBudget( NpcRole.Melee, remaining, allowTank: false );
	}

	private void EnqueueSlotBudget( NpcRole role, float budget, bool allowTank )
	{
		var pool = ContentCatalog.GetNpcsByRole( role, allowTank ).ToList();
		if ( pool.Count == 0 ) return;

		var minCost = pool.Min( x => x.ThreatEquivalent );
		var safety = 0;

		while ( budget >= minCost * 0.75f && safety++ < 24 )
		{
			var affordable = pool.Where( x => x.ThreatEquivalent <= budget + 0.35f ).ToList();
			var pick = affordable.Count > 0
				? affordable[Random.Shared.Next( affordable.Count )]
				: pool.OrderBy( x => x.ThreatEquivalent ).First();

			_spawnQueue.Enqueue( pick );
			budget -= pick.ThreatEquivalent;
		}
	}

	private void DrainOneQueuedSpawn()
	{
		if ( _spawnQueue.Count == 0 ) return;

		var guard = GuardNpc.Current;
		if ( !guard.IsValid() ) return;

		var entry = _spawnQueue.Dequeue();
		var map = MatchSystem.Current?.ActiveMap ?? ContentCatalog.GetActiveMap( Scene );
		var transform = SpawnPlacement.FindSpawnTransform( Scene, entry.Role, guard.WorldPosition, map, Config );

		NpcFactory.SpawnEnemy( Scene, entry, transform, Config.GuardTargetWeight );
	}

	private void RelocateGuardToNextWaypoint()
	{
		var guard = GuardNpc.Current;
		var map = MatchSystem.Current?.ActiveMap;
		if ( !guard.IsValid() || map?.GuardWaypoints is not { Count: > 1 } waypoints ) return;

		_nextWaypointIndex = (_nextWaypointIndex + 1) % waypoints.Count;
		var target = waypoints[_nextWaypointIndex];
		if ( Scene.NavMesh.IsEnabled && Scene.NavMesh.GetClosestPoint( target ) is { } navTarget )
			target = navTarget;

		guard.CommandRoamTo( target, _nextWaypointIndex );
	}

	private void RefreshAliveMetrics()
	{
		var count = 0;
		var threat = 0f;

		foreach ( var agent in Scene.GetAllComponents<HordeAgent>() )
		{
			if ( !agent.IsValid() || !agent.IsAlive || agent.IsCalibrationSubject ) continue;
			count++;
			threat += agent.ThreatEquivalent;
		}

		AliveEnemyCount = count;
		AliveThreat = threat;
	}

	private bool CanSpawnMore() =>
		AliveEnemyCount < Config.MaxAliveEnemies && AliveThreat < Config.MaxAliveThreat;

	private float GetPlayerScale()
	{
		var players = Math.Max( 1, MatchSystem.Current?.TotalPlayerCount ?? 1 );
		return 1f + (players - 1) * 0.38f;
	}

	private void AddIntensity( float delta )
	{
		if ( delta <= 0f ) return;
		Intensity = Math.Clamp( Intensity + delta, 0f, 1f );
	}

	private void PushBanner( string title, string subtitle )
	{
		BannerTitle = title;
		BannerSubtitle = subtitle;
		BannerSerial++;
	}

	private static NpcEntry PickRandomEntry( IEnumerable<NpcEntry> entries )
	{
		var list = entries.ToList();
		return list.Count > 0 ? list[Random.Shared.Next( list.Count )] : null;
	}
}
