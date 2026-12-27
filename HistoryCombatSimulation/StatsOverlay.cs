using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Hearthstone_Deck_Tracker.Utility.Extensions;
using HdtApi = Hearthstone_Deck_Tracker.API.Core;

namespace HistoryCombatSimulation
{
	public sealed class StatsOverlay
	{
		private static readonly Brush CardBackground = Frozen(145, 10, 12, 15);
		private static readonly Brush CardBorder = Frozen(110, 120, 128, 140);

		private readonly Canvas _layer = new Canvas { Visibility = Visibility.Collapsed };
		private readonly SolidColorBrush _background = new SolidColorBrush(Color.FromArgb(224, 18, 20, 23));
		private readonly SolidColorBrush _headerBackground = new SolidColorBrush(Colors.Transparent);
		private readonly ScaleTransform _scaleTransform = new ScaleTransform(1, 1);
		private readonly Border _visual;
		private readonly StackPanel _content = new StackPanel();
		private readonly Border _header = new Border { CornerRadius = new CornerRadius(3) };
		private readonly TextBlock _title = Text("ANOMALIES", 10, FontWeights.Bold);
		private readonly Button _openWindow = new Button { Content = "\u03A3", Width = 18, Height = 16, MinWidth = 0, MinHeight = 0, FontSize = 10, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Open Combat Statistics" };
		private readonly Button _collapse = new Button { Content = "\u2212", Width = 18, Height = 16, MinWidth = 0, MinHeight = 0, FontSize = 10, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Collapse" };
		private readonly StackPanel _body = new StackPanel();
		private readonly TextBlock _summaryLine = Text(string.Empty, 10, FontWeights.Normal);
		private readonly TileVisual _unusualTile;
		private readonly TileVisual _veryTile;
		private readonly TileVisual _extremeTile;
		private readonly TileVisual _totalTile;

		private Canvas? _canvas;
		private bool _attached;
		private bool _collapsed;
		private double _expandedWidth = double.NaN;
		private bool _dragging;
		private bool _dragMoved;
		private Point _dragStart;
		private double _dragLeft;
		private double _dragTop;
		private PluginSettings? _lastSettings;
		private bool _hasAppliedPosition;
		private OverlaySide _appliedSide;
		private double _appliedScale;
		private double _appliedHorizontalOffset;
		private double _appliedVerticalOffset;
		private int _appliedRangeMatches;
		private bool _appliedOnlyWinLoss;
		private double _appliedCanvasWidth = double.NaN;

		public event EventHandler<OverlayPositionChangedEventArgs>? PositionChanged;
		public event EventHandler? StatisticsRequested;

		public StatsOverlay()
		{
			_visual = new Border { Background = _background, CornerRadius = new CornerRadius(5), Padding = new Thickness(6), IsHitTestVisible = true };
			_header.ToolTip = "Lucky (+) vs Unlucky (\u2212) anomalies across recent Solo Battlegrounds matches.";
			var headerRow = new DockPanel();
			DockPanel.SetDock(_collapse, Dock.Right);
			DockPanel.SetDock(_openWindow, Dock.Right);
			headerRow.Children.Add(_collapse);
			headerRow.Children.Add(_openWindow);
			_title.VerticalAlignment = VerticalAlignment.Center;
			headerRow.Children.Add(_title);
			_header.Background = _headerBackground;
			_header.Child = headerRow;

			_summaryLine.Margin = new Thickness(0, 4, 0, 4);
			var tiles = new Grid();
			for(var i = 0; i < 4; i++)
				tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
			_unusualTile = AddTile(tiles, 0, "!", Brushes.Gold);
			_veryTile = AddTile(tiles, 1, "!!", Brushes.Gold);
			_extremeTile = AddTile(tiles, 2, "!!!", Brushes.OrangeRed);
			_totalTile = AddTile(tiles, 3, "ALL", Brushes.White);

			_body.Children.Add(_summaryLine);
			_body.Children.Add(tiles);
			_content.Children.Add(_header);
			_content.Children.Add(_body);
			_visual.Child = _content;
			_layer.Children.Add(_visual);

			_visual.MouseLeftButtonDown += BeginDrag;
			_visual.MouseMove += Drag;
			_visual.MouseLeftButtonUp += EndDrag;
			_visual.LostMouseCapture += (_, __) => FinishDrag(releaseCapture: false);
			_collapse.Click += (_, __) => ToggleCollapsed();
			_openWindow.Click += (_, __) => StatisticsRequested?.Invoke(this, EventArgs.Empty);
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
			OverlayExtensions.SetIsOverlayHitTestVisible(_openWindow, true);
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
			OverlayExtensions.SetIsOverlayHitTestVisible(_openWindow, false);
			OverlayExtensions.SetIsOverlayHitTestVisible(_collapse, false);
			OverlayExtensions.SetIsOverlayHitTestVisible(_visual, false);
			OverlayExtensions.SetIsOverlayHoverVisible(_visual, false);
			_canvas?.Children.Remove(_layer);
			_lastSettings = null;
			_layer.Visibility = Visibility.Collapsed;
			_canvas = null;
			_attached = false;
			_expandedWidth = double.NaN;
			_hasAppliedPosition = false;
			_appliedCanvasWidth = double.NaN;
		}

		public void Hide() => _layer.Visibility = Visibility.Collapsed;

		public void Update(CombatStatsSummary summary, PluginSettings settings, bool shouldShow)
		{
			if(!_attached || !settings.Enabled || !settings.ShowStatsOverlay || !shouldShow)
			{
				Hide();
				return;
			}
			settings.Normalize();
			var previousLeft = Canvas.GetLeft(_layer);
			var previousTop = Canvas.GetTop(_layer);
			var headerShapeChanged = !_hasAppliedPosition
				|| _appliedRangeMatches != settings.StatsRangeMatches
				|| _appliedOnlyWinLoss != settings.StatsOnlyWinLoss;
			var positionInputChanged = headerShapeChanged
				|| _appliedSide != settings.Side
				|| Math.Abs(_appliedScale - settings.Scale) >= .001
				|| Math.Abs(_appliedHorizontalOffset - settings.StatsHorizontalOffset) >= .01
				|| Math.Abs(_appliedVerticalOffset - settings.StatsVerticalOffset) >= .01;
			if(headerShapeChanged) _expandedWidth = double.NaN;
			var canvasWidth = _canvas?.ActualWidth ?? double.NaN;
			var canvasWidthUnchanged = IsFinite(canvasWidth) && Math.Abs(_appliedCanvasWidth - canvasWidth) < .1;

			_lastSettings = settings;
			var culture = CultureInfo.CurrentCulture;
			var rangeLabel = settings.StatsRangeMatches == 0 ? "ALL" : settings.StatsRangeMatches.ToString(culture) + "G";
			_title.Text = settings.StatsOnlyWinLoss ? "ANOMALIES \u00B7 " + rangeLabel + " \u00B7 W\u2194L" : "ANOMALIES \u00B7 " + rangeLabel;

			UpdateSummaryLine(summary, culture);
			_unusualTile.Update(summary.Unusual, culture);
			_veryTile.Update(summary.VeryUnusual, culture);
			_extremeTile.Update(summary.Extreme, culture);
			_totalTile.Update(summary.Total, culture);
			_body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
			_visual.Width = _collapsed && IsFinite(_expandedWidth) ? _expandedWidth : double.NaN;

			MeasureLayer();
			if(!_collapsed) _expandedWidth = _visual.DesiredSize.Width;
			if(IsFinite(previousLeft) && (_dragging || !positionInputChanged && canvasWidthUnchanged))
				PreserveTopLeft(settings, previousLeft, previousTop);
			else
				Position(settings);

			RememberAppliedPosition(settings);
			ApplyInteraction(settings);
			ApplyBackground(settings);
			_layer.Opacity = settings.Opacity;
			_scaleTransform.ScaleX = settings.Scale;
			_scaleTransform.ScaleY = settings.Scale;
			_layer.RenderTransform = _scaleTransform;
			_layer.Visibility = Visibility.Visible;
		}

		private void UpdateSummaryLine(CombatStatsSummary summary, CultureInfo culture)
		{
			_summaryLine.Inlines.Clear();
			if(summary.CombatCount == 0)
			{
				_summaryLine.Inlines.Add(new Run("No recorded matches yet") { Foreground = Brushes.LightGray });
				return;
			}
			_summaryLine.Inlines.Add(new Run("N " + summary.CombatCount.ToString(culture) + "   ") { Foreground = Brushes.LightGray });
			AppendDiff("W ", summary.ActualWins - summary.ExpectedWins, invertGood: false, culture);
			_summaryLine.Inlines.Add(new Run("   "));
			AppendDiff("L ", summary.ActualLosses - summary.ExpectedLosses, invertGood: true, culture);
		}

		private void AppendDiff(string prefix, double diff, bool invertGood, CultureInfo culture)
		{
			var rounded = Math.Round(diff, 1, MidpointRounding.AwayFromZero);
			_summaryLine.Inlines.Add(new Run(prefix) { Foreground = Brushes.LightGray });
			var sign = rounded > 0 ? "+" : rounded < 0 ? "\u2212" : string.Empty;
			var brush = rounded == 0
				? Brushes.LightGray
				: (rounded > 0) != invertGood ? Brushes.LightGreen : Brushes.Salmon;
			_summaryLine.Inlines.Add(new Run(sign + Math.Abs(rounded).ToString("0.0", culture)) { Foreground = brush, FontWeight = FontWeights.SemiBold });
		}

		private void MeasureLayer()
		{
			(_header.Child as UIElement)?.InvalidateMeasure();
			_header.InvalidateMeasure();
			_content.InvalidateMeasure();
			_visual.InvalidateMeasure();
			_visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			_layer.Width = _visual.DesiredSize.Width;
			_layer.Height = _visual.DesiredSize.Height;
		}

		private void Position(PluginSettings settings)
		{
			var canvas = _canvas;
			if(canvas == null || canvas.ActualWidth <= 0)
				return;
			MeasureLayer();
			var scaledWidth = _layer.Width * settings.Scale;
			var left = settings.Side == OverlaySide.Left
				? settings.StatsHorizontalOffset
				: canvas.ActualWidth - scaledWidth - settings.StatsHorizontalOffset;
			Canvas.SetLeft(_layer, left);
			Canvas.SetTop(_layer, settings.StatsVerticalOffset);
		}

		private void PreserveTopLeft(PluginSettings settings, double left, double top)
		{
			if(_canvas == null || _canvas.ActualWidth <= 0)
				return;
			Canvas.SetLeft(_layer, left);
			Canvas.SetTop(_layer, IsFinite(top) ? top : settings.StatsVerticalOffset);
		}

		private void RememberAppliedPosition(PluginSettings settings)
		{
			_hasAppliedPosition = true;
			_appliedSide = settings.Side;
			_appliedScale = settings.Scale;
			_appliedHorizontalOffset = settings.StatsHorizontalOffset;
			_appliedVerticalOffset = settings.StatsVerticalOffset;
			_appliedRangeMatches = settings.StatsRangeMatches;
			_appliedOnlyWinLoss = settings.StatsOnlyWinLoss;
			_appliedCanvasWidth = _canvas?.ActualWidth ?? double.NaN;
		}

		private void ToggleCollapsed()
		{
			var left = Canvas.GetLeft(_layer);
			var top = Canvas.GetTop(_layer);
			if(!_collapsed)
			{
				MeasureLayer();
				_expandedWidth = _visual.DesiredSize.Width;
				_collapsed = true;
				if(IsFinite(_expandedWidth)) _visual.Width = _expandedWidth;
			}
			else
			{
				_collapsed = false;
				_visual.Width = double.NaN;
			}
			_collapse.Content = _collapsed ? "+" : "\u2212";
			_collapse.ToolTip = _collapsed ? "Expand" : "Collapse";
			_body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
			MeasureLayer();
			if(IsFinite(left)) Canvas.SetLeft(_layer, left);
			if(IsFinite(top)) Canvas.SetTop(_layer, top);
		}

		private void ApplyBackground(PluginSettings settings)
		{
			var opacity = (byte)Math.Round(settings.BackgroundOpacity * 255);
			_background.Color = Color.FromArgb(settings.BackgroundMode == OverlayBackgroundMode.Full ? opacity : (byte)0, 18, 20, 23);
			_headerBackground.Color = Color.FromArgb(settings.BackgroundMode == OverlayBackgroundMode.Header ? opacity : (byte)0, 18, 20, 23);
		}

		private void ApplyInteraction(PluginSettings settings)
		{
			var unlocked = !settings.LockOverlayPosition;
			_visual.IsHitTestVisible = true;
			_visual.Cursor = unlocked ? Cursors.SizeAll : Cursors.Arrow;
			OverlayExtensions.SetIsOverlayHitTestVisible(_visual, unlocked);
		}

		private void BeginDrag(object sender, MouseButtonEventArgs e)
		{
			var canvas = _canvas;
			if(canvas == null || _lastSettings == null || _lastSettings.LockOverlayPosition || _collapse.IsMouseOver || _openWindow.IsMouseOver)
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

		private void Drag(object sender, MouseEventArgs e)
		{
			var canvas = _canvas;
			if(!_dragging || _lastSettings == null || canvas == null || e.LeftButton != MouseButtonState.Pressed)
				return;
			var current = e.GetPosition(canvas);
			var left = _dragLeft + current.X - _dragStart.X;
			var top = _dragTop + current.Y - _dragStart.Y;
			Canvas.SetLeft(_layer, left);
			Canvas.SetTop(_layer, top);
			var scaledWidth = _layer.Width * _lastSettings.Scale;
			var horizontalOffset = OverlayPositionPolicy.HorizontalOffsetFromLeft(_lastSettings.Side, canvas.ActualWidth, scaledWidth, left);
			_lastSettings.SetStatsPosition(horizontalOffset, top);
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
			_lastSettings?.Normalize();
			if(_lastSettings != null)
				PositionChanged?.Invoke(this, new OverlayPositionChangedEventArgs(_lastSettings.StatsHorizontalOffset, _lastSettings.StatsVerticalOffset));
		}

		private static TileVisual AddTile(Grid grid, int column, string caption, Brush captionBrush)
		{
			var title = Text(caption, 9, FontWeights.Bold);
			title.Foreground = captionBrush;
			title.HorizontalAlignment = HorizontalAlignment.Center;
			var net = Text("0", 11, FontWeights.Bold);
			net.HorizontalAlignment = HorizontalAlignment.Center;
			var pair = Text("0/0", 9, FontWeights.Normal);
			pair.Foreground = Brushes.LightGray;
			pair.HorizontalAlignment = HorizontalAlignment.Center;

			var stack = new StackPanel();
			stack.Children.Add(title);
			stack.Children.Add(net);
			stack.Children.Add(pair);

			var card = new Border
			{
				Background = CardBackground,
				BorderBrush = CardBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(3),
				Padding = new Thickness(2, 3, 2, 3),
				Margin = new Thickness(column == 0 ? 0 : 2, 0, column == 3 ? 0 : 2, 0),
				Child = stack
			};
			Grid.SetColumn(card, column);
			grid.Children.Add(card);
			return new TileVisual(net, pair);
		}

		private static TextBlock Text(string text, double size, FontWeight weight) =>
			new TextBlock { Text = text, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = weight };

		private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

		private static Brush Frozen(byte a, byte r, byte g, byte b)
		{
			var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
			brush.Freeze();
			return brush;
		}

		private sealed class TileVisual
		{
			private readonly TextBlock _net;
			private readonly TextBlock _pair;

			public TileVisual(TextBlock net, TextBlock pair)
			{
				_net = net;
				_pair = pair;
			}

			public void Update(AnomalyTierBalance balance, CultureInfo culture)
			{
				var net = balance.Net;
				_net.Text = (net > 0 ? "+" : net < 0 ? "\u2212" : string.Empty) + Math.Abs(net).ToString(culture);
				_net.Foreground = net > 0 ? Brushes.LightGreen : net < 0 ? Brushes.Salmon : Brushes.LightGray;
				_pair.Text = balance.Lucky.ToString(culture) + "/" + balance.Unlucky.ToString(culture);
			}
		}
	}
}
