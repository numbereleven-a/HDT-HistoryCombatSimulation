using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Hearthstone_Deck_Tracker.Hearthstone;
using Hearthstone_Deck_Tracker.Utility.Assets;
using Hearthstone_Deck_Tracker.Utility.Extensions;
using HdtApi = Hearthstone_Deck_Tracker.API.Core;

namespace HistoryCombatSimulation
{
	public sealed class HistoryOverlay
	{
		private readonly Canvas _layer = new Canvas { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		private readonly SolidColorBrush _background = new SolidColorBrush(Color.FromArgb(224, 18, 20, 23));
		private readonly SolidColorBrush _headerBackground = new SolidColorBrush(Colors.Transparent);
		private readonly ScaleTransform _scaleTransform = new ScaleTransform(1, 1);
		private readonly Border _visual;
		private readonly StackPanel _content = new StackPanel();
		private readonly Border _header = new Border { CornerRadius = new CornerRadius(3) };
		private readonly TextBlock _title = Text("COMBAT HISTORY", 13, FontWeights.Bold);
		private readonly Button _statsButton = new Button { Content = "\u03A3", Width = 21, Height = 18, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Open Combat Statistics" };
		private readonly Button _collapse = new Button { Content = "−", Width = 21, Height = 18, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Collapse" };
		private readonly TextBlock _summary = Text(string.Empty, 11, FontWeights.Normal);
		private readonly Grid _columns = new Grid { Height = 18 };
		private readonly TextBlock _older = Text(string.Empty, 10, FontWeights.Normal);
		private readonly StackPanel _rows = new StackPanel();
		private readonly ScrollBar _scroll = new ScrollBar { Orientation = Orientation.Vertical, Width = 8, Minimum = 0, SmallChange = 1, LargeChange = 5, Visibility = Visibility.Collapsed };
		private readonly Dictionary<long, RowVisual> _rowVisuals = new Dictionary<long, RowVisual>();
		private HistoryLayout? _layout;
		private bool? _showDamageColumn;
		private bool? _showHeroColumn;
		private IReadOnlyList<CombatRow> _lastRows = Array.Empty<CombatRow>();
		private PluginSettings? _lastSettings;
		private bool _attached;
		private Canvas? _canvas;
		private bool _changingScroll;
		private int _lastRowCount;
		private int? _visibleRows;
		private readonly IReadOnlyList<CombatRow> _previewRows = CreatePreviewRows();
		private bool _dragging;
		private bool _dragMoved;
		private Point _dragStart;
		private double _dragLeft;
		private double _dragTop;
		private bool _collapsed;
		private double _normalExpandedWidth = double.NaN;
		private double _compactCollapsedLeft = double.NaN;
		private bool _hasAppliedPosition;
		private OverlaySide _appliedSide;
		private HistoryLayout _appliedLayout;
		private double _appliedScale;
		private bool _appliedShowDamageColumn;
		private bool _appliedShowHeroColumn;
		private bool _appliedShowMatchSummary;
		private double _appliedHorizontalOffset;
		private double _appliedVerticalOffset;
		private double _appliedCanvasWidth = double.NaN;
		public event EventHandler<OverlayPositionChangedEventArgs>? PositionChanged;
		public event EventHandler? StatisticsRequested;

		public HistoryOverlay()
		{
			_visual = new Border { Background = _background, CornerRadius = new CornerRadius(5), Padding = new Thickness(7), IsHitTestVisible = true };
			_header.ToolTip = "Anomaly markers appear when the most likely result did not happen: ! above 50%, !! at least 80%, !!! at least 95% expected probability by default.";
			var headerContent = new DockPanel();
			DockPanel.SetDock(_collapse, Dock.Right);
			DockPanel.SetDock(_statsButton, Dock.Right);
			headerContent.Children.Add(_collapse);
			headerContent.Children.Add(_statsButton);
			headerContent.Children.Add(_title);
			_header.Background = _headerBackground; _header.Child = headerContent; _content.Children.Add(_header); _content.Children.Add(_summary); _content.Children.Add(_columns); _content.Children.Add(_older); _content.Children.Add(_rows);
			_visual.Child = _content; _layer.Children.Add(_visual); _layer.Children.Add(_scroll);
			_scroll.ValueChanged += (_, __) => { if(!_changingScroll && _lastSettings != null) RenderViewport(_lastRows, _lastSettings); };
			_visual.MouseLeftButtonDown += BeginDrag; _visual.MouseMove += Drag; _visual.MouseLeftButtonUp += EndDrag; _visual.LostMouseCapture += (_, __) => FinishDrag(releaseCapture: false);
			_statsButton.Click += (_, __) => StatisticsRequested?.Invoke(this, EventArgs.Empty);
			_collapse.Click += (_, __) => ToggleCollapsed();
		}

		public bool Attach()
		{
			var canvas = HdtApi.OverlayCanvas;
			if(canvas == null)
				return false;
			if(_attached && ReferenceEquals(_canvas, canvas) && canvas.Children.Contains(_layer))
				return false;
			_canvas?.Children.Remove(_layer);
			if(!canvas.Children.Contains(_layer))
				canvas.Children.Add(_layer);
			OverlayExtensions.SetIsOverlayHitTestVisible(_scroll, true);
			OverlayExtensions.SetIsOverlayHitTestVisible(_statsButton, true);
			OverlayExtensions.SetIsOverlayHitTestVisible(_collapse, true);
			OverlayExtensions.SetIsOverlayHoverVisible(_visual, true);
			_canvas = canvas;
			_attached = true;
			return true;
		}

		public void Detach()
		{
			if(!_attached)
				return;
			_dragging = false;
			_dragMoved = false;
			if(_visual.IsMouseCaptured) _visual.ReleaseMouseCapture();
			OverlayExtensions.SetIsOverlayHitTestVisible(_scroll, false);
			OverlayExtensions.SetIsOverlayHitTestVisible(_statsButton, false);
			OverlayExtensions.SetIsOverlayHitTestVisible(_collapse, false);
			OverlayExtensions.SetIsOverlayHitTestVisible(_visual, false);
			OverlayExtensions.SetIsOverlayHoverVisible(_visual, false);
			_canvas?.Children.Remove(_layer);
			_changingScroll = true;
			_scroll.Value = 0;
			_changingScroll = false;
			_lastRowCount = 0;
			_visibleRows = null;
			_normalExpandedWidth = double.NaN;
			_compactCollapsedLeft = double.NaN;
			_appliedCanvasWidth = double.NaN;
			_rows.Children.Clear();
			_rowVisuals.Clear();
			_lastRows = Array.Empty<CombatRow>();
			_lastSettings = null;
			_layer.Visibility = Visibility.Collapsed;
			_canvas = null;
			_attached = false;
			_hasAppliedPosition = false;
		}

		public void Hide() => _layer.Visibility = Visibility.Collapsed;

		public void Update(IReadOnlyList<CombatRow> rows, PluginSettings settings, bool shouldShow)
		{
			if(!_attached || !settings.Enabled || !shouldShow) { Hide(); return; }
			var previousLeft = Canvas.GetLeft(_layer);
			var previousTop = Canvas.GetTop(_layer);
			var positionInputChanged = !_hasAppliedPosition
				|| _appliedSide != settings.Side
				|| _appliedLayout != settings.Layout
				|| Math.Abs(_appliedScale - settings.Scale) >= .001
				|| _appliedShowDamageColumn != settings.ShowDamageColumn
				|| _appliedShowHeroColumn != settings.ShowHeroColumn
				|| _appliedShowMatchSummary != settings.ShowMatchSummary
				|| Math.Abs(_appliedHorizontalOffset - settings.HorizontalOffset) >= .01
				|| Math.Abs(_appliedVerticalOffset - settings.VerticalOffset) >= .01;
			var canvasWidth = _canvas?.ActualWidth ?? double.NaN;
			var canvasWidthUnchanged = IsFinite(canvasWidth) && Math.Abs(_appliedCanvasWidth - canvasWidth) < .1;
			var preview = rows.Count == 0 && settings.ShowOverlayPreview;
			if(rows.Count == 0 && !preview)
			{
				_lastRowCount = 0;
				_visibleRows = null;
				_changingScroll = true;
				_scroll.Value = 0;
				_changingScroll = false;
				_rows.Children.Clear();
				_rowVisuals.Clear();
				_lastRows = Array.Empty<CombatRow>();
				_lastSettings = null;
				Hide();
				return;
			}
			var displayRows = preview ? _previewRows : rows;
			settings.Normalize(); _lastRows = displayRows; _lastSettings = settings;
			ApplyLayoutDensity(settings.Layout);
			_header.ToolTip = settings.StrictAnomalies ? "Strict anomalies: one unique most likely result did not happen. ! for any miss, !! from 80%, !!! from 95%. Equal highest chances are not marked." : "Anomaly markers appear when the most likely result did not happen: ! above the configured light threshold, !! above the strong threshold, !!! above the extreme threshold.";
			if(preview)
				foreach(var row in displayRows) row.Anomaly = AnomalyClassifier.Classify(row.Outcome, row.Probabilities, settings.GetThresholds(), settings.StrictAnomalies);
			var currentRowIdentities = new HashSet<long>(displayRows.Select(row => row.Identity));
			var containsStaleRows = _rowVisuals.Keys.Any(existing => !currentRowIdentities.Contains(existing));
			if(_layout != settings.Layout || _showDamageColumn != settings.ShowDamageColumn || _showHeroColumn != settings.ShowHeroColumn || containsStaleRows)
			{
				if(_layout != settings.Layout || _showDamageColumn != settings.ShowDamageColumn || _showHeroColumn != settings.ShowHeroColumn)
					_normalExpandedWidth = double.NaN;
				_layout = settings.Layout; _showDamageColumn = settings.ShowDamageColumn; _showHeroColumn = settings.ShowHeroColumn; _rows.Children.Clear(); _rowVisuals.Clear(); ConfigureColumnHeader(settings.Layout, settings.ShowHeroColumn, settings.ShowDamageColumn);
			}
			foreach(var row in displayRows)
			{
				if(!_rowVisuals.TryGetValue(row.Identity, out var visual))
				{
					visual = new RowVisual(settings.Layout, settings.ShowHeroColumn, settings.ShowDamageColumn); _rowVisuals.Add(row.Identity, visual); _rows.Children.Add(visual.Grid);
				}
				visual.Update(row, settings);
			}
			_title.Text = preview ? "COMBAT HISTORY   PREVIEW" : "COMBAT HISTORY";
			_summary.Visibility = settings.ShowMatchSummary && settings.Layout == HistoryLayout.Normal ? Visibility.Visible : Visibility.Collapsed;
			if(settings.ShowMatchSummary && settings.Layout == HistoryLayout.Normal)
			{
				var s = AnomalyClassifier.Summarize(displayRows);
				_summary.Text = string.Format(CultureInfo.CurrentCulture, "N {0}   ACTUAL / EXPECTED   W {1}/{2:0.0}   T {3}/{4:0.0}   L {5}/{6:0.0}", s.SampleSize, s.ActualWins, s.ExpectedWins, s.ActualTies, s.ExpectedTies, s.ActualLosses, s.ExpectedLosses);
			}
			var wasAtNewest = Math.Abs(_scroll.Value - _scroll.Maximum) < .5;
			_changingScroll = true; _scroll.Maximum = Math.Max(0, displayRows.Count - settings.VisibleRows); _scroll.ViewportSize = settings.VisibleRows;
			if(HistoryViewportPolicy.ShouldScrollToNewest(_lastRowCount, displayRows.Count, _visibleRows, settings.VisibleRows, wasAtNewest)) _scroll.Value = _scroll.Maximum;
			_scroll.Visibility = displayRows.Count > settings.VisibleRows ? Visibility.Visible : Visibility.Collapsed; _changingScroll = false;
			_lastRowCount = displayRows.Count; _visibleRows = settings.VisibleRows;
			ApplyCollapsedWidth(settings);
			RenderViewport(displayRows, settings);
			if(!_collapsed && settings.Layout == HistoryLayout.Normal)
				_normalExpandedWidth = _visual.DesiredSize.Width;
			if(IsFinite(previousLeft) && (_dragging || settings.Layout == HistoryLayout.Compact && !positionInputChanged && canvasWidthUnchanged))
				PreserveTopLeft(settings, previousLeft, previousTop);
			else
				Position(settings);
			if(!_dragging && _collapsed && settings.Layout == HistoryLayout.Compact)
			{
				if(positionInputChanged || !canvasWidthUnchanged || !IsFinite(_compactCollapsedLeft))
					_compactCollapsedLeft = Canvas.GetLeft(_layer);
				else
					Canvas.SetLeft(_layer, _compactCollapsedLeft);
			}
			RememberAppliedPosition(settings);
			ApplyInteraction(settings); ApplyBackground(settings); _layer.Opacity = settings.Opacity; _scaleTransform.ScaleX = settings.Scale; _scaleTransform.ScaleY = settings.Scale; _layer.RenderTransform = _scaleTransform; _layer.Visibility = Visibility.Visible;
		}

		private void ApplyBackground(PluginSettings settings)
		{
			var opacity = (byte)Math.Round(settings.BackgroundOpacity * 255);
			_background.Color = Color.FromArgb(settings.BackgroundMode == OverlayBackgroundMode.Full ? opacity : (byte)0, 18, 20, 23);
			_headerBackground.Color = Color.FromArgb(settings.BackgroundMode == OverlayBackgroundMode.Header ? opacity : (byte)0, 18, 20, 23);
		}

		private void ApplyLayoutDensity(HistoryLayout layout)
		{
			var metrics = OverlayLayoutMetrics.For(layout);
			var compact = layout == HistoryLayout.Compact;
			_visual.Padding = compact ? new Thickness(metrics.Padding, 1, metrics.Padding, metrics.Padding) : new Thickness(metrics.Padding);
			_title.FontSize = metrics.TitleFontSize;
			_title.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
			_statsButton.Width = metrics.CollapseWidth;
			_statsButton.Height = metrics.CollapseHeight;
			_statsButton.FontSize = compact ? 8 : 11;
			_statsButton.Margin = new Thickness(compact ? 0 : 5, 0, 0, 0);
			_collapse.Width = metrics.CollapseWidth;
			_collapse.Height = metrics.CollapseHeight;
			_collapse.FontSize = compact ? 8 : 12;
			_collapse.Margin = new Thickness(compact ? 2 : 3, 0, 0, 0);
			_header.Height = compact ? metrics.CollapseHeight : double.NaN;
			_columns.Height = metrics.HeaderHeight;
			_older.FontSize = layout == HistoryLayout.Compact ? 9 : 10;
		}

		private void PreserveTopLeft(PluginSettings settings, double left, double top)
		{
			var canvas = _canvas;
			if(canvas == null || canvas.ActualWidth <= 0)
				return;
			Canvas.SetLeft(_layer, left);
			Canvas.SetTop(_layer, IsFinite(top) ? top : settings.VerticalOffset);
			// This is a transient geometry correction. Persisting a derived right-side
			// offset here makes small startup-size differences accumulate across sessions.
			// Only an explicit drag or settings change is allowed to modify the saved offset.
		}

		private void RememberAppliedPosition(PluginSettings settings)
		{
			_hasAppliedPosition = true;
			_appliedSide = settings.Side;
			_appliedLayout = settings.Layout;
			_appliedScale = settings.Scale;
			_appliedShowDamageColumn = settings.ShowDamageColumn;
			_appliedShowHeroColumn = settings.ShowHeroColumn;
			_appliedShowMatchSummary = settings.ShowMatchSummary;
			_appliedHorizontalOffset = settings.HorizontalOffset;
			_appliedVerticalOffset = settings.VerticalOffset;
			_appliedCanvasWidth = _canvas?.ActualWidth ?? double.NaN;
		}

		private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

		private void RenderViewport(IReadOnlyList<CombatRow> rows, PluginSettings settings)
		{
			var start = Math.Max(0, Math.Min((int)Math.Round(_scroll.Value), Math.Max(0, rows.Count - settings.VisibleRows)));
			var end = Math.Min(rows.Count, start + settings.VisibleRows);
			for(var i = 0; i < rows.Count; i++)
				if(_rowVisuals.TryGetValue(rows[i].Identity, out var visual))
					visual.Grid.Visibility = i >= start && i < end ? Visibility.Visible : Visibility.Collapsed;
			var newer = rows.Count - end;
			_older.Visibility = start > 0 || newer > 0 ? Visibility.Visible : Visibility.Collapsed;
			_older.Text = start > 0 && newer > 0 ? "+" + start + " older  •  +" + newer + " newer" : start > 0 ? "+" + start + " older" : newer > 0 ? "+" + newer + " newer" : string.Empty;
			ApplyCollapsedVisibility(settings);
			// Child visibility and column changes can still be queued when we measure the border.
			(_header.Child as UIElement)?.InvalidateMeasure();
			_header.InvalidateMeasure();
			_content.InvalidateMeasure();
			_visual.InvalidateMeasure();
			_visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			Canvas.SetLeft(_scroll, _visual.DesiredSize.Width + 2); Canvas.SetTop(_scroll, 4); _scroll.Height = Math.Max(20, _visual.DesiredSize.Height - 8);
			_layer.Width = _visual.DesiredSize.Width + (_scroll.Visibility == Visibility.Visible ? 10 : 0); _layer.Height = _visual.DesiredSize.Height;
		}

		private void Position(PluginSettings settings)
		{
			var canvas = _canvas;
			if(canvas == null)
				return;
			var width = canvas.ActualWidth;
			if(width <= 0)
				return;
			_visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			var scaledWidth = (_visual.DesiredSize.Width + (_scroll.Visibility == Visibility.Visible ? 10 : 0)) * settings.Scale;
			var left = settings.Side == OverlaySide.Left ? settings.HorizontalOffset : width - scaledWidth - settings.HorizontalOffset;
			if(_collapsed && settings.Layout == HistoryLayout.Compact)
			{
				var metrics = OverlayLayoutMetrics.For(HistoryLayout.Compact);
				left = OverlayPositionPolicy.CompactCollapsedLeftFromHorizontalOffset(
					settings.Side,
					width,
					CompactExpandedWidth(settings),
					CompactExpandedExtraWidth(settings, _lastRows.Count),
					metrics.CompactCollapsedWidth,
					settings.Scale,
					settings.HorizontalOffset);
			}
			Canvas.SetLeft(_layer, left); Canvas.SetTop(_layer, settings.VerticalOffset);
		}

		private void ApplyInteraction(PluginSettings settings)
		{
			var unlocked = !settings.LockOverlayPosition; _visual.IsHitTestVisible = true; _visual.Cursor = unlocked ? Cursors.SizeAll : Cursors.Arrow; OverlayExtensions.SetIsOverlayHitTestVisible(_visual, unlocked);
		}

		private void BeginDrag(object sender, MouseButtonEventArgs e)
		{
			var canvas = _canvas;
			if(canvas == null || _lastSettings == null || _lastSettings.LockOverlayPosition || _collapse.IsMouseOver || _statsButton.IsMouseOver)
				return;
			var dragLeft = Canvas.GetLeft(_layer);
			var dragTop = Canvas.GetTop(_layer);
			if(!IsFinite(dragLeft) || !IsFinite(dragTop))
				return;
			_dragging = true;
			_dragMoved = false;
			_dragStart = e.GetPosition(canvas);
			_dragLeft = dragLeft;
			_dragTop = dragTop;
			_visual.CaptureMouse();
			e.Handled = true;
		}

		private void ToggleCollapsed()
		{
			var left = Canvas.GetLeft(_layer);
			var top = Canvas.GetTop(_layer);
			_visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			var compact = _lastSettings?.Layout == HistoryLayout.Compact;
			var expandingCompact = _collapsed && compact;
			var compactTargetLeft = left;
			if(compact && _lastSettings != null && IsFinite(left))
			{
				var metrics = OverlayLayoutMetrics.For(HistoryLayout.Compact);
				compactTargetLeft = OverlayPositionPolicy.CompactLeftAfterToggle(
					left,
					CompactExpandedWidth(_lastSettings),
					metrics.CompactCollapsedWidth,
					_lastSettings.Scale,
					collapsing: !_collapsed);
			}
			if(!_collapsed)
			{
				if(_lastSettings?.Layout == HistoryLayout.Normal)
					_normalExpandedWidth = _visual.DesiredSize.Width;
				else if(compact && IsFinite(compactTargetLeft))
					_compactCollapsedLeft = compactTargetLeft;
				_collapsed = true;
				ApplyCollapsedWidth(_lastSettings);
			}
			else { _collapsed = false; _visual.Width = double.NaN; }
			_collapse.Content = _collapsed ? "+" : "−"; _collapse.ToolTip = _collapsed ? "Expand" : "Collapse";
			if(_lastSettings != null && _lastRows.Count > 0)
			{
				RenderViewport(_lastRows, _lastSettings);
				if(!compact && !_collapsed)
					Position(_lastSettings);
				else if(expandingCompact && IsFinite(compactTargetLeft))
					Canvas.SetLeft(_layer, compactTargetLeft);
				else if(compact && IsFinite(_compactCollapsedLeft))
					Canvas.SetLeft(_layer, _compactCollapsedLeft);
				else if(IsFinite(left))
					Canvas.SetLeft(_layer, left);
				else Position(_lastSettings);
				if(IsFinite(top)) Canvas.SetTop(_layer, top);
			}
			if(expandingCompact)
				_compactCollapsedLeft = double.NaN;
		}

		private void ApplyCollapsedWidth(PluginSettings? settings)
		{
			if(!_collapsed || settings == null || !OverlayPositionPolicy.PreserveExpandedWidthWhenCollapsed(settings.Layout))
			{
				_visual.Width = double.NaN;
				return;
			}
			if(!double.IsNaN(_normalExpandedWidth) && !double.IsInfinity(_normalExpandedWidth))
				_visual.Width = _normalExpandedWidth;
		}

		private void ApplyCollapsedVisibility(PluginSettings settings)
		{
			var compactCollapsed = _collapsed && settings.Layout == HistoryLayout.Compact;
			_statsButton.Visibility = compactCollapsed ? Visibility.Collapsed : Visibility.Visible;
			_collapse.Margin = new Thickness(compactCollapsed ? 0 : settings.Layout == HistoryLayout.Compact ? 2 : 3, 0, 0, 0);
			_rows.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible; _columns.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
			_summary.Visibility = !_collapsed && settings.ShowMatchSummary && settings.Layout == HistoryLayout.Normal ? Visibility.Visible : Visibility.Collapsed;
			if(_collapsed) _older.Visibility = Visibility.Collapsed;
			_scroll.Visibility = !_collapsed && _lastRows.Count > settings.VisibleRows ? Visibility.Visible : Visibility.Collapsed;
		}

		private void Drag(object sender, MouseEventArgs e)
		{
			var canvas = _canvas;
			if(!_dragging || _lastSettings == null || canvas == null || e.LeftButton != MouseButtonState.Pressed)
				return;
			var current = e.GetPosition(canvas); var left = _dragLeft + current.X - _dragStart.X; var top = _dragTop + current.Y - _dragStart.Y;
			Canvas.SetLeft(_layer, left); Canvas.SetTop(_layer, top);
			if(_collapsed && _lastSettings.Layout == HistoryLayout.Compact)
				_compactCollapsedLeft = left;
			_dragMoved = true;
			e.Handled = true;
		}

		private void EndDrag(object sender, MouseButtonEventArgs e)
		{
			if(!_dragging) return;
			FinishDrag(releaseCapture: true);
			e.Handled = true;
		}

		private void FinishDrag(bool releaseCapture)
		{
			if(!_dragging) return;
			_dragging = false;
			if(releaseCapture && _visual.IsMouseCaptured) _visual.ReleaseMouseCapture();
			if(!_dragMoved) return;
			_dragMoved = false;
			var canvas = _canvas;
			if(canvas == null || _lastSettings == null) return;
			// A history update may have replaced the settings snapshot since the last mouse move.
			var left = Canvas.GetLeft(_layer);
			var top = Canvas.GetTop(_layer);
			var scaledWidth = _layer.Width * _lastSettings.Scale;
			var horizontalOffset = OverlayPositionPolicy.HorizontalOffsetFromLeft(_lastSettings.Side, canvas.ActualWidth, scaledWidth, left);
			if(_collapsed && _lastSettings.Layout == HistoryLayout.Compact)
			{
				var metrics = OverlayLayoutMetrics.For(HistoryLayout.Compact);
				horizontalOffset = OverlayPositionPolicy.CompactDragHorizontalOffset(
					_lastSettings.Side,
					canvas.ActualWidth,
					CompactExpandedWidth(_lastSettings),
					CompactExpandedExtraWidth(_lastSettings, _lastRows.Count),
					metrics.CompactCollapsedWidth,
					_lastSettings.Scale,
					left);
			}
			_lastSettings.SetPosition(horizontalOffset, top);
			_lastSettings.Normalize();
			PositionChanged?.Invoke(this, new OverlayPositionChangedEventArgs(_lastSettings.HorizontalOffset, _lastSettings.VerticalOffset));
		}

		private void ConfigureColumnHeader(HistoryLayout layout, bool showHero, bool showDamage)
		{
			_columns.Children.Clear(); _columns.ColumnDefinitions.Clear();
			var metrics = OverlayLayoutMetrics.For(layout);
			var column = 0; AddHeaderColumn("#", metrics.TurnWidth, column++, metrics.HeaderFontSize);
			if(showHero) AddHeaderColumn("HERO", metrics.HeroWidth, column++, metrics.HeaderFontSize);
			if(layout == HistoryLayout.Normal)
			{
				AddHeaderColumn("WIN", metrics.ProbabilityWidth, column++, metrics.HeaderFontSize); AddHeaderColumn("TIE", metrics.ProbabilityWidth, column++, metrics.HeaderFontSize); AddHeaderColumn("LOSS", metrics.ProbabilityWidth, column++, metrics.HeaderFontSize);
			}
			else AddHeaderColumn("W/T/L", metrics.ProbabilityWidth, column++, metrics.HeaderFontSize);
			if(showDamage) AddHeaderColumn("DMG", metrics.DamageWidth, column++, metrics.HeaderFontSize);
			AddHeaderColumn("RESULT", metrics.ResultWidth, column, metrics.HeaderFontSize);
		}

		private void AddHeaderColumn(string value, double width, int column, double fontSize)
		{
			_columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) }); AddHeader(value, column, fontSize);
		}

		private void AddHeader(string value, int column, double fontSize)
		{
			var label = Text(value, fontSize, FontWeights.Bold); label.TextAlignment = TextAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center; System.Windows.Controls.Grid.SetColumn(label, column); _columns.Children.Add(label);
		}

		private static double CompactExpandedWidth(PluginSettings settings)
		{
			var metrics = OverlayLayoutMetrics.For(HistoryLayout.Compact);
			return metrics.CompactExpandedWidth(settings.ShowHeroColumn, settings.ShowDamageColumn);
		}

		private static double CompactExpandedExtraWidth(PluginSettings settings, int rowCount) => rowCount > settings.VisibleRows ? 10 : 0;

		private static TextBlock Text(string text, double size, FontWeight weight) => new TextBlock { Text = text, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = weight };

		private static IReadOnlyList<CombatRow> CreatePreviewRows()
		{
			return new[]
			{
				PreviewRow(5, "TB_BaconShop_HERO_01", new SimulationProbabilities(.74, .04, .22), CombatOutcome.Tie, 0),
				PreviewRow(6, "TB_BaconShop_HERO_08", new SimulationProbabilities(.62, .03, .35), CombatOutcome.Win, 12),
				PreviewRow(7, "TB_BaconShop_HERO_16", new SimulationProbabilities(.96, .01, .03), CombatOutcome.Loss, -9, true)
			};
		}

		private static CombatRow PreviewRow(int turn, string hero, SimulationProbabilities probabilities, CombatOutcome outcome, int damage, bool ghost = false)
		{
			return new CombatRow(new CombatSnapshot(turn, turn, turn, hero, ghost, 40, 40)) { Probabilities = probabilities, Outcome = outcome, CombatDamage = damage, IsFinalized = true };
		}

		private sealed class RowVisual
		{
			private static bool _portraitFailureLogged;
			public RowVisual(HistoryLayout layout, bool showHero, bool showDamage)
			{
				var metrics = OverlayLayoutMetrics.For(layout);
				Layout = layout; ShowHero = showHero; Grid = new Grid { Height = metrics.RowHeight, Margin = new Thickness(0, 1, 0, 0) };
				var column = 0; AddColumn(metrics.TurnWidth); Turn = AddText(column++);
				PortraitImage = new Image { Stretch = Stretch.Uniform }; Portrait = new Border { Width = metrics.PortraitSize, Height = metrics.PortraitSize, CornerRadius = new CornerRadius(layout == HistoryLayout.Compact ? 2 : 3), BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), ClipToBounds = true, Child = PortraitImage };
				GhostMarker = Text("\u2620", metrics.AnomalyFontSize, FontWeights.Bold); GhostMarker.Foreground = Brushes.White; GhostMarker.Background = Brushes.Black; GhostMarker.HorizontalAlignment = HorizontalAlignment.Right; GhostMarker.VerticalAlignment = VerticalAlignment.Bottom; GhostMarker.Visibility = Visibility.Collapsed;
				if(showHero)
				{
					AddColumn(metrics.HeroWidth); var portraitCell = new Grid(); portraitCell.Children.Add(Portrait); portraitCell.Children.Add(GhostMarker); System.Windows.Controls.Grid.SetColumn(portraitCell, column++); Grid.Children.Add(portraitCell);
				}
				if(layout == HistoryLayout.Normal)
				{
					AddColumn(metrics.ProbabilityWidth); Win = AddText(column++); AddColumn(metrics.ProbabilityWidth); Tie = AddText(column++); AddColumn(metrics.ProbabilityWidth); Loss = AddText(column++);
				}
				else { AddColumn(metrics.ProbabilityWidth); Compact = AddText(column++); }
				if(showDamage) { AddColumn(metrics.DamageWidth); Damage = AddText(column++); }
				AddColumn(metrics.ResultWidth); var resultColumn = column;
				var result = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
				Outcome = Text(string.Empty, metrics.OutcomeFontSize, FontWeights.SemiBold); Outcome.VerticalAlignment = VerticalAlignment.Center; result.Children.Add(Outcome);
				AnomalyText = Text(string.Empty, metrics.AnomalyFontSize, FontWeights.Bold); AnomalyBadge = new Border { CornerRadius = new CornerRadius(3), Padding = new Thickness(layout == HistoryLayout.Compact ? 2 : 3, 0, layout == HistoryLayout.Compact ? 2 : 3, 1), Margin = new Thickness(layout == HistoryLayout.Compact ? 2 : 4, 0, 0, 0), BorderThickness = new Thickness(1), Child = AnomalyText, Visibility = Visibility.Collapsed }; result.Children.Add(AnomalyBadge);
				System.Windows.Controls.Grid.SetColumn(result, resultColumn); Grid.Children.Add(result);
			}

			public HistoryLayout Layout { get; }
			private bool ShowHero { get; }
			public Grid Grid { get; }
			private TextBlock Turn { get; }
			private Border Portrait { get; }
			private TextBlock? Win { get; }
			private TextBlock? Tie { get; }
			private TextBlock? Loss { get; }
			private TextBlock? Compact { get; }
			private TextBlock? Damage { get; }
			private TextBlock Outcome { get; }
			private Border AnomalyBadge { get; }
			private TextBlock AnomalyText { get; }
			private Image PortraitImage { get; }
			private TextBlock GhostMarker { get; }
			private string? _loadedHeroCardId;
			private Card? _loadedHeroCard;
			private bool _usingPreferredPortrait;
			private bool _portraitDownloadAttempted;
			private int _portraitRequestId;

			public void Update(CombatRow row, PluginSettings settings)
			{
				var culture = CultureInfo.CurrentCulture; Turn.Text = row.Snapshot.Turn.ToString(culture); var p = row.Probabilities;
				if(Layout == HistoryLayout.Normal) { Win!.Text = HistoryFormatting.NormalProbability(p?.Win, culture); Tie!.Text = HistoryFormatting.NormalProbability(p?.Tie, culture); Loss!.Text = HistoryFormatting.NormalProbability(p?.Loss, culture); }
				else Compact!.Text = HistoryFormatting.CompactProbabilities(p, culture);
				if(Damage != null) { var damage = row.CombatDamage.GetValueOrDefault(); Damage.Text = HistoryFormatting.CombatDamage(row.CombatDamage, culture); Damage.Foreground = !row.CombatDamage.HasValue ? Brushes.LightGray : damage > 0 ? Brushes.LightGreen : damage < 0 ? Brushes.Salmon : Brushes.Khaki; }
				Outcome.Text = HistoryFormatting.OutcomeLetter(row.Outcome); Outcome.Foreground = row.Outcome == CombatOutcome.Win ? Brushes.LightGreen : row.Outcome == CombatOutcome.Loss ? Brushes.Salmon : row.Outcome == CombatOutcome.Tie ? Brushes.Khaki : Brushes.LightGray;
				var marker = settings.ShowAnomalyStatus && row.Probabilities != null && row.Outcome != CombatOutcome.Unknown ? HistoryFormatting.AnomalyMarker(row.Anomaly) : string.Empty;
				AnomalyText.Text = marker; AnomalyBadge.Visibility = marker.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
				if(marker.Length > 0)
				{
					var extreme = row.Anomaly == AnomalySeverity.Extreme; AnomalyText.Foreground = extreme ? Brushes.White : Brushes.Black;
					AnomalyBadge.Background = extreme ? Brushes.OrangeRed : Brushes.Gold; AnomalyBadge.BorderBrush = extreme ? Brushes.LightSalmon : Brushes.Khaki;
				}
				if(ShowHero)
				{
					if(!string.Equals(_loadedHeroCardId, row.Snapshot.HeroCardId, StringComparison.Ordinal))
					{
						_loadedHeroCardId = row.Snapshot.HeroCardId; _loadedHeroCard = Database.GetCardFromId(_loadedHeroCardId); _portraitRequestId++; _portraitDownloadAttempted = false; SetBestCachedPortrait(_loadedHeroCard);
					}
					else if(!_usingPreferredPortrait && _loadedHeroCard != null)
					{
						var preferred = AssetDownloaders.cardPortraitDownloader?.TryGetAssetData(_loadedHeroCard, false);
						if(preferred != null) { PortraitImage.Source = preferred; PortraitImage.Stretch = Stretch.Uniform; Portrait.Background = Brushes.Black; _usingPreferredPortrait = true; }
						else RequestMissingPortrait(_loadedHeroCard);
					}
					GhostMarker.Visibility = row.Snapshot.IsGhost ? Visibility.Visible : Visibility.Collapsed;
				}
			}

			private void SetBestCachedPortrait(Card? card)
			{
				if(card == null) { PortraitImage.Source = null; Portrait.Background = Brushes.DimGray; _usingPreferredPortrait = false; return; }
				try
				{
					var preferred = AssetDownloaders.cardPortraitDownloader?.TryGetAssetData(card, false);
					var portrait = preferred ?? AssetDownloaders.cardTileDownloader?.TryGetAssetData(card, false);
					PortraitImage.Source = portrait; PortraitImage.Stretch = preferred != null ? Stretch.Uniform : Stretch.UniformToFill; Portrait.Background = portrait != null ? Brushes.Black : card.Background; _usingPreferredPortrait = preferred != null;
					if(preferred == null) RequestMissingPortrait(card);
				}
				catch(Exception ex)
				{
					PortraitImage.Source = null; Portrait.Background = card.Background; _usingPreferredPortrait = false;
					LogPortraitFailureOnce(ex);
				}
			}

			private async void RequestMissingPortrait(Card card)
			{
				var downloader = AssetDownloaders.cardPortraitDownloader; if(downloader == null || _portraitDownloadAttempted) return;
				var requestId = _portraitRequestId; _portraitDownloadAttempted = true;
				try
				{
					var portrait = await downloader.GetAssetData(card);
					if(requestId != _portraitRequestId || !ReferenceEquals(card, _loadedHeroCard) || portrait == null) return;
					PortraitImage.Source = portrait; PortraitImage.Stretch = Stretch.Uniform; Portrait.Background = Brushes.Black; _usingPreferredPortrait = true;
				}
				catch(Exception ex) { LogPortraitFailureOnce(ex); }
			}

			private static void LogPortraitFailureOnce(Exception exception)
			{
				if(_portraitFailureLogged) return;
				_portraitFailureLogged = true;
				PluginLog.Warn("hero portrait could not be loaded", exception);
			}

			private void AddColumn(double width) => Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
			private TextBlock AddText(int column) { var text = Text(string.Empty, OverlayLayoutMetrics.For(Layout).RowFontSize, FontWeights.SemiBold); text.TextAlignment = TextAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center; System.Windows.Controls.Grid.SetColumn(text, column); Grid.Children.Add(text); return text; }
		}
	}

	public sealed class OverlayPositionChangedEventArgs : EventArgs
	{
		public OverlayPositionChangedEventArgs(double horizontalOffset, double verticalOffset)
		{
			HorizontalOffset = horizontalOffset;
			VerticalOffset = verticalOffset;
		}

		public double HorizontalOffset { get; }
		public double VerticalOffset { get; }
	}
}
