using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Hearthstone_Deck_Tracker;
using Hearthstone_Deck_Tracker.API;
using Hearthstone_Deck_Tracker.Plugins;

namespace HistoryCombatSimulation
{
	public sealed class HistoryCombatSimulationPlugin : IPlugin
	{
		private readonly object _stateSync = new object();
		private readonly CombatHistoryTracker _tracker = new CombatHistoryTracker();
		private readonly BattlegroundsGameAdapter _game = new BattlegroundsGameAdapter();
		private readonly BobsBuddyResultsSource _bobsBuddy = new BobsBuddyResultsSource();
		private readonly HistoryOverlay _overlay = new HistoryOverlay();
		private readonly StatsOverlay _statsOverlay = new StatsOverlay();
		private readonly Stopwatch _attachRetry = Stopwatch.StartNew();
		private readonly Stopwatch _uptime = Stopwatch.StartNew();
		private readonly Stopwatch _missingSimulationPoll = new Stopwatch();
		private readonly Stopwatch _unknownOutcomePoll = new Stopwatch();
		private readonly Stopwatch _lateSimulationWindow = new Stopwatch();
		private readonly Stopwatch _lateSimulationPoll = new Stopwatch();
		private readonly OutcomeRecoveryGate _outcomeRecoveryGate = new OutcomeRecoveryGate();
		private readonly CombatTurnAdvanceGate _combatTurnAdvanceGate = new CombatTurnAdvanceGate();
		private readonly SoloMatchReentryGate _soloMatchReentryGate = new SoloMatchReentryGate();
		private readonly ReconnectGameStartGate _gameStartGate = new ReconnectGameStartGate();
		private PluginSettings _settings = new PluginSettings();
		private CombatStatsStore _stats = new CombatStatsStore();
		private SettingsWindow? _settingsWindow;
		private StatsWindow? _statsWindow;
		private MenuItem? _menu;
		private MenuItem? _enabledMenuItem;
		private MenuItem? _lockMenuItem;
		private volatile bool _loaded;
		private long _loadGeneration;
		private bool? _wasCombat;
		private bool _insideSoloMatch;
		private long _matchEpoch;
		private long? _statsClearedEpoch;
		private CombatSnapshot? _activeSnapshot;
		private bool _activeSnapshotHasReliableStart;
		private bool _observedCombatStart;
		private readonly List<(int Turn, PredamageInfo Hit)> _earlyHits = new();
		private int _friendlyDamageAmount;
		private int _opponentDamageAmount;
		private int? _awaitingDefinitiveResultTurn;
		private long? _awaitingDefinitiveResultEpoch;
		private OutcomeEvidence? _awaitingDefinitiveEvidence;
		private bool _reconnectRecoveryActive;
		private bool _wasReconnect;
		private CombatSnapshot? _pendingUnknownSnapshot;
		private int _pendingFriendlyDamageAmount;
		private int _pendingOpponentDamageAmount;
		private bool _pendingSnapshotStartedMidCombat;
		private int? _lateSimulationTurn;
		private bool? _lastFocusAllowsOverlay;
		private bool? _lastModeAllowsOverlay;
		private double _lastCanvasWidth = double.NaN;
		private double _lastCanvasHeight = double.NaN;
		private bool _trackingEnabled;
		private bool _waitingForNextGameStart;
		private int? _skippedCombatTurn;
		private bool _updateFailureLogged;

		internal bool IsLoaded => _loaded;

		public string Name => "History Combat Simulation";
		public string Description => "Shows an in-memory Battlegrounds combat history using Bob's Buddy results.\n\nGitHub: https://github.com/numbereleven-a/HDT-HistoryCombatSimulation";
		public string ButtonText => "Settings";
		public string Author => "numbereleven-a";
		public Version Version => PluginVersion.Hdt;
		public MenuItem MenuItem => _menu ??= BuildMenu();

		public void OnLoad()
		{
			lock(_stateSync)
			{
				if(_loaded) return;
				try
				{
					_loadGeneration++;
					ResetSessionState();
					_settings = PluginSettings.Load();
					_stats = CombatStatsStore.Load();
					_tracker.SetThresholds(_settings.GetThresholds(), _settings.StrictAnomalies);
					_tracker.Changed += OnHistoryChanged;
					_bobsBuddy.ResultAvailable += OnSimulationResult;
					_overlay.PositionChanged += OnOverlayPositionChanged;
					_overlay.StatisticsRequested += OnStatisticsRequested;
					_statsOverlay.PositionChanged += OnStatsOverlayPositionChanged;
					_statsOverlay.StatisticsRequested += OnStatisticsRequested;
					_trackingEnabled = _settings.Enabled;
					var enabled = _settings.Enabled;
					var lockPosition = _settings.LockOverlayPosition;
					_loaded = true;
					HdtEventBridge.Attach(this);
					InvokeUi(() =>
					{
						if(_enabledMenuItem != null) _enabledMenuItem.IsChecked = enabled;
						if(_lockMenuItem != null) _lockMenuItem.IsChecked = lockPosition;
						_settingsWindow?.Close(); _settingsWindow = null;
						_statsWindow?.Close(); _statsWindow = null;
						_overlay.Detach(); _statsOverlay.Detach();
						TryAttachUiComponents();
					}, sessionOnly: true);
				}
				catch(Exception ex)
				{
					_loaded = false;
					HdtEventBridge.Detach(this);
					_tracker.Changed -= OnHistoryChanged;
					_bobsBuddy.ResultAvailable -= OnSimulationResult;
					_overlay.PositionChanged -= OnOverlayPositionChanged;
					_overlay.StatisticsRequested -= OnStatisticsRequested;
					_statsOverlay.PositionChanged -= OnStatsOverlayPositionChanged;
					_statsOverlay.StatisticsRequested -= OnStatisticsRequested;
					PluginLog.Error("load failed", ex);
				}
			}
		}

		public void OnUnload()
		{
			lock(_stateSync)
			{
				try
				{
					_loaded = false;
					_loadGeneration++;
					HdtEventBridge.Detach(this);
					_tracker.Changed -= OnHistoryChanged;
					_bobsBuddy.ResultAvailable -= OnSimulationResult;
					_overlay.PositionChanged -= OnOverlayPositionChanged;
					_overlay.StatisticsRequested -= OnStatisticsRequested;
					_statsOverlay.PositionChanged -= OnStatsOverlayPositionChanged;
					_statsOverlay.StatisticsRequested -= OnStatisticsRequested;
					_bobsBuddy.Dispose();
					ResetSessionState();
					InvokeUi(() =>
					{
						_settingsWindow?.Close(); _settingsWindow = null;
						_statsWindow?.Close(); _statsWindow = null;
						_overlay.Detach(); _statsOverlay.Detach();
					}, allowUnloaded: true, sessionOnly: true);
					_settings?.Save();
				}
				catch(Exception ex)
				{
					PluginLog.Error("unload failed", ex);
				}
			}
		}

		public void OnButtonPress() => ShowSettings();

		private void ResetSessionState()
		{
			_matchEpoch++;
			_statsClearedEpoch = null;
			_insideSoloMatch = false; _wasCombat = null; _activeSnapshot = null;
			_activeSnapshotHasReliableStart = false; _observedCombatStart = false; _earlyHits.Clear();
			_friendlyDamageAmount = 0; _opponentDamageAmount = 0; _reconnectRecoveryActive = false;
			_wasReconnect = false; _trackingEnabled = false; _waitingForNextGameStart = false; _skippedCombatTurn = null; _updateFailureLogged = false;
			_missingSimulationPoll.Reset(); _attachRetry.Restart();
			StopLateSimulationRecovery(); ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery();
			_combatTurnAdvanceGate.Reset(); _gameStartGate.Reset(); _soloMatchReentryGate.GameStarted();
			_lastFocusAllowsOverlay = null; _lastModeAllowsOverlay = null; _lastCanvasWidth = double.NaN; _lastCanvasHeight = double.NaN;
			_tracker.Unload();
		}

		public void OnUpdate()
		{
			lock(_stateSync) UpdateCore();
		}

		private void UpdateCore()
		{
			if(!_loaded) return;
			try
			{
				if(_attachRetry.ElapsedMilliseconds >= 2000)
				{
					_attachRetry.Restart();
					InvokeUi(TryAttachUiComponents);
				}
				if(!_trackingEnabled || _waitingForNextGameStart) { PumpOverlay(); return; }
				var combat = _game.IsCombatPhase;
				// A late result is bound to the completed turn only. Close that binding
				// before polling once the next combat edge is visible. Pause during an
				// unresolved game start so a new match can never confirm the old turn.
				var lateSimulationAction = LateSimulationRecoveryPolicy.Decide(_lateSimulationTurn.HasValue, _gameStartGate.IsPending, _wasCombat, combat);
				if(lateSimulationAction == LateSimulationRecoveryAction.Stop) StopLateSimulationRecovery();
				else if(lateSimulationAction == LateSimulationRecoveryAction.Poll) PollLateSimulationRecovery();
				var isSoloBattlegrounds = _game.IsSoloBattlegrounds;
				if(!isSoloBattlegrounds && _game.IsUnsupportedActiveMatch && (_gameStartGate.IsPending || _insideSoloMatch && !_tracker.HasRows))
				{
					_gameStartGate.Reset();
					StartMatch(solo: false);
				}
				if(!_soloMatchReentryGate.ShouldTrack(isSoloBattlegrounds))
				{
					PumpOverlay(); return;
				}
				var reconnect = _game.IsReconnect;
				var gameStartDecision = _gameStartGate.Resolve(isSoloBattlegrounds, reconnect, _uptime.ElapsedMilliseconds, _insideSoloMatch);
				if(gameStartDecision == GameStartDecision.Wait) { PumpOverlay(); return; }
				var resuming = gameStartDecision == GameStartDecision.ContinueExistingMatch;
				if(gameStartDecision == GameStartDecision.StartNewMatch || !_insideSoloMatch) StartMatch(solo: true);
				else if(_activeSnapshot != null)
				{
					var turn = _game.Turn;
					if(!combat && CombatTurnBoundary.PastFollowingShop(_activeSnapshot.Turn, turn)
						|| resuming && combat && CombatTurnBoundary.HasAdvanced(_activeSnapshot.Turn, turn))
						FinalizeInterruptedCombat();
				}

				// HDT keeps IsReconnect set on the match, not only on the interrupted combat.
				var justReconnected = resuming || reconnect && !_wasReconnect;
				_wasReconnect = reconnect;
				var enteredCombat = _wasCombat == false && combat;
				if(enteredCombat) { StopLateSimulationRecovery(); _observedCombatStart = true; _skippedCombatTurn = null; }
				if(combat && _wasCombat != true) ClearUnknownOutcomeRecovery();
				if(_activeSnapshot != null && _combatTurnAdvanceGate.ShouldRollOver(_activeSnapshot.Turn, _game.Turn, combat, _uptime.ElapsedMilliseconds)) FinalizeInterruptedCombat();
				if(justReconnected && (combat || _activeSnapshot != null))
				{
					_reconnectRecoveryActive = true;
					if(_activeSnapshot == null) _observedCombatStart = false;
					else
					{
						_missingSimulationPoll.Restart();
						InvokeUi(_bobsBuddy.EnableGuardedRecovery, requireCapture: true);
					}
				}
				if(combat && _activeSnapshot == null && _skippedCombatTurn != _game.Turn) TryBeginCombat();
				if(combat && _activeSnapshot != null && _missingSimulationPoll.ElapsedMilliseconds >= (_reconnectRecoveryActive ? 10000 : 2000)
					&& (!_tracker.ActiveRowHasSimulation || _bobsBuddy.NeedsConfirmation))
				{
					_missingSimulationPoll.Restart();
					InvokeUi(_bobsBuddy.PollRecovery, requireCapture: true);
				}
				if(_wasCombat == true && !combat)
				{
					// A temporary turn advance at the end of combat was not a new combat.
					_bobsBuddy.DiscardEarlyReset();
					FinalizeActiveCombat();
				}
				if(!combat) TryRecoverUnknownOutcome();
				_wasCombat = combat; _updateFailureLogged = false; PumpOverlay();
			}
			catch(Exception ex)
			{
				if(!_updateFailureLogged)
				{
					_updateFailureLogged = true;
					PluginLog.Error("update failed", ex);
				}
				_lastFocusAllowsOverlay = null; _lastModeAllowsOverlay = null; _lastCanvasWidth = double.NaN; _lastCanvasHeight = double.NaN;
				InvokeUi(() => { _overlay.Hide(); _statsOverlay.Hide(); });
			}
		}

		private void StartMatch(bool solo)
		{
			if(_insideSoloMatch) RecordCurrentMatchStats();
			_matchEpoch++; _insideSoloMatch = solo; _wasCombat = null; _activeSnapshot = null;
			_activeSnapshotHasReliableStart = false; _observedCombatStart = false; _earlyHits.Clear();
			_friendlyDamageAmount = 0; _opponentDamageAmount = 0;
			_reconnectRecoveryActive = false; _wasReconnect = false; _skippedCombatTurn = null; _missingSimulationPoll.Reset();
			_combatTurnAdvanceGate.Reset(); StopLateSimulationRecovery();
			_bobsBuddy.StartMatch(_matchEpoch);
			ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery(); _tracker.StartNewMatch();
		}

		private void TryBeginCombat()
		{
			var snapshot = _game.SnapshotCombat(); if(snapshot == null) return;
			var row = _tracker.BeginCombat(snapshot); if(row == null) { _skippedCombatTurn = snapshot.Turn; return; }
			StopLateSimulationRecovery(); ClearUnknownOutcomeRecovery();
			_activeSnapshot = row.Snapshot;
			_activeSnapshotHasReliableStart = _observedCombatStart && !_earlyHits.Exists(hit => hit.Turn == snapshot.Turn || hit.Turn <= 0);
			_friendlyDamageAmount = 0; _opponentDamageAmount = 0; ClearAwaitingDefinitiveResult();
			foreach(var hit in _earlyHits)
				if(hit.Turn == snapshot.Turn) RecordDamage(hit.Hit, snapshot);
			_earlyHits.Clear();
			_missingSimulationPoll.Restart();
			_bobsBuddy.BeginCombat(row.Snapshot.Turn, guardedRecovery: _reconnectRecoveryActive, matchEpoch: _matchEpoch);
		}

		private void FinalizeInterruptedCombat()
		{
			var snapshot = _activeSnapshot; if(snapshot == null) return;
			_bobsBuddy.EndCombat();
			var outcome = CombatOutcomeResolver.ResolveObservedDamage(_friendlyDamageAmount, _opponentDamageAmount, out var damage);
			_tracker.FinalizeCombat(snapshot.Turn, outcome, damage);
			ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery();
			// Hits for the next turn may already be buffered while its transition is confirmed.
			_activeSnapshot = null; _activeSnapshotHasReliableStart = false; _observedCombatStart = false;
			_friendlyDamageAmount = 0; _opponentDamageAmount = 0; _missingSimulationPoll.Reset(); _reconnectRecoveryActive = false;
		}

		private void FinalizeActiveCombat(CombatOutcome? definitiveMatchResult = null)
		{
			var snapshot = _activeSnapshot;
			if(snapshot == null)
			{
				_observedCombatStart = false;
				_reconnectRecoveryActive = false;
				_earlyHits.Clear();
				return;
			}
			var forceUncertain = !_activeSnapshotHasReliableStart;
			var evidence = _game.GetOutcomeEvidence(snapshot, _friendlyDamageAmount, _opponentDamageAmount, forceUncertain || _reconnectRecoveryActive);
			var outcome = CombatOutcomeResolver.Resolve(evidence, definitiveMatchResult);
			var damage = CombatOutcomeResolver.ResolveDamage(outcome, evidence);
			if(!_tracker.ActiveRowHasSimulation || _bobsBuddy.NeedsConfirmation) StartLateSimulationRecovery(snapshot.Turn);
			else _bobsBuddy.EndCombat();
			_tracker.FinalizeCombat(snapshot.Turn, outcome, damage);
			if(!definitiveMatchResult.HasValue && outcome == CombatOutcome.Unknown)
			{
				_awaitingDefinitiveResultTurn = snapshot.Turn;
				_awaitingDefinitiveResultEpoch = _matchEpoch;
				_awaitingDefinitiveEvidence = evidence;
			}
			else ClearAwaitingDefinitiveResult();
			if(_awaitingDefinitiveResultTurn.HasValue)
			{
				_pendingUnknownSnapshot = snapshot;
				_pendingFriendlyDamageAmount = _friendlyDamageAmount;
				_pendingOpponentDamageAmount = _opponentDamageAmount;
				_pendingSnapshotStartedMidCombat = forceUncertain;
				_outcomeRecoveryGate.Reset();
				if(_reconnectRecoveryActive && !forceUncertain) _unknownOutcomePoll.Restart();
				else _unknownOutcomePoll.Reset();
			}
			else ClearUnknownOutcomeRecovery();
			_activeSnapshot = null;
			_activeSnapshotHasReliableStart = false;
			_observedCombatStart = false;
			_earlyHits.Clear();
			_friendlyDamageAmount = 0;
			_opponentDamageAmount = 0;
			_missingSimulationPoll.Reset();
			_reconnectRecoveryActive = false;
		}

		private void TryRecoverUnknownOutcome()
		{
			var snapshot = _pendingUnknownSnapshot; if(snapshot == null || !_unknownOutcomePoll.IsRunning || _unknownOutcomePoll.ElapsedMilliseconds < 10000) return;
			if(CombatTurnBoundary.PastFollowingShop(snapshot.Turn, _game.Turn)) { ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery(); return; }
			_unknownOutcomePoll.Restart();
			var evidence = _game.GetOutcomeEvidence(snapshot, _pendingFriendlyDamageAmount, _pendingOpponentDamageAmount, _pendingSnapshotStartedMidCombat);
			var outcome = CombatOutcomeResolver.Resolve(evidence);
			if(!_outcomeRecoveryGate.TryConfirm(outcome, evidence)) return;
			_tracker.ApplyDefinitiveResult(snapshot.Turn, outcome, CombatOutcomeResolver.ResolveDamage(outcome, evidence)); ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery();
		}

		private void ClearUnknownOutcomeRecovery()
		{
			_pendingUnknownSnapshot = null; _pendingFriendlyDamageAmount = 0; _pendingOpponentDamageAmount = 0; _pendingSnapshotStartedMidCombat = false; _outcomeRecoveryGate.Reset(); _unknownOutcomePoll.Reset();
		}

		private void ClearAwaitingDefinitiveResult()
		{
			_awaitingDefinitiveResultTurn = null; _awaitingDefinitiveResultEpoch = null; _awaitingDefinitiveEvidence = null;
		}

		private void StartLateSimulationRecovery(int turn)
		{
			_lateSimulationTurn = turn; _lateSimulationWindow.Restart(); _lateSimulationPoll.Restart(); _bobsBuddy.BeginPostCombatRecovery();
		}

		private void PollLateSimulationRecovery()
		{
			if(!_lateSimulationTurn.HasValue) return;
			if(_lateSimulationWindow.ElapsedMilliseconds >= 30000 || CombatTurnBoundary.PastFollowingShop(_lateSimulationTurn.Value, _game.Turn)) { StopLateSimulationRecovery(); return; }
			if(_lateSimulationPoll.ElapsedMilliseconds < 2000) return;
			_lateSimulationPoll.Restart(); InvokeUi(PollLateSimulationRecoveryOnUi, requireCapture: true);
		}

		private void PollLateSimulationRecoveryOnUi()
		{
			lock(_stateSync)
			{
				if(!_loaded || !_lateSimulationTurn.HasValue) return;
				var action = LateSimulationRecoveryPolicy.Decide(true, _gameStartGate.IsPending, _wasCombat, _game.IsCombatPhase);
				if(action == LateSimulationRecoveryAction.Stop) StopLateSimulationRecovery();
				else if(action == LateSimulationRecoveryAction.Poll) _bobsBuddy.PollLateRecovery();
			}
		}

		private void StopLateSimulationRecovery()
		{
			_lateSimulationTurn = null; _lateSimulationWindow.Reset(); _lateSimulationPoll.Reset(); _bobsBuddy.EndCombat();
		}

		internal void HandleGameStart()
		{
			lock(_stateSync) HandleGameStartCore();
		}

		private void HandleGameStartCore()
		{
			if(!_loaded) return;
			if(_settings.Enabled && _waitingForNextGameStart) { _waitingForNextGameStart = false; _trackingEnabled = true; }
			if(!_trackingEnabled) return;
			_gameStartGate.Notify(); _soloMatchReentryGate.GameStarted();
		}

		internal void HandleGameEnd()
		{
			lock(_stateSync) HandleGameEndCore();
		}

		private void HandleGameEndCore()
		{
			if(!_loaded) return;
			if(!_trackingEnabled || _waitingForNextGameStart || !_insideSoloMatch || _gameStartGate.IsPending) return;
			ExitSoloMatch(); _soloMatchReentryGate.MatchEnded();
		}

		private void ExitSoloMatch()
		{
			if(_activeSnapshot != null) FinalizeActiveCombat();
			_insideSoloMatch = false; _wasCombat = null; _observedCombatStart = false; _earlyHits.Clear(); _reconnectRecoveryActive = false; _combatTurnAdvanceGate.Reset(); _missingSimulationPoll.Reset(); _unknownOutcomePoll.Reset();
			if(!_awaitingDefinitiveResultTurn.HasValue) ClearUnknownOutcomeRecovery();
			var recorded = RecordCurrentMatchStats();
			var ended = _tracker.EndMatch();
			if(!ended && _tracker.SnapshotRows().Count == 0) RefreshOverlay();
			else if(!ended && recorded) RefreshStatsUiIfActive();
		}

		internal void HandleDefinitiveMatchResult(CombatOutcome outcome)
		{
			lock(_stateSync) HandleDefinitiveMatchResultCore(outcome);
		}

		private void HandleDefinitiveMatchResultCore(CombatOutcome outcome)
		{
			if(!_loaded) return;
			if(!_trackingEnabled || _waitingForNextGameStart || _gameStartGate.IsPending) return;
			if(_insideSoloMatch)
			{
				if(_activeSnapshot != null) FinalizeActiveCombat(outcome);
				else TryApplyAwaitingDefinitiveResult(outcome);
				ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery();
				ExitSoloMatch();
				_soloMatchReentryGate.MatchEnded();
				return;
			}
			if(_tracker.RetainingCompletedMatch && _awaitingDefinitiveResultTurn.HasValue && _awaitingDefinitiveResultEpoch == _matchEpoch)
			{
				TryApplyAwaitingDefinitiveResult(outcome);
				ClearAwaitingDefinitiveResult(); ClearUnknownOutcomeRecovery();
				if(RecordCurrentMatchStats()) RefreshStatsUiIfActive();
			}
		}

		private void TryApplyAwaitingDefinitiveResult(CombatOutcome outcome)
		{
			if(!_awaitingDefinitiveResultTurn.HasValue || _awaitingDefinitiveResultEpoch != _matchEpoch) return;
			var evidence = ResolveDefinitiveMatchEvidence(outcome);
			if(evidence != null)
				_tracker.ApplyDefinitiveResult(_awaitingDefinitiveResultTurn.Value, outcome, CombatOutcomeResolver.ResolveDamage(outcome, evidence));
		}

		private OutcomeEvidence? ResolveDefinitiveMatchEvidence(CombatOutcome outcome)
		{
			if(_pendingUnknownSnapshot != null)
			{
				var currentEvidence = _game.GetOutcomeEvidence(_pendingUnknownSnapshot, _pendingFriendlyDamageAmount, _pendingOpponentDamageAmount, _pendingSnapshotStartedMidCombat);
				if(CombatOutcomeResolver.SupportsDefinitiveMatchResult(outcome, currentEvidence))
					return currentEvidence;
			}
			return _awaitingDefinitiveEvidence != null && CombatOutcomeResolver.SupportsDefinitiveMatchResult(outcome, _awaitingDefinitiveEvidence)
				? _awaitingDefinitiveEvidence
				: null;
		}

		internal void HandleDamage(PredamageInfo info)
		{
			lock(_stateSync) HandleDamageCore(info);
		}

		private void HandleDamageCore(PredamageInfo info)
		{
			if(!_loaded) return;
			if(!_trackingEnabled || _waitingForNextGameStart || _gameStartGate.IsPending || info?.Entity == null || info.Value <= 0) return;
			var turn = _game.Turn;
			if(_activeSnapshot == null || CombatTurnBoundary.HasAdvanced(_activeSnapshot.Turn, turn))
			{
				if(_insideSoloMatch && _game.IsCombatPhase && info.Entity.IsHero) _earlyHits.Add((turn, info));
				return;
			}
			RecordDamage(info, _activeSnapshot);
		}

		private void RecordDamage(PredamageInfo info, CombatSnapshot snapshot)
		{
			// HDT may repeat the same predicted hero-damage event. Combat applies one final
			// hero hit per side, so keep the strongest observation instead of summing duplicates.
			var target = _game.IdentifyDamageTarget(info.Entity, snapshot);
			if(target == DamageTarget.Friendly) _friendlyDamageAmount = Math.Max(_friendlyDamageAmount, info.Value);
			else if(target == DamageTarget.Opponent) _opponentDamageAmount = Math.Max(_opponentDamageAmount, info.Value);
		}

		private void OnSimulationResult(object? sender, SimulationResultEventArgs e)
		{
			lock(_stateSync)
			{
				if(!_loaded || !_trackingEnabled || _waitingForNextGameStart || e.MatchEpoch != _matchEpoch || !_bobsBuddy.IsCurrent(e)) return;
				if(_gameStartGate.IsPending) { _bobsBuddy.ClearPublished(e); return; }
				_tracker.UpdateSimulation(e.Turn, e.Probabilities);
				if(_lateSimulationTurn == e.Turn) StopLateSimulationRecovery();
				if(_tracker.RetainingCompletedMatch && RecordCurrentMatchStats()) RefreshStatsUiIfActive();
			}
		}
		private void OnHistoryChanged(object? sender, EventArgs e)
		{
			lock(_stateSync)
			{
				if(_insideSoloMatch || _tracker.RetainingCompletedMatch)
					RecordCurrentMatchStats();
				RefreshOverlay();
			}
		}
		private void OnOverlayPositionChanged(object? sender, OverlayPositionChangedEventArgs e)
		{
			lock(_stateSync)
			{
				_settings.SetPosition(e.HorizontalOffset, e.VerticalOffset);
				_settingsWindow?.SyncPosition();
				_settings.Save();
			}
		}
		private void OnStatsOverlayPositionChanged(object? sender, OverlayPositionChangedEventArgs e)
		{
			lock(_stateSync)
			{
				_settings.SetStatsPosition(e.HorizontalOffset, e.VerticalOffset);
				_settings.Save();
			}
		}
		private void OnStatisticsRequested(object? sender, EventArgs e) => ShowStatistics();
		private bool RecordCurrentMatchStats()
		{
			if(_settings == null || !_settings.RecordStatistics || _statsClearedEpoch == _matchEpoch) return false;
			if(!_stats.RecordOrUpdateMatch(_matchEpoch, _tracker.SnapshotRows())) return false;
			_stats.Save();
			return true;
		}
		private CombatStatsSummary BuildStatsSummary(PluginSettings settings) =>
			_stats.Summarize(settings.StatsRangeMatches, settings.GetThresholds(), settings.StrictAnomalies, settings.StatsOnlyWinLoss);
		private void RefreshStatsUiIfActive()
		{
			if(_settings == null || !_settings.ShowStatsOverlay && _statsWindow == null) return;
			RefreshOverlay();
		}
		private void RefreshOverlay()
		{
			var settings = _settings.Snapshot();
			var rows = _tracker.SnapshotRows();
			var modeAllowsOverlay = _insideSoloMatch || !_game.IsUnsupportedActiveMatch;
			var hasContentOrPreview = (_insideSoloMatch || _tracker.RetainingCompletedMatch) && modeAllowsOverlay || settings.ShowOverlayPreview;
			var focusAllowsOverlay = !settings.HideWhenHearthstoneNotForeground || User32.IsHearthstoneInForeground();
			var statsShouldShow = (modeAllowsOverlay || settings.ShowOverlayPreview) && focusAllowsOverlay;
			var statsSummary = settings.ShowStatsOverlay || _statsWindow != null ? BuildStatsSummary(settings) : null;
			_lastFocusAllowsOverlay = focusAllowsOverlay; _lastModeAllowsOverlay = modeAllowsOverlay;
			InvokeUi(() =>
			{
				_overlay.Update(rows, settings, hasContentOrPreview && focusAllowsOverlay);
				if(statsSummary != null)
				{
					_statsOverlay.Update(statsSummary, settings, statsShouldShow);
					_statsWindow?.Refresh(statsSummary, settings);
				}
				else _statsOverlay.Hide();
			});
		}

		private void PumpOverlay()
		{
			var focusAllowsOverlay = !_settings.HideWhenHearthstoneNotForeground || User32.IsHearthstoneInForeground();
			var modeAllowsOverlay = _insideSoloMatch || !_game.IsUnsupportedActiveMatch;
			var canvas = Hearthstone_Deck_Tracker.API.Core.OverlayCanvas;
			if(canvas == null) { _lastCanvasWidth = double.NaN; _lastCanvasHeight = double.NaN; return; }
			var width = canvas.ActualWidth; var height = canvas.ActualHeight;
			if(_lastFocusAllowsOverlay == focusAllowsOverlay && _lastModeAllowsOverlay == modeAllowsOverlay && Math.Abs(_lastCanvasWidth - width) < .1 && Math.Abs(_lastCanvasHeight - height) < .1) return;
			_lastFocusAllowsOverlay = focusAllowsOverlay; _lastModeAllowsOverlay = modeAllowsOverlay; _lastCanvasWidth = width; _lastCanvasHeight = height; RefreshOverlay();
		}

		private void TryAttachUiComponents()
		{
			lock(_stateSync)
			{
				// Dispatcher work queued by OnUpdate may run after HDT unloads the
				// plugin. Never reattach either component to a stale plugin instance.
				if(!_loaded) return;
				var overlayAttached = _overlay.Attach();
				var statsOverlayAttached = _statsOverlay.Attach();
				_bobsBuddy.TryAttach();
				if(overlayAttached || statsOverlayAttached) RefreshOverlay();
			}
		}

		private MenuItem BuildMenu()
		{
			var root = new MenuItem { Header = "History Combat Simulation" };
			_enabledMenuItem = new MenuItem { Header = "Enabled", IsCheckable = true, IsChecked = _settings.Enabled };
			_enabledMenuItem.Click += (_, __) =>
			{
				try
				{
					lock(_stateSync) { if(!_loaded) return; _settings.Enabled = _enabledMenuItem.IsChecked; ApplyEnabledState(); _settingsWindow?.SyncMenuOptions(); _settings.Save(); RefreshOverlay(); }
				}
				catch(Exception ex) { PluginLog.Error("menu action failed", ex); }
			};
			var statistics = new MenuItem { Header = "Statistics" }; statistics.Click += (_, __) => ShowStatistics();
			var settings = new MenuItem { Header = "Settings" }; settings.Click += (_, __) => ShowSettings();
			_lockMenuItem = new MenuItem { Header = "Lock overlay position", IsCheckable = true, IsChecked = _settings.LockOverlayPosition };
			_lockMenuItem.Click += (_, __) =>
			{
				try
				{
					lock(_stateSync) { if(!_loaded) return; _settings.LockOverlayPosition = _lockMenuItem.IsChecked; _settingsWindow?.SyncMenuOptions(); _settings.Save(); RefreshOverlay(); }
				}
				catch(Exception ex) { PluginLog.Error("menu action failed", ex); }
			};
			root.Items.Add(_enabledMenuItem); root.Items.Add(_lockMenuItem); root.Items.Add(statistics); root.Items.Add(settings); return root;
		}

		private void ShowStatistics() => InvokeUi(() =>
		{
			lock(_stateSync)
			{
				var settings = _settings.Snapshot();
				var summary = BuildStatsSummary(settings);
				if(_statsWindow != null) { _statsWindow.Refresh(summary, settings); _statsWindow.Activate(); return; }
				_statsWindow = new StatsWindow(summary, settings, OnStatsOptionsChanged, OnStatsResetRequested);
				_statsWindow.Closed += (_, __) => { lock(_stateSync) _statsWindow = null; };
				_statsWindow.Show();
			}
		}, sessionOnly: true);

		private void OnStatsOptionsChanged(int rangeMatches, bool onlyWinLoss, bool showStatsOverlay)
		{
			lock(_stateSync)
			{
				if(!_loaded) return;
				var candidate = _settings.Snapshot();
				candidate.StatsRangeMatches = rangeMatches;
				candidate.StatsOnlyWinLoss = onlyWinLoss;
				candidate.ShowStatsOverlay = showStatsOverlay;
				candidate.Normalize();
				_settings.CopyFrom(candidate);
				_settings.Save();
				_settingsWindow?.SyncStatsOptions();
				RefreshOverlay();
			}
		}

		private void OnStatsResetRequested()
		{
			lock(_stateSync)
			{
				if(!_loaded) return;
				_statsClearedEpoch = _matchEpoch;
				_stats.Clear();
				_stats.Save();
				RefreshOverlay();
			}
		}

		private void ShowSettings() => InvokeUi(() =>
		{
			lock(_stateSync)
			{
				if(_settingsWindow != null) { _settingsWindow.Activate(); return; }
				_settingsWindow = new SettingsWindow(_settings, ApplySettings, Version, ShowStatistics);
				_settingsWindow.Closed += (_, __) => { lock(_stateSync) _settingsWindow = null; };
				_settingsWindow.Show();
			}
		}, sessionOnly: true);
		private void ApplySettings(PluginSettings candidate)
		{
			lock(_stateSync)
			{
				_settings.CopyFrom(candidate);
				ApplySettingsCore();
			}
		}

		private void ApplySettingsCore()
		{
			_settings.Normalize();
			ApplyEnabledState();
			_settings.Save();
			if(_enabledMenuItem != null) _enabledMenuItem.IsChecked = _settings.Enabled;
			if(_lockMenuItem != null) _lockMenuItem.IsChecked = _settings.LockOverlayPosition;
			_tracker.SetThresholds(_settings.GetThresholds(), _settings.StrictAnomalies);
			RefreshOverlay();
		}

		private void ApplyEnabledState()
		{
			if(_settings.Enabled == _trackingEnabled && !_waitingForNextGameStart) return;
			if(!_settings.Enabled)
			{
				_trackingEnabled = false; _waitingForNextGameStart = false;
				if(_activeSnapshot != null) FinalizeInterruptedCombat();
				StopLateSimulationRecovery(); ClearUnknownOutcomeRecovery(); ClearAwaitingDefinitiveResult();
				_wasCombat = null; _insideSoloMatch = false; _skippedCombatTurn = null;
				return;
			}
			_trackingEnabled = false; _waitingForNextGameStart = true;
		}
		private void InvokeUi(Action action, bool allowUnloaded = false, bool sessionOnly = false, bool requireCapture = false)
		{
			long loadGeneration, matchEpoch, captureGeneration;
			lock(_stateSync)
			{
				loadGeneration = _loadGeneration; matchEpoch = _matchEpoch; captureGeneration = _bobsBuddy.Generation;
			}
			Action safeAction = () =>
			{
				try
				{
					lock(_stateSync)
					{
						if(loadGeneration != _loadGeneration || (!_loaded && !allowUnloaded)) return;
						if(!sessionOnly && matchEpoch != _matchEpoch) return;
						if(requireCapture && captureGeneration != _bobsBuddy.Generation) return;
						action();
					}
				}
				catch(Exception ex) { PluginLog.Error("UI action failed", ex); }
			};
			var dispatcher = Application.Current?.Dispatcher;
			if(dispatcher == null || dispatcher.CheckAccess()) safeAction();
			else dispatcher.BeginInvoke(safeAction);
		}
	}
}
