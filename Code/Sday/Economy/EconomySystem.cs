using System;
using System.Linq;

namespace Sday;

/// <summary>
/// Host-authoritative economy ledger.
/// Converts ThreatEquivalent kills into split team rewards (70% killer, 30% shared among living teammates).
/// </summary>
[Title( "Sday Economy System" ), Category( "Sday" ), Icon( "payments" )]
public sealed class EconomySystem : Component
{
	private const float KillerShareRatio = 0.70f;

	public static EconomySystem Current =>
		Game.ActiveScene?.GetAllComponents<EconomySystem>().FirstOrDefault( x => x.IsValid() );

	[Sync( SyncFlags.FromHost )] public int TeamEarnedCredits { get; private set; }

	public void ResetForNewMatch()
	{
		if ( !Networking.IsHost ) return;
		TeamEarnedCredits = 0;
	}

	public void AwardKillCredits( HordeAgent victim, in DamageInfo damage )
	{
		if ( !Networking.IsHost || victim is null ) return;

		var totalReward = Math.Max( 10, (int)MathF.Round( victim.ThreatEquivalent * ContentCatalog.BaseRewardPerThreat ) );
		TeamEarnedCredits += totalReward;

		var killer = damage.Attacker?.Root?.GetComponent<SdayPlayer>()
			?? DamageBlame.Find( damage )?.GetComponent<SdayPlayer>();

		var livingPlayers = Scene.GetAllComponents<SdayPlayer>()
			.Where( x => x.IsValid() && x.Player?.IsAlive == true )
			.ToList();

		if ( livingPlayers.Count == 0 ) return;

		if ( killer.IsValid() && livingPlayers.Count == 1 )
		{
			killer.RecordKill( totalReward );
			return;
		}

		if ( killer.IsValid() )
		{
			var killerCut = Math.Max( 1, (int)MathF.Round( totalReward * KillerShareRatio ) );
			var teamPool = Math.Max( 0, totalReward - killerCut );
			var others = livingPlayers.Where( x => x != killer ).ToList();

			killer.RecordKill( killerCut );

			if ( teamPool > 0 && others.Count > 0 )
			{
				var perTeammate = Math.Max( 1, teamPool / others.Count );
				foreach ( var mate in others )
					mate.AddCredits( perTeammate );
			}
			return;
		}

		// Non-player kill fallback: split evenly among living players.
		var share = Math.Max( 1, totalReward / livingPlayers.Count );
		foreach ( var sp in livingPlayers )
			sp.AddCredits( share );
	}
}
