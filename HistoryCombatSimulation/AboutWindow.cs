using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HistoryCombatSimulation
{
	internal sealed class AboutWindow : Window
	{
		private const string Address = "UQCPR4mSZ_FgQ54Ng-0pHg8ZuBA3OtPQFccw9CKCyFGWBPFU";
		private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(192, 175, 255));

		public AboutWindow(Window owner)
		{
			Owner = owner;
			Title = "About";
			ShowInTaskbar = false;
			WindowStartupLocation = WindowStartupLocation.CenterOwner;
			ResizeMode = ResizeMode.NoResize;
			SizeToContent = SizeToContent.WidthAndHeight;
			Background = new SolidColorBrush(Color.FromRgb(25, 23, 33));
			UseLayoutRounding = true;
			var panel = new StackPanel { Margin = new Thickness(20), Background = Background };
			var title = LabelText("History Combat Simulation", 26);
			title.Inlines.Add(new Run("  " + PluginVersion.Display) { FontSize = 17, Foreground = Accent });
			panel.Children.Add(title);
			panel.Children.Add(LabelText("Project and development support", 14));

			var columns = new UniformGrid { Rows = 1, Margin = new Thickness(0, 18, 0, 18) };
			columns.Children.Add(Column("GitHub", "GitHub.png", VersionChecker.DefaultRepository,
				"https://github.com/" + VersionChecker.DefaultRepository));
			columns.Children.Add(Column("Boosty", "Boosty.png", "boosty.to/numbereleven", "https://boosty.to/numbereleven"));
			columns.Children.Add(Column("Telegram Wallet", "TON.png", "USDT (Tether) on TON"));
			panel.Children.Add(columns);

			var wallet = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(43, 39, 55)) };
			var copy = new Button { Content = "Copy address", MinWidth = 120, Height = 30, Margin = new Thickness(6) };
			var address = new TextBox
			{
				Text = Address, IsReadOnly = true, FontFamily = new FontFamily("Consolas"),
				FontSize = 15, Foreground = Brushes.White, Background = Brushes.Transparent,
				BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
				HorizontalContentAlignment = HorizontalAlignment.Center
			};
			copy.Click += (sender, args) =>
			{
				try
				{
					Clipboard.SetText(Address);
					copy.Content = "Copied";
				}
				catch (ExternalException)
				{
					address.Focus();
					address.SelectAll();
					copy.Content = "Press Ctrl+C";
				}
			};
			DockPanel.SetDock(copy, Dock.Right);
			wallet.Children.Add(copy);
			wallet.Children.Add(address);
			panel.Children.Add(wallet);
			var close = new Button
			{
				Content = "OK", Width = 90, Height = 28, IsCancel = true,
				Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center
			};
			panel.Children.Add(close);
			Content = new Viewbox { Child = panel, StretchDirection = StretchDirection.DownOnly,
				MaxWidth = SystemParameters.WorkArea.Width - 24, MaxHeight = SystemParameters.WorkArea.Height - 48 };
		}

		private static TextBlock LabelText(string text, double size)
		{
			return new TextBlock
			{
				Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
				Foreground = Brushes.White, FontSize = size, FontWeight = size > 14 ? FontWeights.SemiBold : FontWeights.Normal
			};
		}

		private static StackPanel Column(string title, string resource, string caption, string? url = null)
		{
			var panel = new StackPanel { Width = 220 };
			panel.Children.Add(LabelText(title, 17));
			using (var stream = typeof(AboutWindow).Assembly.GetManifestResourceStream(resource))
			{
				var image = new Image
				{
					Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad),
					Width = 180, Height = 180, Margin = new Thickness(0, 10, 0, 10)
				};
				RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
				panel.Children.Add(image);
			}
			var label = LabelText("", 13);
			if (url == null)
				label.Text = caption;
			else
			{
				var link = new Hyperlink(new Run(caption)) { Foreground = Accent, ToolTip = url };
				link.Click += (sender, args) => SettingsWindow.OpenPage(url);
				label.Inlines.Add(link);
			}
			panel.Children.Add(label);
			return panel;
		}
	}
}
