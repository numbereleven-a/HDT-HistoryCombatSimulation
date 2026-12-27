using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace HistoryCombatSimulation
{
	public sealed class StatsWindow : Window
	{
		private static readonly int[] Ranges = { 25, 50, 100, 0 };
		private static readonly Brush WindowBackground = Frozen(25, 23, 33);
		private static readonly Brush SurfaceBackground = Frozen(36, 33, 48);
		private static readonly Brush HeaderBackground = Frozen(43, 39, 55);
		private static readonly Brush SubtleBorder = Frozen(64, 59, 82);
		private static readonly Brush MutedForeground = Frozen(184, 179, 204);
		private static readonly Brush ActiveButtonBackground = Frozen(112, 92, 224);
		private static readonly Brush InactiveButtonBackground = Frozen(52, 47, 68);
		private static readonly Brush GoodBrush = Brushes.LightGreen;
		private static readonly Brush BadBrush = Brushes.Salmon;
		private static readonly Brush NeutralBrush = MutedForeground;

		private readonly Action<int, bool, bool> _optionsChanged;
		private readonly Action _resetRequested;
		private readonly Dictionary<int, Button> _rangeButtons = new Dictionary<int, Button>();
		private readonly TextBlock _metaText = new TextBlock { FontSize = 12, Foreground = MutedForeground, VerticalAlignment = VerticalAlignment.Center };
		private readonly TextBlock _expectedText = new TextBlock { FontSize = 12, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
		private readonly CheckBox _onlyWinLoss = new CheckBox { Content = "Only W \u2194 L", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Count only pure win/loss flips (expected loss \u2192 win or expected win \u2192 loss), excluding ties." };
		private readonly CheckBox _showStatsOverlay = new CheckBox { Content = "Show compact anomaly summary overlay", Foreground = Brushes.White, Margin = new Thickness(0, 10, 0, 0) };
		private readonly TextBlock _modeNote = new TextBlock { FontSize = 11, Foreground = MutedForeground, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
		private readonly Button _resetButton = CreateActionButton("Reset", 82);
		private readonly TierRow _unusualRow;
		private readonly TierRow _veryUnusualRow;
		private readonly TierRow _extremeRow;
		private readonly TierRow _totalRow;
		private bool _updatingControls;
		private int _selectedRange = 100;

		public StatsWindow(CombatStatsSummary summary, PluginSettings settings, Action<int, bool, bool> optionsChanged, Action resetRequested)
		{
			_optionsChanged = optionsChanged;
			_resetRequested = resetRequested;
			Title = "Combat Statistics";
			Width = 470;
			Height = 435;
			MinWidth = 440;
			MinHeight = 395;
			ResizeMode = ResizeMode.CanResize;
			Background = WindowBackground;
			Foreground = Brushes.White;
			FontFamily = new FontFamily("Segoe UI");
			UseLayoutRounding = true;
			ConfigureOwner();

			var root = new Grid { Margin = new Thickness(14), Background = WindowBackground };
			root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
			root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

			var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
			var rangePanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
			DockPanel.SetDock(rangePanel, Dock.Right);
			foreach(var range in Ranges)
			{
				var captured = range;
				var button = new Button
				{
					Content = range == 0 ? "All" : range.ToString(CultureInfo.InvariantCulture),
					MinWidth = 40,
					MinHeight = 0,
					Height = 26,
					Padding = new Thickness(8, 0, 8, 0),
					Margin = new Thickness(4, 0, 0, 0),
					HorizontalContentAlignment = HorizontalAlignment.Center,
					VerticalContentAlignment = VerticalAlignment.Center,
					BorderBrush = SubtleBorder,
					ToolTip = range == 0 ? "Show all stored matches" : "Show the last " + range + " matches"
				};
				button.Click += (_, __) =>
				{
					if(_updatingControls || _selectedRange == captured) return;
					_selectedRange = captured;
					NotifyOptionsChanged();
				};
				_rangeButtons.Add(range, button);
				rangePanel.Children.Add(button);
			}
			header.Children.Add(rangePanel);
			header.Children.Add(new TextBlock { Text = "Combat Statistics", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
			Grid.SetRow(header, 0);
			root.Children.Add(header);

			var summaryCard = new Border
			{
				Background = SurfaceBackground,
				BorderBrush = SubtleBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(4),
				Padding = new Thickness(10, 8, 10, 8),
				Margin = new Thickness(0, 0, 0, 10)
			};
			var summaryStack = new StackPanel();
			var metaRow = new DockPanel();
			DockPanel.SetDock(_onlyWinLoss, Dock.Right);
			metaRow.Children.Add(_onlyWinLoss);
			metaRow.Children.Add(_metaText);
			summaryStack.Children.Add(metaRow);
			summaryStack.Children.Add(_expectedText);
			summaryCard.Child = summaryStack;
			Grid.SetRow(summaryCard, 1);
			root.Children.Add(summaryCard);

			var bodyStack = new StackPanel();
			var tableBorder = new Border { Background = SurfaceBackground, BorderBrush = SubtleBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
			var table = new Grid();
			table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
			table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });

			AddTableHeader(table);
			_unusualRow = AddTierRow(table, 1, "!", Brushes.Gold, Brushes.Black, Brushes.Khaki);
			_veryUnusualRow = AddTierRow(table, 2, "!!", Brushes.Gold, Brushes.Black, Brushes.Khaki);
			_extremeRow = AddTierRow(table, 3, "!!!", Brushes.OrangeRed, Brushes.White, Brushes.LightSalmon);
			_totalRow = AddTotalRow(table, 4);
			tableBorder.Child = table;
			bodyStack.Children.Add(tableBorder);
			bodyStack.Children.Add(_showStatsOverlay);
			bodyStack.Children.Add(_modeNote);
			Grid.SetRow(bodyStack, 2);
			root.Children.Add(bodyStack);

			var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
			var okButton = CreateActionButton("OK", 82);
			okButton.IsDefault = true;
			okButton.IsCancel = true;
			okButton.Click += (_, __) => Close();
			DockPanel.SetDock(okButton, Dock.Right);
			footer.Children.Add(okButton);
			_resetButton.HorizontalAlignment = HorizontalAlignment.Left;
			_resetButton.Click += (_, __) => ConfirmReset();
			footer.Children.Add(_resetButton);
			Grid.SetRow(footer, 3);
			root.Children.Add(footer);

			_onlyWinLoss.Checked += (_, __) => { if(!_updatingControls) NotifyOptionsChanged(); };
			_onlyWinLoss.Unchecked += (_, __) => { if(!_updatingControls) NotifyOptionsChanged(); };
			_showStatsOverlay.Checked += (_, __) => { if(!_updatingControls) NotifyOptionsChanged(); };
			_showStatsOverlay.Unchecked += (_, __) => { if(!_updatingControls) NotifyOptionsChanged(); };

			Content = root;
			Refresh(summary, settings);
		}

		public void Refresh(CombatStatsSummary summary, PluginSettings settings)
		{
			_updatingControls = true;
			try
			{
				_selectedRange = PluginSettings.NormalizeStatsRange(settings.StatsRangeMatches);
				_onlyWinLoss.IsChecked = settings.StatsOnlyWinLoss;
				_showStatsOverlay.IsChecked = settings.ShowStatsOverlay;
				UpdateRangeButtons();

				var culture = CultureInfo.CurrentCulture;
				var combatWord = summary.CombatCount == 1 ? "combat" : "combats";
				if(summary.MatchCount == 0)
					_metaText.Text = "No recorded matches yet";
				else if(summary.TotalStoredMatches > summary.MatchCount)
					_metaText.Text = string.Format(culture, "Last {0} of {1} matches \u00B7 {2} {3}", summary.MatchCount, summary.TotalStoredMatches, summary.CombatCount, combatWord);
				else
					_metaText.Text = string.Format(culture, "{0} {1} \u00B7 {2} {3}", summary.MatchCount, summary.MatchCount == 1 ? "match" : "matches", summary.CombatCount, combatWord);

				UpdateExpectedText(summary, culture);

				var unusualLabel = settings.StrictAnomalies ? "miss" : "\u2265" + settings.UnusualExpectedPercent.ToString("0", culture) + "%";
				var veryLabel = settings.StrictAnomalies ? "\u226580%" : "\u2265" + settings.VeryUnusualExpectedPercent.ToString("0", culture) + "%";
				var extremeLabel = settings.StrictAnomalies ? "\u226595%" : "\u2265" + settings.ExtremeExpectedPercent.ToString("0", culture) + "%";

				_unusualRow.Update(unusualLabel, summary.Unusual, culture);
				_veryUnusualRow.Update(veryLabel, summary.VeryUnusual, culture);
				_extremeRow.Update(extremeLabel, summary.Extreme, culture);
				_totalRow.Update(string.Empty, summary.Total, culture);

				_resetButton.IsEnabled = summary.TotalStoredMatches > 0;
				var rules = settings.StrictAnomalies ? "Strict anomaly rules" : "Custom threshold rules";
				var filter = settings.StatsOnlyWinLoss ? " (pure W\u2194L flips only)." : ".";
				_modeNote.Text = "Lucky (+): result beat the most likely simulation. Unlucky (\u2212): worse. " + rules + filter;
			}
			finally
			{
				_updatingControls = false;
			}
		}

		private void UpdateExpectedText(CombatStatsSummary summary, CultureInfo culture)
		{
			_expectedText.Inlines.Clear();
			if(summary.CombatCount == 0)
			{
				_expectedText.Inlines.Add(new Run("Finish a Solo Battlegrounds match with simulation results to populate statistics.") { Foreground = NeutralBrush });
				return;
			}
			AppendOutcomeMetric("W ", summary.ActualWins, summary.ExpectedWins, invertGood: false, culture);
			_expectedText.Inlines.Add(new Run("    "));
			AppendOutcomeMetric("T ", summary.ActualTies, summary.ExpectedTies, invertGood: false, culture, neutralDiff: true);
			_expectedText.Inlines.Add(new Run("    "));
			AppendOutcomeMetric("L ", summary.ActualLosses, summary.ExpectedLosses, invertGood: true, culture);
		}

		private void AppendOutcomeMetric(string label, int actual, double expected, bool invertGood, CultureInfo culture, bool neutralDiff = false)
		{
			var rounded = Math.Round(actual - expected, 1, MidpointRounding.AwayFromZero);
			_expectedText.Inlines.Add(new Run(label) { FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
			_expectedText.Inlines.Add(new Run(string.Format(culture, "{0}/{1:0.0} (", actual, expected)) { Foreground = Brushes.White });
			var sign = rounded > 0 ? "+" : rounded < 0 ? "\u2212" : string.Empty;
			var brush = neutralDiff || rounded == 0
				? NeutralBrush
				: (rounded > 0) != invertGood ? GoodBrush : BadBrush;
			_expectedText.Inlines.Add(new Run(sign + Math.Abs(rounded).ToString("0.0", culture)) { Foreground = brush, FontWeight = FontWeights.SemiBold });
			_expectedText.Inlines.Add(new Run(")") { Foreground = Brushes.White });
		}

		private void UpdateRangeButtons()
		{
			foreach(var pair in _rangeButtons)
			{
				var active = pair.Key == _selectedRange;
				pair.Value.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
				pair.Value.Background = active ? ActiveButtonBackground : InactiveButtonBackground;
				pair.Value.Foreground = active ? Brushes.White : MutedForeground;
			}
		}

		private void NotifyOptionsChanged() =>
			_optionsChanged(_selectedRange, _onlyWinLoss.IsChecked == true, _showStatsOverlay.IsChecked == true);

		private void ConfirmReset()
		{
			var answer = MessageBox.Show(this, "Clear all recorded combat statistics?", "Reset Statistics", MessageBoxButton.YesNo, MessageBoxImage.Question);
			if(answer == MessageBoxResult.Yes)
				_resetRequested();
		}

		private void ConfigureOwner()
		{
			var owner = Application.Current?.MainWindow;
			if(owner == null || ReferenceEquals(owner, this) || new WindowInteropHelper(owner).Handle == IntPtr.Zero)
			{
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
				return;
			}
			try
			{
				Owner = owner;
				WindowStartupLocation = WindowStartupLocation.CenterOwner;
			}
			catch(InvalidOperationException)
			{
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
			}
		}

		private static Button CreateActionButton(string content, double width) => new Button
		{
			Content = content,
			Width = width,
			Height = 28,
			MinHeight = 0,
			Padding = new Thickness(8, 0, 8, 0),
			Background = InactiveButtonBackground,
			Foreground = Brushes.White,
			BorderBrush = SubtleBorder,
			HorizontalContentAlignment = HorizontalAlignment.Center,
			VerticalContentAlignment = VerticalAlignment.Center
		};

		private static Brush Frozen(byte r, byte g, byte b)
		{
			var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
			brush.Freeze();
			return brush;
		}

		private static void AddTableHeader(Grid table)
		{
			table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			var headerBg = new Border { Background = HeaderBackground, BorderBrush = SubtleBorder, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(3, 3, 0, 0) };
			Grid.SetRow(headerBg, 0);
			Grid.SetColumnSpan(headerBg, 4);
			table.Children.Add(headerBg);
			AddHeaderCell(table, 0, "Tier", HorizontalAlignment.Left);
			AddHeaderCell(table, 1, "Lucky (+)", HorizontalAlignment.Right);
			AddHeaderCell(table, 2, "Unlucky (\u2212)", HorizontalAlignment.Right);
			AddHeaderCell(table, 3, "Net", HorizontalAlignment.Right);
		}

		private static void AddHeaderCell(Grid table, int column, string text, HorizontalAlignment alignment)
		{
			var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = MutedForeground, HorizontalAlignment = alignment, Margin = new Thickness(10, 6, 10, 6) };
			Grid.SetRow(label, 0);
			Grid.SetColumn(label, column);
			table.Children.Add(label);
		}

		private static TierRow AddTierRow(Grid table, int rowIndex, string badgeText, Brush badgeBg, Brush badgeFg, Brush badgeBorder)
		{
			table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			var divider = new Border { BorderBrush = SubtleBorder, BorderThickness = new Thickness(0, 0, 0, 1) };
			Grid.SetRow(divider, rowIndex);
			Grid.SetColumnSpan(divider, 4);
			table.Children.Add(divider);

			var labelPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 6, 6, 6) };
			var badge = new Border
			{
				Background = badgeBg,
				BorderBrush = badgeBorder,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(3),
				MinWidth = 26,
				Padding = new Thickness(4, 0, 4, 1),
				Child = new TextBlock { Text = badgeText, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = badgeFg, HorizontalAlignment = HorizontalAlignment.Center }
			};
			var desc = new TextBlock { FontSize = 12, Foreground = MutedForeground, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
			labelPanel.Children.Add(badge);
			labelPanel.Children.Add(desc);
			Grid.SetRow(labelPanel, rowIndex);
			Grid.SetColumn(labelPanel, 0);
			table.Children.Add(labelPanel);

			return CreateNumericCells(table, rowIndex, desc, bold: false);
		}

		private static TierRow AddTotalRow(Grid table, int rowIndex)
		{
			table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			var bg = new Border { Background = HeaderBackground, CornerRadius = new CornerRadius(0, 0, 3, 3) };
			Grid.SetRow(bg, rowIndex);
			Grid.SetColumnSpan(bg, 4);
			table.Children.Add(bg);

			var label = new TextBlock { Text = "Total", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 7, 6, 7) };
			Grid.SetRow(label, rowIndex);
			Grid.SetColumn(label, 0);
			table.Children.Add(label);

			return CreateNumericCells(table, rowIndex, null, bold: true);
		}

		private static TierRow CreateNumericCells(Grid table, int rowIndex, TextBlock? description, bool bold)
		{
			var weight = bold ? FontWeights.Bold : FontWeights.SemiBold;
			var lucky = new TextBlock { FontSize = 12, FontWeight = weight, Foreground = GoodBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 6, 10, 6) };
			var unlucky = new TextBlock { FontSize = 12, FontWeight = weight, Foreground = BadBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 6, 10, 6) };
			var net = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 6, 10, 6) };
			Grid.SetRow(lucky, rowIndex); Grid.SetColumn(lucky, 1); table.Children.Add(lucky);
			Grid.SetRow(unlucky, rowIndex); Grid.SetColumn(unlucky, 2); table.Children.Add(unlucky);
			Grid.SetRow(net, rowIndex); Grid.SetColumn(net, 3); table.Children.Add(net);
			return new TierRow(description, lucky, unlucky, net);
		}

		private sealed class TierRow
		{
			private readonly TextBlock? _description;
			private readonly TextBlock _lucky;
			private readonly TextBlock _unlucky;
			private readonly TextBlock _net;

			public TierRow(TextBlock? description, TextBlock lucky, TextBlock unlucky, TextBlock net)
			{
				_description = description;
				_lucky = lucky;
				_unlucky = unlucky;
				_net = net;
			}

			public void Update(string description, AnomalyTierBalance balance, CultureInfo culture)
			{
				if(_description != null) _description.Text = description;
				_lucky.Text = balance.Lucky.ToString(culture);
				_unlucky.Text = balance.Unlucky.ToString(culture);
				var net = balance.Net;
				_net.Text = (net > 0 ? "+" : net < 0 ? "\u2212" : string.Empty) + Math.Abs(net).ToString(culture);
				_net.Foreground = net > 0 ? GoodBrush : net < 0 ? BadBrush : NeutralBrush;
			}
		}
	}
}
