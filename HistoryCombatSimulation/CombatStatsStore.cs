using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Hearthstone_Deck_Tracker;

namespace HistoryCombatSimulation
{
	public sealed class CombatStatsEntry
	{
		public CombatStatsEntry() { }

		public CombatStatsEntry(double win, double tie, double loss, CombatOutcome outcome)
		{
			Win = win;
			Tie = tie;
			Loss = loss;
			Outcome = outcome;
		}

		[XmlAttribute("w")]
		public double Win { get; set; }

		[XmlAttribute("t")]
		public double Tie { get; set; }

		[XmlAttribute("l")]
		public double Loss { get; set; }

		[XmlAttribute("o")]
		public CombatOutcome Outcome { get; set; }

		internal bool TryToProbabilities(out SimulationProbabilities? probabilities)
		{
			probabilities = null;
			if(Outcome == CombatOutcome.Unknown)
				return false;
			if(!IsFiniteProbability(Win) || !IsFiniteProbability(Tie) || !IsFiniteProbability(Loss) || !(Math.Abs(Win + Tie + Loss - 1d) <= .015))
				return false;
			probabilities = new SimulationProbabilities(Win, Tie, Loss);
			return true;
		}

		private static bool IsFiniteProbability(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= 1;
	}

	public sealed class MatchStatsRecord
	{
		[XmlElement("c")]
		public List<CombatStatsEntry> Combats { get; set; } = new List<CombatStatsEntry>();
	}

	[XmlRoot("CombatStatistics")]
	public sealed class CombatStatsArchive
	{
		[XmlElement("m")]
		public List<MatchStatsRecord> Matches { get; set; } = new List<MatchStatsRecord>();
	}

	public sealed class AnomalyTierBalance
	{
		public AnomalyTierBalance(int lucky, int unlucky)
		{
			Lucky = lucky;
			Unlucky = unlucky;
		}

		public int Lucky { get; }
		public int Unlucky { get; }
		public int Net => Lucky - Unlucky;
	}

	public sealed class CombatStatsSummary
	{
		public CombatStatsSummary(
			int matchCount,
			int totalStoredMatches,
			int combatCount,
			int actualWins,
			int actualTies,
			int actualLosses,
			double expectedWins,
			double expectedTies,
			double expectedLosses,
			AnomalyTierBalance unusual,
			AnomalyTierBalance veryUnusual,
			AnomalyTierBalance extreme)
		{
			MatchCount = matchCount;
			TotalStoredMatches = totalStoredMatches;
			CombatCount = combatCount;
			ActualWins = actualWins;
			ActualTies = actualTies;
			ActualLosses = actualLosses;
			ExpectedWins = expectedWins;
			ExpectedTies = expectedTies;
			ExpectedLosses = expectedLosses;
			Unusual = unusual;
			VeryUnusual = veryUnusual;
			Extreme = extreme;
			Total = new AnomalyTierBalance(unusual.Lucky + veryUnusual.Lucky + extreme.Lucky, unusual.Unlucky + veryUnusual.Unlucky + extreme.Unlucky);
		}

		public int MatchCount { get; }
		public int TotalStoredMatches { get; }
		public int CombatCount { get; }
		public int ActualWins { get; }
		public int ActualTies { get; }
		public int ActualLosses { get; }
		public double ExpectedWins { get; }
		public double ExpectedTies { get; }
		public double ExpectedLosses { get; }
		public AnomalyTierBalance Unusual { get; }
		public AnomalyTierBalance VeryUnusual { get; }
		public AnomalyTierBalance Extreme { get; }
		public AnomalyTierBalance Total { get; }
	}

	public sealed class CombatStatsStore
	{
		public const int MaxStoredMatches = 500;
		private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(CombatStatsArchive));
		private readonly object _sync = new object();
		private readonly List<MatchStatsRecord> _matches = new List<MatchStatsRecord>();
		private readonly string? _defaultPath;
		private long? _lastRecordedMatchEpoch;

		public CombatStatsStore() : this(null) { }
		private CombatStatsStore(string? defaultPath) => _defaultPath = defaultPath;

		public int StoredMatchCount { get { lock(_sync) return _matches.Count; } }

		public static CombatStatsStore Load(string? filePath = null)
		{
			string? path = null;
			try { path = filePath ?? GetDefaultPath(); }
			catch(Exception ex) { PluginLog.Warn("statistics path could not be resolved", ex); }
			var store = new CombatStatsStore(path);
			try
			{
				if(string.IsNullOrEmpty(path) || !File.Exists(path))
					return store;
				using(var stream = File.OpenRead(path))
				{
					var archive = Serializer.Deserialize(stream) as CombatStatsArchive;
					if(archive?.Matches == null)
						return store;
					foreach(var match in archive.Matches)
					{
						var sanitized = SanitizeMatch(match);
						if(sanitized != null)
							store._matches.Add(sanitized);
					}
					store.TrimLocked();
				}
			}
			catch(Exception ex)
			{
				PluginLog.Warn("statistics load failed; starting empty", ex);
			}
			return store;
		}

		public bool RecordOrUpdateMatch(long matchEpoch, IReadOnlyList<CombatRow> rows)
		{
			var record = BuildMatchRecord(rows);
			if(record == null)
				return false;
			lock(_sync)
			{
				if(_lastRecordedMatchEpoch == matchEpoch && _matches.Count > 0)
				{
					if(SameMatch(_matches[_matches.Count - 1], record))
						return false;
					_matches[_matches.Count - 1] = record;
				}
				else
				{
					_matches.Add(record);
					_lastRecordedMatchEpoch = matchEpoch;
					TrimLocked();
				}
			}
			return true;
		}

		public void Clear()
		{
			lock(_sync)
			{
				_matches.Clear();
				_lastRecordedMatchEpoch = null;
			}
		}

		public CombatStatsSummary Summarize(int maxMatches, AnomalyThresholds thresholds, bool strict, bool onlyWinLossFlips)
		{
			MatchStatsRecord[] slice;
			int totalStored;
			lock(_sync)
			{
				totalStored = _matches.Count;
				var take = maxMatches > 0 ? Math.Min(maxMatches, _matches.Count) : _matches.Count;
				var start = _matches.Count - take;
				slice = new MatchStatsRecord[take];
				for(var i = 0; i < take; i++)
					slice[i] = _matches[start + i];
			}
			return SummarizeRecords(slice, totalStored, thresholds, strict, onlyWinLossFlips);
		}

		public void Save(string? filePath = null)
		{
			string? temporaryPath = null;
			try
			{
				CombatStatsArchive snapshot;
				lock(_sync)
				{
					snapshot = new CombatStatsArchive
					{
						Matches = _matches.Select(CloneMatch).ToList()
					};
				}
				var path = filePath ?? _defaultPath;
				if(string.IsNullOrEmpty(path))
					return;
				var directory = Path.GetDirectoryName(path);
				if(string.IsNullOrEmpty(directory))
					return;
				Directory.CreateDirectory(directory);
				temporaryPath = path + ".tmp";
				using(var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
				{
					Serializer.Serialize(stream, snapshot);
					stream.Flush(true);
				}
				if(File.Exists(path)) File.Replace(temporaryPath, path, null);
				else File.Move(temporaryPath, path);
			}
			catch(Exception ex)
			{
				PluginLog.Error("statistics save failed", ex);
				if(temporaryPath != null)
					try { File.Delete(temporaryPath); }
					catch { }
			}
		}

		public static CombatStatsSummary SummarizeRecords(
			IReadOnlyList<MatchStatsRecord> matches,
			int totalStoredMatches,
			AnomalyThresholds thresholds,
			bool strict,
			bool onlyWinLossFlips)
		{
			int combats = 0, actualW = 0, actualT = 0, actualL = 0;
			double expectedW = 0, expectedT = 0, expectedL = 0;
			int uLucky = 0, uUnlucky = 0, vuLucky = 0, vuUnlucky = 0, exLucky = 0, exUnlucky = 0;

			foreach(var match in matches)
			{
				if(match?.Combats == null) continue;
				foreach(var entry in match.Combats)
				{
					if(entry == null || !entry.TryToProbabilities(out var p) || p == null)
						continue;
					combats++;
					expectedW += p.Win;
					expectedT += p.Tie;
					expectedL += p.Loss;
					if(entry.Outcome == CombatOutcome.Win) actualW++;
					else if(entry.Outcome == CombatOutcome.Tie) actualT++;
					else if(entry.Outcome == CombatOutcome.Loss) actualL++;

					var severity = AnomalyClassifier.Classify(entry.Outcome, p, thresholds, strict);
					if(severity == AnomalySeverity.None)
						continue;
					if(!AnomalyClassifier.TryGetExpectedOutcome(p, out var expectedOutcome, out _) || expectedOutcome == entry.Outcome)
						continue;
					if(onlyWinLossFlips && (expectedOutcome == CombatOutcome.Tie || entry.Outcome == CombatOutcome.Tie))
						continue;

					var lucky = OutcomeRank(entry.Outcome) > OutcomeRank(expectedOutcome);
					if(severity == AnomalySeverity.Unusual) { if(lucky) uLucky++; else uUnlucky++; }
					else if(severity == AnomalySeverity.VeryUnusual) { if(lucky) vuLucky++; else vuUnlucky++; }
					else if(severity == AnomalySeverity.Extreme) { if(lucky) exLucky++; else exUnlucky++; }
				}
			}

			return new CombatStatsSummary(
				matches.Count,
				totalStoredMatches,
				combats,
				actualW,
				actualT,
				actualL,
				expectedW,
				expectedT,
				expectedL,
				new AnomalyTierBalance(uLucky, uUnlucky),
				new AnomalyTierBalance(vuLucky, vuUnlucky),
				new AnomalyTierBalance(exLucky, exUnlucky));
		}

		private static int OutcomeRank(CombatOutcome outcome) => outcome == CombatOutcome.Win ? 2 : outcome == CombatOutcome.Tie ? 1 : 0;

		private static bool SameMatch(MatchStatsRecord left, MatchStatsRecord right)
		{
			if(left.Combats.Count != right.Combats.Count)
				return false;
			for(var i = 0; i < left.Combats.Count; i++)
			{
				var a = left.Combats[i];
				var b = right.Combats[i];
				if(a.Outcome != b.Outcome || !a.Win.Equals(b.Win) || !a.Tie.Equals(b.Tie) || !a.Loss.Equals(b.Loss))
					return false;
			}
			return true;
		}

		private static MatchStatsRecord? BuildMatchRecord(IReadOnlyList<CombatRow> rows)
		{
			if(rows == null || rows.Count == 0)
				return null;
			var combats = new List<CombatStatsEntry>();
			foreach(var row in rows)
			{
				if(row == null || !row.IsFinalized || row.Outcome == CombatOutcome.Unknown || row.Probabilities == null)
					continue;
				combats.Add(new CombatStatsEntry(row.Probabilities.Win, row.Probabilities.Tie, row.Probabilities.Loss, row.Outcome));
			}
			return combats.Count > 0 ? new MatchStatsRecord { Combats = combats } : null;
		}

		private static MatchStatsRecord? SanitizeMatch(MatchStatsRecord? match)
		{
			if(match?.Combats == null || match.Combats.Count == 0)
				return null;
			var valid = new List<CombatStatsEntry>();
			foreach(var entry in match.Combats)
			{
				if(entry != null && entry.TryToProbabilities(out _))
					valid.Add(new CombatStatsEntry(entry.Win, entry.Tie, entry.Loss, entry.Outcome));
			}
			return valid.Count > 0 ? new MatchStatsRecord { Combats = valid } : null;
		}

		private static MatchStatsRecord CloneMatch(MatchStatsRecord match) => new MatchStatsRecord
		{
			Combats = match.Combats.Select(c => new CombatStatsEntry(c.Win, c.Tie, c.Loss, c.Outcome)).ToList()
		};

		private void TrimLocked()
		{
			if(_matches.Count > MaxStoredMatches)
				_matches.RemoveRange(0, _matches.Count - MaxStoredMatches);
		}

		private static string GetDefaultPath() => Path.Combine(Config.Instance.ConfigDir, "HistoryCombatSimulation", "stats.xml");
	}
}
