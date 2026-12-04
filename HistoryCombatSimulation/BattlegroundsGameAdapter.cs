using System;
using System.Collections.Generic;
using System.Linq;
using HearthDb.Enums;
using Hearthstone_Deck_Tracker;
using Hearthstone_Deck_Tracker.Hearthstone.Entities;

namespace HistoryCombatSimulation
{
	public sealed class BattlegroundsGameAdapter
	{
		public bool IsSoloBattlegrounds => Core.Game != null && !Core.Game.IsInMenu && Core.Game.IsBattlegroundsSoloMatch && !Core.Game.IsBattlegroundsDuosMatch;
		public bool IsUnsupportedActiveMatch => Core.Game != null && !Core.Game.IsInMenu
			&& (Core.Game.IsBattlegroundsDuosMatch
				|| Core.Game.CurrentGameMode != Hearthstone_Deck_Tracker.Enums.GameMode.None
				&& Core.Game.CurrentGameMode != Hearthstone_Deck_Tracker.Enums.GameMode.All
				&& Core.Game.CurrentGameMode != Hearthstone_Deck_Tracker.Enums.GameMode.Battlegrounds);
		public bool IsCombatPhase => Core.Game?.IsBattlegroundsCombatPhase == true;
		public int Turn => Core.Game?.GetTurnNumber() ?? 0;
		public bool IsReconnect => Core.Game?.CurrentGameStats?.IsReconnect == true;

		public CombatSnapshot? SnapshotCombat()
		{
			var game = Core.Game;
			if(game == null || !TryScanHeroes(game.Entities.Values, out var heroes))
				return null;
			var opponentId = game.PlayerEntity?.GetTag(GameTag.NEXT_OPPONENT_PLAYER_ID) ?? 0;
			if(opponentId <= 0)
				opponentId = game.OpponentEntity?.GetTag(GameTag.PLAYER_ID) ?? 0;
			var opponent = FindHero(heroes, opponentId);
			var friendly = FindHero(heroes, GetLocalPlayerId());
			if(opponent == null || opponentId <= 0)
				return null;
			return new CombatSnapshot(Turn, opponentId, opponent.Id, opponent.CardId ?? string.Empty, IsKnownDefeatedHero(opponent),
				Durability(friendly), Durability(opponent));
		}

		public OutcomeEvidence GetOutcomeEvidence(CombatSnapshot before, int friendlyDamageAmount, int opponentDamageAmount, bool forceUncertain = false, bool allowReconnectRecovery = false)
		{
			var game = Core.Game;
			TryScanHeroes(game?.Entities.Values, out var heroes);
			var friendly = FindHero(heroes, GetLocalPlayerId());
			var opponent = FindHero(heroes, before.OpponentPlayerId);
			var friendlyAfter = Durability(friendly); var opponentAfter = Durability(opponent);
			var uncertain = forceUncertain || IsReconnect && !allowReconnectRecovery || !before.FriendlyDurability.HasValue || !before.OpponentDurability.HasValue || !friendlyAfter.HasValue || !opponentAfter.HasValue;
			return new OutcomeEvidence(before.FriendlyDurability, friendlyAfter, before.OpponentDurability, opponentAfter, friendlyDamageAmount > 0, opponentDamageAmount > 0, uncertain, friendlyDamageAmount, opponentDamageAmount);
		}

		public DamageTarget IdentifyDamageTarget(Entity entity, CombatSnapshot active)
		{
			if(entity == null || !entity.IsHero) return DamageTarget.None;
			var playerId = entity.GetTag(GameTag.PLAYER_ID);
			var localPlayerId = GetLocalPlayerId();
			if(playerId > 0 && localPlayerId > 0 && playerId == localPlayerId) return DamageTarget.Friendly;
			if(playerId > 0 && playerId == active.OpponentPlayerId || active.OpponentEntityId > 0 && entity.Id == active.OpponentEntityId) return DamageTarget.Opponent;
			return DamageTarget.None;
		}

		private static int GetLocalPlayerId()
		{
			var game = Core.Game; if(game == null) return 0;
			var tagged = game.PlayerEntity?.GetTag(GameTag.PLAYER_ID) ?? 0; return tagged > 0 ? tagged : game.Player?.Id ?? 0;
		}

		private static int? Durability(Entity? hero) => hero == null || hero.GetTag(GameTag.HEALTH) <= 0 ? (int?)null : hero.Health + hero.GetTag(GameTag.ARMOR);
		private static bool IsKnownDefeatedHero(Entity hero) => hero.GetTag(GameTag.HEALTH) > 0 && hero.Health <= 0;
		private static bool TryScanHeroes(IEnumerable<Entity>? entities, out Entity[] heroes)
		{
			heroes = Array.Empty<Entity>();
			if(entities == null)
				return false;
			try
			{
				heroes = entities.Where(entity => entity != null && entity.IsHero).ToArray();
				return true;
			}
			catch(InvalidOperationException)
			{
				return false;
			}
		}

		private static Entity? FindHero(IEnumerable<Entity> heroes, int playerId) =>
			playerId <= 0
				? null
				: heroes.Where(hero => hero.GetTag(GameTag.PLAYER_ID) == playerId)
					.OrderByDescending(hero => hero.GetTag(GameTag.PLAYER_LEADERBOARD_PLACE) is > 0 and <= 8)
					.FirstOrDefault();
	}

	public enum DamageTarget { None, Friendly, Opponent }
}
